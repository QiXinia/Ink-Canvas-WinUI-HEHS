package hehs.inkcanvas.qiqi

import android.content.Context
import hehs.inkcanvas.qiqi.board.InkTaper
import kotlin.math.roundToInt

/** Keep the document palette separate from the whiteboard and from protected document data. */
internal class PageInkTools(context: Context) {
    private val prefs = context.getSharedPreferences("reader-ink-tools", Context.MODE_PRIVATE)
    var penColor = prefs.getInt("pen-color", 0xffd13438.toInt())
    var markerColor = prefs.getInt("marker-color", 0xffffdf32.toInt())
    var penWidth = prefs.getInt("pen-width", 3).coerceIn(1, 120)
    var markerWidth = prefs.getInt("marker-width", 24).coerceIn(1, 120)
    var markerOpacity = prefs.getInt("marker-opacity", -1).takeIf { it in 1..100 }
    var penTaper = InkTaper.entries.firstOrNull { it.name == prefs.getString("pen-taper", null) }
    var ellipticalNib = if (prefs.contains("pen-ellipse")) prefs.getBoolean("pen-ellipse", false) else null
    var eraserWidth = prefs.getFloat("eraser-diameter-dp", Float.NaN)
        .takeIf { it.isFinite() }?.coerceIn(4f, 200f) ?: prefs.getInt("eraser-dp", 18).coerceIn(4, 160).toFloat()
    var wholeStroke = prefs.getBoolean("whole-stroke", true)
    var fingerDraw = if (prefs.contains("finger")) prefs.getBoolean("finger", true) else null
    var smartScript: Boolean
        get() = prefs.getBoolean("smart-script", false)
        set(value) { prefs.edit().putBoolean("smart-script", value).apply() }

    fun save() {
        prefs.edit().apply {
            putInt("pen-color", penColor)
            putInt("marker-color", markerColor)
            putInt("pen-width", penWidth)
            putInt("marker-width", markerWidth)
            markerOpacity?.let { putInt("marker-opacity", it) }
            penTaper?.let { putString("pen-taper", it.name) }
            ellipticalNib?.let { putBoolean("pen-ellipse", it) }
            putFloat("eraser-diameter-dp", eraserWidth)
            putInt("eraser-dp", eraserWidth.roundToInt().coerceIn(4, 160))
            putBoolean("whole-stroke", wholeStroke)
            fingerDraw?.let { putBoolean("finger", it) }
        }.apply()
    }
}
