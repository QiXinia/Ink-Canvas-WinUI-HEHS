package hehs.inkcanvas.qiqi

import android.content.Context
import android.view.View
import android.view.ViewGroup

/** Reflow existing controls when the sheet is resized. Editors and sliders keep focus and values. */
internal class InkGrid @JvmOverloads constructor(
    context: Context,
    private val maxColumns: Int = 2,
    private val minCellDp: Int = 96,
    spacingDp: Int = 0,
    private val balance: Boolean = false,
    private val topAligned: Boolean = false
) : ViewGroup(context) {
    private val gap = context.dp(spacingDp)
    private var columns = 1
    private var rowHeights = IntArray(0)

    override fun onViewAdded(child: View) {
        super.onViewAdded(child)
        // A narrow window can use one row per child. Resizing never needs a fresh array.
        if (childCount > rowHeights.size) rowHeights = IntArray(maxOf(childCount, rowHeights.size * 2, 4))
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val width = MeasureSpec.getSize(widthMeasureSpec)
        val inner = (width - paddingLeft - paddingRight).coerceAtLeast(0)
        columns = ((inner + gap) / (context.dp(minCellDp) + gap)).coerceIn(1, maxColumns)
        val rows = (childCount + columns - 1) / columns
        if (balance && rows > 1) columns = (childCount + rows - 1) / rows
        rowHeights.fill(0, 0, rows)
        for (index in 0 until childCount) {
            val view = getChildAt(index)
            val column = index % columns
            val span = (inner + gap) * (column + 1) / columns - (inner + gap) * column / columns - gap
            view.measure(MeasureSpec.makeMeasureSpec(span.coerceAtLeast(0), MeasureSpec.EXACTLY),
                MeasureSpec.makeMeasureSpec(0, MeasureSpec.UNSPECIFIED))
            val row = index / columns
            rowHeights[row] = maxOf(rowHeights[row], view.measuredHeight)
        }
        var height = paddingTop + gap * (rows - 1).coerceAtLeast(0) + paddingBottom
        for (row in 0 until rows) height += rowHeights[row]
        setMeasuredDimension(width, resolveSize(height, heightMeasureSpec))
    }

    override fun onLayout(changed: Boolean, left: Int, top: Int, right: Int, bottom: Int) {
        val inner = width - paddingLeft - paddingRight
        var y = paddingTop
        for (index in 0 until childCount) {
            val view = getChildAt(index)
            val offset = (inner + gap) * (index % columns) / columns
            val x = if (layoutDirection == View.LAYOUT_DIRECTION_RTL) width - paddingRight - offset - view.measuredWidth
                else paddingLeft + offset
            val rowHeight = rowHeights[index / columns]
            val itemTop = if (topAligned) y else y + (rowHeight - view.measuredHeight) / 2
            view.layout(x, itemTop, x + view.measuredWidth, itemTop + view.measuredHeight)
            if ((index + 1) % columns == 0) y += rowHeight + gap
        }
    }
}
