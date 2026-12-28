package hehs.inkcanvas.qiqi

import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.ImageView
import hehs.inkcanvas.qiqi.board.BoardBackground
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.BoardRenderer
import hehs.inkcanvas.qiqi.board.Vec

/** Small paper samples use the same grid, axes and background colors as the actual board. */
internal fun BoardMenus.paperChoices(sheet: InkSheet) {
    val papers = mapOf(
        BoardBackground.WHITE to "board.canvas.whiteboard", BoardBackground.BLACK to "board.canvas.blackboard",
        BoardBackground.GREEN to "board.canvas.greenBoard", BoardBackground.CREAM to "board.canvas.creamPaper",
        BoardBackground.GRID to "board.canvas.gridPaper", BoardBackground.DOTS to "modules.infinite.paper.dotted",
        BoardBackground.RULED to "board.canvas.linedPaper", BoardBackground.COORDINATE to "board.canvas.coordinatePaper"
    )
    val grid = InkGrid(host, 4, minCellDp = 74, spacingDp = 6, balance = true)
    val sample = Vec(120f, 66f)
    val painter = BoardRenderer()
    for ((paper, key) in papers) {
        val name = tr(key)
        val current = board.backgroundStyle == paper
        val page = BoardPage(paper = paper, viewport = sample, spacing = 14f)
        val image = painter.render(page, sample, 120, 66, includeInk = false)
        grid.addView(ui.row(true).apply {
            isSelected = current
            isFocusable = true
            contentDescription = name
            tooltipText = name
            background = ui.clickable(if (current) ui.highlight else ui.card, 8, if (current) ui.accent else null)
            setPadding(host.dp(6), host.dp(6), host.dp(6), host.dp(5))
            addView(ImageView(host).apply {
                importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
                scaleType = ImageView.ScaleType.CENTER_CROP
                background = ui.round(ui.surface, 4)
                foreground = ui.round(android.graphics.Color.TRANSPARENT, 4, ui.border)
                clipToOutline = true
                setImageBitmap(image)
            }, MATCH_PARENT, host.dp(42))
            addView(ui.label(name, 13f, if (current) ui.accent else ui.text, current).apply {
                gravity = Gravity.CENTER
                maxLines = 2
                ellipsize = TextUtils.TruncateAt.END
                setPadding(0, host.dp(5), 0, 0)
                importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
            }, MATCH_PARENT, WRAP_CONTENT)
            setOnClickListener {
                board.backgroundStyle = paper
                sheet.dismiss()
            }
        })
    }
    painter.clear()
    sheet.add(grid)
}
