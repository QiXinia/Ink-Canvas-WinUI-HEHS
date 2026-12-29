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
@Config(sdk = [29, 35], qualifiers = "mdpi")
class BoardPalmInputTest {
    private val hardware = TouchScreenProfile("test-touch", 0, 720, 1280, 160)
    private val profile = PalmCalibration(hardware, 24f)
    private val ink = stroke(Vec(25f, 85f), Vec(250f, 85f))
    private val otherLayer = stroke(Vec(25f, 99f), Vec(250f, 99f), layer = 1)
    private val backdrop = BoardObject(ObjectKind.TEXT, Box(80f, 65f, 134f, 102f), locked = true, text = "Locked")
    private val elements = listOf(ink, otherLayer, backdrop)

    private fun stroke(a: Vec, b: Vec, layer: Int = 0) = Stroke(listOf(a, b).map { Sample(it, width = 4f) },
        InkStyle(width = 4f, taper = InkTaper.NONE), layer = layer)

    private fun board() = InkBoard(RuntimeEnvironment.getApplication()).apply {
        layout(0, 0, 360, 260)
        editor.load(BoardFile(main = Deck(listOf(BoardPage(elements, layers = 2, viewport = Vec(360f, 260f))))))
        tool = InkTool.PEN
    }

    private fun dispatcher(board: InkBoard, validHardware: Boolean = true) =
        BoardInput(board, board.editor, BoardRenderer()) { event, _, index, _ ->
            if (!validHardware || event.pen(index)) null
            else TouchContact(hardware, event.getTouchMajor(index), event.getTouchMinor(index))
        }

    @Test fun fingerAndUncalibratedOrUnavailableHardwareKeepNormalWriting() {
        for ((options, supported) in listOf(BoardPalmOptions() to true,
            BoardPalmOptions(mode = BoardPalmMode.CALIBRATED_ERASE, calibration = profile) to false,
            BoardPalmOptions(mode = BoardPalmMode.CALIBRATED_ERASE) to true)) {
            val board = board().apply { palmOptions = options }
            val input = dispatcher(board, supported)
            sequence(board, input, 36f)
            assertEquals(elements, board.editor.page.elements.dropLast(1))
            assertTrue(board.editor.page.elements.last() is Stroke)
        }
        val board = board().apply { palmOptions = BoardPalmOptions(mode = BoardPalmMode.CALIBRATED_ERASE, calibration = profile) }
        val input = dispatcher(board)
        sequence(board, input, 12f)
        assertEquals(elements, board.editor.page.elements.dropLast(1))
    }

    @Test fun calibratedPalmOnlyPublishesAreaEraseOnReleaseAndOneUndoRestoresThePage() {
        val board = board().apply {
            palmOptions = BoardPalmOptions(mode = BoardPalmMode.CALIBRATED_ERASE, calibration = profile)
            eraseWholeStroke = true
        }
        val input = dispatcher(board)
        val before = board.revision
        sequence(board, input, 36f, release = false)
        assertEquals(elements, board.editor.page.elements)
        assertEquals(before, board.revision)
        send(board, input, MotionEvent.ACTION_UP, 215L, listOf(finger(120f, 85f, 0f)))
        val after = board.editor.page.elements
        assertTrue(after.size > 2)
        assertTrue(otherLayer in after && backdrop in after && ink !in after)
        assertTrue(after.filterIsInstance<Stroke>().filter { it.layer == 0 }.all {
            it.samples.last().pos.x < 120f || it.samples.first().pos.x > 120f
        })
        board.undo()
        assertEquals(elements, board.editor.page.elements)
        assertFalse(board.canUndo)
        board.redo()
        assertEquals(after, board.editor.page.elements)
    }

    @Test fun canceledRejectedAndRestingPalmsDoNotEraseOrRecordHistory() {
        for (mode in listOf(BoardPalmMode.CALIBRATED_ERASE, BoardPalmMode.REJECT)) {
            val board = board().apply { palmOptions = BoardPalmOptions(mode = mode, calibration = profile) }
            val input = dispatcher(board)
            sequence(board, input, 36f, release = false)
            send(board, input, MotionEvent.ACTION_CANCEL, 230L, listOf(finger(120f, 85f, 36f)))
            send(board, input, MotionEvent.ACTION_UP, 235L, listOf(finger(120f, 85f, 0f)))
            send(board, input, MotionEvent.ACTION_DOWN, 250L, listOf(finger(110f, 85f, 36f)))
            send(board, input, MotionEvent.ACTION_MOVE, 350L, listOf(finger(111f, 85f, 36f)))
            send(board, input, MotionEvent.ACTION_MOVE, 400L, listOf(finger(110f, 85f, 36f)))
            send(board, input, MotionEvent.ACTION_UP, 430L, listOf(finger(110f, 85f, 0f)))
            assertEquals(elements, board.editor.page.elements)
            assertFalse(board.canUndo)
        }
    }

    @Test fun stylusPriorityRollsBackAnUncommittedFingerPanAndDoesNotAdoptAStaleFinger() {
        val board = board().apply { fingerDraw = false }
        val input = dispatcher(board)
        val initial = board.editor.page.view
        val physicalPenCoordinates = board.worldToScreen
        send(board, input, MotionEvent.ACTION_DOWN, 100L, listOf(finger(55f, 60f)))
        send(board, input, MotionEvent.ACTION_MOVE, 135L, listOf(finger(100f, 60f)))
        assertNotEquals(initial, board.editor.page.view)
        val pen = Pointer(2, Vec(140f, 120f), MotionEvent.TOOL_TYPE_STYLUS)
        send(board, input, secondary(MotionEvent.ACTION_POINTER_DOWN), 145L, listOf(finger(100f, 60f), pen),
            transform = physicalPenCoordinates)
        assertEquals(initial, board.editor.page.view)
        val moved = pen.copy(pos = Vec(210f, 120f))
        send(board, input, MotionEvent.ACTION_MOVE, 165L, listOf(finger(130f, 60f), moved))
        send(board, input, secondary(MotionEvent.ACTION_POINTER_UP), 185L, listOf(finger(134f, 60f), moved))
        send(board, input, MotionEvent.ACTION_MOVE, 195L, listOf(finger(150f, 60f)))
        send(board, input, MotionEvent.ACTION_UP, 215L, listOf(finger(152f, 60f)))
        assertEquals(initial, board.editor.page.view)
        assertEquals(elements, board.editor.page.elements.dropLast(1))
        val drawn = board.editor.page.elements.last() as Stroke
        assertTrue(drawn.samples.first().pos.distance(pen.pos) < .01f)
        assertTrue(drawn.samples.last().pos.distance(moved.pos) < .01f)
    }

    @Test fun disablingPenPriorityLeavesTheFirstPointerInControl() {
        val board = board().apply { palmOptions = BoardPalmOptions(penPriority = false) }
        val input = dispatcher(board)
        val first = finger(50f, 52f)
        val pen = Pointer(2, Vec(150f, 155f), MotionEvent.TOOL_TYPE_STYLUS)
        send(board, input, MotionEvent.ACTION_DOWN, 100L, listOf(first))
        send(board, input, secondary(MotionEvent.ACTION_POINTER_DOWN), 120L, listOf(first, pen))
        val moved = finger(90f, 60f)
        send(board, input, MotionEvent.ACTION_MOVE, 150L, listOf(moved, pen))
        send(board, input, secondary(MotionEvent.ACTION_POINTER_UP), 180L, listOf(moved, pen))
        send(board, input, MotionEvent.ACTION_UP, 210L, listOf(moved))
        val result = board.editor.page.elements.last() as Stroke
        assertTrue(result.samples.first().pos.distance(first.pos) < .01f)
        assertTrue(result.samples.last().pos.distance(moved.pos) < .01f)
    }

    private fun sequence(board: InkBoard, input: BoardInput, width: Float, release: Boolean = true) {
        send(board, input, MotionEvent.ACTION_DOWN, 100L, listOf(finger(95f, 85f, width)))
        send(board, input, MotionEvent.ACTION_MOVE, 135L, listOf(finger(102f, 85f, width)))
        send(board, input, MotionEvent.ACTION_MOVE, 185L, listOf(finger(120f, 85f, width)))
        if (release) send(board, input, MotionEvent.ACTION_UP, 215L, listOf(finger(120f, 85f, 0f)))
    }

    private data class Pointer(val id: Int, val pos: Vec, val kind: Int, val width: Float = 12f)
    private fun finger(x: Float, y: Float, width: Float = 12f) = Pointer(1, Vec(x, y), MotionEvent.TOOL_TYPE_FINGER, width)
    private fun secondary(action: Int) = action or (1 shl MotionEvent.ACTION_POINTER_INDEX_SHIFT)

    private fun send(board: InkBoard, input: BoardInput, action: Int, time: Long, pointers: List<Pointer>,
                     transform: Affine = board.worldToScreen) {
        val properties = pointers.map { p -> MotionEvent.PointerProperties().apply { id = p.id; toolType = p.kind } }.toTypedArray()
        val coords = pointers.map { p ->
            val pixel = transform(p.pos)
            MotionEvent.PointerCoords().apply { x = pixel.x; y = pixel.y; pressure = .5f; touchMajor = p.width; touchMinor = p.width * .7f }
        }.toTypedArray()
        val event = MotionEvent.obtain(100L, time, action, pointers.size, properties, coords, 0, 0, 1f, 1f,
            -1, 0, InputDevice.SOURCE_TOUCHSCREEN, 0)
        try { assertTrue(input.touch(event)) } finally { event.recycle() }
    }
}
