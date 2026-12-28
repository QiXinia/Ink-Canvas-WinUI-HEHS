package hehs.inkcanvas.qiqi.plugins

import android.graphics.Canvas
import android.graphics.Color
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.provider.OpenableColumns
import android.text.InputFilter
import android.text.InputType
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
import java.util.concurrent.Executors

/** The activity supplies its adaptive phone/tablet sheet. Each close cancels the pending operation. */
internal class InkCastPlugin(
    private val host: FeatureHost,
    private val newLink: () -> InkCastLink = ::InkCastConnection
) {
    private val activity get() = host.activity
    private val worker = Executors.newSingleThreadExecutor()
    private val timer = Handler(Looper.getMainLooper())
    private var sheet: InkSheet? = null
    private var editor: EditText? = null
    private var client: InkCastLink? = null
    private var remote: Pages? = null
    private var pairing = false
    private var takingPhoto = false
    private var showingCamera = false
    private var sendingFrame = false
    private var cameraShare = false
    private var frozenMedia: InkCastMedia? = null
    private var stagedStill: File? = null
    private var closed = false
    private var generation = 0
    private fun s(key: String) = host.str(key)

    fun open() {
        if (closed) return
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
            section(s("app.inkCast.file") + " · .inkaction.json")
            text(s("app.inkCast.notice"))
            choices(InkChoice(s("app.inkCast.pair")) { pair(session, pagesOnly = false) }, columns = 1)
            choices(InkChoice(s("dialogs.common.import"), "OpenFile") { pick(session) },
                InkChoice(s("app.inkCast.export"), "Save") { export(session) }, columns = 1)
        }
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

    fun pause() {
        // The camera activity can temporarily pause the board before we have a ticket.
        if (pairing && !takingPhoto) cancel()
    }

    fun layoutChanged() { remote?.show() }

    private fun closeSheet() {
        editor?.text?.clear()
        editor = null
        sheet?.onClose = null
        sheet?.dismiss()
        sheet = null
    }

    private fun cancel() {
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
        closeSheet()
        client?.close()
        client = null
    }

    private fun panel(title: String = s("app.inkCast.title"), build: InkSheet.() -> Unit) {
        closeSheet()
        val next = InkSheet(host.ui, title, host.layout)
        next.onClose = { if (sheet === next) cancel() }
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
            text(s(if (pagesOnly) "app.inkCast.pageHint" else "app.inkCast.pairHint"))
            choices(InkChoice(s("app.inkCast.scan"), selected = true) { scan(session, pagesOnly) }, columns = 1)
            val field = input("", s("app.inkCast.pastePair")).apply {
                isSaveEnabled = false
                importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS
                imeOptions = imeOptions or EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING
                inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD or
                    InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
                filters = arrayOf(InputFilter.LengthFilter(2048))
            }
            editor = field
            choices(InkChoice(s("board.common.confirm"), selected = true) {
                val code = field.text.toString()
                // Clear the code without firing the sheet's ordinary session-cancel callback.
                closeSheet()
                background(session, "app.inkCast.failed", { InkCastInvitation.parse(code) }) { peer ->
                    review(session, peer, pagesOnly)
                }
            }, columns = 1)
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
        if (pagesOnly && !pages || cameraShare && peer.mode != InkCastMode.MEDIA &&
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
        }
        if (peer.mode == InkCastMode.MEDIA) {
            val still = frozenMedia
            panel(s(action)) {
                text("Windows · $endpoint")
                text(s("app.inkCast.mediaHint"))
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
        panel(s(if (pages) "app.inkCast.pages" else "app.inkCast.title")) {
            text((if (pages) "Windows" else s("app.inkCast.address")) + " · " + endpoint)
            text(s(if (pages) "app.inkCast.pageHint" else if (peer.mode == InkCastMode.LIVE)
                "app.inkCast.mediaHint" else "app.inkCast.notice"))
            if (outgoing.isNotEmpty()) text(summary(outgoing))
            choices(InkChoice(s(action), selected = true) {
                connect(session, peer, endpoint, outgoing)
            }, columns = 1)
        }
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
        val connection = newLink()
        client = connection
        val pages = peer.mode == InkCastMode.PAGES
        val presenting = peer.mode == InkCastMode.MEDIA || peer.mode == InkCastMode.LIVE
        fun waiting(number: String) = panel(s(if (pages) "app.inkCast.pages" else if (presenting)
            "app.inkCast.sendMedia" else "app.inkCast.title")) {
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
                if (peer.mode == InkCastMode.LIVE) startCameraPresentation(session, connection)
                else {
                    cancel()
                    host.message(s("app.inkCast.receivedMedia"))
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
