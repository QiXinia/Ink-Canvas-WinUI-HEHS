package hehs.inkcanvas.qiqi.plugins

import android.graphics.Canvas
import android.graphics.Color
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.provider.OpenableColumns
import android.text.InputFilter
import android.text.InputType
import android.view.KeyEvent
import android.view.View
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkChoice
import hehs.inkcanvas.qiqi.InkSheet
import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.InkPainter
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.dp
import java.io.File
import java.io.Closeable
import hehs.inkcanvas.qiqi.lab.LabBridgeProtocol
import hehs.inkcanvas.qiqi.lab.LabSeries
import org.json.JSONObject
import java.util.concurrent.Executors
import java.net.SocketTimeoutException

/** The activity supplies its adaptive phone/tablet sheet. Each close cancels the pending operation. */
internal class InkCastPlugin(
    private val host: FeatureHost,
    private val easyTier: EasyTierRoutes? = null,
    private val allowEasyTier: () -> Boolean = { false },
    private val allowCloud: () -> Boolean = { false },
    private val watchCloud: () -> Unit = {},
    private val newLink: () -> InkCastLink = { InkCastConnection() },
) {
    private class LabStream(var latest: LabSeries, val state: (Boolean) -> Unit) {
        var ready = false
        var sent: LabSeries? = null
        var sentAt = -5_000L
        var sequence = 0
    }
    private class ScreenStream {
        var ready = false
        var paused = false
        var latest: ByteArray? = null
        var pauseImage: ByteArray? = null
        var sent: ByteArray? = null
        var sentAt = -5_000L
    }
    private val activity get() = host.activity
    private val worker = Executors.newSingleThreadExecutor()
    private val timer = Handler(Looper.getMainLooper())
    private var sheet: InkSheet? = null
    private var editor: EditText? = null
    private var client: InkCastLink? = null
    private var remote: Pages? = null
    private var expectedVideo: InkCastMode? = null
    private var projectWindow: InkCastProjectWindow? = null
    private var screen: ScreenStream? = null
    private var pairing = false
    private var takingPhoto = false
    private var showingCamera = false
    private var sendingFrame = false
    private var cameraShare = false
    private var frozenMedia: InkCastMedia? = null
    private var stagedStill: File? = null
    private var lab: LabStream? = null
    private var vpn: EasyTierRoutes.Route? = null
    private var vpnWatch: Closeable? = null
    private var closed = false
    private var generation = 0
    private fun s(key: String) = host.str(key)

    fun open() {
        if (closed) return
        screen?.takeIf { it.ready }?.let { showScreenControls(it); return }
        cancel()
        val session = generation
        panel {
            val forward = if (host.ui.strings.direction == View.LAYOUT_DIRECTION_RTL) "ChevronLeft" else "ChevronRight"
            choices(InkChoice(s("app.inkCast.pages"), forward, selected = true) {
                pair(session, pagesOnly = true)
            }, columns = 1)
            choices(InkChoice(s("app.inkCast.sendMedia"), forward) {
                pair(session, pagesOnly = false)
            }, columns = 1)
            if (host.hasScreenCapture()) choices(InkChoice(s("app.presentation.shareScreen"), "Share") {
                pairVideo(InkCastMode.SCREEN)
            }, columns = 1)
            choices(InkChoice(s("app.presentation.viewWindows"), "TVMonitor") {
                pairVideo(InkCastMode.PROJECT)
            }, columns = 1)
            if (allowCloud()) choices(InkChoice(s("app.presentation.cloud"), "SyncFolder") {
                if (!active(session) || !allowCloud()) return@InkChoice
                closeSheet()
                watchCloud()
            }, columns = 1)
            section(s("app.inkCast.file") + " · .inkaction.json")
            text(s("app.inkCast.notice"))
            choices(InkChoice(s("app.inkCast.pair")) { pair(session, pagesOnly = false) }, columns = 1)
            choices(InkChoice(s("dialogs.common.import"), "OpenFile") { pick(session) },
                InkChoice(s("app.inkCast.export"), "Save") { export(session) }, columns = 1)
        }
    }

    private fun pairVideo(mode: InkCastMode) {
        expectedVideo = mode
        pair(generation, pagesOnly = false)
    }

    fun openVisualizerShare(file: File?) {
        if (closed) { file?.delete(); return }
        cancel()
        cameraShare = true
        val session = generation
        if (file == null) pair(session, pagesOnly = false)
        else loadFrozenMedia(session, file)
    }

    private fun loadFrozenMedia(session: Int, file: File) {
        stagedStill = file
        background(session, "app.inkCast.invalid", {
            try { file.inputStream().use { InkCastMedia.fromFile("Photo.jpg", it) } }
            finally { file.delete() }
        }) { media ->
            stagedStill = null
            frozenMedia = media
            pair(session, pagesOnly = false)
        }
    }

    fun close() {
        closed = true
        cancel()
        worker.shutdownNow()
    }

    fun stop() = cancel()

    fun openLab(frame: LabSeries, state: (Boolean) -> Unit) {
        if (closed) { state(false); return }
        cancel()
        lab = LabStream(frame, state)
        pair(generation, pagesOnly = false)
    }

    fun offerLab(frame: LabSeries) { lab?.latest = frame }

    fun stopLab() { if (lab != null) cancel() }

    fun stopEasyTier() { if (vpn != null) cancel() }

    fun pause() {
        // The camera activity can temporarily pause the board before we have a ticket.
        if (lab?.ready == true || screen?.ready == true || projectWindow != null || pairing && !takingPhoto) cancel()
    }

    fun layoutChanged() {
        val pages = remote
        if (pages != null) pages.show() else sheet?.fit(host.layout)
        projectWindow?.fit()
    }

    private fun closeSheet() {
        editor?.text?.clear()
        editor = null
        sheet?.onClose = null
        sheet?.dismiss()
        sheet = null
    }

    private fun cancel() {
        val stream = lab
        lab = null
        val capture = screen
        screen = null
        vpnWatch?.close()
        vpnWatch = null
        vpn = null
        generation++
        timer.removeCallbacksAndMessages(null)
        pairing = false
        takingPhoto = false
        if (showingCamera) host.stopLivePresentation()
        showingCamera = false
        sendingFrame = false
        cameraShare = false
        frozenMedia = null
        stagedStill?.delete()
        stagedStill = null
        remote = null
        expectedVideo = null
        projectWindow?.close()
        projectWindow = null
        closeSheet()
        client?.close()
        client = null
        if (capture != null) host.stopScreenCapture()
        stream?.state?.invoke(false)
    }

    private fun panel(title: String = s("app.inkCast.title"), dismissed: () -> Unit = ::cancel, build: InkSheet.() -> Unit) {
        closeSheet()
        val next = InkSheet(host.ui, title, host.layout)
        next.onClose = { if (sheet === next) dismissed() }
        sheet = next
        next.apply(build).show()
    }

    private fun active(session: Int) =
        !closed && session == generation && !activity.isFinishing && !activity.isDestroyed

    private fun <T> background(session: Int, errorKey: String, task: () -> T, success: (T) -> Unit) {
        if (!active(session)) return
        worker.execute {
            val result = runCatching(task)
            activity.runOnUiThread {
                if (active(session)) result.fold(success) {
                    cancel()
                    host.message(s(errorKey))
                }
            }
        }
    }

    private fun pick(session: Int) {
        closeSheet()
        host.pick(listOf("application/json", "text/plain", "application/octet-stream")) { uri ->
            if (uri != null) background(session, "app.inkCast.invalid", {
                requireNotNull(activity.contentResolver.openInputStream(uri)).use(InkCastAction::read)
            }, ::preview)
        }
    }

    private fun summary(strokes: List<Stroke>) =
        host.str("app.inkCast.summary", strokes.size, strokes.sumOf { it.samples.size })

    private fun capture(): List<Stroke>? {
        val strokes = host.board.exportStrokes(activeLayerOnly = true)
        if (strokes.isEmpty()) {
            host.message(s("app.inkCast.empty"))
            return null
        }
        if (strokes.size > 256 || strokes.any { it.samples.size > 4096 } || strokes.sumOf { it.samples.size } > 16384) {
            host.message(s("app.inkCast.invalid"))
            return null
        }
        return strokes
    }

    private fun export(session: Int) {
        val strokes = capture() ?: return
        closeSheet()
        background(session, "app.inkCast.invalid", { InkCastAction.encode(strokes) }) { bytes ->
            host.saveAs("InkCanvas.inkaction.json", "application/json") { uri ->
                if (uri != null) background(session, "dialogs.toast.saveFailed", {
                    requireNotNull(activity.contentResolver.openOutputStream(uri, "wt")).use { it.write(bytes) }
                }) { host.message(s("app.inkCast.file") + s("dialogs.roster.savedSuffix")) }
            }
        }
    }

    private fun preview(strokes: List<Stroke>) {
        val page = host.board.pageIndex
        val layer = host.board.layerIndex
        val revision = host.board.revision
        panel {
            text(summary(strokes))
            add(object : View(activity) {
                private val painter = InkPainter()
                private val area = strokes.map { it.bounds }.reduce(Box::union)
                override fun onMeasure(w: Int, h: Int) =
                    setMeasuredDimension(MeasureSpec.getSize(w), activity.dp(148))

                override fun onDraw(canvas: Canvas) {
                    canvas.drawColor(Color.WHITE)
                    val scale = 0.82f * minOf(width / area.width.coerceAtLeast(1f), height / area.height.coerceAtLeast(1f))
                    canvas.save()
                    canvas.translate(width / 2f, height / 2f)
                    canvas.scale(scale, scale)
                    canvas.translate(-area.center.x, -area.center.y)
                    strokes.forEach { painter.draw(canvas, it) }
                    canvas.restore()
                }
            })
            choices(InkChoice(s("app.construction.insertBoard"), selected = true) {
                val sameTarget = page == host.board.pageIndex && layer == host.board.layerIndex &&
                    revision == host.board.revision
                cancel()
                if (!sameTarget || !host.board.insertStrokes(strokes)) host.message(s("app.construction.nothingToInsert"))
            }, columns = 1)
        }
    }

    private fun expire(session: Int, delay: Long) {
        timer.removeCallbacksAndMessages(null)
        timer.postDelayed({
            if (active(session)) {
                cancel()
                host.message(s("app.inkCast.expired"))
            }
        }, delay.coerceIn(1L, 150000L))
    }

    private fun pair(session: Int, pagesOnly: Boolean) {
        pairing = true
        expire(session, 120000)
        panel(s(if (pagesOnly) "app.inkCast.pages" else "app.inkCast.pair")) {
            val hint = when {
                pagesOnly -> "app.inkCast.pageHint"
                lab != null -> "app.presentation.mobileLabHint"
                expectedVideo == InkCastMode.SCREEN -> "app.presentation.mobileScreenHint"
                expectedVideo == InkCastMode.PROJECT -> "app.presentation.mobileProjectHint"
                else -> "app.inkCast.pairHint"
            }
            text(s(hint))
            choices(InkChoice(s("app.inkCast.scan"), selected = true) { scan(session, pagesOnly) }, columns = 1)
            val field = input("", s("app.inkCast.pastePair")).apply {
                isSaveEnabled = false
                importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS
                imeOptions = (imeOptions and EditorInfo.IME_MASK_ACTION.inv()) or EditorInfo.IME_ACTION_DONE or
                    EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING
                inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD or
                    InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
                filters = arrayOf(InputFilter.LengthFilter(2048))
            }
            editor = field
            fun submit() {
                if (editor !== field) return
                val code = field.text.toString()
                // Clear the code without firing the sheet's ordinary session-cancel callback.
                closeSheet()
                background(session, "app.inkCast.failed", { InkCastInvitation.parse(code) }) { peer ->
                    review(session, peer, pagesOnly)
                }
            }
            field.setOnEditorActionListener { _, action, event ->
                when {
                    event?.keyCode == KeyEvent.KEYCODE_ENTER -> {
                        if (event.action == KeyEvent.ACTION_UP && !event.isCanceled) submit()
                        true
                    }
                    action == EditorInfo.IME_ACTION_DONE -> { submit(); true }
                    else -> false
                }
            }
            choices(InkChoice(s("board.common.confirm"), selected = true, click = ::submit), columns = 1)
        }
    }

    private fun scan(session: Int, pagesOnly: Boolean) {
        closeSheet()
        takingPhoto = true
        host.scanPairingPhoto { bitmap ->
            if (active(session)) takingPhoto = false
            if (bitmap == null) {
                if (active(session)) pair(session, pagesOnly)
                return@scanPairingPhoto
            }
            val width = bitmap.width
            val height = bitmap.height
            try {
                if (!active(session)) return@scanPairingPhoto
                require(width.toLong() * height in 1..4_000_000L)
                val pixels = IntArray(width * height)
                bitmap.getPixels(pixels, 0, width, 0, 0, width, height)
                background(session, "app.inkCast.failed", {
                    try { InkCastScanner.decode(width, height, pixels) } finally { pixels.fill(0) }
                }) { invitation -> review(session, invitation, pagesOnly) }
            } catch (_: RuntimeException) {
                host.message(s("app.inkCast.failed"))
                pair(session, pagesOnly)
            } finally {
                bitmap.recycle()
            }
        }
    }

    private fun review(session: Int, peer: InkCastInvitation, pagesOnly: Boolean) {
        val pages = peer.mode == InkCastMode.PAGES
        if (expectedVideo != peer.mode.takeIf(InkCastMode::streamsVideo) ||
            (peer.mode == InkCastMode.LAB) != (lab != null) || pagesOnly && !pages || cameraShare && peer.mode != InkCastMode.MEDIA &&
            (peer.mode != InkCastMode.LIVE || frozenMedia != null)) {
            cancel()
            host.message(s("app.inkCast.failed"))
            return
        }
        expire(session, peer.expires - System.currentTimeMillis())
        val outgoing = if (peer.mode == InkCastMode.PUSH) capture() ?: return cancel() else emptyList()
        val endpoint = "${peer.address.hostAddress}:${peer.port}"
        val action = when (peer.mode) {
            InkCastMode.PUSH -> "controls.assistant.send"
            InkCastMode.PULL -> "app.inkCast.receive"
            InkCastMode.PAGES -> "app.inkCast.pageConnect"
            InkCastMode.MEDIA -> "app.inkCast.sendMedia"
            InkCastMode.LIVE -> "app.inkCast.liveStart"
            InkCastMode.LAB -> "app.presentation.labTitle"
            InkCastMode.SCREEN -> "app.presentation.shareScreen"
            InkCastMode.PROJECT -> "app.presentation.viewWindows"
        }
        if (peer.mode == InkCastMode.MEDIA) {
            val still = frozenMedia
            panel(s(action)) {
                text("Windows · $endpoint")
                text(s("app.inkCast.mediaHint"))
                routeOption(session, peer, pagesOnly)
                if (still != null) choices(InkChoice(s(action), "Share", selected = true) {
                    connect(session, peer, endpoint, emptyList(), still)
                }, columns = 1) else choices(
                    InkChoice(s("app.inkCast.chooseMedia"), "OpenFile", selected = true) { chooseMedia(session, peer, endpoint, false) },
                    InkChoice(s("app.inkCast.takeMedia")) { chooseMedia(session, peer, endpoint, true) },
                    columns = 1
                )
            }
            return
        }
        if (peer.mode == InkCastMode.LIVE && !host.hasLivePresentation()) {
            cancel()
            host.message(s("app.inkCast.liveScanRequired"))
            return
        }
        panel(s(if (pages) "app.inkCast.pages" else if (peer.mode.streamsVideo) action else "app.inkCast.title")) {
            text((if (pages) "Windows" else s("app.inkCast.address")) + " · " + endpoint)
            text(s(when (peer.mode) {
                InkCastMode.PAGES -> "app.inkCast.pageHint"
                InkCastMode.LIVE -> "app.inkCast.mediaHint"
                InkCastMode.SCREEN -> "app.presentation.confirmPrivacy"
                InkCastMode.PROJECT -> "app.presentation.mobileProjectHint"
                else -> "app.inkCast.notice"
            }))
            routeOption(session, peer, pagesOnly)
            if (outgoing.isNotEmpty()) text(summary(outgoing))
            choices(InkChoice(s(action), selected = true) {
                connect(session, peer, endpoint, outgoing)
            }, columns = 1)
        }
    }

    private fun InkSheet.routeOption(session: Int, peer: InkCastInvitation, pagesOnly: Boolean) {
        val routes = if (allowEasyTier()) easyTier?.candidates(peer.address).orEmpty() else emptyList()
        if (routes.isEmpty() && vpn == null) return
        command(InkChoice(s("app.easyTier.route"), "Settings") {
            panel(s("app.easyTier.mobileChooseTunnel")) {
                text(s("app.easyTier.notice"))
                command(InkChoice(s("app.easyTier.direct"), selected = vpn == null) {
                    vpn = null
                    review(session, peer, pagesOnly)
                })
                for (route in routes) command(InkChoice(route.label, selected = vpn == route) {
                    vpn = route
                    review(session, peer, pagesOnly)
                })
                if (routes.isEmpty()) text(s("app.easyTier.mobileNoTunnel"))
            }
        }, detail = vpn?.label ?: s("app.easyTier.direct"), opensMenu = true)
    }

    private fun chooseMedia(session: Int, peer: InkCastInvitation, endpoint: String, takePhoto: Boolean) {
        closeSheet()
        takingPhoto = true // Keep the pending ticket while a system camera or file picker is visible.
        if (takePhoto) host.capturePhoto { file ->
            if (active(session)) takingPhoto = false
            if (!active(session) || file == null) {
                file?.delete()
                if (active(session)) review(session, peer, false)
            } else background(session, "app.inkCast.invalid", {
                try { file.inputStream().use { InkCastMedia.fromFile("Photo.jpg", it) } }
                finally { file.delete() }
            }) { connect(session, peer, endpoint, emptyList(), it) }
        } else host.pick(listOf("image/jpeg", "image/png", "application/pdf")) { uri ->
            if (active(session)) takingPhoto = false
            if (uri == null) {
                if (active(session)) review(session, peer, false)
            } else background(session, "app.inkCast.invalid", { readMedia(uri) }) {
                connect(session, peer, endpoint, emptyList(), it)
            }
        }
    }

    private fun readMedia(uri: Uri): InkCastMedia {
        val resolver = activity.contentResolver
        val name = resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use {
            if (it.moveToFirst()) it.getString(0) else null
        }.orEmpty()
        return requireNotNull(resolver.openInputStream(uri)).use { InkCastMedia.fromFile(name, it) }
    }

    private fun connect(session: Int, peer: InkCastInvitation, endpoint: String, strokes: List<Stroke>, media: InkCastMedia? = null) {
        if (!active(session) || client != null) return
        val route = vpn
        val connection = if (route == null) newLink() else runCatching {
            val adapter = checkNotNull(easyTier)
            check(allowEasyTier())
            val socket = adapter.open(route, peer.address)
            try {
                vpnWatch = adapter.watch(route, peer.address) {
                    if (active(session)) {
                        cancel()
                        host.message(s("app.easyTier.routeLost"))
                    }
                }
                InkCastConnection(socket)
            } catch (error: Exception) {
                socket.close()
                throw error
            }
        }.getOrElse {
            cancel()
            host.message(s("app.easyTier.mobileRouteMismatch"))
            return
        }
        client = connection
        val pages = peer.mode == InkCastMode.PAGES
        val presenting = peer.mode == InkCastMode.MEDIA || peer.mode == InkCastMode.LIVE || peer.mode == InkCastMode.LAB ||
            peer.mode.streamsVideo
        val waitingTitle = when (peer.mode) {
            InkCastMode.PAGES -> "app.inkCast.pages"
            InkCastMode.SCREEN -> "app.presentation.shareScreen"
            InkCastMode.PROJECT -> "app.presentation.viewWindows"
            InkCastMode.LAB -> "app.presentation.labTitle"
            InkCastMode.MEDIA, InkCastMode.LIVE -> "app.inkCast.sendMedia"
            else -> "app.inkCast.title"
        }
        fun waiting(number: String) = panel(s(waitingTitle)) {
            text((if (pages) "Windows" else s("app.inkCast.address")) + " · " + endpoint)
            if (number.isNotEmpty()) {
                add(host.ui.label(number, 32f, host.ui.accent, true))
                text(s(if (pages) "app.inkCast.pageVerify" else "app.inkCast.verify"))
            }
            choices(InkChoice(s("app.inkCast.stop"), "Cancel") { cancel() }, columns = 1)
        }
        fun verify(number: String) {
            activity.runOnUiThread { if (active(session) && client === connection) waiting(number) }
        }
        waiting("")
        if (presenting) {
            background(session, "app.inkCast.failed", {
                connection.openPresentation(peer, ::verify)
                if (media != null) connection.present(media, live = false)
            }) {
                when (peer.mode) {
                    InkCastMode.LIVE -> startCameraPresentation(session, connection)
                    InkCastMode.LAB -> startLabPresentation(session, connection)
                    InkCastMode.PROJECT -> watchProject(session, connection)
                    InkCastMode.SCREEN -> startScreenPresentation(session, connection)
                    else -> { cancel(); host.message(s("app.inkCast.receivedMedia")) }
                }
            }
            return
        }
        if (pages) {
            background(session, "app.inkCast.failed", { connection.openPages(peer, ::verify) }) { initial ->
                timer.removeCallbacksAndMessages(null)
                timer.postDelayed({
                    if (active(session)) {
                        cancel()
                        host.message(s("app.inkCast.pageEnded"))
                    }
                }, InkCastPageState.MAX_SESSION_MS)
                val controller = Pages(session, connection, endpoint, initial)
                remote = controller
                controller.show()
                controller.update(initial)
            }
            return
        }
        background(session, "app.inkCast.failed", {
            connection.use {
                val bytes = if (peer.mode == InkCastMode.PUSH) InkCastAction.encode(strokes) else null
                it.exchange(peer, bytes, ::verify)
            }
        }) { incoming ->
            cancel()
            if (incoming != null) preview(incoming) else host.message(s("app.inkCast.sent"))
        }
    }

    private fun watchProject(session: Int, connection: InkCastLink) {
        closeSheet()
        pairing = false
        timer.removeCallbacksAndMessages(null)
        val viewer = InkCastProjectWindow(host, ::cancel)
        projectWindow = viewer
        fun receive() {
            if (!active(session) || projectWindow !== viewer) return
            background(session, "app.presentation.ended", {
                runCatching { InkCastVideoFrame.decode(connection.readProject()) }
            }) { result ->
                result.fold({ bitmap ->
                    viewer.present(bitmap) {
                        background(session, "app.presentation.ended", connection::acknowledgeProject) { receive() }
                    }
                }, { error ->
                    cancel()
                    val key = when (error) {
                        is SocketTimeoutException -> "app.presentation.timedOut"
                        is IllegalArgumentException -> "app.presentation.invalid"
                        else -> "app.presentation.ended"
                    }
                    host.message(s(key))
                })
            }
        }
        receive()
    }

    private fun startScreenPresentation(session: Int, connection: InkCastLink) {
        if (!host.hasScreenCapture()) return cancel()
        closeSheet()
        pairing = false
        timer.removeCallbacksAndMessages(null)
        val stream = ScreenStream()
        screen = stream
        fun deliver() {
            if (!active(session) || screen !== stream) return
            val image = if (stream.paused) stream.pauseImage else stream.latest
            val now = SystemClock.elapsedRealtime()
            if (image == null || image === stream.sent && now - stream.sentAt < 4_500L) {
                timer.postDelayed(::deliver, 350L)
                return
            }
            background(session, "app.presentation.ended", { connection.presentScreen(image) }) {
                stream.sent = image
                stream.sentAt = now
                timer.postDelayed(::deliver, 350L)
            }
        }
        timer.postDelayed({
            if (active(session) && stream.latest == null) {
                cancel()
                host.message(s("app.presentation.captureUnavailable"))
            }
        }, InkCastVideoFrame.IDLE_MS.toLong())
        timer.postDelayed({ if (active(session)) cancel() }, InkCastPageState.MAX_SESSION_MS)
        host.startScreenCapture(ready = {
            if (active(session) && screen === stream) {
                stream.ready = true
                host.message(s("app.presentation.projecting"))
                deliver()
            }
        }, frame = {
            if (active(session) && screen === stream && !stream.paused) stream.latest = it
        }, finished = { success ->
            if (active(session) && screen === stream) {
                cancel()
                host.message(s(if (success) "app.presentation.ended" else "app.presentation.captureUnavailable"))
            }
        })
    }

    private fun showScreenControls(stream: ScreenStream) {
        panel(s(if (stream.paused) "app.presentation.paused" else "app.presentation.projecting"), dismissed = { sheet = null }) {
            choices(InkChoice(s(if (stream.paused) "app.presentation.resume" else "app.presentation.pause")) {
                stream.paused = !stream.paused
                host.pauseScreenCapture(stream.paused)
                stream.pauseImage = null
                if (stream.paused) {
                    stream.latest?.let { last ->
                        val label = s("app.presentation.paused")
                        background(generation, "app.presentation.invalid", { InkCastVideoFrame.paused(last, label) }) { image ->
                            if (stream.paused && stream.latest === last) stream.pauseImage = image ?: last
                        }
                    }
                }
                showScreenControls(stream)
            }, InkChoice(s("app.presentation.stop"), "Cancel", selected = true, click = ::cancel), columns = 1)
        }
    }

    private fun startLabPresentation(session: Int, connection: InkCastLink) {
        val stream = lab ?: return cancel()
        closeSheet()
        pairing = false
        stream.ready = true
        stream.state(true)
        timer.removeCallbacksAndMessages(null)
        timer.postDelayed({ if (active(session)) cancel() }, InkCastPageState.MAX_SESSION_MS)
        fun deliver() {
            if (!active(session) || lab !== stream) return
            val frame = stream.latest
            val now = SystemClock.elapsedRealtime()
            if (stream.sent === frame && now - stream.sentAt < 4_500L) {
                timer.postDelayed(::deliver, 350L)
                return
            }
            val json = JSONObject(frame.json.toString()).put("seq", ++stream.sequence)
            val wire = LabBridgeProtocol.frame(json) ?: return cancel()
            background(session, "app.inkCast.failed", { connection.presentLab(wire) }) {
                stream.sent = frame
                stream.sentAt = now
                timer.postDelayed(::deliver, 350L)
            }
        }
        deliver()
    }

    private fun startCameraPresentation(session: Int, connection: InkCastLink) {
        takingPhoto = true
        showingCamera = true
        timer.removeCallbacksAndMessages(null)
        timer.postDelayed({ if (active(session)) cancel() }, InkCastPageState.MAX_SESSION_MS)
        closeSheet()
        host.startLivePresentation({ jpeg ->
            if (active(session) && showingCamera && !sendingFrame) {
                sendingFrame = true
                background(session, "app.inkCast.failed", {
                    connection.present(InkCastMedia(4, "", jpeg), live = true)
                }) { sendingFrame = false }
            }
        }, {
            if (active(session)) {
                showingCamera = false
                cancel()
            }
        })
    }

    /** Only the approved channel and last response live as long as the foreground controls. */
    private inner class Pages(
        private val session: Int,
        private val link: InkCastLink,
        private val endpoint: String,
        private var state: InkCastPageState
    ) {
        private lateinit var controls: InkCastPageControls
        private var ready = false
        private val refresh = Runnable { request(0) }

        fun show() {
            if (!active(session) || remote !== this) return
            controls = InkCastPageControls(host, endpoint, ::request, ::cancel)
            panel(s("app.inkCast.pages")) {
                controls.attach(this)
                controls.render(state, ready)
            }
        }

        fun update(status: InkCastPageState) {
            state = status
            controls.render(state, false)
            timer.postDelayed({
                if (active(session) && remote === this) {
                    ready = true
                    controls.render(state, true)
                }
            }, InkCastPageState.MIN_STEP_MS)
            timer.postDelayed(refresh, 10000)
        }

        private fun request(step: Int) {
            if (!ready || !state.permits(step) || !active(session) || remote !== this) return
            ready = false
            timer.removeCallbacks(refresh)
            controls.render(state, false)
            background(session, "app.inkCast.pageEnded", { link.page(step) }, ::update)
        }
    }
}
