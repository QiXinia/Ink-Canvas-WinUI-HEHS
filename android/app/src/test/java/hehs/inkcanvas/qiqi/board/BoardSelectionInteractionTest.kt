package hehs.inkcanvas.qiqi.board

import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.Looper
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import hehs.inkcanvas.qiqi.MainActivity
import java.io.File
import java.time.Duration
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [29, 35], qualifiers = "mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class BoardSelectionInteractionTest {
    private fun JSONArray.points() = List(length()) { index ->
        val xy = getJSONArray(index)
        Vec(xy.getDouble(0).toFloat(), xy.getDouble(1).toFloat())
    }

    private fun line(id: String, coordinates: List<Vec>, order: Int = 0, layer: Int = 0, group: ShapeSource? = null) =
        Stroke(coordinates.map { Sample(it, width = 2f) }, InkStyle(width = 2f, taper = InkTaper.NONE),
            shape = group != null, source = group, layer = layer, order = order.toLong(), id = id)

    private fun load(board: InkBoard, page: BoardPage) {
        board.editor.load(BoardFile(main = Deck(listOf(page))))
        val size = View.MeasureSpec.makeMeasureSpec(360, View.MeasureSpec.EXACTLY)
        board.measure(size, size)
        board.layout(0, 0, 360, 360)
        board.requireFullRegionSelection = false
    }

    private fun touch(board: InkBoard, path: List<Vec>, metaState: Int = 0, cancel: Boolean = false) {
        var time = 100L
        fun send(action: Int, at: Vec) {
            val point = board.worldToScreen(at)
            val event = MotionEvent.obtain(100L, time, action, point.x, point.y, metaState)
            time += 16L
            try { assertTrue(board.onTouchEvent(event)) } finally { event.recycle() }
        }
        send(MotionEvent.ACTION_DOWN, path.first())
        for (point in path.drop(1)) send(MotionEvent.ACTION_MOVE, point)
        send(if (cancel) MotionEvent.ACTION_CANCEL else MotionEvent.ACTION_UP, path.last())
    }

    @Test fun nativeContactsMatchEverySharedSelectionInteraction() {
        val fixture = generateSequence(File(".").absoluteFile) { it.parentFile }
            .map { File(it, "shared/mobile/selection-interactions.json") }.first(File::isFile)
        val data = JSONObject(fixture.readText())
        val source = data.getJSONArray("strokes")
        val groups = mutableMapOf<String, ShapeSource>()
        val strokes = List(source.length()) { index ->
            val item = source.getJSONObject(index)
            val group = item.optString("group").takeIf(String::isNotBlank)?.let { id ->
                groups.getOrPut(id) { ShapeSource(newId(), "inkcanvas.shape", "") }
            }
            line(item.getString("id"), item.getJSONArray("points").points(), index, item.optInt("layer"), group)
        }
        val page = BoardPage(strokes, layers = 2, viewport = Vec(360f, 360f))
        val cases = data.getJSONArray("cases")
        for (i in 0 until cases.length()) {
            val case = cases.getJSONObject(i)
            val board = InkBoard(RuntimeEnvironment.getApplication())
            load(board, page)
            board.tool = if (case.optBoolean("lasso")) InkTool.LASSO else InkTool.SELECT
            val steps = case.getJSONArray("steps")
            for (index in 0 until steps.length()) {
                val step = steps.getJSONObject(index)
                if (step.has("multi")) board.multiSelect = step.getBoolean("multi")
                step.optJSONArray("path")?.let { points ->
                    val shift = if (step.optBoolean("shift")) KeyEvent.META_SHIFT_ON else 0
                    val control = if (step.optBoolean("control")) KeyEvent.META_CTRL_ON else 0
                    touch(board, points.points(), shift or control, step.optBoolean("cancel"))
                }
                val expectation = step.getJSONArray("expect")
                val expected = List(expectation.length(), expectation::getString).toSet()
                val label = "${case.getString("name")} step ${index + 1}"
                assertEquals(label, expected, board.editor.selection)
                assertEquals(label, step.getBoolean("mode"), board.multiSelect)
                assertEquals(label, strokes, board.editor.page.elements)
                assertFalse(label, board.canUndo)
            }
        }
    }

    @Test fun normalDragMovesASingleSelectionWhileBackExitsMultiSelectBeforeDeselecting() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            val board = host.board
            val mark = line("selected", listOf(Vec(35f, 130f), Vec(200f, 130f)))
            load(board, BoardPage(listOf(mark), viewport = Vec(360f, 360f)))
            board.tool = InkTool.SELECT
            val middle = Vec(116f, 130f)
            touch(board, listOf(middle))
            touch(board, listOf(middle, middle + Vec(20f, 28f)))
            assertEquals(Vec(55f, 158f), (board.editor.page.elements.single() as Stroke).samples.first().pos)
            board.undo()
            assertEquals(listOf(mark), board.editor.page.elements)
            assertEquals(setOf(mark.id), board.editor.selection)
            board.multiSelect = true
            shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(120))
            host.back()
            assertFalse(board.multiSelect)
            assertEquals(setOf(mark.id), board.editor.selection)
            host.back()
            assertFalse(board.hasSelection)
        } finally {
            controller.pause().stop().destroy()
        }
    }

    @Test fun multiSelectTintIsVisibleOnlyInTheInteractiveCanvas() {
        val board = InkBoard(RuntimeEnvironment.getApplication())
        val stroke = line("selected", listOf(Vec(36f, 130f), Vec(160f, 130f)))
        val other = line("other", listOf(Vec(190f, 220f), Vec(303f, 220f)), order = 1)
        load(board, BoardPage(listOf(stroke, other), viewport = Vec(360f, 360f)))
        board.tool = InkTool.LASSO
        touch(board, listOf(Vec(98f, 130f)))
        fun render() = Bitmap.createBitmap(360, 360, Bitmap.Config.ARGB_8888).also { board.draw(Canvas(it)) }
        val plain = render()
        val output = board.exportPageBitmap(0)
        board.multiSelect = true
        val active = render()
        val exported = board.exportPageBitmap(0)
        try {
            assertNotEquals(plain.getPixel(98, 130), active.getPixel(98, 130))
            assertEquals(plain.getPixel(224, 220), active.getPixel(224, 220))
            assertTrue(output.sameAs(exported))
            assertEquals(listOf(stroke, other), board.editor.page.elements)
            assertFalse(board.canUndo)
        } finally {
            for (image in listOf(plain, active, output, exported)) image.recycle()
        }
    }
}
