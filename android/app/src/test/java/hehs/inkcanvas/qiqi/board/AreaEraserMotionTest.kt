package hehs.inkcanvas.qiqi.board

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.view.InputDevice
import android.view.MotionEvent
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File
import kotlin.math.roundToInt

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [29, 35], qualifiers = "w420dp-h300dp-land-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class AreaEraserMotionTest {
    @Test fun matchesDesktopAndHarmonyAtEverySampleAndDensity() {
        val fixture = generateSequence(File(".").absoluteFile) { it.parentFile }
            .map { File(it, "shared/mobile/eraser-speed.json") }.first(File::isFile)
        val root = JSONObject(fixture.readText())
        assertEquals(1, root.getInt("version"))
        val cases = root.getJSONArray("cases")
        assertTrue(cases.length() >= 5)
        for (i in 0 until cases.length()) {
            val path = cases.getJSONObject(i)
            val samples = path.getJSONArray("samples")
            for (density in listOf(1f, 1.5f, 2.75f)) {
                fun point(at: Int) = samples.getJSONArray(at).let {
                    Vec(it.getDouble(1).toFloat() * density, it.getDouble(2).toFloat() * density)
                }
                val motion = AreaEraserMotion(path.getDouble("baseRadius").toFloat(), density,
                    point(0), samples.getJSONArray(0).getLong(0))
                for (j in 0 until samples.length()) {
                    val sample = samples.getJSONArray(j)
                    motion.update(point(j), sample.getLong(0))
                    assertEquals(path.getString("name") + " @ $density #$j", sample.getDouble(3), motion.radius.toDouble(), .001)
                }
                val last = motion.radius
                motion.update(Vec(Float.NaN, 20f), 9999L)
                motion.update(Vec(0f, 20f), 1L)
                assertEquals(last, motion.radius, 0f)
            }
        }
    }

    private val line = Stroke(listOf(Sample(Vec(250f, 151f), width = 2f), Sample(Vec(260f, 151f), width = 2f)),
        InkStyle(color = 0xffb34a22.toInt(), width = 2f, taper = InkTaper.NONE))

    private fun board() = InkBoard(RuntimeEnvironment.getApplication()).apply {
        layout(0, 0, 420, 300)
        editor.load(BoardFile(main = Deck(listOf(BoardPage(listOf(line), viewport = Vec(420f, 300f))))))
        tool = InkTool.ERASER
        eraseWholeStroke = false
        eraserWidth = 40f
    }

    private fun send(board: InkBoard, action: Int, x: Float, time: Long, tail: Boolean = false, batch: Boolean = false) {
        val properties = MotionEvent.PointerProperties().apply {
            id = 0
            toolType = if (tail) MotionEvent.TOOL_TYPE_ERASER else MotionEvent.TOOL_TYPE_FINGER
        }
        val point = MotionEvent.PointerCoords().apply { this.x = x; y = 125f; pressure = .5f }
        val event = MotionEvent.obtain(100, time, action, 1, arrayOf(properties), arrayOf(point), 0, 0, 1f, 1f,
            -1, 0, if (tail) InputDevice.SOURCE_STYLUS else InputDevice.SOURCE_TOUCHSCREEN, 0)
        if (batch) for (i in 2..6) event.addBatch(100L + 16L * i, 20f + 50f * i, 125f, .5f, 0f, 0)
        try { assertTrue(board.onTouchEvent(event)) } finally { event.recycle() }
    }

    private fun sweep(board: InkBoard, tail: Boolean = false, batch: Boolean = false) {
        send(board, MotionEvent.ACTION_DOWN, 20f, 100, tail)
        if (batch) send(board, MotionEvent.ACTION_MOVE, 70f, 116, tail, true)
        else for (i in 1..6) send(board, MotionEvent.ACTION_MOVE, 20f + 50f * i, 100L + 16L * i, tail)
    }

    @Test fun onlyTheEnabledAreaEraserReachesAnOffsetStrokeAndUndoIsAtomic() {
        for (variant in listOf("off", "whole", "tail", "area", "history")) {
            val board = board()
            board.speedEraser = variant != "off"
            board.eraseWholeStroke = variant == "whole"
            val tail = variant == "tail"
            sweep(board, tail, batch = variant == "history")
            assertEquals(listOf(line), board.editor.page.elements)
            send(board, MotionEvent.ACTION_UP, 320f, 204, tail)
            if (variant == "area" || variant == "history") {
                assertTrue(variant, board.editor.page.elements.isEmpty())
                assertTrue(board.canUndo)
                board.undo()
                assertFalse(board.canUndo)
            } else assertFalse(variant, board.canUndo)
            assertEquals(variant, listOf(line), board.editor.page.elements)
        }
    }

    @Test fun cursorFollowsTheSweepAndCancelResetsItWithoutAnEdit() {
        val board = board().apply { speedEraser = true }
        fun assertCursor(x: Int, expectedRadius: Float) {
            val surface = Bitmap.createBitmap(board.width, board.height, Bitmap.Config.ARGB_8888)
            try {
                board.draw(Canvas(surface))
                val edge = (1..60).lastOrNull { y ->
                    val color = surface.getPixel(x, 125 - y)
                    Color.blue(color) - Color.red(color) > 65
                }
                assertNotNull("Eraser outline", edge)
                assertEquals(expectedRadius.roundToInt().toFloat(), edge!!.toFloat(), 2f)
            } finally { surface.recycle() }
        }
        sweep(board)
        val motion = AreaEraserMotion(20f, 1f, Vec(20f, 125f), 100)
        for (i in 1..6) motion.update(Vec(20f + 50f * i, 125f), 100L + 16L * i)
        assertTrue(motion.radius > 28f)
        assertCursor(320, motion.radius)
        send(board, MotionEvent.ACTION_CANCEL, 320f, 204)
        assertFalse(board.canUndo)
        assertEquals(listOf(line), board.editor.page.elements)
        send(board, MotionEvent.ACTION_DOWN, 90f, 350)
        assertCursor(90, 20f)
        send(board, MotionEvent.ACTION_CANCEL, 90f, 360)
    }
}
