package hehs.inkcanvas.qiqi.features

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.FrameLayout
import android.widget.HorizontalScrollView
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.ScrollView
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkChoice
import hehs.inkcanvas.qiqi.InkSheet
import hehs.inkcanvas.qiqi.MediaLimitException
import hehs.inkcanvas.qiqi.board.BackgroundPages
import hehs.inkcanvas.qiqi.dp
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract
import hehs.inkcanvas.qiqi.readPhoto
import hehs.inkcanvas.qiqi.stageFile
import hehs.inkcanvas.qiqi.toolbarLabelsEnabled
import java.io.File
import java.io.IOException
import java.util.concurrent.Executors

/** Gallery persists in the current board session. The native camera and picker return only user-selected images. */
internal class PaperScanner(
    private val host: FeatureHost,
    private val book: ScanBook,
    private val bridge: RendererConnection = OfficeBridge(host.activity),
    private val onClose: () -> Unit
) : AutoCloseable {
    private val activity = host.activity
    private val ui = host.ui
    private fun tr(key: String, vararg args: Any) = host.str(key, *args)
    private fun bar(key: String, vararg args: Any) = tr("modules.other.visualizer.toolbar.$key", *args)
    private fun exported(key: String, vararg args: Any) = tr("modules.other.visualizer.export.$key", *args)
    private fun dp(value: Int) = activity.dp(value)
    private val window = FeatureWindow(host, tr("app.scan.title"), ::back)
    private val live = host.hasLiveScan()
    private val session = ScanSession(bridge, bridge::transfer)
    private val worker = Executors.newSingleThreadExecutor()
    private var busy = false
    private var writing = false
    private var closed = false
    private var sheet: InkSheet? = null
    private var comparison = emptyList<Int>()
    private var slot = 0
    private var displayed: ScanPage? = null
    private var original: ScanPage? = null
    private var rendered: ScanPage? = null
    private var settings: Correction? = null
    private var editing = false
    private var checking = false
    private var pending: ScanPage? = null
    private var pendingEdit: Correction? = null
    private val thumbnails = mutableMapOf<ScanPage, Bitmap>()
    private val header = ui.row()
    private val headline = ui.label("", 16f, bold = true).apply {
        maxLines = 1
        ellipsize = TextUtils.TruncateAt.END
    }
    private val body = ui.row()
    private val content = FrameLayout(activity).apply {
        background = ui.round(ui.card, 12)
        clipToOutline = true
    }
    private val preview = PagePreview(activity) { step ->
        if (busy || editing || comparison.isNotEmpty()) return@PagePreview
        val index = book.selected + step
        if (index in book.pages.indices) select(index)
    }
    private val editor = ScanSurface(ui)
    private val empty = ui.row(true).apply {
        addView(ui.icon("Camera", 42f, ui.accent), dp(64), dp(58))
        addView(ui.label(tr("app.scan.title"), 20f, bold = true))
    }
    private val progress = ProgressBar(activity)
    private val toolbar = ui.row()
    private val options = ui.row()
    private val optionScroll = HorizontalScrollView(activity).apply {
        isHorizontalScrollBarEnabled = false
        addView(options)
    }

    fun show() {
        val root = window.panel
        header.addView(ui.action(tr("dialogs.common.back"), "ChevronLeft", caption = false) { back() }, dp(48), dp(48))
        header.addView(headline, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        header.addView(ui.action(bar("insertExport"), "More", caption = false) {
            if (!busy) if (editing) filters() else menu()
        }, dp(48), dp(48))
        root.addView(header, MATCH_PARENT, WRAP_CONTENT)
        root.addView(body, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        content.addView(preview, MATCH_PARENT, MATCH_PARENT)
        content.addView(editor, MATCH_PARENT, MATCH_PARENT)
        content.addView(empty, MATCH_PARENT, MATCH_PARENT)
        content.addView(progress, FrameLayout.LayoutParams(dp(46), dp(46), Gravity.CENTER))
        root.addView(optionScroll, MATCH_PARENT, WRAP_CONTENT)
        root.addView(toolbar, MATCH_PARENT, WRAP_CONTENT)
        window.setOnDismissListener { close() }
        window.show()
        window.fit()
        if (book.selected >= 0) select(book.selected) else refresh()
    }

    fun layoutChanged() {
        if (closed || !window.isShowing) return
        window.fit()
        refresh()
    }

    private fun showSheet(title: String, fill: InkSheet.() -> Unit) {
        if (closed || busy) return
        sheet?.dismiss()
        val next = InkSheet(ui, title, host.layout)
        sheet = next
        next.onClose = { if (sheet === next) sheet = null }
        next.fill()
        next.show()
    }

    private fun active() = !closed && !activity.isFinishing && !activity.isDestroyed
    private fun <T> work(run: () -> T, done: (T) -> Unit) {
        if (busy || !active()) return
        busy = true
        refresh()
        worker.execute {
            val result = runCatching(run)
            activity.runOnUiThread {
                if (!active()) return@runOnUiThread
                busy = false
                try {
                    done(result.getOrThrow())
                } catch (error: Throwable) {
                    val message = when {
                        writing -> tr("dialogs.toast.saveFailed")
                        error is MediaLimitException || error is OfficeSizeException || error is OutOfMemoryError ->
                            tr("modules.other.visualizer.window.imageTooLarge")
                        error is java.util.concurrent.TimeoutException -> tr("app.office.renderTimeout")
                        error is IllegalStateException -> tr("app.office.rendererNotReady")
                        else -> tr("app.office.corruptOrUnsupported")
                    }
                    host.message(message)
                } finally {
                    writing = false
                    if (!closed) refresh()
                }
            }
        }
    }

    private fun decode(page: ScanPage, thumbnail: Boolean = false): Bitmap {
        val bytes = page.bytes()
        val params = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size, params)
        if (params.outWidth != page.width || params.outHeight != page.height) throw IOException()
        params.inJustDecodeBounds = false
        params.inSampleSize = 1
        if (thumbnail) while (maxOf(page.width, page.height) / params.inSampleSize > 156) params.inSampleSize *= 2
        return BitmapFactory.decodeByteArray(bytes, 0, bytes.size, params) ?: throw IOException()
    }

    private fun showPage(page: ScanPage, image: Bitmap) {
        displayed = page
        preview.setPage(image)
        preview.contentDescription = if (comparison.isEmpty())
            tr("modules.other.visualizer.window.photoName", book.selected + 1)
        else bar("splitView", comparison.size)
    }

    private fun select(index: Int) {
        val page = book.pages.getOrNull(index) ?: return
        work({ decode(page) }) {
            book.select(index)
            comparison = emptyList()
            showPage(page, it)
        }
    }

    private fun addPhoto(camera: Boolean, useLive: Boolean = false) {
        if (busy || book.pages.size >= OfficeContract.SCAN_PAGE_LIMIT) return
        if (camera) {
            val receive: (File?) -> Unit = { photo ->
                if (photo != null) {
                    if (!active() || busy) photo.delete() else accept { photo }
                }
            }
            if (useLive) host.captureLiveScan(receive) else host.capturePhoto(receive)
        } else {
            host.pick(listOf("image/*")) { source ->
                if (source != null) accept { stageFile(activity, source, OfficeContract.MAX_DOCUMENT) }
            }
        }
    }

    private data class ResultPage(
        val raw: ScanPage, val corrected: ScanPage, val settings: Correction, val bitmap: Bitmap
    )

    private fun accept(file: () -> File) {
        work({
            val source = file()
            val photo = try {
                if (source.length() !in 1..OfficeContract.MAX_DOCUMENT.toLong()) throw MediaLimitException()
                readPhoto(source)
            } finally {
                source.delete()
            }
            val raw = session.open(photo)
            val edit = Correction(raw.corners)
            val page = session.render(edit)
            ResultPage(raw, page, edit, decode(page))
        }) { result ->
            try {
                book.save(result.corrected)
            } catch (error: Exception) {
                result.bitmap.recycle()
                throw error
            }
            original = result.raw
            settings = result.settings
            rendered = result.corrected
            comparison = emptyList()
            showPage(result.corrected, result.bitmap)
        }
    }

    private fun startEdit() {
        val page = displayed ?: return
        if (comparison.isNotEmpty() || editing || book.selected < 0) return
        val existing = if (page === rendered) settings else null
        val source = if (existing != null) original ?: page else page
        work({
            val raw = session.open(source.bytes())
            raw to decode(raw)
        }) { (raw, bitmap) ->
            val edit = existing ?: Correction(fullSheet, filter = 0)
            original = raw
            rendered = page
            settings = edit
            pendingEdit = edit
            editing = true
            checking = false
            editor.show(bitmap, edit.corners)
        }
    }

    private fun change(edit: Correction) {
        if (checking) checkEdit(edit) else pendingEdit = edit
        refresh()
    }

    private fun checkEdit(edit: Correction) {
        work({
            val corrected = session.render(edit)
            corrected to decode(corrected)
        }) { (image, bitmap) ->
            pending = image
            pendingEdit = edit
            checking = true
            preview.setPage(bitmap)
        }
    }

    private fun finishEdit(accept: Boolean) {
        val page = (if (accept) pending else displayed) ?: return
        work({ decode(page) }) { bitmap ->
            if (accept) {
                try {
                    book.save(page, book.selected)
                } catch (error: Exception) {
                    bitmap.recycle()
                    throw error
                }
                settings = pendingEdit
                rendered = page
            }
            editing = false
            checking = false
            pending = null
            pendingEdit = null
            editor.show(null, fullSheet)
            showPage(page, bitmap)
        }
    }

    private fun filters() {
        val edit = pendingEdit ?: return
        showSheet(bar("pictureMode")) {
            choices(OfficeContract.scanFilters.mapIndexed { index, key ->
                InkChoice(tr(key), if (index == edit.filter) "CheckMark" else "", selected = edit.filter == index) {
                    dismiss()
                    change(edit.copy(filter = index))
                }
            })
        }
    }

    private fun compose(indices: List<Int>, active: Int = 0) {
        if (indices.isEmpty() || indices == comparison) return
        val pages = indices.map { book.pages[it] }
        work({
            val image = session.compare(pages)
            image to decode(image)
        }) { (page, bitmap) ->
            comparison = indices
            slot = active
            showPage(page, bitmap)
        }
    }

    private fun compare(count: Int) = compose(comparisonPages(book.pages.size, book.selected, count))
    private fun choosePage(index: Int) {
        if (busy || editing) return
        if (comparison.isEmpty()) select(index)
        else compose(selectComparisonPage(comparison, slot, index, book.pages.size), (slot + 1) % comparison.size)
    }

    private fun insertPage() {
        val page = displayed ?: return
        val before = host.target()
        work({ page.bytes() }) { data ->
            if (before != host.target()) host.message(exported("boardChanged"))
            else if (host.board.addImage(data)) close()
            else host.message(exported("boardRejected"))
        }
    }

    private fun insertAll() {
        val before = host.target()
        val pages = book.pages
        if (pages.size > host.board.availableBackgroundPages) {
            host.message(tr("modules.pdf.pageRange.exceedsCapacity"))
            return
        }
        work({ BackgroundPages.prepare(pages.map { it.bytes() }) }) { prepared ->
            if (before != host.target()) host.message(exported("boardChanged"))
            else if (host.board.addBackgroundPages(prepared)) close()
            else host.message(exported("boardRejected"))
        }
    }

    private fun save(pdf: Boolean) {
        if (displayed == null || busy) return
        val pages = when {
            pdf -> book.pages
            comparison.isNotEmpty() -> comparison.map { book.pages[it] }
            else -> listOf(book.pages[book.selected])
        }
        val filename = when {
            pdf -> exported("galleryPdfName") + ".pdf"
            comparison.isNotEmpty() -> exported("comparisonFile")
            else -> exported("imageFile")
        }
        host.saveAs(filename, if (pdf) "application/pdf" else "image/png") { uri ->
            if (uri != null && active() && !busy) {
                writing = true
                work({
                    val data = if (pdf) session.pdf(pages) else session.png(pages)
                    host.writeCopy(uri, data)
                }) {
                    host.message(if (pdf) exported("pdfExported", pages.size) else exported("saved", filename))
                }
            }
        }
    }

    private fun remove(all: Boolean) {
        val title = if (all) bar("clearGallery") else tr("dialogs.common.delete")
        showSheet(title) {
            if (!all) text(tr("modules.other.visualizer.window.photoName", book.selected + 1))
            choices(InkChoice(tr("dialogs.common.cancel"), "Cancel") { dismiss() },
                InkChoice(title, "Delete", color = ui.danger) {
                    dismiss()
                    if (all) book.clear() else book.delete()
                    comparison = emptyList()
                    if (rendered !== null && book.pages.none { it === rendered }) {
                        rendered = null
                        original = null
                        settings = null
                        worker.execute { runCatching { bridge.call("closeScan") } }
                    }
                    if (book.selected >= 0) select(book.selected) else {
                        displayed = null
                        preview.setPage(null)
                        refresh()
                    }
                })
        }
    }

    private fun menu() {
        val count = book.pages.size
        val split = comparison.isNotEmpty()
        val single = count > 0 && !split
        showSheet(bar("galleryCount", count)) {
            if (live) choices(
                InkChoice(tr(LiveScanContract.LIVE), "RedEye", enabled = count < OfficeContract.SCAN_PAGE_LIMIT) {
                    dismiss(); addPhoto(true, useLive = true)
                }
            )
            choices(
                InkChoice(bar("capture"), "Camera", enabled = count < OfficeContract.SCAN_PAGE_LIMIT) {
                    dismiss(); addPhoto(true)
                },
                InkChoice(tr("app.scan.importPhoto"), "ImageExport", enabled = count < OfficeContract.SCAN_PAGE_LIMIT) {
                    dismiss(); addPhoto(false)
                }
            )
            if (count == 0) return@showSheet
            section(bar("insertExport"))
            choices(
                InkChoice(bar("insertBoard"), "Import", selected = true) { dismiss(); insertPage() },
                InkChoice(tr("modules.pdf.toolbar.importByPage"), "Add") { dismiss(); insertAll() },
                InkChoice(exported("pngType"), "Save") { dismiss(); save(false) },
                InkChoice(bar("exportGalleryPdf"), "PDF") { dismiss(); save(true) }
            )
            section(bar("switchLayout"))
            choices(
                InkChoice(bar("singleView"), "Document", single) { dismiss(); select(book.selected) },
                InkChoice(bar("splitView", 2), "Switch", comparison.size == 2, count >= 2) { dismiss(); compare(2) },
                InkChoice(bar("splitView", 4), "ViewAll", comparison.size == 4, count >= 4) { dismiss(); compare(4) }
            )
            section(bar("galleryCount", count))
            fun move(delta: Int) {
                dismiss()
                book.move(book.selected + delta)
                refresh()
            }
            choices(
                InkChoice(tr("modules.pdf.organizer.forward"), "ChevronLeft", enabled = single && book.selected > 0) { move(-1) },
                InkChoice(tr("modules.pdf.organizer.backward"), "ChevronRight",
                    enabled = single && book.selected < count-1) { move(1) },
                InkChoice(tr("dialogs.common.delete"), "Delete", enabled = single, color = ui.danger) {
                    dismiss(); remove(false)
                },
                InkChoice(bar("clearGallery"), "Delete", color = ui.danger) { dismiss(); remove(true) }
            )
        }
    }

    private val requested = mutableSetOf<ScanPage>()
    private fun requestThumbnail(page: ScanPage) {
        if (!requested.add(page)) return
        worker.execute {
            val small = runCatching { decode(page, thumbnail = true) }.getOrNull()
            activity.runOnUiThread {
                if (small == null) return@runOnUiThread
                if (!active() || page !in book.pages) {
                    small.recycle()
                    requested.remove(page)
                } else {
                    thumbnails[page] = small
                    for ((key, view) in thumbnailViews) if (key == page) view.setImageBitmap(small)
                }
            }
        }
    }

    private val thumbnailViews = mutableListOf<Pair<ScanPage, ImageView>>()
    private fun gallery(vertical: Boolean): View {
        val row = ui.row(vertical)
        var current: View? = null
        for ((index, page) in book.pages.withIndex()) {
            val active = if (comparison.isEmpty()) book.selected == index else index in comparison
            val tile = FrameLayout(activity).apply {
                background = ui.clickable(if (active) ui.highlight else ui.card)
                isSelected = active
                isFocusable = true
                contentDescription = tr("modules.other.visualizer.window.photoName", index + 1)
                setOnClickListener { choosePage(index) }
                isEnabled = !busy
            }
            val thumbnail = ImageView(activity).apply {
                setPadding(dp(4), dp(4), dp(4), dp(4))
                scaleType = ImageView.ScaleType.FIT_CENTER
                importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
            }
            thumbnailViews += page to thumbnail
            thumbnails[page]?.let { thumbnail.setImageBitmap(it) } ?: requestThumbnail(page)
            tile.addView(thumbnail, MATCH_PARENT, MATCH_PARENT)
            val number = ui.label((index + 1).toString(), 12f, if (active) ui.accent else ui.secondary, true)
            number.gravity = Gravity.CENTER
            number.background = ui.round(ui.surface, 5, if (active) ui.accent else ui.border)
            tile.addView(number, FrameLayout.LayoutParams(dp(24), dp(21), Gravity.BOTTOM or Gravity.END))
            row.addView(tile, LinearLayout.LayoutParams(dp(if (vertical) 94 else 70), dp(if (vertical) 76 else 54)).apply {
                setMargins(dp(3), dp(3), dp(3), dp(3))
            })
            if (index == book.selected) current = tile
        }
        val scroll = if (vertical) ScrollView(activity).apply { addView(row) }
        else HorizontalScrollView(activity).apply {
            isHorizontalScrollBarEnabled = false
            addView(row)
        }
        current?.let { item ->
            item.post { item.requestRectangleOnScreen(android.graphics.Rect(0, 0, item.width, item.height), true) }
        }
        return scroll
    }

    private fun refresh() {
        val layout = host.layout
        val split = comparison.isNotEmpty()
        val emptyGallery = book.pages.isEmpty()
        headline.text = when {
            editing && checking -> tr("app.scan.correctPreview")
            editing -> exported("cornerHint")
            split -> bar("splitView", comparison.size)
            else -> bar("galleryCount", book.pages.size)
        }
        val vertical = layout.tablet || layout.side
        body.removeAllViews()
        body.orientation = if (vertical) LinearLayout.HORIZONTAL else LinearLayout.VERTICAL
        body.addView(content, if (vertical) LinearLayout.LayoutParams(0, MATCH_PARENT, 1f)
            else LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        thumbnailViews.clear()
        for (key in thumbnails.keys.toList()) if (key !in book.pages) {
            thumbnails.remove(key)?.recycle()
            requested.remove(key)
        }
        if (!emptyGallery && !editing) {
            val gallery = gallery(vertical)
            body.addView(gallery, if (vertical) LinearLayout.LayoutParams(WRAP_CONTENT, MATCH_PARENT)
                else LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
        }
        progress.visibility = if (busy) View.VISIBLE else View.GONE
        empty.visibility = if (emptyGallery && !busy) View.VISIBLE else View.GONE
        editor.visibility = if (editing && !checking) View.VISIBLE else View.GONE
        editor.isEnabled = !busy
        preview.visibility = if (!editing || checking) View.VISIBLE else View.GONE
        preview.isEnabled = !busy
        options.removeAllViews()
        toolbar.removeAllViews()
        fun option(text: String, icon: String, selected: Boolean = false, action: () -> Unit) {
            options.addView(ui.action(text, icon, selected = selected, enabled = !busy, action = action))
        }
        fun primary(text: String, icon: String, enabled: Boolean = true, main: Boolean = false, action: () -> Unit) {
            val button = ui.action(text, icon, stacked = !layout.tablet && !layout.side,
                caption = host.activity.toolbarLabelsEnabled && (!layout.side || layout.width >= 680),
                selected = main, enabled = enabled && !busy, action = action)
            toolbar.addView(button, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        }
        val edit = pendingEdit
        if (editing && edit != null) {
            option(tr(OfficeContract.scanFilters[edit.filter]), "Color") { filters() }
            option(bar("rotate"), "Rotate", edit.turns != 0) { change(edit.copy(turns = (edit.turns + 1) % 4)) }
            option(bar("mirror"), "Switch", edit.mirror) { change(edit.copy(mirror = !edit.mirror)) }
            primary(bar("cancelCorrection"), "Cancel") { finishEdit(false) }
            if (checking) {
                primary(tr("app.scan.remarkCorners"), "Edit") { checking = false; refresh() }
                primary(bar("applyCorrection"), "CheckMark", main = true) { finishEdit(true) }
            } else {
                primary(tr("dialogs.common.reset"), "Undo") {
                    editor.reset(fullSheet)
                }
                primary(tr("app.scan.correctPreview"), "RedEye", main = true) {
                    checkEdit(edit.copy(corners = editor.corners))
                }
            }
        } else {
            if (split) for ((index, page) in comparison.withIndex()) {
                option(tr("modules.other.visualizer.panes.chooseMedia", page + 1), "ImageExport", slot == index) {
                    slot = index
                    refresh()
                }
            }
            val room = book.pages.size < OfficeContract.SCAN_PAGE_LIMIT
            if (live && emptyGallery) {
                primary(tr(LiveScanContract.LIVE), "RedEye", room, true) { addPhoto(true, useLive = true) }
            } else if (live && room && !split) {
                option(tr(LiveScanContract.LIVE), "RedEye") { addPhoto(true, useLive = true) }
            }
            primary(tr("app.scan.capture"), "Camera", room, emptyGallery && !live) { addPhoto(true) }
            primary(tr("app.scan.importPhoto"), "ImageExport", room) { addPhoto(false) }
            if (!emptyGallery) {
                if (split) primary(bar("singleView"), "Document") { select(book.selected) }
                else primary(bar("smartCorrection"), "Edit") { startEdit() }
                primary(bar("insertBoard"), "Import", main = true) { insertPage() }
            }
        }
        optionScroll.visibility = if (options.childCount == 0) View.GONE else View.VISIBLE
    }

    private fun back() {
        if (writing) return
        when {
            busy -> close()
            checking -> { checking = false; refresh() }
            editing -> finishEdit(false)
            comparison.isNotEmpty() -> select(book.selected)
            else -> close()
        }
    }

    override fun close() {
        if (closed) return
        closed = true
        sheet?.dismiss()
        worker.shutdownNow()
        bridge.close()
        preview.setPage(null)
        editor.show(null, fullSheet)
        window.dismiss()
        thumbnails.values.forEach { it.recycle() }
        thumbnails.clear()
        onClose()
    }
}
