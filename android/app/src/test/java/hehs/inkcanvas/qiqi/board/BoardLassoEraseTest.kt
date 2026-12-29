package hehs.inkcanvas.qiqi.board

import android.view.InputDevice
import android.view.MotionEvent
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "mdpi")
class BoardLassoEraseTest {
    private val loop = Box(25f, 34f, 112f, 112f).corners()
    private var time = 100L

    @Test fun sparseCrossingsRemoveTheWholeShapeAndEditableObjectsWithOneUndo() {
        val group = ShapeSource(newId(), "inkcanvas.shape", "")
        val first = mark(Vec(5f, 62f), Vec(145f, 62f), group = group, order = 6L)
        val otherContour = mark(Vec(140f, 100f), Vec(210f, 100f), group = group, order = 8L)
        val otherLayer = mark(Vec(41f, 71f), Vec(74f, 71f), layer = 1, order = 4L)
        val hidden = mark(Vec(40f, 84f), Vec(100f, 84f), color = 0x000000ff, order = 3L)
        val outside = mark(Vec(152f, 136f), Vec(186f, 136f), order = 12L)
        val locked = BoardObject(ObjectKind.IMAGE, Box(0f, 0f, 360f, 260f), locked = true, order = 0L)
        val objectHit = BoardObject(ObjectKind.TEXT, Box(78f, 77f, 145f, 123f), text = "QA", order = 5L)
        val original = BoardPage(listOf(locked, hidden, otherLayer, objectHit, first, otherContour, outside), layers = 2)
        val board = board(original)
        board.zoomBy(1.2f)
        val revision = board.revision
        trace(board)
        assertEquals(revision, board.revision)
        assertEquals(original.elements, board.editor.page.elements)
        send(board, MotionEvent.ACTION_UP, loop.first())
        assertEquals(listOf(locked, hidden, otherLayer, outside), board.editor.page.elements)
        assertTrue(board.canUndo)
        board.undo()
        assertEquals(original.elements, board.editor.page.elements)
        assertFalse(board.canUndo)
        board.redo()
        assertEquals(listOf(locked, hidden, otherLayer, outside), board.editor.page.elements)
    }

    @Test fun tapsStraightSwipesCancellationSecondTouchAndPageChangesDoNotErase() {
        val line = mark(Vec(60f, 45f), Vec(100f, 90f))
        val original = BoardPage(listOf(line))
        val board = board(original, original.copy(elements = listOf(line.copy(id = newId()))))
        trace(board)
        assertTrue(board.cancelSelectionGesture())
        send(board, MotionEvent.ACTION_UP, loop.first())
        trace(board)
        send(board, MotionEvent.ACTION_CANCEL, loop.first())
        send(board, MotionEvent.ACTION_DOWN, Vec(35f, 35f))
        send(board, MotionEvent.ACTION_MOVE, Vec(75f, 75f))
        send(board, MotionEvent.ACTION_UP, Vec(115f, 115f))
        send(board, MotionEvent.ACTION_DOWN, line.samples[0].pos)
        send(board, MotionEvent.ACTION_UP, line.samples[0].pos)
        trace(board)
        send(board, MotionEvent.ACTION_POINTER_DOWN or (1 shl MotionEvent.ACTION_POINTER_INDEX_SHIFT),
            loop.last(), other = Vec(140f, 160f))
        send(board, MotionEvent.ACTION_POINTER_UP or (1 shl MotionEvent.ACTION_POINTER_INDEX_SHIFT),
            loop.last(), other = Vec(140f, 160f))
        send(board, MotionEvent.ACTION_UP, loop.first())
        assertEquals(original.elements, board.editor.page.elements)
        assertFalse(board.canUndo)
        trace(board)
        board.goToPage(1)
        send(board, MotionEvent.ACTION_UP, loop.first())
        assertEquals(1, board.editor.page.elements.size)
        board.goToPage(0)
        assertEquals(original.elements, board.editor.page.elements)
    }

    @Test fun penTailAndBarrelButtonKeepTheOrdinaryEraserWhileLassoIsArmed() {
        val first = mark(Vec(43f, 62f), Vec(88f, 62f))
        val second = mark(Vec(43f, 92f), Vec(88f, 92f))
        val board = board(BoardPage(listOf(first, second)))
        board.eraserWidth = 6f
        board.eraseWholeStroke = true
        send(board, MotionEvent.ACTION_DOWN, Vec(60f, 62f), tool = MotionEvent.TOOL_TYPE_ERASER)
        send(board, MotionEvent.ACTION_UP, Vec(60f, 62f), tool = MotionEvent.TOOL_TYPE_ERASER)
        assertEquals(listOf(second), board.editor.page.elements)
        send(board, MotionEvent.ACTION_DOWN, Vec(60f, 92f), tool = MotionEvent.TOOL_TYPE_STYLUS,
            buttons = MotionEvent.BUTTON_STYLUS_PRIMARY)
        send(board, MotionEvent.ACTION_UP, Vec(60f, 92f), tool = MotionEvent.TOOL_TYPE_STYLUS,
            buttons = MotionEvent.BUTTON_STYLUS_PRIMARY)
        assertTrue(board.editor.page.elements.isEmpty())
        assertTrue(board.eraseLasso)
    }

    private fun mark(a: Vec, b: Vec, group: ShapeSource? = null, order: Long? = null,
                     layer: Int = 0, color: Int = 0xff192840.toInt()) =
        Stroke(listOf(Sample(a, width = 3f), Sample(b, width = 3f)),
            InkStyle(color = color, taper = InkTaper.NONE), source = group, shape = group != null,
            layer = layer, order = order)

    private fun board(vararg pages: BoardPage) = InkBoard(RuntimeEnvironment.getApplication()).apply {
        layout(0, 0, 360, 260)
        editor.load(BoardFile(main = Deck(pages.map { it.copy(viewport = Vec(360f, 260f)) })))
        tool = InkTool.ERASER
        eraseLasso = true
    }

    private fun trace(board: InkBoard) {
        send(board, MotionEvent.ACTION_DOWN, loop.first())
        for (point in loop.drop(1)) send(board, MotionEvent.ACTION_MOVE, point)
    }

    private fun send(board: InkBoard, action: Int, point: Vec, other: Vec? = null,
                     tool: Int = MotionEvent.TOOL_TYPE_FINGER, buttons: Int = 0) {
        val points = listOfNotNull(point, other)
        val props = Array(points.size) { index -> MotionEvent.PointerProperties().apply { id = index; toolType = tool } }
        val coords = Array(points.size) { index ->
            val pixel = board.worldToScreen(points[index])
            MotionEvent.PointerCoords().apply { x = pixel.x; y = pixel.y; pressure = .5f; size = .1f }
        }
        val source = if (tool == MotionEvent.TOOL_TYPE_FINGER) InputDevice.SOURCE_TOUCHSCREEN else InputDevice.SOURCE_STYLUS
        val event = MotionEvent.obtain(100L, time, action, props.size, props, coords, 0, buttons, 1f, 1f, -1, 0, source, 0)
        time += 20
        try { assertTrue(board.onTouchEvent(event)) } finally { event.recycle() }
    }
}
