package hehs.inkcanvas.qiqi.board

import android.view.MotionEvent
import android.view.View
import java.io.File
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class BoardSelectionRegionTest {
    @Test fun actualSelectionGeometryMatchesTheSharedWindowsFixture() {
        val fixture = generateSequence(File(".").absoluteFile) { it.parentFile }
            .map { File(it, "shared/mobile/selection-regions.json") }.first(File::isFile)
        val cases = JSONObject(fixture.readText()).getJSONArray("cases")
        val ink = InkPainter()
        for (i in 0 until cases.length()) {
            val case = cases.getJSONObject(i)
            val name = case.getString("name")
            val view = case.optJSONArray("view")?.let { checkNotNull(it.affine()) } ?: Affine.IDENTITY
            val region = BoardSelectionRegion(case.getJSONArray("lasso").positions(), view)
            val width = case.numeric("width", 1f)
            val style = InkStyle(width = width, taper = InkTaper.NONE)
            val element = when {
                case.has("rings") -> {
                    val values = case.getJSONArray("rings")
                    val contours = List(values.length()) { values.getJSONArray(it).positions() }
                    Stroke(contours.flatten().map { Sample(it, width = width) }, style, shape = true,
                        source = ShapeSource(newId(), "inkcanvas.shape", "", contours.map(List<Vec>::size)))
                }
                case.has("bounds") -> {
                    val rect = case.getJSONArray("bounds")
                    BoardObject(ObjectKind.IMAGE, Box(rect.number(0), rect.number(1), rect.number(2), rect.number(3)),
                        transform = checkNotNull(case.getJSONArray("matrix").affine()))
                }
                else -> Stroke(case.getJSONArray("points").positions().map { Sample(it, width = width) }, style)
            }
            assertEquals("$name valid", case.getBoolean("valid"), region.valid)
            assertEquals("$name full", case.getBoolean("full"), region.matches(element, full = true, ink))
            val partial = case.getBoolean("partial")
            assertEquals("$name partial", partial, region.matches(element, full = false, ink))
            val editor = BoardEngine()
            editor.load(BoardFile(main = Deck(listOf(BoardPage(listOf(element))))))
            editor.eraseRegion { region.matches(it, full = false, ink) }
            assertEquals("$name lasso erase", partial, editor.page.elements.isEmpty())
        }
    }

    @Test fun completeSelectionRequiresTheWholeGroupAndSkipsLockedOrInvisibleObjects() {
        val group = ShapeSource(newId(), "inkcanvas.shape", "")
        fun mark(x: Float, y: Float, shape: ShapeSource? = null, color: Int = 0xff102030.toInt()) =
            Stroke(listOf(Sample(Vec(x, y), width = 2f), Sample(Vec(x + 18f, y), width = 2f)),
                InkStyle(color = color, taper = InkTaper.NONE), shape = shape != null, source = shape)
        val first = mark(20f, 25f, group)
        val second = mark(112f, 66f, group)
        val regular = mark(28f, 60f)
        val hidden = mark(22f, 80f, color = 0x000000ff)
        val locked = BoardObject(ObjectKind.IMAGE, Box(17f, 19f, 70f, 79f), locked = true, order = 5L)
        val transparent = locked.copy(locked = false, opacity = 0f, id = newId(), order = 6L)
        val page = BoardPage(listOf(first, regular, hidden, second, locked, transparent))
        val board = BoardEngine().also { it.load(BoardFile(main = Deck(listOf(page)))) }
        val region = BoardSelectionRegion(Box(0f, 0f, 100f, 100f).corners(), Affine.IDENTITY)
        val ink = InkPainter()
        board.selectRegion(full = true) { region.matches(it, full = true, ink) }
        assertEquals(setOf(regular.id), board.selection)
        board.selectRegion(full = false) { region.matches(it, full = false, ink) }
        assertEquals(setOf(first.id, second.id, regular.id), board.selection)
        board.deleteSelection()
        assertEquals(listOf(hidden, locked, transparent), board.page.elements)
        board.undo()
        assertEquals(page.elements, board.page.elements)
        board.selectPoint(Vec(30f, 60f), 6f)
        assertEquals(setOf(regular.id), board.selection)
    }

    @Test fun rotatedSelectionKeepsItsHandlesAndUndoRestoresTheEarlierFrame() {
        val picture = BoardObject(ObjectKind.IMAGE, Box(25f, 45f, 175f, 120f))
        val text = BoardObject(ObjectKind.TEXT, Box(210f, 115f, 315f, 170f), text = "Selection")
        val page = BoardPage(elements = listOf(picture, text))
        val editor = BoardEngine().also { it.load(BoardFile(main = Deck(listOf(page)))) }
        editor.selectAll()
        val initial = checkNotNull(editor.selectionFrame)
        val transform = Affine.about(initial.bounds.center, Affine.rotate(.58f)).then(Affine.translate(Vec(50f, 30f)))
        editor.transformSelection(transform)
        val expected = initial.copy(transform = initial.transform.then(transform))
        assertEquals(expected, editor.selectionFrame)
        assertEquals(setOf(picture.id, text.id), editor.selection)
        editor.undo()
        assertEquals(initial, editor.selectionFrame)
        assertEquals(page.elements, editor.page.elements)
        editor.deselect()
        assertEquals(null, editor.selectionFrame)
        editor.redo()
        assertEquals(expected, editor.selectionFrame)
        editor.undo()
        editor.selectPoint(picture.rect.center, 8f)
        assertEquals(setOf(picture.id), editor.selection)
        editor.redo()
        assertEquals(setOf(picture.id, text.id), editor.selection)
        assertEquals(expected, editor.selectionFrame)
    }

    @Test fun closedTouchLassoSelectsItsRegionAndBackCancelsWithoutDroppingThePreviousSelection() {
        fun line(points: List<Vec>) = Stroke(points.map { Sample(it, width = 2f) }, InkStyle(taper = InkTaper.NONE))
        val inside = line(listOf(Vec(30f, 48f), Vec(75f, 48f)))
        val crossing = line(listOf(Vec(84f, 77f), Vec(151f, 77f)))
        val former = line(listOf(Vec(220f, 215f), Vec(260f, 215f)))
        val viewport = Vec(360f, 360f)
        val board = InkBoard(RuntimeEnvironment.getApplication())
        val spec = View.MeasureSpec.makeMeasureSpec(360, View.MeasureSpec.EXACTLY)
        board.measure(spec, spec)
        board.layout(0, 0, 360, 360)
        board.editor.load(BoardFile(main = Deck(listOf(BoardPage(listOf(inside, crossing, former), viewport = viewport)))))
        board.tool = InkTool.LASSO
        board.editor.selectPoint(Vec(240f, 215f), 6f)
        val loop = Box(10f, 10f, 100f, 100f).corners()
        var step = 0L
        fun touch(action: Int, point: Vec) {
            val pixel = board.worldToScreen(point)
            val event = MotionEvent.obtain(0L, step++ * 16, action, pixel.x, pixel.y, 0)
            try { assertTrue(board.onTouchEvent(event)) } finally { event.recycle() }
        }
        fun trace() {
            touch(MotionEvent.ACTION_DOWN, loop.first())
            for (point in loop.drop(1)) touch(MotionEvent.ACTION_MOVE, point)
        }
        trace()
        assertTrue(board.cancelSelectionGesture())
        assertEquals(setOf(former.id), board.editor.selection)
        trace()
        touch(MotionEvent.ACTION_UP, loop.first())
        assertEquals(setOf(inside.id), board.editor.selection)
        board.requireFullRegionSelection = false
        trace()
        touch(MotionEvent.ACTION_UP, loop.first())
        assertEquals(setOf(inside.id, crossing.id), board.editor.selection)
    }

    private fun JSONArray.positions() = List(length()) { i ->
        val row = getJSONArray(i)
        Vec(row.number(0), row.number(1))
    }
}
