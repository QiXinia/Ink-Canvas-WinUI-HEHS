package hehs.inkcanvas.qiqi

import android.content.ClipData
import android.content.Intent
import android.net.Uri
import android.text.InputType
import hehs.inkcanvas.qiqi.features.OfficeInput
import hehs.inkcanvas.qiqi.features.OfficeContract
import hehs.inkcanvas.qiqi.features.OfficeRoute
import hehs.inkcanvas.qiqi.features.fileName
import hehs.inkcanvas.qiqi.features.target
import hehs.inkcanvas.qiqi.board.BoardImages
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.ENB_MAX_ARCHIVE
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.enbHasUnsupportedContent
import hehs.inkcanvas.qiqi.board.readEnb
import java.io.File
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter

internal class DocumentActions(private val host: MainActivity) {
    val video = BoardVideo(host)
    val library by lazy { LocalLibrary(host) }
    private var pdfReader: PdfReader? = null
    private var protectedPdf: ProtectedPdfBook? = null
    private var passwordSheet: InkSheet? = null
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
        passwordSheet?.dismiss()
        protectedPdf?.close()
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
                DocumentRoute.ENB -> host.task("app.board.openFailed", {
                    val staged = stageFile(host, uri, ENB_MAX_ARCHIVE)
                    try { readEnb(staged) } finally { staged.delete() }
                }) { snapshot ->
                    host.replaceDocument {
                        board.load(snapshot)
                        host.savedOrReplaced()
                    }
                }
                DocumentRoute.BOARD -> host.replaceDocument {
                    host.task("app.board.openFailed", {
                        checkNotNull(resolver.openInputStream(uri)).use(host::loadBoardWithPdf)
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

    fun acceptVisualizer(uri: Uri?, target: Triple<Long, Boolean, Int>) {
        if (uri != null) importPhoto(uri, true, asPage = false, target = target)
    }

    private fun importPhoto(uri: Uri, camera: Boolean, asPage: Boolean = camera,
                            target: Triple<Long, Boolean, Int>? = null) {
        host.task("board.image.insertFailed", {
            val file = if (camera) ExchangeProvider.file(host, uri) else stageFile(host, uri, 64 * 1024 * 1024)
            try {
                if (target == null) {
                    if (file.length() > 64 * 1024 * 1024) throw MediaLimitException()
                    readPhoto(file)
                } else {
                    if (file.length() !in 1L..24 * 1024 * 1024) throw MediaLimitException()
                    val encoded = file.readBytes()
                    val info = BoardImages.inspect(encoded)
                    require(info.mime == "image/jpeg" && maxOf(info.size.x, info.size.y) <= 4096f)
                    encoded
                }
            } finally { file.delete() }
        }) { data ->
            if (target != null && host.target() != target)
                return@task host.message(host.str("modules.other.visualizer.export.boardChanged"))
            if (asPage) {
                if (!board.addBackgroundPages(listOf(data))) throw PageLimitException()
                board.fitAll()
            } else if (!board.addImage(data)) throw MediaLimitException()
        }
    }

    fun choosePdf() = host.pick(listOf("application/pdf")) { uri -> if (uri != null) openPdf(uri) }

    private fun openPdf(uri: Uri) {
        if (pdfReader != null || protectedPdf != null) return
        host.task("app.pdf.openInvalid", {
            val title = host.fileName(uri).ifBlank { "PDF" }
            val file = stageFile(host, uri, OfficeContract.MAX_PDF_DOCUMENT)
            try { title to PdfInput.inspect(file) }
            catch (error: Throwable) { file.delete(); throw error }
        }, dispose = { it.second.file.delete() }) { (title, input) ->
            if (input.requiresSecurityCheck) {
                val book = try { ProtectedPdfBook(host, input.file, uri) }
                catch (error: Throwable) { input.file.delete(); throw error }
                protectedPdf = book
                unlockPdf(title, book)
            } else {
                showPdf(title, DevicePdfBook(host, input, uri))
            }
        }
    }

    private fun showPdf(title: String, book: PdfBook) {
        try {
            val viewer = PdfReader(host, title, book) { pdfReader = null }
            pdfReader = viewer
            viewer.show()
        } catch (error: Throwable) {
            val viewer = pdfReader
            if (viewer != null) viewer.close()
            else book.close()
            throw error
        }
    }

    private fun unlockPdf(title: String, book: ProtectedPdfBook, password: String = "") {
        host.task("app.pdf.openInvalid", { runCatching { book.unlock(password) } }, dispose = { book.close() }) { result ->
            if (protectedPdf !== book) return@task
            when (result.getOrNull()) {
                ProtectedPdfOpen.OPENED -> {
                    protectedPdf = null
                    showPdf(title, book)
                }
                ProtectedPdfOpen.PASSWORD -> askPdfPassword(title, book, password.isNotEmpty())
                else -> {
                    protectedPdf = null
                    book.close()
                    host.message(tr("app.pdf.openInvalid"))
                }
            }
        }
    }

    private fun askPdfPassword(title: String, book: ProtectedPdfBook, retry: Boolean) {
        passwordSheet = host.sheet(tr("app.pdf.openEncrypted")) {
            text(title).apply {
                maxLines = 2
                ellipsize = android.text.TextUtils.TruncateAt.END
            }
            val editor = input("", tr("modules.pdf.module.passwordPlaceholder")).apply {
                inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD
                importantForAutofill = android.view.View.IMPORTANT_FOR_AUTOFILL_NO
                imeOptions = android.view.inputmethod.EditorInfo.IME_ACTION_GO or
                    android.view.inputmethod.EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING or
                    android.view.inputmethod.EditorInfo.IME_FLAG_NO_EXTRACT_UI
                isSaveEnabled = false
            }
            val warning = fieldWarning(editor, tr("modules.pdf.module.passwordIncorrect"), retry)
            add(warning)
            onClose = {
                editor.text.clear()
                passwordSheet = null
                if (protectedPdf === book) {
                    protectedPdf = null
                    book.close()
                }
            }
            fun submit() {
                val value = editor.text.toString()
                if (value.isEmpty()) {
                    warning.text = tr("modules.pdf.module.passwordRequired")
                    showWarning(warning)
                    editor.requestFocus()
                    return
                }
                editor.text.clear()
                onClose = null
                passwordSheet = null
                dismiss()
                unlockPdf(title, book, value)
            }
            editor.setOnEditorActionListener { _, _, _ -> submit(); true }
            add(android.widget.Space(host).apply { minimumHeight = host.dp(12) })
            primary(InkChoice(tr("dialogs.common.open"), "OpenFile") { submit() })
        }
    }

    fun share(kind: OutputKind, snapshot: BoardSnapshot) {
        host.task("dialogs.toast.saveFailed", {
            val uri = ExchangeProvider.create(host, kind.extension)
            val file = ExchangeProvider.file(host, uri)
            try {
                val mergedInk = ExchangeCopies(host.cacheDir).useCopy(file) {
                    file.outputStream().buffered().use { snapshot.writeDocument(kind, it) }
                }
                uri to mergedInk
            } catch (error: Throwable) { file.delete(); throw error }
        }) { (uri, mergedInk) ->
            if (mergedInk) host.message(tr("app.board.pdfPartialInk"))
            send(kind, uri)
        }
    }

    fun exportEnb(share: Boolean = false) {
        val snapshot = board.snapshot()
        host.task("dialogs.toast.saveFailed", { snapshot.enbHasUnsupportedContent() }) { limited ->
            val action = { export(OutputKind.ENB, share, snapshot = snapshot) }
            if (!limited) action()
            else host.sheet(tr("dialogs.common.export") + " ENB") {
                text(tr("app.board.enbExportLimitations"))
                choices(
                    InkChoice(tr("dialogs.common.cancel")) { dismiss() },
                    InkChoice(tr(if (share) "mobile.share" else "dialogs.common.export"), "SaveCopy", color = host.ui.accent) {
                        dismiss()
                        action()
                    },
                )
            }
        }
    }

    fun export(kind: OutputKind, share: Boolean = false, snapshot: BoardSnapshot = board.snapshot(),
               afterSave: (() -> Unit)? = null) {
        val name = "Ink Canvas " + LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss")) +
            "." + kind.extension
        if (share) return this.share(kind, snapshot)
        host.saveAs(name, kind.mime) { uri ->
            if (uri == null) return@saveAs
            host.task("dialogs.toast.saveFailed", {
                if (kind == OutputKind.BOARD) ArchiveStatusStore(host.filesDir).track(snapshot, { (_, bytes) ->
                    runCatching { host.fileName(uri) }.getOrDefault(name).ifBlank { name } to bytes
                }) { writeExport(uri, kind, snapshot) }.first
                else writeExport(uri, kind, snapshot).first
            }) { mergedInk ->
                if (kind == OutputKind.BOARD) {
                    if (board.revision != snapshot.revision) {
                        host.message(tr("board.exit.stillChanging"))
                        return@task
                    }
                    board.markSaved()
                    host.savedOrReplaced()
                    host.message(tr("app.board.saved"))
                } else if (kind == OutputKind.PDF) {
                    host.message(if (mergedInk) tr("app.board.pdfPartialInk")
                        else tr("modules.other.visualizer.export.pdfExported", snapshot.pageCount))
                } else host.message(tr("modules.other.visualizer.export.saved", name))
                afterSave?.invoke()
            }
        }
    }

    private fun writeExport(uri: Uri, kind: OutputKind, snapshot: BoardSnapshot): Pair<Boolean, Long> {
        // Encode completely before touching a user-selected provider.
        val temp = File.createTempFile("export-", ".tmp", host.cacheDir)
        try {
            val mergedInk = temp.outputStream().buffered().use { snapshot.writeDocument(kind, it) }
            val target = try { resolver.openOutputStream(uri, "wt") }
                catch (_: java.io.FileNotFoundException) { resolver.openOutputStream(uri, "w") }
            val bytes = checkNotNull(target).use { out ->
                temp.inputStream().use { input -> input.copyTo(out, 64 * 1024) }
            }
            return mergedInk to bytes
        } finally { temp.delete() }
    }

    private fun send(kind: OutputKind, uri: Uri) {
        val intent = Intent(Intent.ACTION_SEND).setType(kind.mime)
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            .putExtra(Intent.EXTRA_STREAM, uri)
        intent.clipData = ClipData.newRawUri("Ink Canvas", uri)
        host.startActivity(Intent.createChooser(intent, tr("mobile.share")))
    }
}
