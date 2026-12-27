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
import android.widget.ImageView
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.features.target
import java.text.DateFormat
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.Date
import java.util.Locale

/** Keep mobile quick notes and recovery copies in app-private storage. All file work runs on the host worker. */
internal class LocalLibrary(private val host: MainActivity) {
    private val store = LocalBoardStore(host.filesDir)
    private val ui get() = host.ui
    private val board get() = host.board
    private fun tr(key: String, vararg args: Any) = host.str(key, *args)
    private fun dp(value: Int) = host.dp(value)
    private fun date(item: LocalBoard): String = DateFormat.getDateTimeInstance(
        DateFormat.MEDIUM, DateFormat.MEDIUM, Locale.forLanguageTag(ui.strings.tag)
    ).format(Date(item.modified))

    private fun title(item: LocalBoard) = if (item.checkpoint) date(item) else item.name

    fun open(history: Boolean = false) {
        host.task("app.notice.openLibraryFailed.title", { store.list(history) }) { items ->
            catalog(history, items)
        }
    }

    private fun catalog(history: Boolean, items: List<LocalBoard>) {
        host.sheet(tr("app.module.library")) {
            choices(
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
                    val snapshot = board.snapshot()
                    host.task("app.board.snapshotFailed", { store.checkpoint(snapshot) }) { open(true) }
                }, columns = 1)
            } else {
                choices(
                    InkChoice(tr("controls.boardLibrary.saveCopy"), "SaveCopy", color = ui.accent) {
                        dismiss()
                        nameEditor(board.snapshot(), null)
                    },
                    InkChoice(tr("controls.boardLibrary.openFromFile"), "OpenFile") {
                        dismiss()
                        host.files.openBoard()
                    }
                )
            }
            if (items.isEmpty()) {
                text(tr(if (history) "controls.boardLibrary.noSnapshots" else "controls.boardLibrary.noBoards"))
                return@sheet
            }
            val input = input("", tr(if (history) "modules.library.layout.searchBoards"
                else "controls.boardLibrary.searchPlaceholder"))
            val list = ui.row(true)
            add(list)
            val results = items.map { it to title(it) }
            val pageSize = if (host.layout.tablet) 7 else 5
            fun showPage(offset: Int) {
                list.removeAllViews()
                val term = input.text.toString().trim()
                val found = if (term.isEmpty()) results else results.filter { it.second.contains(term, ignoreCase = true) }
                if (found.isEmpty()) {
                    list.addView(ui.label(tr("modules.library.layout.emptyTitle"), 14f, ui.secondary), MATCH_PARENT, dp(56))
                    return
                }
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
                        addView(ui.icon(if (ui.strings.direction == View.LAYOUT_DIRECTION_RTL) "ChevronLeft"
                            else "ChevronRight", 19f, ui.secondary), dp(26), dp(40))
                        setOnClickListener { dismiss(); preview(item) }
                        setOnLongClickListener { dismiss(); manage(item); true }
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
                override fun afterTextChanged(s: Editable?) = showPage(0)
            })
            showPage(0)
        }
    }

    private fun nameEditor(snapshot: BoardSnapshot?, existing: LocalBoard?) {
        val initial = existing?.name ?: tr("modules.library.window.defaultName") + " " +
            LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss", Locale.ROOT))
        host.sheet(tr(if (snapshot == null) "modules.library.window.rename" else "modules.library.window.saveTitle")) {
            val name = input(initial, tr("modules.library.window.boardName")).apply {
                filters = arrayOf(InputFilter.LengthFilter(120))
                selectAll()
            }
            choices(
                InkChoice(tr("board.common.cancel")) { dismiss(); open() },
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

    private fun manage(item: LocalBoard) {
        host.sheet(title(item)) {
            if (!item.checkpoint) choices(InkChoice(tr("modules.library.window.rename"), "Edit") {
                dismiss()
                nameEditor(null, item)
            }, columns = 1)
            choices(InkChoice(tr("dialogs.common.delete"), "Delete", color = ui.danger) {
                dismiss()
                host.confirm(title(item), tr("dialogs.common.delete")) {
                    host.task("modules.library.window.fileMissing", { store.delete(item) }) { open(item.checkpoint) }
                }
            }, columns = 1)
        }
    }

    private data class Preview(val snapshot: BoardSnapshot, val index: Int, val bitmap: Bitmap)

    private fun preview(item: LocalBoard, existing: BoardSnapshot? = null, index: Int? = null) {
        host.task("app.notice.openLibraryFailed.title", {
            val snapshot = existing ?: store.read(item)
            val page = index ?: snapshot.pageIndex
            val size = rasterSize(snapshot.pageRatio(page), 840)
            Preview(snapshot, page, snapshot.exportPageBitmap(page, size.width, size.height))
        }, dispose = { it.bitmap.recycle() }) { (snapshot, page, bitmap) ->
            host.sheet(title(item)) {
                val cover = ImageView(host).apply {
                    contentDescription = tr("modules.library.inspector.previewAccessibility")
                    scaleType = ImageView.ScaleType.FIT_CENTER
                    adjustViewBounds = true
                    maxHeight = dp(if (host.layout.tablet) 256 else 200)
                    background = ui.round(ui.card, 9)
                    setImageBitmap(bitmap)
                }
                add(cover)
                onClose = { cover.setImageDrawable(null) }
                text(listOf(tr("mobile.page", page + 1), tr("board.pageNavigator.pageCount", snapshot.pageCount))
                    .joinToString(" · "))
                if (snapshot.pageCount > 1) choices(
                    InkChoice(tr("modules.library.inspector.previousPage"), "ChevronLeft", enabled = page > 0) {
                        dismiss(); preview(item, snapshot, page - 1)
                    },
                    InkChoice(tr("modules.library.inspector.nextPage"), "ChevronRight",
                        enabled = page < snapshot.pageCount - 1) { dismiss(); preview(item, snapshot, page + 1) }
                )
                val action = if (item.checkpoint) "dialogs.common.restore" else "modules.library.window.openAction"
                choices(InkChoice(tr(action), if (item.checkpoint) "History" else "OpenFile", color = ui.accent) {
                    dismiss()
                    if (item.checkpoint) restore(item) else host.replaceDocument {
                        board.load(snapshot)
                        host.savedOrReplaced()
                    }
                }, columns = 1)
                choices(
                    InkChoice(tr("modules.library.inspector.copy"), "Copy") { dismiss(); nameEditor(snapshot, null) },
                    InkChoice(tr("mobile.share"), "Share") { dismiss(); host.files.share(OutputKind.BOARD, snapshot) },
                    InkChoice(tr("app.module.library"), "Library") { dismiss(); open(item.checkpoint) },
                    InkChoice(tr("modules.library.inspector.more"), "More") { dismiss(); manage(item) }
                )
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
