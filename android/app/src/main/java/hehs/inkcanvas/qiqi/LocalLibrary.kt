package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.text.Editable
import android.text.InputFilter
import android.text.TextUtils
import android.text.TextWatcher
import android.text.format.Formatter
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.features.target
import java.text.DateFormat
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.Date
import java.util.Locale
import java.util.concurrent.Executors

/** Keep mobile quick notes and recovery copies in app-private storage. All file work runs on the host worker. */
internal class LocalLibrary(private val host: MainActivity) {
    private val store = LocalBoardStore(host.filesDir, host::loadBoardWithPdf)
    private val ui get() = host.ui
    private val board get() = host.board
    private fun tr(key: String, vararg args: Any) = host.str(key, *args)
    private fun dp(value: Int) = host.dp(value)
    private fun date(item: LocalBoard): String = DateFormat.getDateTimeInstance(
        DateFormat.MEDIUM, DateFormat.MEDIUM, Locale.forLanguageTag(ui.strings.tag)
    ).format(Date(item.modified))

    private fun title(item: LocalBoard) = if (item.checkpoint) date(item) else item.name

    fun createSnapshot() {
        val snapshot = board.snapshot()
        host.task("app.board.snapshotFailed", { store.checkpoint(snapshot) }) { open(true) }
    }

    fun open(history: Boolean = false) {
        host.task("app.notice.openLibraryFailed.title", { store.list(history) }) { items ->
            catalog(history, items)
        }
    }

    private fun catalog(history: Boolean, items: List<LocalBoard>, query: String = "", first: Int = 0) {
        host.sheet(tr("app.module.library")) {
            var filter = query
            var startIndex = first
            fun back() = catalog(history, items, filter, startIndex)
            segments(
                InkChoice(tr("controls.boardLibrary.localBoards"), "Library", selected = !history) {
                    if (history) { dismiss(); open() }
                },
                InkChoice(tr("controls.boardLibrary.historySnapshots"), "History", selected = history) {
                    if (!history) { dismiss(); open(true) }
                }
            )
            if (history) {
                choices(InkChoice(tr("controls.boardLibrary.createSnapshot"), "Add", color = ui.accent) {
                    dismiss()
                    createSnapshot()
                }, columns = 1)
            } else {
                choices(
                    InkChoice(tr("controls.boardLibrary.saveCopy"), "SaveCopy", color = ui.accent) {
                        dismiss()
                        nameEditor(board.snapshot(), null, ::back)
                    },
                    InkChoice(tr("controls.boardLibrary.openFromFile"), "OpenFile") {
                        dismiss()
                        host.files.openBoard()
                    }
                )
            }
            if (items.isEmpty()) {
                emptyState(if (history) "History" else "Library",
                    tr(if (history) "controls.boardLibrary.noSnapshots" else "controls.boardLibrary.noBoards"))
                return@sheet
            }
            val input = editor(query, tr(if (history) "modules.library.layout.searchBoards"
                else "controls.boardLibrary.searchPlaceholder"))
            val clear = ui.action(tr("modules.library.layout.clearFilters"), "Cancel", caption = false) { input.text.clear() }
            fun showClear() {
                clear.visibility = if (input.text.isNullOrEmpty()) View.GONE else View.VISIBLE
                input.setPaddingRelative(dp(44), input.paddingTop, dp(if (clear.visibility == View.VISIBLE) 48 else 12),
                    input.paddingBottom)
            }
            input.imeOptions = (input.imeOptions and EditorInfo.IME_MASK_ACTION.inv()) or EditorInfo.IME_ACTION_SEARCH
            input.setOnEditorActionListener { _, action, _ ->
                if (action != EditorInfo.IME_ACTION_SEARCH) return@setOnEditorActionListener false
                host.getSystemService(InputMethodManager::class.java)?.hideSoftInputFromWindow(input.windowToken, 0)
                true
            }
            add(FrameLayout(host).apply {
                layoutDirection = ui.strings.direction
                setPadding(0, dp(6), 0, dp(4))
                addView(input, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
                addView(ui.icon("Search", 19f, ui.secondary), FrameLayout.LayoutParams(dp(42), dp(48), Gravity.START or Gravity.CENTER_VERTICAL))
                addView(clear, FrameLayout.LayoutParams(dp(48), dp(48), Gravity.END or Gravity.CENTER_VERTICAL))
            })
            showClear()
            val list = ui.row(true)
            add(list)
            val results = items.map { it to title(it) }
            val pageSize = if (host.layout.tablet) 7 else 5
            fun showPage(start: Int) {
                list.removeAllViews()
                val term = input.text.toString().trim()
                filter = term
                startIndex = 0
                val found = if (term.isEmpty()) results else results.filter { it.second.contains(term, ignoreCase = true) }
                if (found.isEmpty()) {
                    list.addView(ui.label(tr("modules.library.layout.emptyTitle"), 14f, ui.secondary), MATCH_PARENT, dp(56))
                    return
                }
                val offset = start.coerceIn(0, found.lastIndex) / pageSize * pageSize
                startIndex = offset
                for ((item, label) in found.drop(offset).take(pageSize)) {
                    val size = Formatter.formatShortFileSize(host, item.bytes)
                    val info = if (history) size else listOf(date(item), size).joinToString(" · ")
                    val text = ui.row(true).apply {
                        gravity = Gravity.START
                        addView(ui.label(label, 15f, bold = true).apply {
                            maxLines = 1
                            ellipsize = TextUtils.TruncateAt.MIDDLE
                        }, MATCH_PARENT, WRAP_CONTENT)
                        addView(ui.label(info, 12f, ui.secondary), MATCH_PARENT, WRAP_CONTENT)
                    }
                    val entry = ui.row().apply {
                        isFocusable = true
                        contentDescription = label
                        tooltipText = label
                        minimumHeight = dp(62)
                        background = ui.clickable(ui.card)
                        setPaddingRelative(dp(10), dp(8), dp(10), dp(8))
                        addView(ui.icon(if (history) "History" else "Handwriting", 22f, ui.accent), dp(40), dp(40))
                        addView(text, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                        addView(ui.icon("ChevronRight", 19f, ui.secondary), dp(26), dp(40))
                        setOnClickListener { dismiss(); preview(item, ::back) }
                        setOnLongClickListener { dismiss(); manage(item, ::back); true }
                    }
                    list.addView(entry, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply {
                        setMargins(0, dp(5), 0, 0)
                    })
                }
                if (found.size > pageSize) {
                    val navigation = ui.row()
                    navigation.addView(ui.action(tr("app.office.previousGroup"), "ChevronLeft",
                        caption = false, enabled = offset > 0) { showPage(offset - pageSize) }, dp(48), dp(48))
                    val pages = (found.size + pageSize - 1) / pageSize
                    val label = listOf(1 + offset / pageSize, pages).joinToString(" / ") { ui.strings.number(it) }
                    navigation.addView(ui.label(label).apply { gravity = Gravity.CENTER }, dp(94), dp(48))
                    navigation.addView(ui.action(tr("app.office.nextGroup"), "ChevronRight", caption = false,
                        enabled = offset + pageSize < found.size) { showPage(offset + pageSize) }, dp(48), dp(48))
                    list.addView(navigation)
                }
            }
            input.addTextChangedListener(object : TextWatcher {
                override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) = Unit
                override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) = Unit
                override fun afterTextChanged(s: Editable?) {
                    showClear()
                    showPage(0)
                }
            })
            showPage(first)
        }
    }

    private fun nameEditor(snapshot: BoardSnapshot?, existing: LocalBoard?, back: () -> Unit) {
        val initial = existing?.name ?: tr("modules.library.window.defaultName") + " " +
            LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss", Locale.ROOT))
        host.sheet(tr(if (snapshot == null) "modules.library.window.rename" else "modules.library.window.saveTitle")) {
            parent(back)
            val name = input(initial, tr("modules.library.window.boardName")).apply {
                filters = arrayOf(InputFilter.LengthFilter(120))
                selectAll()
            }
            choices(
                InkChoice(tr("board.common.cancel")) { dismiss(); back() },
                InkChoice(tr("board.common.confirm"), "CheckMark", color = ui.accent) {
                    val title = LocalBoardStore.safeTitle(name.text.toString())
                    if (title == null) { name.error = tr("app.board.enterValidName"); return@InkChoice }
                    dismiss()
                    host.task("app.board.saveNameExists", {
                        if (snapshot != null) store.saveCopy(title, snapshot)
                        else store.rename(requireNotNull(existing), title)
                    }) {
                        if (snapshot != null) host.message(tr("modules.library.window.copyCreated"))
                        open()
                    }
                }
            )
        }
    }

    private fun manage(item: LocalBoard, back: () -> Unit) {
        host.sheet(title(item)) {
            parent(back)
            if (!item.checkpoint) command(InkChoice(tr("modules.library.window.rename"), "Edit") {
                dismiss()
                nameEditor(null, item) { manage(item, back) }
            }, opensMenu = true)
            command(InkChoice(tr("dialogs.common.delete"), "Delete", color = ui.danger) {
                dismiss()
                host.confirm(title(item), tr("dialogs.common.delete")) {
                    host.task("modules.library.window.fileMissing", { store.delete(item) }) { open(item.checkpoint) }
                }
            })
        }
    }

    private data class Preview(val snapshot: BoardSnapshot, val index: Int, val bitmap: Bitmap)

    private fun render(snapshot: BoardSnapshot, index: Int): Bitmap {
        val size = rasterSize(snapshot.pageRatio(index), 840)
        return snapshot.exportPageBitmap(index, size.width, size.height)
    }

    private fun preview(item: LocalBoard, back: () -> Unit, index: Int? = null) {
        host.task("app.notice.openLibraryFailed.title", {
            val snapshot = store.read(item)
            val page = index?.coerceIn(0, snapshot.pageCount - 1) ?: snapshot.pageIndex
            Preview(snapshot, page, render(snapshot, page))
        }, dispose = { it.bitmap.recycle() }) { (snapshot, initial, bitmap) ->
            host.sheet(title(item)) {
                parent(back)
                var page = initial
                fun reopen() = preview(item, back, page)
                mediaColumns(first = {
                    val cover = ImageView(host).apply {
                        contentDescription = tr("modules.library.inspector.previewAccessibility")
                        scaleType = ImageView.ScaleType.FIT_CENTER
                        background = ui.round(ui.card, 8, ui.border)
                        setPadding(dp(4), dp(4), dp(4), dp(4))
                        setImageBitmap(bitmap)
                    }
                    add(ui.row().apply { addView(cover, MATCH_PARENT, dp(if (host.layout.tablet) 236 else 196)) })
                    val counter = ui.label("", 14f, ui.secondary).apply {
                        gravity = Gravity.CENTER
                        accessibilityLiveRegion = android.view.View.ACCESSIBILITY_LIVE_REGION_POLITE
                    }
                    // Render only the requested page. While it loads the visible page remains actionable.
                    val worker = Executors.newSingleThreadExecutor()
                    var closed = false
                    var loading = false
                    fun update(button: android.view.View, enabled: Boolean) {
                        button.isEnabled = enabled
                        button.alpha = if (enabled) 1f else .38f
                    }
                    lateinit var previous: LinearLayout
                    lateinit var next: LinearLayout
                    fun showPosition() {
                        counter.text = listOf(tr("mobile.page", page + 1),
                            tr("board.pageNavigator.pageCount", snapshot.pageCount)).joinToString(" · ")
                        update(previous, !loading && page > 0)
                        update(next, !loading && page < snapshot.pageCount - 1)
                    }
                    fun turn(target: Int) {
                        if (closed || loading || target !in 0 until snapshot.pageCount) return
                        loading = true
                        showPosition()
                        worker.execute {
                            val result = runCatching { render(snapshot, target) }
                            host.runOnUiThread {
                                if (closed || host.isDestroyed || host.isFinishing) {
                                    result.getOrNull()?.recycle()
                                    return@runOnUiThread
                                }
                                loading = false
                                result.onSuccess {
                                    page = target
                                    cover.setImageBitmap(it)
                                }.onFailure { host.message(tr("app.notice.openLibraryFailed.title")) }
                                showPosition()
                            }
                        }
                    }
                    previous = ui.action(tr("modules.library.inspector.previousPage"), "ChevronLeft",
                        caption = false) { turn(page - 1) }
                    next = ui.action(tr("modules.library.inspector.nextPage"), "ChevronRight",
                        caption = false) { turn(page + 1) }
                    add(ui.row().apply {
                        if (snapshot.pageCount > 1) addView(previous, dp(48), dp(48))
                        addView(counter, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                        if (snapshot.pageCount > 1) addView(next, dp(48), dp(48))
                        minimumHeight = dp(42)
                    })
                    showPosition()
                    onClose = {
                        closed = true
                        worker.shutdownNow()
                        cover.setImageDrawable(null)
                    }
                }, second = {
                    val action = if (item.checkpoint) "dialogs.common.restore" else "modules.library.window.openAction"
                    primary(InkChoice(tr(action), if (item.checkpoint) "History" else "OpenFile") {
                        val selected = page
                        dismiss()
                        if (item.checkpoint) restore(item) else host.replaceDocument {
                            board.load(snapshot)
                            board.goToPage(selected)
                            host.savedOrReplaced()
                        }
                    })
                    if (host.layout.tablet) text(listOf(date(item), Formatter.formatShortFileSize(host, item.bytes))
                        .joinToString(" · "))
                    val actions = arrayOf(
                        InkChoice(tr("modules.library.inspector.copy"), "Copy") {
                            dismiss(); nameEditor(snapshot, null, ::reopen)
                        },
                        InkChoice(tr("mobile.share"), "Share") { dismiss(); host.files.share(OutputKind.BOARD, snapshot) },
                        InkChoice(tr("modules.library.inspector.more"), "More") { dismiss(); manage(item, ::reopen) }
                    )
                    if (host.layout.tablet) {
                        divider()
                        actions.forEach { command(it, opensMenu = it == actions.last()) }
                    } else shortcuts(*actions)
                })
            }
        }
    }

    private fun restore(item: LocalBoard) {
        val before = board.snapshot()
        val target = host.target()
        host.task("app.board.restoreSnapshotFailed", { store.restore(item, before) }) { restored ->
            if (host.target() != target) host.message(tr("modules.other.visualizer.export.boardChanged"))
            else {
                board.load(restored)
                host.savedOrReplaced()
            }
        }
    }
}
