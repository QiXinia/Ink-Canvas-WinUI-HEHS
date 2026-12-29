package hehs.inkcanvas.qiqi

import android.content.SharedPreferences
import hehs.inkcanvas.qiqi.board.InkToShapeOptions

internal fun SharedPreferences.inkToShapeOptions() = InkToShapeOptions(
    enabled = getBoolean("canvas.inkToShape", true),
    holdMillis = getInt("canvas.holdMilliseconds", 450).coerceIn(300, 1500).let { (it + 25) / 50 * 50 },
    roundShapes = getBoolean("canvas.recognizeRoundShapes", true),
    polygons = getBoolean("canvas.recognizePolygons", true),
    cube = getBoolean("canvas.recognizeCube", true),
    axes = getBoolean("canvas.recognizeAxes", true),
    autoAlign = getBoolean("canvas.autoAlign", false),
    angle = getInt("canvas.alignmentAngle", 5).coerceIn(1, 12),
)

/** Use the desktop canvas IDs for navigation targets, search and stored preferences. */
internal fun BoardMenus.shapeSettingsRows(): List<SettingsRow> = buildList {
    val hold = "settings.canvas.section.hold"
    val align = "settings.canvas.section.autoAlign"
    val prefs = host.preferences
    fun refresh() { board.inkToShape = prefs.inkToShapeOptions() }
    fun setting(key: String, id: String, group: String = hold, render: InkSheet.(String, String) -> Unit) {
        val title = "settings.canvas.$key.title"
        val value = "canvas.$id"
        add(SettingsRow(SettingsPage.CANVAS, title, value, tr(group), group) { render(tr(title), value) })
    }
    fun option(key: String, id: String) {
        setting(key, id) { title, value ->
            toggle(title, prefs.getBoolean(value, true)) { prefs.edit().putBoolean(value, it).apply(); refresh() }
        }
    }
    option("inkToShape", "inkToShape")
    setting("holdDelay", "holdMilliseconds") { title, value ->
        slider(title, board.inkToShape.holdMillis, 300..1500, step = 50) {
            prefs.edit().putInt(value, it).apply()
            refresh()
        }
    }
    option("roundShapes", "recognizeRoundShapes")
    option("polygons", "recognizePolygons")
    option("cube", "recognizeCube")
    option("axes", "recognizeAxes")
    setting("autoAlign", "autoAlign", align) { title, value ->
        toggle(title, board.inkToShape.autoAlign) { prefs.edit().putBoolean(value, it).apply(); refresh() }
        text(tr("settings.canvas.autoAlign.note")).textSize = 12f
    }
    setting("alignAngle", "alignmentAngle", align) { title, value ->
        slider(title, board.inkToShape.angle, 1..12) {
            prefs.edit().putInt(value, it).apply()
            refresh()
        }
    }
}
