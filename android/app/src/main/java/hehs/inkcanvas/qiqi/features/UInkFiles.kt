package hehs.inkcanvas.qiqi.features

import android.net.Uri
import android.provider.DocumentsContract
import android.widget.ProgressBar
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkChoice
import hehs.inkcanvas.qiqi.InkSheet
import hehs.inkcanvas.qiqi.board.BoardCodec
import hehs.inkcanvas.qiqi.board.BoardObject
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.ObjectKind
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.pointsToSameDocument
import hehs.inkcanvas.qiqi.stageFile
import java.io.IOException
import java.util.Base64
import java.util.concurrent.Executors
import java.util.concurrent.Future
import org.json.JSONArray
import org.json.JSONObject

internal class UInkResourceRequired : IOException()
internal class UInkUnsupported(val side: Boolean) : IOException()
internal class UInkNameMismatch : IOException()
internal data class UInkOutput(val document: ByteArray, val images: ByteArray?)

/** Uses the exact same offline MessagePack codec as Harmony. No file URI crosses the bridge. */
internal class UInkSession(private val renderer: OfficeTransport) {
    fun read(sendDocument: () -> Unit, sendImages: (() -> Unit)? = null): BoardSnapshot {
        if (sendImages != null) {
            sendImages()
            check(renderer.request("stageUinkResources", maxChars = 64) == true)
        }
        sendDocument()
        val frame = renderer.request("readUink", sendImages != null, maxChars = 64 * 1024 * 1024) as JSONObject
        return BoardSnapshot(BoardCodec.readManifest(frame), 0, Vec(1280f, 720f))
    }

    fun write(snapshot: BoardSnapshot, send: (ByteArray) -> Unit): UInkOutput {
        val document = snapshot.document
        if (document.inSide || document.side?.pages?.let { it.size > 1 || it.any { page ->
                page.elements.isNotEmpty() || page.layers > 1 || page.name.isNotEmpty()
            } } == true) throw UInkUnsupported(side = true)
        var media = 0L
        var hasImages = false
        for (page in document.main.pages) for (obj in page.elements.filterIsInstance<BoardObject>()) {
            if (obj.kind != ObjectKind.IMAGE || obj.contentType.lowercase() !in imageTypes) {
                throw UInkUnsupported(side = false)
            }
            val size = checkNotNull(obj.data).size
            media += size
            require(size in 1..(8 * 1024 * 1024) && media <= 27 * 1024 * 1024)
            hasImages = true
        }
        val payload = BoardCodec.exchangeManifest(document).toString().toByteArray()
        require(payload.size in 1..OfficeContract.MAX_DOCUMENT)
        send(payload)
        val files = renderer.request("writeUink", maxChars = 128 * 1024 * 1024) as JSONArray
        require(files.length() == 2)
        val primary = Base64.getDecoder().decode(files.getString(0))
        val companion = files.getString(1).takeIf { it.isNotEmpty() }?.let { Base64.getDecoder().decode(it) }
        require(primary.size in 1..OfficeContract.MAX_DOCUMENT && (companion != null) == hasImages)
        if (companion != null) require(companion.size in 1..OfficeContract.MAX_DOCUMENT)
        return UInkOutput(primary, companion)
    }

    companion object {
        private val imageTypes = setOf("image/png", "image/jpeg", "image/gif", "image/bmp", "image/webp")
        fun matches(primary: String, companion: String, writing: Boolean) =
            primary.endsWith(".uink", ignoreCase = true) &&
                companion.equals(primary + ".extra", ignoreCase = !writing)

        // Some SAF providers expose only opaque document IDs, so never invent a path for them.
        fun sameLocation(primaryAuthority: String?, companionAuthority: String?,
                         primaryId: String?, companionId: String?): Boolean {
            if (primaryAuthority != companionAuthority) return false
            if (primaryId == null || companionId == null) return true
            if (primaryId == companionId) return false
            if ('/' !in primaryId && '/' !in companionId) return true
            return primaryId.substringBeforeLast('/', "") == companionId.substringBeforeLast('/', "")
        }
    }
}

internal class UInkFiles(private val host: FeatureHost) : AutoCloseable {
    private val worker = Executors.newSingleThreadExecutor()
    private var bridge: OfficeBridge? = null
    private var pending: Future<*>? = null
    private var sheet: InkSheet? = null
    private var closed = false
    private var generation = 0
    private var writing = false
    private val activity get() = host.activity
    private val valid get() = !closed && !activity.isFinishing && !activity.isDestroyed
    private fun str(key: String, vararg args: Any) = host.str(key, *args)

    fun openDocument(uri: Uri) {
        if (!valid || writing || pending != null) return
        host.replaceDocument {
            if (valid) read(uri, null, host.target())
        }
    }

    fun open() {
        if (!valid || writing || pending != null) return
        panel("UInk") {
            choices(
                InkChoice(str("board.file.openBoard"), "OpenFile") {
                    dismiss()
                    host.replaceDocument {
                        if (valid) host.pick(listOf("*/*")) { uri ->
                            if (uri != null && valid) read(uri, null, host.target())
                        }
                    }
                },
                InkChoice(str("app.menu.saveUink"), "Save") {
                    dismiss()
                    val snapshot = host.board.snapshot()
                    render(str("app.menu.saveUink"), "app.board.uinkSaveFailed", { renderer ->
                        UInkSession(renderer).write(snapshot, renderer::send)
                    }) { files -> chooseDestination(files) }
                }, columns = 1
            )
        }
    }

    private fun panel(title: String, body: InkSheet.() -> Unit) {
        sheet?.dismiss()
        sheet = InkSheet(host.ui, title, host.layout).apply(body).also { it.show() }
    }

    private fun read(primary: Uri, companion: Uri?, target: Triple<Long, Boolean, Int>) {
        render("UInk", "app.board.openFailed", { renderer ->
            val name = host.fileName(primary)
            require(name.endsWith(".uink", ignoreCase = true))
            val extra = companion?.let {
                if (!UInkSession.matches(name, host.fileName(it), writing = false) ||
                    !sameLocation(primary, it)) throw UInkNameMismatch()
                val send: () -> Unit = { sendFile(renderer, it) }
                send
            }
            UInkSession(renderer).read({ sendFile(renderer, primary) }, extra)
        }, missing = if (companion != null) null else ({
            panel("UInk") {
                text(str("app.board.chooseExtraResource"))
                choices(InkChoice(str("dialogs.common.open"), "OpenFile") {
                    dismiss()
                    host.pick(listOf("*/*")) { uri -> if (uri != null && valid) read(primary, uri, target) }
                }, columns = 1)
            }
        })) { snapshot ->
            if (host.target() != target) host.message(str("app.board.openFailed"))
            else {
                host.board.load(snapshot)
                host.savedOrReplaced()
            }
        }
    }

    private fun sendFile(renderer: OfficeBridge, uri: Uri) {
        val staged = stageFile(activity, uri, OfficeContract.MAX_DOCUMENT)
        try {
            renderer.send(staged)
        } finally {
            staged.delete()
        }
    }

    private fun chooseDestination(files: UInkOutput) {
        host.saveAs("InkCanvas.uink", "application/octet-stream") { primary ->
            if (!valid || primary == null) return@saveAs
            val name = host.fileName(primary)
            if (!name.endsWith(".uink", ignoreCase = true)) {
                host.message(str("app.board.uinkSaveFailed"))
                return@saveAs
            }
            if (files.images == null) write(primary, null, files)
            else panel("UInk") {
                val companion = name + ".extra"
                text(str("app.board.imageResourceNameFormat", companion))
                choices(InkChoice(str("board.common.save"), "Save") {
                    dismiss()
                    host.saveAs(companion, "application/octet-stream") { resource ->
                        if (valid && resource != null) {
                            if (sameLocation(primary, resource) &&
                                UInkSession.matches(name, host.fileName(resource), writing = true)) {
                                write(primary, resource, files)
                            } else host.message(str("app.board.imageResourceNameFormat", companion))
                        }
                    }
                }, columns = 1)
            }
        }
    }

    private fun sameLocation(primary: Uri, extra: Uri): Boolean {
        fun documentId(uri: Uri) = runCatching { DocumentsContract.getDocumentId(uri) }.getOrNull()
        return !primary.pointsToSameDocument(extra) && UInkSession.sameLocation(primary.authority, extra.authority,
            documentId(primary), documentId(extra))
    }

    /** Do not commit the main document until its companion has been written successfully. */
    private fun write(primary: Uri, companion: Uri?, files: UInkOutput) {
        writing = true
        worker.execute {
            val result = runCatching {
                files.images?.let { host.writeCopy(checkNotNull(companion), it) }
                host.writeCopy(primary, files.document)
            }
            activity.runOnUiThread {
                writing = false
                if (valid) host.message(str(if (result.isSuccess) "app.board.uinkSaved" else "app.board.uinkSaveFailed"))
            }
        }
    }

    private fun <T> render(title: String, failure: String, work: (OfficeBridge) -> T,
                           missing: (() -> Unit)? = null, complete: (T) -> Unit) {
        if (!valid || pending != null || writing) return
        val renderer = runCatching { OfficeBridge(activity) }.getOrElse {
            host.message(str(failure))
            return
        }
        bridge = renderer
        val token = ++generation
        panel(title) {
            add(ProgressBar(activity))
            onClose = { if (generation == token) cancelRender() }
        }
        pending = worker.submit {
            val result = runCatching { work(renderer) }
            activity.runOnUiThread {
                if (!valid || token != generation) return@runOnUiThread
                pending = null
                sheet?.onClose = null
                sheet?.dismiss()
                sheet = null
                bridge = null
                renderer.close()
                result.fold(complete) { error ->
                    when {
                        error is UInkResourceRequired && missing != null -> missing()
                        error is UInkNameMismatch -> host.message(str("app.board.extraResourceMismatch"))
                        error is UInkUnsupported && error.side -> host.message(str("app.board.sideBoardSaveUnsupported"))
                        error is UInkUnsupported -> host.message(str(failure) + " · " + str("app.menu.saveBoard") + " (.icink)")
                        else -> host.message(str(failure))
                    }
                }
            }
        }
    }

    private fun cancelRender() {
        generation++
        pending?.cancel(true)
        pending = null
        bridge?.close()
        bridge = null
    }

    override fun close() {
        closed = true
        cancelRender()
        sheet?.onClose = null
        sheet?.dismiss()
        sheet = null
        // A confirmed Storage Access Framework write is allowed to finish even during rotation.
        worker.shutdown()
    }
}
