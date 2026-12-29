package hehs.inkcanvas.qiqi.cloud

import android.text.InputFilter
import android.text.InputType
import android.text.format.Formatter
import android.view.View
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkChoice
import hehs.inkcanvas.qiqi.InkSheet
import hehs.inkcanvas.qiqi.LocalBoardStore
import hehs.inkcanvas.qiqi.loadBoardWithPdf
import java.text.DateFormat
import java.util.Date
import java.util.Locale
import java.util.concurrent.Executors
import java.util.concurrent.Future

internal fun EditText.cloudCredentialField(variation: Int, maxLength: Int) {
    inputType = InputType.TYPE_CLASS_TEXT or variation or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
    isSaveEnabled = false
    importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
    imeOptions = EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING or EditorInfo.IME_ACTION_NEXT
    filters = arrayOf(InputFilter.LengthFilter(maxLength))
    textDirection = View.TEXT_DIRECTION_LTR
}

/** Manual cloud transfer. Closing this panel discards its session and cancels pending UI callbacks. */
internal class CloudTools(
    private val host: FeatureHost,
    private val create: () -> CloudSession = {
        CloudSession(host.activity.cacheDir, LocalBoardStore(host.activity.filesDir, host.activity::loadBoardWithPdf))
    }
) : AutoCloseable {
    private val worker = Executors.newSingleThreadExecutor()
    private var session: CloudSession? = null
    private var pending: Future<*>? = null
    private var sheet: InkSheet? = null
    private var address = ""
    private var email = ""
    private var name = ""
    private var entries = emptyList<CloudBoard>()
    private var page = 0
    private var status = ""
    private var error = false
    private var busy = false
    private var closed = false
    private var restored: CloudCopy? = null
    private var endpointInput: EditText? = null
    private var emailInput: EditText? = null
    private var nameInput: EditText? = null
    private var secretInput: EditText? = null
    private val ui get() = host.ui
    private fun tr(key: String, vararg args: Any) = host.str(key, *args)
    private fun limit() = tr("controls.boardCloud.transferLimit", CLOUD_LIMIT_MIB)

    fun open() {
        if (closed || session != null) return
        session = create()
        render()
    }

    private fun clearPanel() {
        sheet?.let { it.onClose = null }
        sheet?.dismiss()
        sheet = null
        secretInput?.text?.clear()
        secretInput = null
        emailInput = null
        endpointInput = null
        nameInput = null
    }

    private fun leave() {
        pending?.cancel(true)
        pending = null
        session?.close()
        session = null
        clearPanel()
        entries = emptyList()
        page = 0
        address = ""
        email = ""
        name = ""
        restored = null
        error = false
        status = ""
        busy = false
    }

    fun stop() = leave()

    override fun close() {
        closed = true
        leave()
        worker.shutdownNow()
    }

    private fun readFields() {
        endpointInput?.let { address = it.text.toString().trim() }
        emailInput?.let { email = it.text.toString().trim() }
        nameInput?.let { name = it.text.toString().trim() }
    }

    fun layoutChanged() {
        if (sheet == null) return
        readFields()
        // The password lives only in the current editor. Do not include it in saved instance state.
        render(secretInput?.text?.toString().orEmpty())
    }

    private fun render(secret: String = "") {
        val owner = session ?: return
        clearPanel()
        val next = InkSheet(ui, tr("app.module.cloudSync"), host.layout)
        sheet = next
        next.onClose = { if (sheet === next) leave() }
        with(next) {
            val copy = restored
            when {
                busy -> text(tr("controls.boardCloud.processing"))
                copy != null -> {
                    text(tr(CLOUD + "service.restoredCopy", copy.local.name))
                    text(tr("board.pageNavigator.pageCount", copy.snapshot.pageCount))
                    choices(
                        InkChoice(tr("board.pageNavigator.backToList"), "Library") {
                            restored = null
                            render()
                        },
                        InkChoice(tr("modules.library.window.openAction"), "OpenFile", color = ui.accent) {
                            leave()
                            host.replaceDocument {
                                host.board.load(copy.snapshot)
                                host.savedOrReplaced()
                            }
                        }, columns = if (host.layout.compact) 1 else 2
                    )
                }
                else -> {
                    if (status.isNotBlank()) text(status, accent = error)
                    if (!owner.signedIn) login(secret)
                    else columns({ current() }, { library() })
                }
            }
            show()
        }
    }

    private fun InkSheet.login(secret: String) {
        text(tr("controls.boardCloud.mobileNotice"))
        text(limit())
        endpointInput = input(address, tr("controls.boardCloud.servicePlaceholder")).apply {
            cloudCredentialField(InputType.TYPE_TEXT_VARIATION_URI, 2048)
        }
        emailInput = input(email, tr("controls.boardCloud.accountEmail")).apply {
            cloudCredentialField(InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS, 254)
        }
        secretInput = input(secret, tr(CLOUD + "view.password")).apply {
            cloudCredentialField(InputType.TYPE_TEXT_VARIATION_PASSWORD, 512)
            imeOptions = EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING or EditorInfo.IME_ACTION_DONE
            setOnEditorActionListener { _, action, _ ->
                if (action == EditorInfo.IME_ACTION_DONE) { signIn(); true } else false
            }
        }
        choices(InkChoice(tr("controls.boardCloud.signIn"), "Lock", selected = true) { signIn() }, columns = 1)
    }

    private fun signIn() {
        val password = secretInput?.text?.toString() ?: return
        readFields()
        val url = address
        val account = email
        submit({ login(url, account, password); list() }) { entries = it }
    }

    private fun InkSheet.current() {
        section(tr(CLOUD + "view.account"))
        text(listOf(address, email).joinToString("\n"))
        choices(
            InkChoice(tr("modules.library.window.refresh"), "Refresh") {
                submit({ list() }) {
                    entries = it
                    page = 0
                    status = tr(CLOUD + "view.filesRefreshed")
                }
            },
            InkChoice(tr(CLOUD + "view.logout"), "PowerButton") {
                submit({ logout() }) {
                    name = ""
                    entries = emptyList()
                    page = 0
                    status = tr(CLOUD + "view.loggedOut")
                }
            }, columns = if (host.layout.compact) 1 else 2
        )
        section(tr("controls.boardCloud.uploadCurrent"))
        text(limit())
        nameInput = input(name, tr("modules.library.window.boardName")).apply {
            filters = arrayOf(InputFilter.LengthFilter(48))
        }
        choices(InkChoice(tr("controls.boardCloud.uploadCurrent"), "SyncFolder", selected = true) {
            readFields()
            val title = LocalBoardStore.safeTitle(name)
            if (title == null) {
                status = tr(CLOUD + "service.invalidFileName")
                error = true
                render()
            } else {
                val snapshot = host.board.snapshot()
                submit({ upload(title, snapshot) }) { item ->
                    entries = (listOf(item) + entries.filter { it.id != item.id }).take(100)
                    status = tr(CLOUD + "service.completed", item.title)
                    page = 0
                    name = ""
                }
            }
        }, columns = 1)
    }

    private fun InkSheet.library() {
        section(tr(CLOUD + "view.viewFiles"))
        if (entries.isEmpty()) {
            text(tr(CLOUD + "view.noFiles"))
            return
        }
        val step = if (host.layout.tablet) 6 else 4
        page = page.coerceIn(0, entries.lastIndex / step)
        val format = DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.SHORT,
            Locale.forLanguageTag(ui.strings.tag))
        val choices = entries.drop(step * page).take(step).map { item ->
            val info = listOfNotNull(item.created?.let { format.format(Date.from(it)) },
                Formatter.formatShortFileSize(host.activity, item.size)).joinToString(" · ")
            val title = listOf(item.title, info, tr(CLOUD + "view.restoreCopy")).joinToString("\n")
            InkChoice(title, "Download", enabled = item.available) {
                submit({ restore(item) }) { restored = it }
            }
        }
        choices(choices, columns = 1)
        if (entries.size > step) {
            val rtl = ui.strings.direction == View.LAYOUT_DIRECTION_RTL
            choices(
                InkChoice(tr("app.courseware.previousPage"), if (rtl) "ChevronRight" else "ChevronLeft",
                    enabled = page > 0) { readFields(); page--; render() },
                InkChoice(tr("app.courseware.nextPage"), if (rtl) "ChevronLeft" else "ChevronRight",
                    enabled = (page + 1) * step < entries.size) { readFields(); page++; render() }
            )
        }
        if (entries.size == 100) text(tr(CLOUD + "view.filesLimited"))
    }

    private fun <T> submit(action: CloudSession.() -> T, success: (T) -> Unit) {
        val owner = session ?: return
        if (busy) return
        readFields()
        busy = true
        error = false
        status = ""
        render()
        pending = worker.submit {
            val result = try { Result.success(owner.action()) } catch (failure: Exception) { Result.failure(failure) }
            host.activity.runOnUiThread {
                if (session !== owner || closed) return@runOnUiThread
                busy = false
                pending = null
                if (!owner.signedIn) {
                    entries = emptyList()
                    page = 0
                    name = ""
                }
                result.fold(success) { failure ->
                    error = true
                    status = when {
                        failure !is CloudFailure -> tr(CLOUD + "view.operationFailed")
                        failure.status != null -> tr(failure.key, failure.status)
                        failure.key == "controls.boardCloud.transferLimit" -> limit()
                        else -> tr(failure.key)
                    }
                }
                render()
            }
        }
    }
}
