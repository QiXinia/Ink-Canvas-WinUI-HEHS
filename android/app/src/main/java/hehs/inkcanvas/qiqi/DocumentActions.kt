package hehs.inkcanvas.qiqi

import android.content.ClipData
import android.content.Intent
import android.net.Uri
import hehs.inkcanvas.qiqi.features.OfficeInput
import hehs.inkcanvas.qiqi.features.OfficeRoute
import hehs.inkcanvas.qiqi.features.fileName
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.InkTool
import java.io.File
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter

internal class DocumentActions(private val host: MainActivity) {
    val video = BoardVideo(host)
    val library by lazy { LocalLibrary(host) }
    private var pdfReader: PdfReader? = null
    private val photos = PhotoPages(host)

    fun layoutChanged() {
        photos.layoutChanged()
        pdfReader?.layoutChanged()
    }

    fun pause() {
        pdfReader?.pause()
        video.close()
    }

    fun close() {
        photos.close()
        pdfReader?.close()
        video.close()
    }
    fun chooseVideo() = video.choose()

    private val board get() = host.board
    private val resolver get() = host.contentResolver
    private fun tr(key: String, vararg args: Any) = host.str(key, *args)

    fun newBoard() = host.replaceDocument {
        board.newDocument()
        host.menus.tool(InkTool.PEN)
        host.savedOrReplaced()
    }

    fun openBoard() = host.pick(listOf("*/*")) { uri -> if (uri != null) open(uri) }

    fun open(uri: Uri, officeHint: String? = null) {
        if (!host.acceptsDocument(uri)) return
        host.task("app.board.openFailed", {
            val name = host.fileName(uri)
            val providerType = runCatching { resolver.getType(uri) }.getOrNull()?.substringBefore(';')?.trim()
            // Some share providers expose only an opaque identifier and a binary stream.
            val mime = if (providerType.isNullOrEmpty() || providerType == "*/*" ||
                providerType.equals("application/octet-stream", true)) officeHint else providerType
            val route = DocumentRoute.choose(name, mime)
            route to OfficeRoute.format(name, mime)?.let { OfficeInput(name, it) }
        }) { (route, office) ->
            when (route) {
                DocumentRoute.OFFICE -> host.features.openDocument(uri, checkNotNull(office))
                DocumentRoute.UINK -> host.features.openUInk(uri)
                DocumentRoute.PDF -> openPdf(uri)
                DocumentRoute.IMAGE -> importPhoto(uri, false)
                DocumentRoute.VIDEO -> video.open(uri)
                DocumentRoute.BOARD -> host.replaceDocument {
                    host.task("app.board.openFailed", {
                        checkNotNull(resolver.openInputStream(uri)).use { BoardSnapshot.load(it) }
                    }) { snapshot ->
                        board.load(snapshot)
                        host.savedOrReplaced()
                    }
                }
            }
        }
    }

    fun chooseImage() = host.gallery()

    fun openPhotos(uris: List<Uri>) {
        if (uris.isEmpty() || !uris.all(host::acceptsDocument)) return
        if (uris.size == 1) importPhoto(uris.single(), false) else photos.open(uris)
    }

    fun acceptCamera(uri: Uri?) {
        if (uri != null) importPhoto(uri, true)
    }

    private fun importPhoto(uri: Uri, camera: Boolean) {
        host.task("board.image.insertFailed", {
            val file = if (camera) ExchangeProvider.file(host, uri) else stageFile(host, uri, 64 * 1024 * 1024)
            try {
                if (file.length() > 64 * 1024 * 1024) throw MediaLimitException()
                readPhoto(file)
            } finally { file.delete() }
        }) { data ->
            if (camera) {
                if (!board.addBackgroundPages(listOf(data))) throw PageLimitException()
                board.fitAll()
            } else if (!board.addImage(data)) throw MediaLimitException()
        }
    }

    fun choosePdf() = host.pick(listOf("application/pdf")) { uri -> if (uri != null) openPdf(uri) }

    private fun openPdf(uri: Uri) {
        if (pdfReader != null) return
        host.task("app.pdf.openInvalid", {
            val title = host.fileName(uri).ifBlank { "PDF" }
            val file = stageFile(host, uri, 128 * 1024 * 1024)
            try { title to PdfInput.inspect(file) }
            catch (error: Throwable) { file.delete(); throw error }
        }, dispose = { it.second.file.delete() }) { (title, input) ->
            val book = DevicePdfBook(host, input, uri)
            try {
                val viewer = PdfReader(host, title, book) { pdfReader = null }
                pdfReader = viewer
                viewer.show()
            } catch (error: Throwable) {
                val viewer = pdfReader
                if (viewer != null) viewer.close()
                else { book.cancel(); book.close() }
                throw error
            }
        }
    }

    fun share(kind: OutputKind, snapshot: BoardSnapshot) {
        host.task("dialogs.toast.saveFailed", {
            val uri = ExchangeProvider.create(host, kind.extension)
            val file = ExchangeProvider.file(host, uri)
            try {
                file.outputStream().buffered().use { snapshot.writeDocument(kind, it) }
                uri
            } catch (error: Throwable) { file.delete(); throw error }
        }) { send(kind, it) }
    }

    fun export(kind: OutputKind, share: Boolean = false, afterSave: (() -> Unit)? = null) {
        val snapshot = board.snapshot()
        val name = "Ink Canvas " + LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss")) +
            "." + kind.extension
        if (share) return this.share(kind, snapshot)
        host.saveAs(name, kind.mime) { uri ->
            if (uri == null) return@saveAs
            host.task("dialogs.toast.saveFailed", {
                // Encode completely before touching a user-selected provider.
                val temp = File.createTempFile("export-", ".tmp", host.cacheDir)
                try {
                    temp.outputStream().buffered().use { snapshot.writeDocument(kind, it) }
                    val target = try { resolver.openOutputStream(uri, "wt") }
                        catch (_: java.io.FileNotFoundException) { resolver.openOutputStream(uri, "w") }
                    checkNotNull(target).use { out ->
                        temp.inputStream().use { input -> input.copyTo(out, 64 * 1024) }
                    }
                } finally { temp.delete() }
            }) {
                if (kind == OutputKind.BOARD) {
                    if (board.revision != snapshot.revision) {
                        host.message(tr("board.exit.stillChanging"))
                        return@task
                    }
                    board.markSaved()
                    host.savedOrReplaced()
                    host.message(tr("app.board.saved"))
                } else if (kind == OutputKind.PDF) {
                    host.message(tr("modules.other.visualizer.export.pdfExported", snapshot.pageCount))
                } else host.message(tr("modules.other.visualizer.export.saved", name))
                afterSave?.invoke()
            }
        }
    }

    private fun send(kind: OutputKind, uri: Uri) {
        val intent = Intent(Intent.ACTION_SEND).setType(kind.mime)
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            .putExtra(Intent.EXTRA_STREAM, uri)
        intent.clipData = ClipData.newRawUri("Ink Canvas", uri)
        host.startActivity(Intent.createChooser(intent, tr("mobile.share")))
    }
}
