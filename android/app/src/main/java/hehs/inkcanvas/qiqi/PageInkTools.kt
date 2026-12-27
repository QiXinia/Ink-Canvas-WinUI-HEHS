package hehs.inkcanvas.qiqi

import android.content.Context

/** Keep the document palette separate from the whiteboard and from protected document data. */
internal class PageInkTools(context: Context) {
    private val prefs = context.getSharedPreferences("reader-ink-tools", Context.MODE_PRIVATE)
    var penColor = prefs.getInt("pen-color", 0xffd13438.toInt())
    var markerColor = prefs.getInt("marker-color", 0xffffdf32.toInt())
    var penWidth = prefs.getInt("pen-width", 3).coerceIn(1, 120)
    var markerWidth = prefs.getInt("marker-width", 24).coerceIn(1, 120)
    var markerOpacity = prefs.getInt("marker-opacity", -1).takeIf { it in 1..100 }
    var eraserWidth = prefs.getInt("eraser-dp", 18).coerceIn(4, 160)
    var wholeStroke = prefs.getBoolean("whole-stroke", true)
    var fingerDraw = if (prefs.contains("finger")) prefs.getBoolean("finger", true) else null

    fun save() {
        prefs.edit().apply {
            putInt("pen-color", penColor)
            putInt("marker-color", markerColor)
            putInt("pen-width", penWidth)
            putInt("marker-width", markerWidth)
            markerOpacity?.let { putInt("marker-opacity", it) }
            putInt("eraser-dp", eraserWidth)
            putBoolean("whole-stroke", wholeStroke)
            fingerDraw?.let { putBoolean("finger", it) }
        }.apply()
    }
}
