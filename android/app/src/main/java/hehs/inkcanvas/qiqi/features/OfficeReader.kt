package hehs.inkcanvas.qiqi.features

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import android.text.InputFilter
import android.text.TextUtils
import android.view.Gravity
import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ProgressBar
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkChoice
import hehs.inkcanvas.qiqi.ReaderHeading
import hehs.inkcanvas.qiqi.InkSheet
import hehs.inkcanvas.qiqi.MediaLimitException
import hehs.inkcanvas.qiqi.PageInkSession
import hehs.inkcanvas.qiqi.PageInkSource
import hehs.inkcanvas.qiqi.PageInkStore
import hehs.inkcanvas.qiqi.PageLimitException
import hehs.inkcanvas.qiqi.dp
import hehs.inkcanvas.qiqi.pagePicker
import hehs.inkcanvas.qiqi.pageRange
import hehs.inkcanvas.qiqi.pointsToSameDocument
import hehs.inkcanvas.qiqi.readerWidth
import hehs.inkcanvas.qiqi.readerHeight
import hehs.inkcanvas.qiqi.readerTopCommands
import hehs.inkcanvas.qiqi.shortReader
import hehs.inkcanvas.qiqi.stageFile
import hehs.inkcanvas.qiqi.toolbarLabelsEnabled
import java.io.File
import java.io.IOException
import java.util.concurrent.Executors
import java.util.concurrent.Future
import java.util.concurrent.TimeoutException

internal class OfficeReader(
    private val host: FeatureHost,
    private val renderer: RendererConnection = OfficeBridge(host.activity),
    private val player: () -> PresentationPlayer = { NativePresentationPlayer(host.activity) },
    store: PageInkStore = PageInkStore.device(host.activity),
    private val onClose: () -> Unit
) : AutoCloseable {
    private val activity = host.activity
    private val ui = host.ui
    private val numbers = java.text.NumberFormat.getIntegerInstance(
        java.util.Locale.forLanguageTag(ui.strings.tag)
    ).apply { isGroupingUsed = false }
    private val dialog = FeatureWindow(host, str("app.menu.section.courseware"), ::back).apply { document = true }
    private val heading = ReaderHeading(host)
    private val document = OfficeSession(renderer)
    private val worker = Executors.newSingleThreadExecutor()
    private var task: Future<*>? = null
    private var sheet: InkSheet? = null
    private var busy = false
    private var closed = false
    private var dirty = false
    private var fileName = ""
    private var word = false
    private var stage = 0
    private var query = ""
    private var matches: List<OfficeMatch> = emptyList()
    private var cancellable = false
    @Volatile private var writing = false
    private var source: Uri? = null
    @Volatile private var cancelled = false
    private var current: OfficeView? = null
    var onAvailable: (() -> Unit)? = null
    val readyForDocument get() = active() && current != null && !busy && sheet == null &&
        mediaWindow == null && !ink.awaitingDecision
    private val preview = PagePreview(activity) { delta -> turn(delta) }
    private val ink = PageInkSession(host, preview, store)
    private val header = ui.row()
    private val footer = ui.row()
    private val commandDivider = View(activity).apply { setBackgroundColor(ui.border) }
    private val imageArea = FrameLayout(activity)
    private val presentation = PresentationControls(host, dialog, preview, imageArea, header, footer)
    private var mediaWindow: PresentationMedia? = null
    private var loadingMedia = false
    private val title = ui.label("", 16f, bold = true).apply {
        maxLines = 1
        ellipsize = TextUtils.TruncateAt.MIDDLE
    }
    private val previous = ui.action(str("app.courseware.previousPage"), "ChevronLeft", caption = false) { turn(-1) }
    private val next = ui.action(str("app.courseware.nextPage"), "ChevronRight", caption = false) { turn(1) }
    private val counter = ui.label("", 15f, ui.accent, true).apply {
        gravity = Gravity.CENTER
        background = ui.clickable(ui.highlight)
        isFocusable = true
        contentDescription = str("app.courseware.page")
        setOnClickListener { jump() }
    }
    private val progress = ProgressBar(activity)
    private val status = ui.label("", 14f, ui.secondary).apply {
        gravity = Gravity.CENTER
        maxLines = 1
        ellipsize = TextUtils.TruncateAt.END
    }
    private val cancelTask = ui.action(str("dialogs.common.cancel"), "Cancel") { cancelled = true }
    private val actions = ui.row()
    private val compact get() = host.layout.width < 600 || host.layout.side || activity.resources.configuration.fontScale >= 1.5f
    private val captions get() = activity.toolbarLabelsEnabled && !host.layout.shortReader && host.layout.width >= 300 &&
        activity.resources.configuration.fontScale < 1.65f
    private val annotate = ui.action(str("modules.pdf.toolbar.importToBoard"), "Import",
        selected = true) { chooseImport() }
    private val compactAnnotate = ui.action(str("modules.pdf.toolbar.importToBoard"), "Import",
        selected = true, stacked = true) { chooseImport() }
    private val panel = dialog.panel

    private fun str(key: String, vararg args: Any) = host.str(key, *args)
    private fun active() = !closed && !activity.isFinishing && !activity.isDestroyed

    private fun showDialog() {
        ink.onChanged = { update() }
        ink.onDialogClosed = { onAvailable?.invoke() }
        dialog.setOnDismissListener { close() }
        dialog.setOnKeyListener { _, key, event ->
            when (key) {
                KeyEvent.KEYCODE_ESCAPE -> {
                    if (event.action == KeyEvent.ACTION_UP) back()
                    true
                }
                KeyEvent.KEYCODE_S, KeyEvent.KEYCODE_Z, KeyEvent.KEYCODE_Y -> {
                    if (event.isCtrlPressed && event.action == KeyEvent.ACTION_DOWN &&
                        event.repeatCount == 0 && current != null && !busy) {
                        when (key) {
                            KeyEvent.KEYCODE_S -> {
                                val textOnly = !ink.dirty && ink.snapshot().pages.isEmpty()
                                if (word && (event.isShiftPressed || textOnly)) saveWord() else savePdf()
                            }
                            KeyEvent.KEYCODE_Z -> if (event.isShiftPressed) ink.redo() else ink.undo()
                            KeyEvent.KEYCODE_Y -> ink.redo()
                        }
                    }
                    event.isCtrlPressed
                }
                KeyEvent.KEYCODE_F -> {
                    if (event.isCtrlPressed && event.action == KeyEvent.ACTION_DOWN && event.repeatCount == 0) find()
                    event.isCtrlPressed
                }
                KeyEvent.KEYCODE_F3 -> {
                    if (event.action == KeyEvent.ACTION_UP && !busy) navigateMatch(event.isShiftPressed)
                    true
                }
                KeyEvent.KEYCODE_G -> {
                    if (event.isCtrlPressed && event.action == KeyEvent.ACTION_DOWN && event.repeatCount == 0) jump()
                    event.isCtrlPressed
                }
                KeyEvent.KEYCODE_F5, KeyEvent.KEYCODE_F11 -> {
                    if (word || current == null) return@setOnKeyListener false
                    if (event.action == KeyEvent.ACTION_UP) {
                        if (key == KeyEvent.KEYCODE_F11 && presentation.active) leavePresentation()
                        else present(key == KeyEvent.KEYCODE_F5 && !event.isShiftPressed)
                    }
                    true
                }
                KeyEvent.KEYCODE_MOVE_HOME, KeyEvent.KEYCODE_MOVE_END -> {
                    if (word || current == null) return@setOnKeyListener false
                    if (event.action == KeyEvent.ACTION_UP) {
                        if (key == KeyEvent.KEYCODE_MOVE_HOME) display(0)
                        else display(current!!.count - 1, Int.MAX_VALUE)
                    }
                    true
                }
                KeyEvent.KEYCODE_SPACE, KeyEvent.KEYCODE_MEDIA_NEXT -> {
                    if (word || event.isAltPressed || event.isCtrlPressed) return@setOnKeyListener false
                    if (event.action == KeyEvent.ACTION_UP) turn(if (event.isShiftPressed) -1 else 1)
                    true
                }
                KeyEvent.KEYCODE_PAGE_UP, KeyEvent.KEYCODE_DPAD_LEFT, KeyEvent.KEYCODE_MEDIA_PREVIOUS -> {
                    if (event.action == KeyEvent.ACTION_UP) turn(-1)
                    true
                }
                KeyEvent.KEYCODE_PAGE_DOWN, KeyEvent.KEYCODE_DPAD_RIGHT -> {
                    if (event.action == KeyEvent.ACTION_UP) turn(1)
                    true
                }
                else -> false
            }
        }
        header.addView(ui.action(str("dialogs.common.back"), "ChevronLeft", caption = false, action = ::back),
            activity.dp(48), activity.dp(48))
        heading.attach(header, title)
        header.addView(previous, activity.dp(48), activity.dp(48))
        counter.maxLines = 1
        counter.setAutoSizeTextTypeUniformWithConfiguration(9, 16, 1, android.util.TypedValue.COMPLEX_UNIT_DIP)
        header.addView(counter, activity.dp(92), activity.dp(48))
        header.addView(next, activity.dp(48), activity.dp(48))
        panel.addView(header, MATCH_PARENT, WRAP_CONTENT)
        panel.addView(ink.toolbar, MATCH_PARENT, WRAP_CONTENT)
        imageArea.apply {
            background = ui.round(ui.card, 6, ui.border)
            clipToOutline = true
            addView(preview, MATCH_PARENT, MATCH_PARENT)
            addView(progress, FrameLayout.LayoutParams(activity.dp(44), activity.dp(44), Gravity.CENTER))
        }
        panel.addView(imageArea, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        panel.addView(status, MATCH_PARENT, WRAP_CONTENT)
        panel.addView(cancelTask, MATCH_PARENT, WRAP_CONTENT)
        footer.addView(actions, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        footer.addView(commandDivider, LinearLayout.LayoutParams(activity.dp(1), activity.dp(24)).apply {
            marginStart = activity.dp(8)
            marginEnd = activity.dp(8)
        })
        footer.addView(annotate, WRAP_CONTENT, WRAP_CONTENT)
        footer.addView(compactAnnotate, activity.dp(52), WRAP_CONTENT)
        panel.addView(footer, MATCH_PARENT, WRAP_CONTENT)
        panel.addView(presentation.bar, MATCH_PARENT, WRAP_CONTENT)
        dialog.show()
        layoutChanged()
    }

    fun pause() {
        ink.cancel()
        ink.recovery.flush()
        if (loadingMedia) cancelled = true
        mediaWindow?.interrupted()
    }

    fun layoutChanged() {
        if (closed || !dialog.isShowing) return
        val layout = host.layout
        presentation.fit()
        val commandIndex = if (layout.readerTopCommands) 1 else panel.childCount - 2
        if (panel.indexOfChild(footer) != commandIndex) {
            panel.removeView(footer)
            panel.addView(footer, commandIndex, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
        }
        footer.setPaddingRelative(0, 0, 0, if (layout.readerTopCommands) activity.dp(4) else 0)
        commandDivider.visibility = if (layout.readerTopCommands) View.VISIBLE else View.GONE
        sheet?.fit(layout)
        ink.layoutChanged()
        mediaWindow?.layoutChanged()
        val short = compact
        annotate.getChildAt(1).visibility = if (captions) View.VISIBLE else View.GONE
        annotate.minimumWidth = activity.dp(48)
        compactAnnotate.getChildAt(1).visibility = if (captions) View.VISIBLE else View.GONE
        compactAnnotate.visibility = if (short) View.VISIBLE else View.GONE
        annotate.visibility = if (short) View.GONE else View.VISIBLE
        compactAnnotate.layoutParams = compactAnnotate.layoutParams.apply {
            width = activity.dp(if (captions) (layout.width / 4).coerceIn(58, 100) else 48)
        }
        val remaining = layout.readerWidth - 144
        title.visibility = if (remaining >= 112) View.VISIBLE else View.GONE
        counter.layoutParams = counter.layoutParams.apply {
            width = activity.dp(if (remaining < 112) remaining.coerceAtLeast(48) else if (layout.compact) 72 else 92)
        }
        update()
    }

    private fun update() {
        val state = current
        val changed = dirty || ink.dirty
        val inlineTools = !presentation.active && host.layout.readerWidth >= 610 && host.layout.readerHeight < 352
        val compactTitle = host.layout.width < 480 || (ink.active && inlineTools && host.layout.width < 780)
        val fullTitle = if (changed) listOf(str("modules.pdf.status.unsaved"), fileName).joinToString(" · ") else fileName
        title.text = if (compactTitle) fileName else fullTitle
        title.tooltipText = fullTitle
        title.contentDescription = fullTitle
        counter.tooltipText = fullTitle
        val badge = if (changed && compactTitle) ui.round(ui.accent, 4).apply { setSize(activity.dp(7), activity.dp(7)) } else null
        title.setCompoundDrawablesRelativeWithIntrinsicBounds(if (title.visibility == View.VISIBLE) badge else null,
            null, null, null)
        counter.setCompoundDrawablesRelativeWithIntrinsicBounds(if (title.visibility == View.GONE) badge else null,
            null, null, null)
        ink.placeTools(header, previous, panel, if (host.layout.readerTopCommands) 2 else 1, inlineTools)
        counter.text = if (state == null) "…" else listOf(state.index + 1, state.count).joinToString(" / ") { numbers.format(it) }
        progress.visibility = if (busy) View.VISIBLE else View.GONE
        cancelTask.visibility = if (cancellable && busy && !writing) View.VISIBLE else View.GONE
        if (!presentation.active) footer.visibility =
            if (host.layout.shortReader && busy && cancellable) View.GONE else View.VISIBLE
        ink.toolbar.visibility = when {
            !ink.active || (busy && host.layout.shortReader) -> View.GONE
            busy -> View.INVISIBLE
            else -> View.VISIBLE
        }
        status.visibility = if (busy && status.text.isNotEmpty()) View.VISIBLE else View.GONE
        val ready = !busy && state != null
        val annotation = ui.annotationAction(ink.active, ready, ink::toggle)
        heading.update(when { state == null -> ""; word -> "Word"; else -> "PPT" }, annotation,
            wordPage = if (word && state != null) preview else null)
        val forward = if (!word && state != null && stage < state.page.steps) "app.courseware.nextAnimation"
            else "app.courseware.nextPage"
        next.contentDescription = str(forward)
        next.tooltipText = next.contentDescription
        counter.isEnabled = ready
        preview.isEnabled = ready
        for (button in listOf(previous, next, annotate, compactAnnotate)) {
            button.isEnabled = ready && when (button) {
                previous -> state!!.index > 0
                next -> if (word) state!!.index + 1 < state.count else state!!.advance(stage) != null
                else -> true
            }
            button.alpha = if (button.isEnabled) 1f else .4f
        }
        actions.removeAllViews()
        if (state == null) return
        val choices = mutableListOf<InkChoice>()
        fun action(key: String, icon: String, run: () -> Unit) {
            choices += InkChoice(str(key), icon, click = run)
        }
        val contextual = buildList {
            if (!word && state.page.media.isNotEmpty()) {
                add(InkChoice(str("app.courseware.embeddedMedia"), "Movies") { mediaList(state) })
            }
            if (!word && state.page.notes.isNotBlank()) {
                add(InkChoice(str("app.courseware.notesShort"), "Memo") {
                    showText(state.page.notes, str("app.courseware.notes"))
                })
            }
        }
        if (!presentation.active && !heading.expanded) choices += annotation
        if (ink.active || ink.dirty) action("app.menu.saveAnnotatedPdf", "SaveCopy") { savePdf() }
        if (!word && !presentation.active) {
            action("app.courseware.present", "Slideshow") { present(false) }
            if (state.page.steps > stage) action("app.courseware.nextAnimation", "Play") { turn(1) }
        }
        choices += contextual
        action("app.courseware.text", "Document") {
            work({ document.text(state.index) }) { text -> showText(text, str("app.office.pageText", state.index + 1)) }
        }
        if (word) action("app.courseware.editBody", "Edit") { paragraphs(0) }
        action("modules.pdf.contextMenu.searchDocument", "Search") { find() }
        if (word) action("app.courseware.saveAsDocx", "Save") { saveWord() }
        if (!ink.active && !ink.dirty) action("app.menu.saveAnnotatedPdf", "SaveCopy") { savePdf() }
        action("board.pageNavigator.overview", "BulletedList", ::jump)
        action("modules.pdf.contextMenu.zoomIn", "ZoomIn") { preview.zoomBy(1.35f) }
        action("modules.pdf.contextMenu.zoomOut", "ZoomOut") { preview.zoomBy(1 / 1.35f) }
        if (!word || !heading.expanded) {
            action("modules.pdf.toolbar.fitPage", "FitPage") { preview.resetZoom() }
            action("modules.pdf.toolbar.fitWidth", "FitWidth") { preview.fitWidth() }
        }
        if (presentation.active) {
            presentation.render(state, stage, ready, ink.active, ::leavePresentation, { turn(-1) }, ::jump,
                { turn(1) }, ink::toggle, contextual) { more(choices) }
            return
        }
        val short = compact
        val maximum = when {
            short -> ((host.layout.readerWidth - compactAnnotate.layoutParams.width /
                activity.resources.displayMetrics.density) / 72f).toInt().coerceIn(3, if (host.layout.side) 6 else 3)
            host.layout.width < 780 -> 4
            else -> 6
        }
        if (choices.size > maximum) {
            val extra = choices.drop(maximum - 1)
            choices.subList(maximum - 1, choices.size).clear()
            action("board.more.title", "Tools") { more(extra) }
        }
        for (item in choices) {
            val label = when {
                item.glyph == "CheckMark" && ink.active -> str("modules.geometry.workbench.done")
                short && item.glyph == "SaveCopy" -> str("modules.infinite.command.saveAs")
                else -> item.title
            }
            val button = ui.action(label, item.glyph, stacked = short && captions, caption = captions,
                selected = item.selected, enabled = ready, action = item.click)
            button.contentDescription = item.title
            button.tooltipText = item.title
            actions.addView(button, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        }
    }

    private fun more(items: List<InkChoice>) {
        sheet(str("board.more.title")) {
            choices(items.map { item -> item.copy(click = { dismiss(); item.click() }) }, columns = 1)
        }
    }

    private fun <T> work(run: () -> T, failureKey: String? = null, done: (T) -> Unit) {
        if (!active() || busy) return
        busy = true
        presentation.stopTransition()
        ink.cancel()
        status.text = ""
        update()
        task = worker.submit {
            val result = runCatching { run() }
            activity.runOnUiThread {
                if (!active()) return@runOnUiThread
                busy = false
                loadingMedia = false
                cancellable = false
                writing = false
                update()
                try {
                    done(result.getOrThrow())
                } catch (error: Throwable) {
                    if (error is InterruptedException) return@runOnUiThread
                    val key = failureKey ?: when (error) {
                        is TimeoutException -> "app.office.renderTimeout"
                        is MediaLimitException -> "app.office.fileTooLarge"
                        is OfficeSizeException -> "app.office.boardDataTooLarge"
                        is WriteFailure -> "dialogs.toast.saveFailed"
                        is IllegalStateException -> "app.office.rendererNotReady"
                        else -> "app.office.corruptOrUnsupported"
                    }
                    host.message(str(key))
                    if (current == null) close()
                } finally {
                    onAvailable?.invoke()
                }
            }
        }
    }

    private fun showPage(state: OfficeView, step: Int, image: Bitmap) {
        val firstPage = current == null
        val transition = !word && current != null && current?.index != state.index
        mediaWindow?.close()
        current = state
        stage = step.coerceAtMost(state.page.steps)
        preview.contentDescription = str("app.shell.coursewarePage", state.index + 1)
        preview.setPage(image)
        if (firstPage) {
            val layout = host.layout
            if (word && layout.tablet && layout.width > layout.height && image.height > image.width)
                preview.fitWidth()
            else preview.resetZoom()
        }
        ink.showPage(state.index)
        update()
        if (transition) presentation.transition(state.page.transition)
    }

    private fun decode(state: OfficeView): Bitmap {
        val bytes = state.page.jpeg
        officePageSize(bytes)
        return BitmapFactory.decodeByteArray(bytes, 0, bytes.size) ?: throw IOException()
    }

    fun open(uri: Uri, input: OfficeInput? = null) {
        showDialog()
        load(uri, input)
    }

    /** A share received over a live lesson must not replace the page or an active edit by itself. */
    fun offerDocument(uri: Uri, input: OfficeInput?) {
        check(readyForDocument)
        sheet(str("app.menu.openCourseware")) {
            text(input?.name?.takeIf { it.isNotBlank() } ?: str("app.menu.section.courseware"))
            choices(InkChoice(str("board.more.openTooltip"), "OpenFile", selected = true) {
                dismiss()
                protectEdits { protectInk(replacing = true) { load(uri, input) } }
            }, InkChoice(str("dialogs.common.cancel"), "Cancel") { dismiss() }, columns = 1)
        }
    }

    private fun load(uri: Uri, input: OfficeInput?) {
        val replacing = current != null
        work({
            val name = input?.name ?: host.fileName(uri)
            val kind = input?.kind ?: OfficeRoute.format(name,
                runCatching { activity.contentResolver.getType(uri) }.getOrNull()) ?: throw IOException()
            val file = stageFile(activity, uri, OfficeContract.MAX_DOCUMENT)
            val identity = try {
                renderer.send(file)
                PageInkSource.office(file, kind)
            } finally { file.delete() }
            // Decode before committing. A truncated or undecodable frame leaves the old session intact.
            lateinit var first: Bitmap
            val state = document.open(kind) { first = decode(it) }
            if (!replacing) prepareRecovery(identity, state)
            Opened(name.ifBlank { kind.uppercase() }, kind.startsWith("doc"), state, first, identity)
        }) { result ->
            if (replacing) {
                if (presentation.active) leavePresentation()
                dirty = false
                query = ""
                matches = emptyList()
                current = null
                ink.replaceDocument()
            }
            source = uri
            word = result.word
            fileName = result.name
            showPage(result.state, 0, result.image)
            fun offer() = ink.offerRecovery(::close) { display(it) }
            // Reading after the previous recovery has closed also serializes renamed copies of one file.
            if (replacing) work({ prepareRecovery(result.identity, result.state) }) { offer() } else offer()
        }
    }

    private fun prepareRecovery(identity: PageInkSource?, state: OfficeView) {
        ink.recovery.prepare(identity, state.count) { index ->
            if (index == state.index) state.page.jpeg else document.page(index).page.jpeg
        }
        ink.recovery.noteLayout(state.index, state.page.jpeg)
    }

    private data class Opened(val name: String, val word: Boolean, val state: OfficeView,
                              val image: Bitmap, val identity: PageInkSource?)

    private fun display(index: Int, step: Int = 0) {
        if (index !in 0 until (current?.count ?: 0)) return
        val animation = !word && index == current?.index && step in 1 until Int.MAX_VALUE
        work({
            val state = document.page(index, step)
            ink.recovery.noteLayout(index, state.page.jpeg)
            state to decode(state)
        }, if (animation) "dialogs.toast.animationPlayFailed" else null) { (state, image) -> showPage(state, step, image) }
    }

    private fun turn(direction: Int) {
        val state = current ?: return
        if (direction > 0 && !word) state.advance(stage)?.let { display(it.page, it.step) }
        else display(state.index + direction)
    }

    private fun present(restart: Boolean) {
        val state = current ?: return
        if (word || busy || !active()) return
        ink.cancel()
        presentation.show(true)
        update()
        if (restart && (state.index != 0 || stage > 0)) display(0)
    }

    private fun leavePresentation() {
        ink.cancel()
        presentation.show(false)
        layoutChanged()
    }

    private fun mediaList(state: OfficeView) {
        sheet(str("app.courseware.embeddedMedia")) {
            choices(state.page.media.map { item ->
                val title = str(if (item.audio) "app.courseware.audioMedia" else "app.courseware.videoMedia", item.label)
                InkChoice(title, if (item.audio) "Play" else "Video") {
                    dismiss()
                    playMedia(state, item)
                }
            }, columns = 1)
        }
    }

    private fun playMedia(state: OfficeView, item: SlideMedia) {
        if (current !== state || busy || !active()) return
        mediaWindow?.close()
        loadingMedia = true
        cancellable = true
        cancelled = false
        work({ document.media(state, item) { cancelled } }, "dialogs.toast.embeddedMediaOpenFailed") { data ->
            if (cancelled || current !== state) return@work
            val playback = player()
            try {
                val window = PresentationMedia(host, item, playback) {
                    mediaWindow = null
                    onAvailable?.invoke()
                }
                mediaWindow = window
                window.show(data)
            } catch (error: Exception) {
                playback.close()
                throw error
            }
        }
    }

    private fun sheet(title: String, build: InkSheet.() -> Unit) {
        sheet?.dismiss()
        val panel = InkSheet(ui, title, host.layout)
        track(panel)
        panel.build()
        panel.show()
    }

    private fun track(panel: InkSheet) {
        sheet = panel
        val release = panel.onClose
        panel.onClose = {
            release?.invoke()
            if (sheet === panel) {
                sheet = null
                onAvailable?.invoke()
            }
        }
    }

    private fun jump() {
        val state = current ?: return
        if (!active() || busy) return
        sheet?.dismiss()
        track(host.pagePicker(state.index, state.count, worker,
            pageTitle = { str("modules.pdf.view.pageLabel", it + 1) },
            thumbnail = { page, edge -> decode(document.thumbnail(page, edge)) },
            choose = { page -> display(page) }))
    }

    private fun navigateMatch(back: Boolean) {
        val page = current?.index ?: return
        if (matches.isEmpty()) { find(); return }
        val match = if (back) matches.lastOrNull { it.page < page } ?: matches.last()
            else matches.firstOrNull { it.page > page } ?: matches.first()
        display(match.page, Int.MAX_VALUE)
    }

    private fun find(offset: Int = 0) {
        val count = current?.count ?: return
        if (busy || !active()) return
        sheet(str("modules.pdf.contextMenu.searchDocument")) {
            val input = input(query, str("modules.pdf.sidebar.searchPlaceholder"))
            input.filters = arrayOf(InputFilter.LengthFilter(512))
            input.selectAll()
            fun submit() {
                val term = input.text.toString().trim()
                if (term.isBlank()) { input.error = str("modules.pdf.sidebar.typeToSearch"); return }
                dismiss()
                cancellable = true
                cancelled = false
                work({
                    try {
                        document.search(term) { end ->
                            if (cancelled) throw InterruptedException()
                            activity.runOnUiThread {
                                if (cancellable && active()) {
                                    status.text = listOf(str("modules.pdf.sidebar.searching"), numbers.format(end),
                                        "/", numbers.format(count)).joinToString(" ")
                                    status.visibility = View.VISIBLE
                                }
                            }
                        }
                    } catch (_: InterruptedException) { null }
                }) { hits ->
                    if (!cancelled && hits != null) {
                        query = term
                        matches = hits
                        find()
                    }
                }
            }
            input.setOnEditorActionListener { _, _, _ -> submit(); true }
            choices(InkChoice(str("modules.pdf.contextMenu.searchDocument"), "Search", selected = true,
                click = ::submit), columns = 1)
            if (query.isNotEmpty()) {
                if (matches.isEmpty()) text(str("app.officeTextPanel.noMatches"))
                else {
                    if (matches.size > 10) choices(
                        InkChoice(str("app.office.previousGroup"), "PageLeft", enabled = offset > 0) {
                            dismiss(); find((offset - 10).coerceAtLeast(0))
                        },
                        InkChoice(str("app.office.nextGroup"), "PageRight", enabled = offset + 10 < matches.size) {
                            dismiss(); find(offset + 10)
                        })
                    choices(matches.drop(offset).take(10).map { hit ->
                        InkChoice(str("modules.pdf.view.pageLabel", hit.page + 1) + "  ·  " + hit.excerpt,
                            selected = hit.page == current?.index) {
                            dismiss(); display(hit.page, Int.MAX_VALUE)
                        }
                    }, columns = 1)
                }
            }
        }
    }

    private fun showText(content: String, heading: String) {
        sheet(heading) { text(content.ifBlank { str("app.office.noSelectableText") }).setTextIsSelectable(true) }
    }

    private fun paragraphs(offset: Int) {
        work({ document.paragraphs(offset) }) { result ->
            sheet(str("app.office.wordBody")) {
                if (result.rows.isEmpty()) text(str("app.office.noEditableParagraphs"))
                if (offset > 0 || offset + result.rows.size < result.total) {
                    choices(
                        InkChoice(str("app.office.previousGroup"), "PageLeft", enabled = offset > 0) {
                            dismiss()
                            paragraphs((offset - 24).coerceAtLeast(0))
                        },
                        InkChoice(str("app.office.nextGroup"), "PageRight", enabled = offset + result.rows.size < result.total) {
                            dismiss()
                            paragraphs(offset + result.rows.size)
                        }
                    )
                }
                choices(result.rows.mapIndexed { slot, content ->
                    val caption = content.take(100).ifBlank { str("app.office.emptyParagraph") }
                    InkChoice("${offset + slot + 1}   $caption", "Edit") {
                        dismiss()
                        editParagraph(offset + slot, content)
                    }
                }, columns = 1)
            }
        }
    }

    private fun editParagraph(number: Int, original: String, draft: String = original) {
        val page = current?.index ?: return
        sheet(str("app.courseware.editBody")) {
            val value = input(draft, singleLine = false)
            choices(InkChoice(str("app.office.applyChanges"), "CheckMark") {
                val updated = value.text.toString()
                if (updated.length > 24000 || updated.any { it.code < 32 }) {
                    value.error = str("app.office.paragraphInvalid")
                } else {
                    dismiss()
                    if (updated != original) protectInk(reflow = true,
                        cancel = { editParagraph(number, original, updated) }) {
                        // The renderer may already have changed its layout even if decoding the new page fails.
                        ink.recovery.clear(disable = true)
                        work({
                            val state = document.replaceParagraph(number, updated, page)
                            state to decode(state)
                        }) { (state, bitmap) ->
                            dirty = true
                            query = ""
                            matches = emptyList()
                            ink.reset()
                            showPage(state, 0, bitmap)
                        }
                    }
                }
            }, columns = 1)
        }
    }

    private class WriteFailure(cause: Throwable) : IOException(cause)

    private fun copyName(extension: String): String {
        val name = fileName.substringBeforeLast('.').replace(Regex("[\\\\/:*?\"<>|]"), "_").take(90).ifBlank { "InkCanvas" }
        return "$name - InkCanvas.$extension"
    }

    private fun validDestination(uri: Uri): Boolean {
        if (!uri.pointsToSameDocument(source)) return true
        host.message(str("app.office.chooseDifferentTarget"))
        return false
    }

    private fun saveWord(after: () -> Unit = {}) {
        if (!word || busy) return
        host.saveAs(copyName("docx"), OfficeContract.types.getValue("docx")) { uri ->
            if (uri == null || !active() || !validDestination(uri)) return@saveAs
            writing = true
            work({
                try { host.writeCopy(uri, document.wordFile()) }
                catch (error: Exception) { throw WriteFailure(error) }
            }) {
                dirty = false
                host.message(str("dialogs.toast.wordCopySaved"))
                update()
                after()
            }
        }
    }

    private fun progress(index: Int, total: Int) {
        if (cancelled || Thread.currentThread().isInterrupted) throw InterruptedException()
        activity.runOnUiThread {
            if (active() && busy && cancellable) {
                status.text = str("modules.pdf.module.preparedProgress", index, total)
                status.visibility = View.VISIBLE
            }
        }
    }

    private fun savePdf(after: () -> Unit = {}) {
        val count = current?.count ?: return
        if (busy) return
        host.saveAs(copyName("pdf"), "application/pdf") { uri ->
            if (uri == null || !active() || !validDestination(uri)) return@saveAs
            val snapshot = ink.snapshot()
            cancellable = true
            cancelled = false
            work({
                val temp = File.createTempFile("office-", ".pdf", activity.cacheDir)
                try {
                    temp.outputStream().buffered().use { output ->
                        document.writePdf(output, snapshot) { progress(it, count) }
                    }
                    writing = true
                    if (cancelled || Thread.currentThread().isInterrupted) throw InterruptedException()
                    activity.runOnUiThread { if (active() && busy) cancelTask.visibility = View.GONE }
                    try { host.writeCopy(uri, temp) } catch (error: Exception) { throw WriteFailure(error) }
                } finally { temp.delete() }
            }) {
                if (!snapshot.sameAs(ink.snapshot())) {
                    host.message(str("modules.pdf.save.snapshotSaved"))
                    return@work
                }
                ink.markSaved()
                host.message(str("modules.other.visualizer.export.pdfExported", count))
                after()
            }
        }
    }

    /** Reflow may renumber every page. Never attach old ink to new text by index. */
    private fun protectInk(
        included: List<Int> = emptyList(), reflow: Boolean = false, replacing: Boolean = false,
        cancel: () -> Unit = {}, then: () -> Unit
    ) {
        val pages = ink.snapshot().pages
        if (if (reflow) pages.isEmpty() else !ink.dirty || (included.isNotEmpty() && included.containsAll(pages))) {
            then()
            return
        }
        sheet(str("app.menu.saveAnnotatedPdf")) {
            text(str(when {
                reflow -> "app.office.reflowClearsInk"
                included.isNotEmpty() -> "app.office.omittedInk"
                else -> "app.office.unsavedInk"
            }))
            choices(InkChoice(str("app.menu.saveAnnotatedPdf"), "SaveCopy", selected = true) {
                dismiss()
                savePdf(then)
            }, InkChoice(str("dialogs.common.discardChanges"), "Delete", color = ui.danger) {
                dismiss()
                if (!reflow && !replacing) ink.recovery.clear()
                then()
            }, InkChoice(str("dialogs.common.cancel"), "Cancel") { dismiss(); cancel() }, columns = 1)
        }
    }

    private fun protectEdits(then: () -> Unit) {
        if (!dirty) { then(); return }
        sheet(str("app.office.unsavedChanges.title")) {
            choices(InkChoice(str("app.courseware.saveAsDocx"), "Save") {
                dismiss()
                saveWord(then)
            }, InkChoice(str("dialogs.common.discardChanges"), "Delete", color = ui.danger) {
                dismiss()
                then()
            }, InkChoice(str("dialogs.common.cancel"), "Cancel") { dismiss() }, columns = 1)
        }
    }

    private fun chooseImport() {
        val state = current ?: return
        if (busy) return
        val capacity = host.board.availableBackgroundPages
        if (capacity < 1) {
            host.message(str("modules.pdf.pageRange.exceedsCapacity"))
            return
        }
        sheet(str("modules.pdf.toolbar.importByPage")) {
            val range = input(numbers.format(state.index + 1), str("modules.pdf.module.rangePlaceholder"))
            text(str("modules.pdf.module.rangePlaceholder"))
            choices(
                InkChoice(str("modules.pdf.organizer.currentPage", state.index + 1), "Document") {
                    range.setText(numbers.format(state.index + 1))
                },
                InkChoice(str("app.office.allPages"), "SelectAll", enabled = capacity >= state.count) {
                    range.setText(listOf(1, state.count).joinToString("-") { numbers.format(it) })
                },
                InkChoice(str("modules.pdf.regionImport.insertToBoard"), "Import", selected = true) {
                    val pages = try {
                        pageRange(range.text.toString(), state.count, capacity)
                    } catch (_: PageLimitException) {
                        range.error = str("modules.pdf.pageRange.exceedsCapacity")
                        return@InkChoice
                    } catch (_: IllegalArgumentException) {
                        range.error = str("modules.pdf.pageRange.invalid")
                        return@InkChoice
                    }
                    dismiss()
                    protectEdits { protectInk(pages) { insert(pages, capacity) } }
                }, columns = 1
            )
        }
    }

    private fun insert(indices: List<Int>, capacity: Int) {
        val before = host.target()
        val snapshot = ink.snapshot()
        cancellable = true
        cancelled = false
        work({
            document.boardPages(indices, capacity, snapshot) { progress(it, indices.size) }
        }) { prepared ->
            if (cancelled) return@work
            if (host.target() != before) {
                host.message(str("modules.geometry.files.targetChanged"))
            } else if (!host.board.addBackgroundPages(prepared)) {
                host.message(str("app.office.boardDataTooLarge"))
            } else {
                close()
            }
        }
    }

    private fun requestClose() {
        when {
            mediaWindow != null -> mediaWindow?.close()
            writing -> return
            cancellable -> cancelled = true
            presentation.active -> leavePresentation()
            busy && !dirty && !ink.dirty -> close()
            !busy -> protectEdits { protectInk { close() } }
        }
    }

    private fun back() {
        if (!busy && mediaWindow == null && !presentation.active && ink.active) ink.toggle() else requestClose()
    }

    override fun close() {
        if (closed) return
        closed = true
        onAvailable = null
        mediaWindow?.close()
        presentation.stopTransition()
        task?.cancel(true)
        worker.shutdownNow()
        renderer.close()
        ink.onChanged = null
        ink.close()
        preview.setPage(null)
        sheet?.dismiss()
        dialog.dismiss()
        current = null
        onClose()
    }
}
