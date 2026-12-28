package hehs.inkcanvas.qiqi.cloud

import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.text.InputType
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkChoice
import hehs.inkcanvas.qiqi.InkSheet
import hehs.inkcanvas.qiqi.LocalBoardStore
import hehs.inkcanvas.qiqi.lab.LabSeries
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

/** Consent, background revocation, and a single latest-frame slot for cloud experiment charts. */
internal class CloudLabTools(
    private val host: FeatureHost,
    private val create: () -> CloudSession = { CloudSession(host.activity.cacheDir, LocalBoardStore(host.activity.filesDir)) },
) : AutoCloseable {
    private class Visit(val session: CloudSession, val first: LabSeries?, val shareState: ((Boolean) -> Unit)?) {
        val canceled = AtomicBoolean()
        var owned: CloudPresentation? = null // Written and stopped on the same network executor.
        var address = ""
        var email = ""
        var busy = false
        var status = ""
        var items = emptyList<CloudPresentation>()
        var watchVersion = 0
        var sent = 0
        var nextSend = 0L
        var sending = false
        var latest: LabSeries? = null
    }

    private val main = Handler(Looper.getMainLooper())
    private val network = Executors.newSingleThreadExecutor()
    private val ui get() = host.ui
    private var visit: Visit? = null
    private var sheet: InkSheet? = null
    private var viewer: CloudLabViewer? = null
    private var addressInput: EditText? = null
    private var emailInput: EditText? = null
    private var passwordInput: EditText? = null
    private var watchTimeout: Runnable? = null
    private var closed = false

    fun open() {
        if (closed || visit != null) return
        val owner = Visit(create(), null, null)
        visit = owner
        render(owner)
    }

    fun share(frame: LabSeries, state: (Boolean) -> Unit) {
        if (closed || visit != null) { state(false); return }
        val owner = Visit(create(), frame, state)
        visit = owner
        render(owner)
    }

    fun offer(frame: LabSeries) {
        val owner = visit ?: return
        val authorized = owner.first?.json ?: return
        val sequence = frame.json.getInt("seq")
        if (owner.sent == 0 || sequence <= owner.sent ||
            sequence <= (owner.latest?.json?.getInt("seq") ?: 0)) return
        if (frame.json.getString("title") != authorized.getString("title") ||
            frame.json.getBoolean("running") && !authorized.getBoolean("running")) {
            stopPublishing()
            return
        }
        owner.latest = frame
        scheduleSend(owner)
    }

    private fun scheduleSend(owner: Visit) {
        if (!active(owner) || owner.sending || owner.latest == null) return
        owner.sending = true
        later(owner, (owner.nextSend - SystemClock.uptimeMillis()).coerceAtLeast(0)) {
            val frame = requireNotNull(owner.latest)
            owner.latest = null
            owner.sent = frame.json.getInt("seq")
            owner.nextSend = SystemClock.uptimeMillis() + 350
            submit(owner, { presentations.publishLab(requireNotNull(owner.owned), frame) }) { result ->
                owner.sending = false
                if (result.isFailure) endShare(result.exceptionOrNull()) else scheduleSend(owner)
            }
        }
    }

    private fun authenticate(owner: Visit) {
        val address = addressInput?.text?.toString()?.trim() ?: return
        val email = emailInput?.text?.toString()?.trim() ?: return
        val password = passwordInput?.text?.toString() ?: return
        owner.address = address
        owner.email = email
        loading(owner)
        submit(owner, { login(address, email, password, realTime = true) }) { result ->
            owner.busy = false
            if (result.isFailure) showFailure(owner, result.exceptionOrNull())
            else if (owner.first == null) refresh(owner) else render(owner)
        }
    }

    private fun startShare(owner: Visit, frame: LabSeries) {
        if (!active(owner) || owner.busy || !owner.session.signedIn) return
        loading(owner)
        submit(owner, {
            val entry = presentations.createLab(frame.json.getString("title"))
            owner.owned = entry
            if (!owner.canceled.get()) presentations.publishLab(entry, frame)
        }) { result ->
            owner.busy = false
            if (result.isFailure) endShare(result.exceptionOrNull()) else {
                owner.sent = frame.json.getInt("seq")
                owner.nextSend = SystemClock.uptimeMillis() + 350
                clearSheet()
                owner.shareState?.invoke(true)
                later(owner, 1_800_000) { endShare(null) }
            }
        }
    }

    private fun endShare(failure: Throwable?) {
        if (failure != null) host.message(failureText(failure))
        stopPublishing()
    }

    private fun refresh(owner: Visit) {
        if (!active(owner) || owner.busy || !owner.session.signedIn) return
        loading(owner)
        submit(owner, { presentations.listLab() }) { result ->
            owner.busy = false
            result.fold({ owner.items = it; render(owner) }, { showFailure(owner, it) })
        }
    }

    private fun watch(owner: Visit, entry: CloudPresentation) {
        clearSheet()
        val version = ++owner.watchVersion
        val view = CloudLabViewer(host, entry.title) {
            if (viewing(owner, version)) returnToList(owner)
        }
        viewer = view
        view.show()
        deadline(owner, version, 20_000)
        readNext(owner, version, entry, after = 0, errors = 0)
    }

    private fun deadline(owner: Visit, version: Int, delay: Long) {
        watchTimeout?.let(main::removeCallbacks)
        val timeout = Runnable { if (viewing(owner, version)) returnToList(owner, "app.presentation.cloudWatchTimeout") }
        watchTimeout = timeout
        main.postAtTime(timeout, owner, SystemClock.uptimeMillis() + delay)
    }

    private fun readNext(owner: Visit, version: Int, entry: CloudPresentation, after: Int, errors: Int) {
        if (!viewing(owner, version)) return
        submit(owner, { presentations.watchLab(entry, after) }) { result ->
            if (!viewing(owner, version)) return@submit
            result.fold({ update ->
                update.frame?.let {
                    viewer?.showFrame(it)
                    deadline(owner, version, 45_000)
                }
                later(owner, 420) { readNext(owner, version, entry, update.revision, 0) }
            }, { failure ->
                when {
                    !owner.session.signedIn -> returnToList(owner, "app.presentation.accessLost")
                    failure is CloudFailure && failure.status == 404 -> returnToList(owner, "app.presentation.ended")
                    failure is CloudFailure && failure.key == "app.presentation.invalid" -> returnToList(owner, failure.key)
                    errors < 2 -> later(owner, 850L * (errors + 1)) { readNext(owner, version, entry, after, errors + 1) }
                    else -> returnToList(owner, "app.presentation.cloudWatchFailed")
                }
            })
        }
    }

    private fun returnToList(owner: Visit, status: String = "") {
        owner.watchVersion++
        main.removeCallbacksAndMessages(owner)
        watchTimeout = null
        viewer?.close()
        viewer = null
        owner.status = if (status.isBlank()) "" else host.str(status)
        if (status == "app.presentation.ended") owner.items = emptyList()
        render(owner)
    }

    private fun viewing(owner: Visit, version: Int) = active(owner) && owner.watchVersion == version && viewer != null

    private fun loading(owner: Visit) {
        owner.busy = true
        owner.status = ""
        render(owner)
    }

    private fun showFailure(owner: Visit, failure: Throwable?) {
        owner.status = failureText(failure)
        render(owner)
    }

    private fun failureText(failure: Throwable?): String = when {
        failure !is CloudFailure -> host.str("app.presentation.cloudWatchFailed")
        failure.status != null -> host.str(failure.key, failure.status)
        else -> host.str(failure.key)
    }

    private fun render(owner: Visit, secret: String = "") {
        if (!active(owner)) return
        clearSheet()
        val next = InkSheet(ui, host.str("app.presentation.cloud"), host.layout)
        sheet = next
        next.onClose = { if (sheet === next) stop() }
        with(next) {
            if (owner.status.isNotBlank()) text(owner.status, accent = true)
            val first = owner.first
            when {
                owner.busy -> text(host.str("controls.boardCloud.processing"))
                !owner.session.signedIn -> credentials(owner, secret)
                first != null -> {
                    text(first.json.getString("title"))
                    text(owner.email)
                    text(host.str(if (first.json.getBoolean("running")) "app.presentation.cloudLiveLabHint" else "app.presentation.cloudLabHint"))
                    choices(InkChoice(host.str("app.presentation.start"), "Play", selected = true) { startShare(owner, first) }, columns = 1)
                }
                else -> {
                    section(host.str("app.presentation.cloudSessions"))
                    if (owner.items.isEmpty()) text(host.str("app.presentation.cloudEmpty"))
                    choices(owner.items.map { entry -> InkChoice(entry.title, "DialShape3") { watch(owner, entry) } }, columns = 1)
                    choices(InkChoice(host.str("modules.library.window.refresh"), "Refresh") { refresh(owner) }, columns = 1)
                }
            }
            show()
        }
    }

    private fun InkSheet.credentials(owner: Visit, secret: String) {
        addressInput = input(owner.address, host.str("controls.boardCloud.servicePlaceholder")).apply {
            cloudCredentialField(InputType.TYPE_TEXT_VARIATION_URI, 2048)
        }
        emailInput = input(owner.email, host.str("controls.boardCloud.accountEmail")).apply {
            cloudCredentialField(InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS, 254)
        }
        passwordInput = input(secret, host.str(CLOUD + "view.password")).apply {
            cloudCredentialField(InputType.TYPE_TEXT_VARIATION_PASSWORD, 512)
            imeOptions = EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING or EditorInfo.IME_ACTION_DONE
            setOnEditorActionListener { _, action, _ ->
                if (action == EditorInfo.IME_ACTION_DONE) { authenticate(owner); true } else false
            }
        }
        choices(InkChoice(host.str("controls.boardCloud.signIn"), "Lock", selected = true) { authenticate(owner) }, columns = 1)
    }

    fun layoutChanged() {
        viewer?.layoutChanged()
        if (sheet == null) return
        val owner = visit ?: return
        addressInput?.let { owner.address = it.text.toString() }
        emailInput?.let { owner.email = it.text.toString() }
        render(owner, passwordInput?.text?.toString().orEmpty())
    }

    private fun clearSheet() {
        sheet?.onClose = null
        sheet?.dismiss()
        sheet = null
        passwordInput?.text?.clear()
        passwordInput = null
        addressInput = null
        emailInput = null
    }

    private fun active(owner: Visit) = !closed && visit === owner && !owner.canceled.get()

    private fun later(owner: Visit, delay: Long, work: () -> Unit) {
        main.postAtTime({ if (active(owner)) work() }, owner, SystemClock.uptimeMillis() + delay)
    }

    private fun <T> submit(owner: Visit, action: CloudSession.() -> T, finish: (Result<T>) -> Unit) {
        network.execute {
            if (owner.canceled.get()) return@execute
            val result = runCatching { owner.session.action() }
            main.post { if (active(owner)) finish(result) }
        }
    }

    fun stopPublishing() { if (visit?.first != null) stop() }

    fun stopWatching() { if (visit?.let { it.first == null } == true) stop() }

    fun stop() {
        val owner = visit ?: return
        visit = null
        owner.canceled.set(true)
        owner.latest = null
        main.removeCallbacksAndMessages(owner)
        watchTimeout = null
        viewer?.close()
        viewer = null
        clearSheet()
        owner.shareState?.invoke(false)
        if (owner.first == null) owner.session.close() else network.execute {
            try { owner.owned?.let { owner.session.presentations.stop(it) } }
            catch (_: Exception) { /* The relay expires a disconnected publisher. */ }
            finally { owner.session.close() }
        }
    }

    override fun close() {
        stop()
        closed = true
        network.shutdown()
    }
}
