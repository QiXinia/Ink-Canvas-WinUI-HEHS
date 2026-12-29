package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
import android.text.InputFilter
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ProgressBar
import hehs.inkcanvas.qiqi.board.InkPainter
import hehs.inkcanvas.qiqi.board.MAX_BOARD_PDF_BYTES
import hehs.inkcanvas.qiqi.features.FeatureWindow
import hehs.inkcanvas.qiqi.features.PagePreview
import hehs.inkcanvas.qiqi.features.writeCopy
import java.io.File
import hehs.inkcanvas.qiqi.features.target
import java.util.concurrent.Executors
import java.util.concurrent.Future

/** A PDF stays local until the user chooses which pages to copy into the board. */
internal class PdfReader(
    private val host: MainActivity, private val name: String, private val book: PdfBook,
    store: PageInkStore = PageInkStore.device(host),
    private val onClose: () -> Unit
) : AutoCloseable {
    private val ui get() = host.ui
    private fun tr(key: String, vararg args: Any) = host.str(key, *args)
    private fun dp(value: Int) = host.dp(value)
    private fun numbers(current: Int, count: Int) = listOf(current, count).joinToString(" / ") { ui.strings.number(it) }
    private val dialog = FeatureWindow(host, name, ::back).apply { document = true }
    private var writer: PdfCopy? = null
    private var importer: PdfBoardImport? = null
    private var organizer: PdfOrganizer? = null
    private var plan: PdfPagePlan? = null
    private var pendingCopy: File? = null
    private val worker = Executors.newSingleThreadExecutor()
    private var task: Future<*>? = null
    private var sheet: InkSheet? = null
    private var busy = false
    private var closed = false
    private var page = -1
    private var term = ""
    private var matches = emptyList<PdfMatch>()
    private var matchIndex = 0
    private val preview = PagePreview(host) { turn(it) }.apply { layoutDirection = ui.strings.direction }
    private val ink = PageInkSession(host, preview, store)
    private val reading = PdfContinuousView(host)
    private var heights: FloatArray? = null
    private var options = PdfReadingOptions(cover = book.count > 2)
    private val continuous get() = options.mode != PdfReadingMode.SINGLE
    private val title = ui.label(name, 15f, bold = true).apply {
        maxLines = 1
        ellipsize = TextUtils.TruncateAt.MIDDLE
        tooltipText = name
    }
    private val heading = ReaderHeading(host)
    private fun toggleInk() {
        if (busy) return
        if (!book.canAnnotate) {
            host.message(tr("modules.pdf.file.viewOnly"))
            return
        }
        if (!ink.active && book.copyFactory == null) host.message(tr("mobile.pdfTooLarge"))
        ink.toggle()
    }

    private val counter = ui.label("", 14f, ui.accent, true).apply {
        isFocusable = true
        gravity = Gravity.CENTER
        background = ui.clickable(ui.highlight)
        maxLines = 1
        setAutoSizeTextTypeUniformWithConfiguration(9, 16, 1, TypedValue.COMPLEX_UNIT_DIP)
        setOnClickListener { overview() }
    }
    private val dismiss = ui.action(tr("dialogs.common.back"), "ChevronLeft", caption = false, action = ::back)
    private val previous = ui.action(tr("modules.pdf.toolbar.previousPage"), "ChevronLeft", caption = false) { turn(-1) }
    private val next = ui.action(tr("modules.pdf.toolbar.nextPage"), "ChevronRight", caption = false) { turn(1) }
    private val progress = ProgressBar(host)
    private val status = ui.label("", 14f, ui.secondary).apply {
        gravity = Gravity.CENTER
        maxLines = 1
        ellipsize = TextUtils.TruncateAt.END
    }
    private val header = ui.row()
    private val footer = ui.row()
    private val searchBar = ui.row()
    private val pager = ui.row()
    private var phoneOverflow = emptyList<InkChoice>()
    private val phoneMore = ui.action(tr("board.more.title"), "Tools", caption = false) { showMore(phoneOverflow) }
    private val phoneControls get() = !host.layout.tablet && !host.layout.side &&
        host.layout.readerWidth >= 310 && !host.layout.shortReader
    private val topCommands get() = host.layout.readerTopCommands

    fun show() {
        header.addView(dismiss, dp(48), dp(48))
        heading.attach(header, title)
        pager.addView(previous, dp(48), dp(48))
        pager.addView(counter, dp(80), dp(48))
        pager.addView(next, dp(48), dp(48))
        header.addView(pager, WRAP_CONTENT, WRAP_CONTENT)
        header.addView(phoneMore, dp(48), dp(48))
        val paper = FrameLayout(host).apply {
            background = ui.round(ui.card, 6, ui.border)
            clipToOutline = true
            addView(preview, MATCH_PARENT, MATCH_PARENT)
            addView(reading, MATCH_PARENT, MATCH_PARENT)
            addView(progress, FrameLayout.LayoutParams(dp(44), dp(44), Gravity.CENTER))
        }
        dialog.panel.apply {
            addView(header, MATCH_PARENT, WRAP_CONTENT)
            addView(searchBar, MATCH_PARENT, WRAP_CONTENT)
            addView(ink.toolbar, MATCH_PARENT, WRAP_CONTENT)
            addView(paper, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
            addView(status, MATCH_PARENT, WRAP_CONTENT)
            addView(footer, MATCH_PARENT, WRAP_CONTENT)
        }
        ink.onChanged = ::update
        dialog.setOnDismissListener { close() }
        dialog.setOnKeyListener { _, code, event ->
            val command: () -> Unit = when {
                code == KeyEvent.KEYCODE_ESCAPE -> ::back
                busy -> return@setOnKeyListener false
                event.isCtrlPressed && code == KeyEvent.KEYCODE_F && book.supportsText -> ::search
                event.isCtrlPressed && code == KeyEvent.KEYCODE_0 -> ::fitPage
                event.isCtrlPressed && code == KeyEvent.KEYCODE_2 -> ::fitWidth
                event.isCtrlPressed && code == KeyEvent.KEYCODE_M -> ::readingMode
                event.isCtrlPressed && code == KeyEvent.KEYCODE_S -> ({ saveCopy() })
                event.isCtrlPressed && code == KeyEvent.KEYCODE_Z -> if (event.isShiftPressed) ink::redo else ink::undo
                event.isCtrlPressed && code == KeyEvent.KEYCODE_Y -> ink::redo
                event.isCtrlPressed && code == KeyEvent.KEYCODE_G -> if (event.isShiftPressed) ({ organize() }) else ::overview
                code == KeyEvent.KEYCODE_F3 && matches.isNotEmpty() -> ({ result(if (event.isShiftPressed) -1 else 1) })
                continuous && code == KeyEvent.KEYCODE_DPAD_UP -> ({ reading.scroll(0f, -reading.height * .3f) })
                continuous && code == KeyEvent.KEYCODE_DPAD_DOWN -> ({ reading.scroll(0f, reading.height * .3f) })
                code == KeyEvent.KEYCODE_PAGE_UP || code == KeyEvent.KEYCODE_DPAD_LEFT -> ({ turn(-1) })
                code == KeyEvent.KEYCODE_PAGE_DOWN || code == KeyEvent.KEYCODE_DPAD_RIGHT -> ({ turn(1) })
                else -> return@setOnKeyListener false
            }
            if (event.action == KeyEvent.ACTION_UP) command()
            true
        }
        dialog.show()
        layoutChanged()
        display(0, opening = true)
    }

    fun layoutChanged() {
        if (closed || !dialog.isShowing) return
        dialog.fit()
        preview.setPaperInset(host.layout.paperInset)
        organizer?.fit()
        dialog.panel.layoutDirection = ui.strings.direction
        preview.layoutDirection = ui.strings.direction
        reading.layoutDirection = ui.strings.direction
        fun label(button: View, key: String) {
            button.contentDescription = tr(key)
            button.tooltipText = button.contentDescription
        }
        label(dismiss, "dialogs.common.back")
        label(previous, "modules.pdf.toolbar.previousPage")
        label(next, "modules.pdf.toolbar.nextPage")
        label(phoneMore, "board.more.title")
        val layout = host.layout
        val panel = dialog.panel
        val commandIndex = if (topCommands) 1 else panel.childCount - 1
        if (panel.indexOfChild(footer) != commandIndex) {
            panel.removeView(footer)
            panel.addView(footer, commandIndex, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
        }
        footer.setPaddingRelative(0, if (topCommands) dp(1) else 0, 0, if (topCommands) dp(4) else 0)
        phoneMore.visibility = if (phoneControls) View.VISIBLE else View.GONE
        if (!phoneControls) placePager(header)
        ink.placeTools(header, pager, panel, panel.indexOfChild(searchBar) + 1,
            layout.readerWidth >= 610 && layout.readerHeight < 352)
        ink.layoutChanged()
        val available = layout.readerWidth - if (layout.inlinePdfPen) 192 else 144
        val caption = phoneControls || available >= 112
        title.visibility = if (caption) View.VISIBLE else View.GONE
        counter.layoutParams = counter.layoutParams.apply {
            width = dp(when {
                phoneControls -> 68
                !caption -> available.coerceAtLeast(48)
                layout.tablet -> 96
                else -> 68
            })
        }
        counter.background = ui.clickable(if (phoneControls) ui.card else ui.highlight)
        if (continuous && page >= 0)
            reading.contentDescription = tr("modules.pdf.module.pageTitle", name, page + 1)
        update()
    }

    private fun placePager(parent: LinearLayout) {
        if (pager.parent === parent) return
        (pager.parent as? LinearLayout)?.removeView(pager)
        val index = if (parent === header) header.indexOfChild(phoneMore) else 0
        parent.addView(pager, index, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT))
    }

    private fun setEnabled(view: View, enabled: Boolean) {
        view.isEnabled = enabled
        view.alpha = if (enabled) 1f else .38f
    }

    private fun update() {
        val ready = page >= 0 && !busy
        val describedTitle = if (ink.dirty) listOf(tr("modules.pdf.status.unsaved"), name).joinToString(" · ") else name
        val compactTitle = ink.dirty && host.layout.width < 480
        title.text = if (compactTitle) name else describedTitle
        title.contentDescription = describedTitle
        title.tooltipText = describedTitle
        title.compoundDrawablePadding = dp(5)
        title.setCompoundDrawablesRelativeWithIntrinsicBounds(
            if (compactTitle) ui.round(ui.accent, 4).apply { setSize(dp(7), dp(7)) } else null, null, null, null
        )
        counter.tooltipText = describedTitle
        counter.setCompoundDrawablesRelativeWithIntrinsicBounds(
            if (ink.dirty && title.visibility == View.GONE) ui.round(ui.accent, 4).apply { setSize(dp(6), dp(6)) } else null,
            null, null, null)
        counter.text = if (page < 0) "…" else numbers(page + 1, book.count)
        counter.contentDescription = tr(if (phoneControls) "board.pageNavigator.overview" else "modules.pdf.contextMenu.goToPage")
        val annotation = ui.annotationAction(ink.active, ready && book.canAnnotate, ::toggleInk)
        heading.update("PDF", annotation, host.layout.inlinePdfPen, readOnly = !book.canAnnotate)
        setEnabled(previous, ready && page > 0)
        setEnabled(next, ready && page < book.count - 1)
        setEnabled(counter, ready)
        previous.visibility = if (phoneControls && book.count == 1) View.GONE else View.VISIBLE
        next.visibility = previous.visibility
        progress.visibility = if (busy) View.VISIBLE else View.GONE
        status.visibility = if (busy && status.text.isNotEmpty()) View.VISIBLE else View.GONE
        preview.isEnabled = ready && !continuous
        reading.isEnabled = ready && continuous
        ink.toolbar.visibility = when {
            !ink.active -> View.GONE
            busy -> View.INVISIBLE
            else -> View.VISIBLE
        }
        footer.removeAllViews()
        placePager(if (phoneControls) footer else header)
        setEnabled(phoneMore, ready)
        searchBar.removeAllViews()
        val showResults = matches.isNotEmpty() && !(ink.active && host.layout.shortReader)
        searchBar.visibility = if (showResults) View.VISIBLE else View.GONE
        if (page < 0) return
        val layout = host.layout
        val width = layout.width
        val save = book.copyFactory != null
        val pinnedCopy = save && (ink.dirty || ink.active || layout.tablet)
        val prioritizeCopy = save && ink.dirty
        val copy = InkChoice(tr("controls.pdfOrganizer.saveCopy"), "SaveCopy", prioritizeCopy) { saveCopy() }
        val pinned = mutableListOf<InkChoice>()
        val optional = mutableListOf<InkChoice>()
        fun option(key: String, icon: String, click: () -> Unit) {
            optional += InkChoice(tr(key), icon, click = click)
        }
        if (!layout.inlinePdfPen) pinned += annotation
        val organizerButton = InkChoice(tr("modules.pdf.organizer.title"), "Pages") { organize() }
        val overviewButton = InkChoice(tr("board.pageNavigator.overview"), "ViewAll", click = ::overview)
        if (book.count in 2..PdfReadingLayout.MAX_READING_PAGES) {
            optional += InkChoice(tr("modules.pdf.toolbar.readingMode"), "GuideWpf",
                selected = continuous, click = ::readingMode)
        }
        option("modules.pdf.toolbar.fitPage", "FitPage", ::fitPage)
        option("modules.pdf.toolbar.fitWidth", "FitWidth", ::fitWidth)
        if (book.supportsText) {
            option("modules.pdf.contextMenu.searchDocument", "Search", ::search)
            option("app.courseware.text", "Document", ::text)
        }
        option("modules.pdf.contextMenu.zoomOut", "ZoomOut") { zoomBy(.8f) }
        option("modules.pdf.contextMenu.zoomIn", "ZoomIn") { zoomBy(1.25f) }
        if (!showResults && matches.isNotEmpty()) {
            option("modules.pdf.search.previousResult", "ChevronUp") { result(-1) }
            option("modules.pdf.search.nextResult", "ChevronDown") { result(1) }
            option("modules.pdf.search.close", "Cancel") { matches = emptyList(); display(page) }
        }
        if (save && !pinnedCopy) optional += copy
        val tail = mutableListOf<InkChoice>()
        if (pinnedCopy) tail += copy
        if (book.supportsPageImport) {
            tail += InkChoice(tr("modules.pdf.toolbar.importToBoard"), "Import", !prioritizeCopy, click = ::importDialog)
        }
        val capacity = layout.readerCapacity - pinned.size - tail.size
        val pageTools = if (book.supportsPageImport) listOf(organizerButton, overviewButton) else listOf(overviewButton)
        val navigation = pageTools.asReversed() + optional
        if (phoneControls) {
            val pagerWidth = if (book.count == 1) 68 else 164
            val phoneSlots = (layout.readerWidth - pagerWidth - 9) / MobileSizing.TOOL
            val first = optional.firstOrNull { it.glyph == "GuideWpf" || it.glyph == "FitPage" }
            if (first != null && phoneSlots > tail.size) pinned += first
            phoneOverflow = navigation.filterNot { it in pinned || it === overviewButton }
            setEnabled(phoneMore, ready && phoneOverflow.isNotEmpty())
        } else if (navigation.size <= capacity) {
            pinned += navigation
        } else {
            val direct = (pageTools + optional).take((capacity - 1).coerceAtLeast(0))
            val extra = navigation.filterNot { it in direct }
            pinned += navigation.filter { it in direct }
            pinned += InkChoice(tr("board.more.title"), "Tools") { showMore(extra) }
        }
        fun group(item: InkChoice) = when (item.glyph) {
            "ViewAll", "Pages", "GuideWpf" -> 0
            "FitPage", "FitWidth", "ZoomOut", "ZoomIn" -> 1
            "Search", "Document", "Tools" -> 2
            else -> 3
        }
        val actions = (pinned + tail).let { if (topCommands) it.sortedBy(::group) else it }
        val labels = host.toolbarLabelsEnabled
        val wide = labels && !layout.shortReader && host.resources.configuration.fontScale < 1.5f &&
            (width >= 860 || layout.tablet && layout.readerWidth >= actions.size * 60)
        val expand = labels && !wide && !layout.shortReader && layout.readerWidth >= (actions.size + 1) * MobileSizing.TOOL
        val phoneCaptions = labels && phoneControls && host.resources.configuration.fontScale < 1.35f
        val groupSpacing = topCommands && layout.readerWidth >= actions.size * MobileSizing.TOOL + 52
        fun divider(inset: Int) {
            footer.addView(View(host).apply { setBackgroundColor(ui.border) }, LinearLayout.LayoutParams(dp(1), dp(24)).apply {
                marginStart = dp(inset)
                marginEnd = dp(inset)
            })
        }
        if (phoneControls && actions.isNotEmpty()) divider(4)
        for ((index, item) in actions.withIndex()) {
            if (groupSpacing && index > 0 && group(actions[index - 1]) != group(item)) divider(8)
            val emphasis = item.selected && item in tail
            val label = when {
                item.glyph == "SaveCopy" && width < 1160 -> tr("modules.infinite.command.saveAs")
                item.glyph == "Import" && phoneControls -> tr("dialogs.common.import")
                else -> item.title
            }
            val button = ui.action(label, item.glyph, stacked = phoneCaptions || wide && width < 1320,
                caption = phoneCaptions || wide || (!phoneControls && emphasis && expand), selected = item.selected,
                enabled = ready && item.enabled, action = item.click)
            button.contentDescription = item.title
            button.tooltipText = item.title
            if (item.glyph == "GuideWpf") {
                val mode = tr(options.mode.label)
                button.tooltipText = listOf(item.title, mode).joinToString(" · ")
                if (android.os.Build.VERSION.SDK_INT >= 30) button.stateDescription = mode
            }
            val weight = if (emphasis && expand && !phoneControls) 1.9f else 1f
            footer.addView(button, LinearLayout.LayoutParams(if (groupSpacing || phoneControls) dp(48) else 0,
                WRAP_CONTENT, weight))
        }
        if (showResults) {
            val count = numbers(matchIndex + 1, matches.size)
            val label = ui.label(listOf(term, count).joinToString(" · "), 14f).apply {
                maxLines = 1
                ellipsize = TextUtils.TruncateAt.START
                setPaddingRelative(dp(8), 0, dp(8), 0)
            }
            searchBar.addView(label, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            fun option(key: String, glyph: String, click: () -> Unit) {
                searchBar.addView(ui.action(tr(key), glyph, caption = false, enabled = ready, action = click),
                    dp(48), dp(48))
            }
            option("modules.pdf.search.previousResult", "ChevronUp") { result(-1) }
            option("modules.pdf.search.nextResult", "ChevronDown") { result(1) }
            option("modules.pdf.search.close", "Cancel") { matches = emptyList(); display(page) }
        }
    }

    private fun showMore(actions: List<InkChoice>) {
        if (busy || actions.isEmpty()) return
        sheet = host.sheet(tr("board.more.title")) {
            choices(actions.map { item -> item.copy(click = { dismiss(); item.click() }) }, columns = 1)
        }
    }

    private fun active() = !closed && !host.isDestroyed && !host.isFinishing

    private fun <T> work(
        message: String, operation: () -> T, failure: String = "app.pdf.renderPageFailed", consume: (T) -> Unit
    ) {
        if (!active() || busy) return
        reading.stop()
        ink.cancel()
        status.text = message
        busy = true
        update()
        task = worker.submit {
            val attempt = runCatching(operation)
            host.runOnUiThread {
                if (!active()) {
                    (attempt.getOrNull() as? Bitmap)?.recycle()
                    (attempt.getOrNull() as? File)?.delete()
                    return@runOnUiThread
                }
                busy = false
                task = null
                attempt.mapCatching(consume).exceptionOrNull()?.let {
                    val key = when (it) {
                        is MediaLimitException, is OutOfMemoryError -> "mobile.tooLarge"
                        is PageLimitException -> "modules.pdf.pageRange.exceedsCapacity"
                        else -> if (page < 0) "app.pdf.openInvalid" else failure
                    }
                    host.message(tr(key))
                    if (page < 0) close()
                }
                if (active()) update()
            }
        }
    }

    private fun step(position: Int, count: Int) = host.runOnUiThread {
        if (active() && busy) {
            status.text = numbers(position, count)
            status.visibility = View.VISIBLE
        }
    }

    private fun turn(delta: Int) {
        val next = page + delta
        if (next in 0 until book.count && next != page) display(next)
    }

    private fun fitPage() = if (continuous) reading.fitPage() else preview.resetZoom()
    private fun fitWidth() = if (continuous) reading.fitWidth() else preview.fitWidth()
    private fun zoomBy(factor: Float) = if (continuous) reading.zoomBy(factor) else preview.zoomBy(factor)

    private fun readingMode() {
        if (busy || closed || page < 0 || book.count !in 2..PdfReadingLayout.MAX_READING_PAGES) return
        reading.stop()
        sheet = host.sheet(tr("modules.pdf.toolbar.readingMode")) {
            fun choice(option: PdfReadingMode, icon: String) = InkChoice(tr(option.label), icon,
                selected = options.mode == option) {
                dismiss()
                setReading(options.copy(mode = option))
            }
            choices(choice(PdfReadingMode.SINGLE, "Document"),
                choice(PdfReadingMode.CONTINUOUS, "ViewAll"), choice(PdfReadingMode.SPREAD, "GuideWpf"),
                columns = 1)
            if (options.mode == PdfReadingMode.SPREAD) {
                fun setting(key: String, selected: Boolean, next: PdfReadingOptions) =
                    InkChoice(tr(key), selected = selected) { dismiss(); setReading(next) }
                choices(
                    setting("app.courseware.singleCover", options.cover, options.copy(cover = true)),
                    setting("app.courseware.spreadCover", !options.cover, options.copy(cover = false)),
                    setting("app.courseware.narrowGutter", !options.wideGutter, options.copy(wideGutter = false)),
                    setting("app.courseware.wideGutter", options.wideGutter, options.copy(wideGutter = true))
                )
            }
        }
    }

    private fun setReading(target: PdfReadingOptions) {
        if (busy || closed || target == options) return
        val focus = matchIndex.takeIf { matches.getOrNull(it)?.page == page }
        if (target.mode == PdfReadingMode.SINGLE) {
            // Keep the old view and journal if the replacement page cannot be opened.
            display(page, focus, switchToSingle = true)
            return
        }
        fun bind(sizes: FloatArray, layout: PdfReadingLayout) {
            heights = sizes
            options = target
            preview.setPage(null)
            preview.visibility = View.GONE
            val binding = PdfContinuousView.Binding(ui, ink, ::activatePage) { index, edge, result ->
                worker.execute {
                    val frame = runCatching { book.render(index, edge) }.getOrNull()
                    host.runOnUiThread { result(frame) }
                }
            }
            reading.bind(binding, layout, page, focus?.let { matches[it] })
            ink.showPage(page)
            update()
        }
        val existing = heights
        if (existing != null) bind(existing, PdfReadingLayout(existing, target))
        else work(tr("mobile.loading"), {
            val sizes = book.readingHeights { step(it, book.count) }
            sizes to PdfReadingLayout(sizes, target)
        }) { (sizes, layout) -> bind(sizes, layout) }
    }

    private fun activatePage(index: Int) {
        if (closed || !continuous) return
        if (reading.contentDescription == null || page != index)
            reading.contentDescription = tr("modules.pdf.module.pageTitle", name, index + 1)
        if (page == index) return
        page = index
        ink.showPage(page)
        counter.text = numbers(page + 1, book.count)
        setEnabled(previous, !busy && page > 0)
        setEnabled(next, !busy && page < book.count - 1)
    }

    private fun display(index: Int, focus: Int? = null, opening: Boolean = false, switchToSingle: Boolean = false) {
        if (busy || closed) return
        if (continuous && !switchToSingle) {
            if (focus != null) matchIndex = focus
            reading.jump(index, focus?.let { matches.getOrNull(it) })
            update()
            return
        }
        val edge = if (Runtime.getRuntime().maxMemory() < 192L * 1024 * 1024) 1600 else 2400
        work(if (opening) tr("modules.pdf.module.opening") else "", {
            if (opening) {
                book.open()
                ink.recovery.prepare(book.recoverySource, book.count, book.initialInk, book.formerInitialInk)
            }
            book.render(index, edge)
        }) { image ->
            page = index
            val target = focus?.let { matches.getOrNull(it) }
            val area = RectF()
            if (target != null) {
                matchIndex = focus
                val canvas = Canvas(image)
                val highlight = Paint().apply { color = 0x80ffc62e.toInt() }
                for (region in target.regions) {
                    val pixels = RectF(region.left * image.width, region.top * image.height,
                        region.right * image.width, region.bottom * image.height)
                    area.union(pixels)
                    canvas.drawRect(pixels, highlight)
                }
            }
            if (opening) ink.reset(book.initialInk)
            if (switchToSingle) {
                options = options.copy(mode = PdfReadingMode.SINGLE)
                reading.release()
                ink.useSurface(preview, null)
                preview.visibility = View.VISIBLE
            }
            preview.setPage(image)
            ink.showPage(index)
            preview.contentDescription = tr("modules.pdf.module.pageTitle", name, index + 1)
            if (!area.isEmpty) preview.focusRegion(area)
            if (opening) ink.offerRecovery(::close) { display(it) }
        }
    }

    private fun thumbnail(index: Int, edge: Int, snapshot: PageInkSnapshot): Bitmap {
        val image = book.render(index, edge)
        try {
            val canvas = Canvas(image)
            val painter = InkPainter()
            for (stroke in snapshot.strokes(index, image.width.toFloat())) painter.draw(canvas, stroke)
            return image
        } catch (error: Throwable) {
            image.recycle()
            throw error
        }
    }

    private fun overview() {
        if (busy || page < 0) return
        reading.stop()
        val snapshot = ink.snapshot()
        sheet = host.pagePicker(page, book.count, worker,
            commands = if (book.supportsPageImport && book.count <= MAX_ORGANIZER_PAGES) {
                listOf(InkChoice(tr("modules.pdf.organizer.title"), "Pages") { organize(backToOverview = true) })
            } else emptyList(),
            thumbnail = { index, edge -> thumbnail(index, edge, snapshot) },
            choose = { display(it) })
    }

    private fun organize(backToOverview: Boolean = false) {
        if (closed || busy || page < 0 || organizer != null || !book.supportsPageImport) return
        reading.stop()
        if (book.count > MAX_ORGANIZER_PAGES) {
            host.message(tr("app.pdf.organizerLimit"))
            return
        }
        ink.cancel()
        val snapshot = ink.snapshot()
        val order = plan ?: PdfPagePlan(book.count, page).also { plan = it }
        organizer = PdfOrganizer(host, order, worker,
            thumbnail = { slot, edge -> thumbnail(slot.source, edge, snapshot).turned(slot.turns) },
            open = { source, annotate ->
                organizer?.close()
                if (annotate && !ink.active && book.copyFactory == null) host.message(tr("mobile.pdfTooLarge"))
                if (ink.active != annotate) ink.toggle()
                if (source != page) display(source)
            },
            addToBoard = { items ->
                if (items.size > host.board.availableBackgroundPages) {
                    host.message(tr("modules.pdf.pageRange.exceedsCapacity"))
                } else {
                    organizer?.close()
                    if (book.hasLegacy) host.message(tr("mobile.pdfLegacy"))
                    insertPages(items)
                }
            },
            save = { arrangement ->
                when {
                    book.copyFactory == null -> host.message(tr("mobile.pdfTooLarge"))
                    arrangement != null && (book.hasLegacy || !book.supportsPageArrangement) ->
                        host.message(tr("app.pdf.organizerUnsafe"))
                    else -> {
                        organizer?.close()
                        saveCopy(arrangement = arrangement)
                    }
                }
            },
            onClose = { organizer = null },
            onReturn = if (backToOverview) ::overview else null
        )
        organizer?.show()
    }

    private fun text() {
        val index = page
        work(tr("mobile.loading"), { book.pageText(index) }) { value ->
            sheet = host.sheet(tr("app.office.pageText", index + 1)) {
                text(value.ifBlank { tr("modules.pdf.sidebar.noMatchesScanNote") }).setTextIsSelectable(true)
            }
        }
    }

    private fun result(delta: Int) {
        val index = Math.floorMod(matchIndex + delta, matches.size)
        display(matches[index].page, index)
    }

    private fun search() {
        reading.stop()
        sheet = host.sheet(tr("modules.pdf.contextMenu.searchDocument")) {
            val query = input(term, tr("modules.pdf.sidebar.searchPlaceholder"))
            query.filters = arrayOf(InputFilter.LengthFilter(512))
            query.selectAll()
            fun submit() {
                val value = query.text.toString().trim()
                if (value.isBlank()) { query.error = tr("modules.pdf.sidebar.typeToSearch"); return }
                dismiss()
                work(tr("modules.pdf.sidebar.searching"), {
                    book.search(value) { step(it, book.count) }
                }) { found ->
                    if (found.isEmpty()) {
                        host.message(tr("modules.pdf.sidebar.noMatchesScanNote"))
                        return@work
                    }
                    term = value
                    matches = found
                    if (found.size >= PDF_MATCH_LIMIT) host.message(tr("modules.pdf.view.limitNote").trim())
                    display(found.first().page, 0)
                }
            }
            query.setOnEditorActionListener { _, _, _ -> submit(); true }
            choices(InkChoice(tr("modules.pdf.sidebar.tabSearch"), "Search", color = ui.accent, click = ::submit),
                columns = 1)
        }
    }

    private fun requestClose() {
        if (closed) return
        if (!ink.dirty) return close()
        sheet = host.sheet(tr("modules.pdf.close.confirmTitle")) {
            if (book.copyFactory == null) text(tr("mobile.pdfTooLarge"))
            choices(
                InkChoice(tr("controls.pdfOrganizer.saveCopy"), "SaveCopy", color = ui.accent,
                    enabled = !busy && book.copyFactory != null) { dismiss(); saveCopy(closeAfter = true) },
                InkChoice(tr("modules.pdf.close.dontSave"), color = ui.danger) {
                    dismiss()
                    ink.recovery.clear()
                    close()
                },
                InkChoice(tr("modules.pdf.close.cancel")) { dismiss() },
                columns = 1
            )
        }
    }

    private fun back() {
        when {
            !busy && ink.active -> ink.toggle()
            !busy && matches.isNotEmpty() -> {
                matches = emptyList()
                display(page)
            }
            else -> requestClose()
        }
    }

    private fun saveCopy(closeAfter: Boolean = false, arrangement: PdfArrangement? = null) {
        if (closed || busy || page < 0 || pendingCopy != null) return
        val prepare = book.copyFactory ?: run { host.message(tr("mobile.pdfTooLarge")); return }
        val snapshot = ink.snapshot()
        val omitted = arrangement != null && !arrangement.sources.containsAll(ink.changedPages())
        val error = if (arrangement != null) "app.pdf.organizerUnsafe" else "modules.pdf.save.failedTitle"
        val engine = runCatching { prepare(snapshot, arrangement) }.getOrElse {
            host.message(tr(error))
            return
        }
        writer = engine
        work(tr("modules.pdf.save.saving"), {
            try {
                val output = File.createTempFile("reader-copy-", ".pdf", host.cacheDir)
                try {
                    engine.write(output, ::step)
                    output
                } catch (error: Throwable) {
                    output.delete()
                    throw error
                }
            } finally {
                host.runOnUiThread {
                    if (writer === engine) {
                        writer = null
                        engine.close()
                    }
                }
            }
        }, failure = error) { output ->
            pendingCopy = output
            val base = if (name.endsWith(".pdf", true)) name.dropLast(4) else name
            val title = base.replace(Regex("[\\\\/:*?\"<>|]"), "_").take(98) + tr("modules.pdf.document.annotationSuffix") + ".pdf"
            host.saveAs(title, "application/pdf") { destination ->
                pendingCopy = null
                if (destination == null || !active() || busy) { output.delete(); return@saveAs }
                if (destination.pointsToSameDocument(book.originalUri)) {
                    output.delete()
                    host.message(tr("app.office.chooseDifferentTarget"))
                    return@saveAs
                }
                work(tr("modules.pdf.save.saving"), {
                    try {
                        host.writeCopy(destination, output)
                    } finally { output.delete() }
                }, failure = "modules.pdf.save.failedTitle") {
                    if (!ink.snapshot().sameAs(snapshot)) host.message(tr("modules.pdf.save.snapshotSaved"))
                    else if (omitted) host.message(tr("app.pdf.organizerOmittedInk"))
                    else {
                        ink.markSaved()
                        host.message(tr("modules.pdf.status.saved"))
                        if (closeAfter) close()
                    }
                }
            }
        }
    }

    private fun importDialog() {
        if (!book.supportsPageImport) return
        reading.stop()
        val capacity = host.board.availableBackgroundPages
        if (capacity <= 0) { host.message(tr("modules.pdf.pageRange.exceedsCapacity")); return }
        sheet = host.sheet(tr("modules.pdf.module.importTitle")) {
            if (book.hasLegacy) text(tr("mobile.pdfLegacy"), accent = true)
            text(tr("modules.pdf.module.importSummary", book.count))
            choices(
                InkChoice(tr("modules.pdf.organizer.currentPage", page + 1), "Document", color = ui.accent) {
                    dismiss()
                    insert(listOf(page))
                },
                InkChoice(tr("app.office.allPages"), "ViewAll", enabled = book.count <= capacity) {
                    dismiss()
                    insert((0 until book.count).toList())
                }
            )
            if (book.count <= 1) return@sheet
            section(tr("mobile.pageRange"))
            val range = input(ui.strings.number(page + 1), tr("modules.pdf.module.rangePlaceholder"))
            range.selectAll()
            text(tr("modules.pdf.module.rangePlaceholder"))
            choices(InkChoice(tr("dialogs.common.import"), "Import", color = ui.accent) {
                val selection = try { pageRange(range.text.toString(), book.count, capacity) }
                    catch (_: PageLimitException) {
                        range.error = tr("modules.pdf.pageRange.exceedsCapacity")
                        return@InkChoice
                    } catch (_: IllegalArgumentException) {
                        range.error = tr("modules.pdf.pageRange.invalid")
                        return@InkChoice
                    }
                dismiss()
                insert(selection)
            }, columns = 1)
        }
    }

    private fun insert(indices: List<Int>) = insertPages(indices.map { PdfSlot(it) })

    private fun insertPages(ordered: List<PdfSlot>) {
        if (!active() || busy) return
        val target = host.target()
        val snapshot = ink.snapshot()
        val available = MAX_BOARD_PDF_BYTES - host.board.snapshot().document.pdfSourceBytes
        val operation = if (available > 0) runCatching { book.boardImport() }.getOrNull() else null
        importer = operation
        work(tr("modules.pdf.module.preparingImport"), {
            if (operation == null) book.importPages(ordered, snapshot) { step(it, ordered.size) }
            else try {
                operation.prepare(ordered, snapshot, available) { step(it, ordered.size) }
            } finally {
                host.runOnUiThread {
                    if (importer === operation) {
                        importer = null
                        operation.close()
                    }
                }
            }
        }, failure = "modules.pdf.module.importFailed") { pages ->
            if (host.target() != target) {
                host.message(tr("modules.other.visualizer.export.boardChanged"))
                return@work
            }
            if (!host.board.addBackgroundPages(pages)) throw PageLimitException()
            val imagePages = pages.pdfImageFallbackCount
            if (ink.dirty && !ordered.map { it.source }.containsAll(ink.changedPages())) requestClose()
            else close()
            if (imagePages > 0) host.message(tr("board.file.pdfImageFallback", imagePages))
        }
    }

    fun pause() = ink.recovery.flush()

    override fun close() {
        if (closed) return
        closed = true
        organizer?.close()
        plan = null
        sheet?.dismiss()
        pendingCopy?.delete()
        pendingCopy = null
        writer?.close()
        writer = null
        importer?.close()
        importer = null
        dialog.dismiss()
        reading.release()
        heights = null
        ink.close()
        preview.setPage(null)
        task?.cancel(true)
        book.cancel()
        // Page and renderer handles are closed on their owning worker, after any non-interruptible render.
        worker.execute { book.close() }
        worker.shutdown()
        onClose()
    }
}
