package hehs.inkcanvas.qiqi.board

import android.os.SystemClock
import android.view.InputDevice
import android.view.MotionEvent
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.File
import org.json.JSONArray
import org.json.JSONObject

/** Sends stylus packets to the normal Android input handler without opening hardware or document storage. */
internal fun proveWritingPipeline(board: InkBoard, output: File) {
    val viewport = Vec(board.width / board.density, board.height / board.density)
    board.editor.load(BoardFile(Deck(listOf(BoardPage(viewport = viewport)))))
    board.backgroundStyle = BoardBackground.BLACK
    board.inkColor = -1
    board.penWidth = 8f
    board.penTaper = InkTaper.NONE
    val properties = arrayOf(MotionEvent.PointerProperties().apply { id = 0; toolType = MotionEvent.TOOL_TYPE_STYLUS })
    val calibration = PressureCalibration(.08f, .88f, 1.2f)
    val summary = JSONArray()

    fun draw(row: Int, options: InkWritingOptions) {
        board.writingOptions = options
        // Use past timestamps for these synthetic packets and play them through one native view.
        val start = SystemClock.uptimeMillis() - 144
        val y = viewport.y * (.09f + row * .10f)
        var endpoint = Vec(0f, 0f)
        var up = 0L
        for (i in 0..8) {
            val t = i / 8f
            val action = when (i) {
                0 -> MotionEvent.ACTION_DOWN
                8 -> MotionEvent.ACTION_UP
                else -> MotionEvent.ACTION_MOVE
            }
            val local = Vec(viewport.x * (.16f + .68f * t), y + if (i > 5) (i - 5) * viewport.y * .009f else 0f)
            endpoint = local
            val position = board.worldToScreen(local)
            val pointer = MotionEvent.PointerCoords().apply {
                x = position.x
                this.y = position.y
                pressure = .12f + .80f * t
                setAxisValue(MotionEvent.AXIS_TILT, .15f)
                setAxisValue(MotionEvent.AXIS_ORIENTATION, .4f)
            }
            val event = MotionEvent.obtain(start, start + 16 * i, action, 1, properties, arrayOf(pointer),
                0, 0, 1f, 1f, 0, 0, InputDevice.SOURCE_STYLUS, 0)
            val measured = System.nanoTime()
            try { check(board.dispatchTouchEvent(event)) } finally { event.recycle() }
            if (i == 8) up = System.nanoTime() - measured
        }
        val stroke = board.exportStrokes().last()
        check(stroke.style.writing == options && stroke.samples.all { it.hasPressure })
        check(stroke.samples.last().pos.distance(endpoint) < .1f)
        val range = stroke.samples.minOf(Sample::width)..stroke.samples.maxOf(Sample::width)
        check((range.endInclusive - range.start < .0001f) == (options.curve == PressureCurve.CONSTANT))
        check((stroke.samples.size == 9) == (options.path == StrokePathMode.SIMPLE))
        summary.put(JSONObject().put("curve", options.curve.name).put("path", options.path.name)
            .put("points", stroke.samples.size).put("maxWidth", range.endInclusive).put("minWidth", range.start)
            .put("fractionalTime", stroke.samples.any { it.subMillisecond != 0f }).put("upMs", up / 1_000_000.0))
    }

    for ((i, curve) in PressureCurve.entries.withIndex()) draw(i, InkWritingOptions(curve = curve, calibration = calibration))
    for ((i, path) in StrokePathMode.entries.withIndex()) {
        draw(PressureCurve.entries.size + i, InkWritingOptions(path = path))
    }
    val archive = ByteArrayOutputStream()
    board.snapshot().save(archive)
    val restored = BoardSnapshot.load(ByteArrayInputStream(archive.toByteArray())).document.deck.current
        .elements.filterIsInstance<Stroke>()
    check(restored == board.exportStrokes())
    check(board.smartScriptSettings.mode == SmartScriptMode.OFF)
    val report = JSONObject().put("densityDpi", board.resources.displayMetrics.densityDpi)
        .put("strokeData", summary).put("archiveVerified", true).put("smartScriptOff", true)
    File(output, "writing-pipeline.json").writeText(report.toString(2))
}
