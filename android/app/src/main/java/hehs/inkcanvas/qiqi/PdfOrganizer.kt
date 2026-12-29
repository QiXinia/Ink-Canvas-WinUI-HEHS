package hehs.inkcanvas.qiqi

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Color
import android.graphics.drawable.ColorDrawable
import android.text.InputFilter
import android.text.TextUtils
import android.util.LruCache
import android.util.TypedValue
import android.view.Gravity
import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.AbsListView
import android.widget.BaseAdapter
import android.widget.FrameLayout
import android.widget.GridView
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.features.FeatureWindow
import java.util.concurrent.ExecutorService
import java.util.concurrent.Future

/** Tile bounds can change while the worker is rendering. Always fit the current image at draw time. */
internal class PdfPageImage(context: Context) : View(context) {
    private val brush = Paint(Paint.FILTER_BITMAP_FLAG)
    private val dest = RectF()
    var bitmap: Bitmap? = null
        set(value) { field = value; invalidate() }

    override fun onDraw(canvas: Canvas) {
        val image = bitmap ?: return
        val scale = minOf(width.toFloat() / image.width, height.toFloat() / image.height)
        val dx = (width - image.width * scale) / 2
        val dy = (height - image.height * scale) / 2
        dest.set(dx, dy, width - dx, height - dy)
        canvas.drawBitmap(image, null, dest, brush)
    }
}

/** A non-destructive arrangement of source pages. Rendering shares the reader's serial PdfRenderer worker. */
internal class PdfOrganizer(
    private val host: MainActivity,
    private val plan: PdfPagePlan,
    private val worker: ExecutorService,
    private val thumbnail: (PdfSlot, Int) -> Bitmap,
    private val open: (source: Int, annotate: Boolean) -> Unit,
    private val addToBoard: (List<PdfSlot>) -> Unit,
    private val save: (PdfArrangement?) -> Unit,
    private val onClose: () -> Unit,
    private val onReturn: (() -> Unit)? = null
) : AutoCloseable {
    private val ui get() = host.ui
    private fun tr(key: String, vararg args: Any) = host.str(key, *args)
    private fun dp(n: Int) = host.dp(n)
    private val dialog = FeatureWindow(host, tr("modules.pdf.organizer.title"), ::back)
    private var rangeSheet: InkSheet? = null
    private var closed = false
    private var short = false
    private var wide = false
    private var condensed = false
    private var crowded = false
    private var cellHeight = 0
    private var columnOffset = 0
    private var columnCount = 1
    private var defaultColumns = 1
    private var maxColumns = 1
    private val header = ui.row()
    private val controls = ui.row(true)
    private val pages = PageTiles()
    private val cache = object : LruCache<PdfSlot, Bitmap>(12 * 1024 * 1024) {
        override fun sizeOf(key: PdfSlot, value: Bitmap) = value.allocationByteCount
    }
    private val pending = mutableMapOf<PdfSlot, Future<*>>()
    private val grid = GridView(host).apply {
        contentDescription = tr("modules.pdf.organizer.gridName")
        layoutDirection = ui.strings.direction
        stretchMode = GridView.STRETCH_COLUMN_WIDTH
        horizontalSpacing = dp(6)
        verticalSpacing = dp(6)
        setPadding(dp(3), dp(4), dp(3), dp(4))
        selector = ColorDrawable(Color.TRANSPARENT)
        adapter = pages
        isVerticalScrollBarEnabled = true
    }

    fun show() {
        dialog.setOnDismissListener { close() }
        dialog.setOnKeyListener { _, code, event ->
            val command: () -> Unit = when {
                code == KeyEvent.KEYCODE_ESCAPE -> ::back
                code == KeyEvent.KEYCODE_FORWARD_DEL -> ({ edit(plan::remove) })
                event.isCtrlPressed && code == KeyEvent.KEYCODE_A -> ({ edit(plan::selectAllOrNone) })
                event.isCtrlPressed && code == KeyEvent.KEYCODE_Z ->
                    ({ edit(if (event.isShiftPressed) plan::redo else plan::undo) })
                event.isCtrlPressed && code == KeyEvent.KEYCODE_Y -> ({ edit(plan::redo) })
                event.isCtrlPressed && code == KeyEvent.KEYCODE_S -> ::saveCopy
                else -> return@setOnKeyListener false
            }
            if (event.action == KeyEvent.ACTION_UP) command()
            true
        }
        dialog.show()
        fit()
        revealSelection()
    }

    fun fit() {
        if (closed) return
        dialog.fit()
        val margin = if (host.layout.tablet) 28 else 0
        val width = host.layout.readerWidth - margin
        val height = host.layout.height - margin - 2 * host.layout.readerInset
        val beside = width >= 510 && height < 488
        short = height < 292 || (!beside && height < 470)
        condensed = !beside && height < 320
        crowded = condensed || width < 252
        val toolsWidth = (width / 2).coerceIn(260, 354)
        val paperWidth = if (beside) width - toolsWidth else width
        wide = host.layout.tablet && width >= 792 && !beside
        defaultColumns = (paperWidth / (if (host.layout.tablet) 176 else 126)).coerceIn(1, 8)
        if (host.layout.tablet) defaultColumns = minOf(defaultColumns, plan.pages.size)
        if (condensed && paperWidth >= 216) defaultColumns = maxOf(2, defaultColumns)
        maxColumns = (paperWidth / 108).coerceIn(1, 10)
        columnCount = (defaultColumns + columnOffset).coerceIn(1, maxColumns)
        val tile = (paperWidth - 6 * columnCount) / columnCount
        val maxHeight = when {
            condensed -> (height - 156).coerceIn(72, 122)
            short -> 122
            beside -> (height - 64).coerceIn(106, 226)
            wide -> (height - 150).coerceIn(180, 452)
            else -> (height - 252).coerceIn(160, 320)
        }
        cellHeight = dp((tile * 1.14f).toInt().coerceIn(72, maxHeight))
        (grid.parent as? ViewGroup)?.removeView(grid)
        (controls.parent as? ViewGroup)?.removeView(controls)
        dialog.panel.apply {
            removeAllViews()
            layoutDirection = ui.strings.direction
            addView(header, MATCH_PARENT, dp(48))
            grid.numColumns = columnCount
            if (beside) {
                val body = ui.row()
                body.addView(grid, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f))
                body.addView(controls, toolsWidth, WRAP_CONTENT)
                addView(body, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
            } else {
                addView(grid, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
                addView(controls, MATCH_PARENT, WRAP_CONTENT)
            }
        }
        update()
    }

    private fun resizeColumns(delta: Int) {
        columnOffset = (columnCount + delta).coerceIn(1, maxColumns) - defaultColumns
        fit()
        revealSelection()
    }

    private fun saveCopy() = save(if (plan.changed) PdfArrangement(plan.pages) else null)

    private fun edit(change: () -> Unit) {
        change()
        update()
        revealSelection()
    }

    private fun revealSelection() {
        val source = plan.selected.firstOrNull() ?: return
        val target = plan.pages.indexOfFirst { it.source == source }
        if (target >= 0 && target !in grid.firstVisiblePosition..grid.lastVisiblePosition)
            grid.setSelection(target)
    }

    private fun range() {
        rangeSheet = host.sheet(tr("mobile.pageRange")) {
            val positions = plan.pages.mapIndexed { i, item -> item.source to (i + 1) }.toMap()
            val selected = plan.selected.joinToString(",") { ui.strings.number(positions.getValue(it)) }
            val range = input(selected, tr("modules.pdf.module.rangePlaceholder"))
            range.filters = arrayOf(InputFilter.LengthFilter(4096))
            range.selectAll()
            text(tr("modules.pdf.module.rangePlaceholder"))
            fun submit() {
                try {
                    plan.selectRange(range.text.toString())
                } catch (_: IllegalArgumentException) {
                    range.error = tr("modules.pdf.pageRange.invalid")
                    return
                }
                dismiss()
                update()
                revealSelection()
            }
            range.setOnEditorActionListener { _, _, _ -> submit(); true }
            choices(InkChoice(tr("board.toolbar.select"), "CheckMark", color = ui.accent, click = ::submit),
                columns = 1)
        }
    }

    private fun additionalControls() {
        rangeSheet = host.sheet(tr("board.more.title")) {
            val all = plan.selected.size == plan.pages.size
            choices(
                InkChoice(tr("mobile.pageRange"), "BulletedList") { dismiss(); range() },
                InkChoice(tr(if (all) "controls.selectionToolbar.deselect" else "controls.selectionPalette.selectAll"),
                    "SelectAll") { dismiss(); edit(plan::selectAllOrNone) },
                InkChoice(tr("modules.pdf.organizer.rotateSelectedCounterclockwise"), "Rotate",
                    enabled = plan.selected.isNotEmpty()) { dismiss(); edit { plan.rotate(-1) } },
                InkChoice(tr("modules.pdf.organizer.deleteSelected"), "Delete", enabled = plan.canRemove, color = ui.danger) {
                    dismiss(); edit(plan::remove)
                },
                InkChoice(tr("controls.pdfOrganizer.resetOrder"), "Restart", enabled = plan.changed) {
                    dismiss(); edit(plan::reset)
                }, columns = 1)
            text(tr("app.pdf.organizerScope"))
        }
    }

    private fun update() {
        header.removeAllViews()
        controls.removeAllViews()
        val count = plan.selected.size
        val all = count == plan.pages.size
        val any = count > 0
        fun LinearLayout.button(key: String, icon: String, enabled: Boolean = true, action: () -> Unit) {
            addView(ui.action(tr(key), icon, caption = false, enabled = enabled, action = action), dp(48), dp(48))
        }
        header.button("dialogs.common.close", "Cancel", action = ::back)
        val heading = if (condensed) listOf(count, plan.pages.size).joinToString(" / ") { ui.strings.number(it) }
            else tr("modules.pdf.organizer.title")
        val title = ui.label(heading, 16f, bold = true).apply {
            if (condensed) contentDescription = tr("modules.pdf.organizer.selectedCount", count, plan.pages.size)
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.END
            setAutoSizeTextTypeUniformWithConfiguration(11, 16, 1, TypedValue.COMPLEX_UNIT_SP)
        }
        header.addView(title, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f))
        val selection = ui.row()
        val summary = ui.label(tr("modules.pdf.organizer.selectedCount", count, plan.pages.size), 14f, ui.accent, true).apply {
            setPaddingRelative(dp(6), 0, 0, 0)
            maxLines = 2
            setAutoSizeTextTypeUniformWithConfiguration(10, 14, 1, TypedValue.COMPLEX_UNIT_SP)
        }
        selection.addView(summary, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f))
        selection.button("mobile.pageRange", "BulletedList", action = ::range)
        selection.button(if (all) "controls.selectionToolbar.deselect" else "controls.selectionPalette.selectAll",
            if (all) "Cancel" else "SelectAll") { edit(plan::selectAllOrNone) }
        if (wide) header.addView(selection, dp(284), dp(48)) else if (!condensed) controls.addView(selection, MATCH_PARENT, dp(48))
        if (host.layout.width >= 500) {
            header.button("modules.pdf.organizer.zoomOutThumbnails", "ZoomOut",
                columnCount < maxColumns) { resizeColumns(1) }
            header.button("modules.pdf.organizer.zoomInThumbnails", "ZoomIn",
                columnCount > 1) { resizeColumns(-1) }
        }
        header.button("modules.pdf.organizer.undo", "Undo", plan.canUndo) { edit(plan::undo) }
        header.button("modules.pdf.organizer.redo", "Redo", plan.canRedo) { edit(plan::redo) }
        if (!crowded) header.button("controls.pdfOrganizer.resetOrder", "Restart", plan.changed) { edit(plan::reset) }
        fun LinearLayout.command(
            key: String, glyph: String, enabled: Boolean = true, caption: String = key,
            selected: Boolean = false, click: () -> Unit
        ) {
            val action = ui.action(tr(caption), glyph, stacked = true, caption = host.toolbarLabelsEnabled && !short, enabled = enabled,
                selected = selected, color = if (glyph == "Delete") ui.danger else null, action = click)
            action.contentDescription = tr(key)
            action.tooltipText = action.contentDescription
            if (key.endsWith("Counterclockwise")) action.getChildAt(0).scaleX = -1f
            addView(action, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        }
        val rtl = ui.strings.direction == View.LAYOUT_DIRECTION_RTL
        val moves = ui.row().apply { background = ui.round(ui.card, 9, ui.border) }
        moves.command("modules.pdf.organizer.moveSelectedForward", if (rtl) "ChevronRight" else "ChevronLeft",
            plan.canMove(-1), "modules.pdf.organizer.forward") { edit { plan.move(-1) } }
        moves.command("modules.pdf.organizer.moveSelectedBackward", if (rtl) "ChevronLeft" else "ChevronRight",
            plan.canMove(1), "modules.pdf.organizer.backward") { edit { plan.move(1) } }
        if (!crowded) moves.command("modules.pdf.organizer.rotateSelectedCounterclockwise", "Rotate", any,
            "modules.pdf.organizer.rotateLeft") { edit { plan.rotate(-1) } }
        moves.command("modules.pdf.organizer.rotateSelectedClockwise", "Rotate", any,
            "modules.pdf.organizer.rotateRight") { edit { plan.rotate(1) } }
        if (crowded) moves.command("board.more.title", "More", click = ::additionalControls)
        else moves.command("modules.pdf.organizer.deleteSelected", "Delete", plan.canRemove,
            "modules.pdf.organizer.delete") { edit(plan::remove) }
        val actions = ui.row()
        actions.command("modules.pdf.organizer.openSelected", "OpenFile", count == 1, "modules.pdf.organizer.open") {
            open(plan.selected.single(), false)
        }
        actions.command("app.webAnnotation.annotate", "PenPalette", count == 1) { open(plan.selected.single(), true) }
        actions.command("modules.pdf.toolbar.importToBoard", "Import", any) { addToBoard(plan.selectedPages()) }
        actions.command("controls.pdfOrganizer.saveCopy", "SaveCopy", caption = "modules.infinite.command.saveAs",
            selected = true, click = ::saveCopy)
        if (wide) {
            val bar = ui.row()
            bar.addView(moves, LinearLayout.LayoutParams(0, WRAP_CONTENT, 5f))
            bar.addView(actions, LinearLayout.LayoutParams(0, WRAP_CONTENT, 4f).apply { marginStart = dp(9) })
            controls.addView(bar, MATCH_PARENT, WRAP_CONTENT)
        } else {
            controls.addView(moves, MATCH_PARENT, WRAP_CONTENT)
            controls.addView(actions, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(4) })
        }
        if (!short) controls.addView(ui.label(tr("app.pdf.organizerScope"), 12f, ui.secondary).apply {
            setPadding(dp(5), dp(4), dp(5), dp(4))
            gravity = Gravity.CENTER
            maxLines = 3
            ellipsize = TextUtils.TruncateAt.END
        }, MATCH_PARENT, WRAP_CONTENT)
        pages.notifyDataSetChanged()
    }

    private inner class Cell {
        val root = ui.row(true).apply {
            isFocusable = true
            isClickable = true
            importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_YES
        }
        val picture = PdfPageImage(host).apply {
            importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
        }
        private val caption = ui.label("", 13f).apply {
            setAutoSizeTextTypeUniformWithConfiguration(9, 14, 1, TypedValue.COMPLEX_UNIT_DIP)
            gravity = Gravity.CENTER
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.END
        }
        private val check = ui.icon("CheckMark", 15f, Color.WHITE)
        lateinit var slot: PdfSlot

        init {
            val frame = FrameLayout(host)
            frame.addView(picture, MATCH_PARENT, MATCH_PARENT)
            frame.addView(check, FrameLayout.LayoutParams(dp(25), dp(25), Gravity.TOP or Gravity.END))
            root.apply {
                tag = this@Cell
                setPadding(dp(6), dp(6), dp(6), dp(2))
                addView(frame, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
                addView(caption, MATCH_PARENT, dp(25))
                setOnClickListener { plan.toggle(slot.source); update() }
                setOnLongClickListener { open(slot.source, true); true }
            }
        }

        fun bind(position: Int) {
            slot = plan.pages[position]
            val selected = slot.source in plan.selected
            root.isSelected = selected
            root.layoutParams = AbsListView.LayoutParams(MATCH_PARENT, cellHeight)
            root.contentDescription = tr("modules.pdf.organizer.selectPage", position + 1)
            root.background = ui.clickable(if (selected) ui.highlight else ui.card, 9,
                if (selected) ui.accent else ui.border)
            val current = ui.strings.number(position + 1)
            val original = tr("modules.pdf.view.pageLabel", slot.source + 1)
            caption.text = if (position == slot.source) original else "$current  ·  $original"
            caption.setTextColor(if (selected) ui.accent else ui.text)
            check.background = ui.round(ui.accent, 14)
            check.visibility = if (selected) View.VISIBLE else View.GONE
            val bitmap = cache.get(slot)
            picture.bitmap = bitmap
            if (bitmap == null) request(slot)
        }
    }

    private inner class PageTiles : BaseAdapter() {
        override fun getCount() = plan.pages.size
        override fun getItem(position: Int) = plan.pages[position]
        override fun getItemId(position: Int) = getItem(position).source.toLong()
        override fun hasStableIds() = true

        override fun getView(position: Int, recycled: View?, parent: ViewGroup): View {
            val cell = recycled?.tag as? Cell ?: Cell()
            cell.bind(position)
            return cell.root
        }
    }

    private fun request(slot: PdfSlot) {
        if (closed || slot in pending) return
        // Drop offscreen work when a fling outpaces the PDF renderer.
        if (pending.size >= 32) {
            val visible = (0 until grid.childCount).mapNotNull { (grid.getChildAt(it).tag as? Cell)?.slot }.toSet()
            for (entry in pending.keys.toList()) if (entry !in visible && pending.getValue(entry).cancel(false))
                pending.remove(entry)
        }
        pending[slot] = worker.submit {
            val result = runCatching { thumbnail(slot, 448) }
            host.runOnUiThread {
                val image = result.getOrNull()
                if (closed || pending.remove(slot) == null) {
                    image?.recycle()
                    return@runOnUiThread
                }
                if (image != null) cache.put(slot, image)
                for (i in 0 until grid.childCount) {
                    val cell = grid.getChildAt(i).tag as? Cell ?: continue
                    if (cell.slot == slot) cell.picture.bitmap = image
                }
            }
        }
    }

    private fun back() {
        if (closed) return
        close()
        onReturn?.invoke()
    }

    override fun close() {
        if (closed) return
        closed = true
        rangeSheet?.dismiss()
        dialog.dismiss()
        pending.values.forEach { it.cancel(false) }
        pending.clear()
        cache.evictAll()
        onClose()
    }
}
