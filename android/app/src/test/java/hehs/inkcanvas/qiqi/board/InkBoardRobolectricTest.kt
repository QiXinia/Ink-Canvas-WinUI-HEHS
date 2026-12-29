package hehs.inkcanvas.qiqi.board

import android.view.InputDevice
import android.view.MotionEvent
import java.io.ByteArrayOutputStream
import org.json.JSONArray
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "mdpi")
class InkBoardRobolectricTest {
    private fun board(w: Int = 360, h: Int = 760) = InkBoard(RuntimeEnvironment.getApplication()).apply {
        layout(0, 0, w, h)
    }

    private fun InkBoard.send(action: Int, stamp: Long, pos: List<Vec>, pen: Boolean = false, p: Float = .5f) {
        val props = Array(pos.size) { i ->
            MotionEvent.PointerProperties().apply {
                id = i + 2
                toolType = if (pen) MotionEvent.TOOL_TYPE_STYLUS else MotionEvent.TOOL_TYPE_FINGER
            }
        }
        val coords = Array(pos.size) { i ->
            MotionEvent.PointerCoords().apply {
                x = pos[i].x
                y = pos[i].y
                pressure = p
                size = .1f
                if (pen) setAxisValue(MotionEvent.AXIS_TILT, Math.toRadians(25.0).toFloat())
            }
        }
        val source = if (pen) InputDevice.SOURCE_STYLUS else InputDevice.SOURCE_TOUCHSCREEN
        val event = MotionEvent.obtain(1000, 1000 + stamp, action, pos.size, props, coords, 0, 0, 1f, 1f, 1, 0, source, 0)
        try {
            assertTrue(onTouchEvent(event))
        } finally {
            event.recycle()
        }
    }

    @Test fun phoneStylusPacketsAndPressureRoundtripInTheTabletViewport() {
        val phone = board()
        phone.tool = InkTool.INK_WASH
        phone.penWidth = 15f
        var starts = 0
        phone.onDrawingStarted = { starts++ }
        phone.send(MotionEvent.ACTION_DOWN, 0, listOf(Vec(15f, 80f)), true, .1f)
        phone.send(MotionEvent.ACTION_MOVE, 20, listOf(Vec(85f, 180f)), true, .85f)
        phone.send(MotionEvent.ACTION_UP, 40, listOf(Vec(115f, 180f)), true, .4f)
        assertEquals(1, starts)
        val stroke = phone.exportStrokes().single()
        assertTrue(stroke.samples.all { it.hasPressure })
        assertEquals(-25f, stroke.samples[1].tiltY, .01f)
        assertTrue(stroke.samples[1].width > stroke.samples[0].width)
        val bytes = ByteArrayOutputStream().also { phone.save(it) }.toByteArray()
        val tablet = board(1280, 800)
        tablet.load(bytes.inputStream())
        assertFalse(tablet.dirty)
        assertFalse(tablet.canUndo)
        assertEquals(stroke, tablet.exportStrokes().single())
        assertEquals(360f / 760f, tablet.snapshot().pageRatio(0), .001f)
    }

    @Test fun disablingHardwarePressureStillDrawsWithThePenAndDoesNotChangeSavedInk() {
        val board = board().apply {
            fingerDraw = false
            penTaper = InkTaper.SMOOTH
            penWidth = 12f
            writingOptions = InkWritingOptions(curve = PressureCurve.CUBED)
        }
        fun stroke(shift: Float, pen: Boolean) {
            board.send(MotionEvent.ACTION_DOWN, 0, listOf(Vec(16f + shift, 80f)), pen, .5f)
            board.send(MotionEvent.ACTION_MOVE, 20, listOf(Vec(76f + shift, 190f)), pen, 1f)
            board.send(MotionEvent.ACTION_UP, 40, listOf(Vec(116f + shift, 204f)), pen, 0f)
        }
        stroke(0f, true)
        val original = board.exportStrokes().single()
        assertTrue(original.samples.take(2).all(Sample::hasPressure))
        assertFalse(original.samples.last().hasPressure)
        board.useHardwarePressure = false
        stroke(65f, true)
        val simulated = board.exportStrokes()[1]
        assertTrue(simulated.samples.none(Sample::hasPressure))
        assertTrue(simulated.samples.any { it.tiltY < -19f })
        assertEquals(PressureCurve.CUBED, simulated.style.writing.curve)
        stroke(130f, false)
        assertEquals(2, board.exportStrokes().size)
        val bytes = ByteArrayOutputStream().also { board.save(it) }.toByteArray()
        val reopened = board().apply { useHardwarePressure = false }
        reopened.load(bytes.inputStream())
        assertEquals(listOf(original, simulated), reopened.exportStrokes())
    }

    @Test fun supportedZeroPressureAndReleaseHaveDifferentSemantics() {
        fun pressure(value: Float, action: Int, axis: StylusPressure, stylus: Boolean = true): Sample {
            val properties = MotionEvent.PointerProperties().apply { id = 1; toolType = MotionEvent.TOOL_TYPE_STYLUS }
            val coords = MotionEvent.PointerCoords().apply { x = 5f; y = 7f; pressure = value }
            val event = MotionEvent.obtain(0L, 100L, action, 1, arrayOf(properties), arrayOf(coords),
                0, 0, 1f, 1f, -1, 0, InputDevice.SOURCE_STYLUS, 0)
            return try { event.inkSample(0, 0, Vec(5f, 7f), stylus, 0L, axis) } finally { event.recycle() }
        }
        for (value in listOf(0f, .5f, 1f)) {
            val actual = pressure(value, MotionEvent.ACTION_MOVE, StylusPressure.AXIS)
            assertTrue(actual.hasPressure)
            assertEquals(value, actual.pressure, 0f)
        }
        val noAxis = pressure(0f, MotionEvent.ACTION_MOVE, StylusPressure.UNKNOWN_DEVICE)
        val released = pressure(0f, MotionEvent.ACTION_UP, StylusPressure.AXIS)
        val disabled = pressure(1f, MotionEvent.ACTION_MOVE, StylusPressure.DISABLED)
        val finger = pressure(.5f, MotionEvent.ACTION_MOVE, StylusPressure.AXIS, stylus = false)
        for (point in listOf(noAxis, released, disabled, finger)) {
            assertFalse(point.hasPressure)
            assertEquals(.5f, point.pressure, 0f)
        }
    }

    @Test fun penTiltIsCapturedPerGestureAndCanBeDisabledIndependentlyOfPressure() {
        val board = board().apply {
            tool = InkTool.INK_WASH
            fingerDraw = false
        }
        board.send(MotionEvent.ACTION_DOWN, 0, listOf(Vec(16f, 70f)), true, .2f)
        board.usePenTilt = false
        board.send(MotionEvent.ACTION_MOVE, 20, listOf(Vec(46f, 92f)), true, .7f)
        board.send(MotionEvent.ACTION_UP, 40, listOf(Vec(76f, 114f)), true, .5f)
        val saved = board.exportStrokes().single()
        assertTrue(saved.samples.all { it.tiltY < -24f && it.hasPressure })

        board.send(MotionEvent.ACTION_DOWN, 50, listOf(Vec(46f, 160f)), true, .2f)
        board.send(MotionEvent.ACTION_MOVE, 70, listOf(Vec(86f, 182f)), true, .7f)
        board.send(MotionEvent.ACTION_UP, 90, listOf(Vec(126f, 194f)), true, .5f)
        val strokes = board.exportStrokes()
        assertEquals(saved, strokes.first())
        assertTrue(strokes.last().samples.all { it.tiltX == 0f && it.tiltY == 0f && it.hasPressure })
        assertTrue(strokes.last().samples[1].width > strokes.last().samples[0].width)
        val bytes = ByteArrayOutputStream().also { board.save(it) }.toByteArray()
        val reopened = board()
        reopened.load(bytes.inputStream())
        assertEquals(strokes, reopened.exportStrokes())
    }

    @Test fun aPortraitBoardRetainsInkInBothTabletMarginsInPreviewsAndPdfOutput() {
        val board = board()
        val portrait = board.snapshot()
        board.layout(0, 0, 1280, 800)
        val originalFit = board.worldToScreen
        board.send(MotionEvent.ACTION_DOWN, 0, listOf(Vec(35f, 480f)))
        board.send(MotionEvent.ACTION_MOVE, 24, listOf(Vec(825f, 510f)))
        board.send(MotionEvent.ACTION_UP, 50, listOf(Vec(1230f, 530f)))
        val wide = board.snapshot()
        assertEquals(360f / 760f, portrait.pageRatio(0), .001f)
        assertTrue(wide.pageRatio(0) > 1.4f)
        assertEquals(originalFit, board.worldToScreen)
        val output = wide.transformedStrokes(0, 1200f, 800f).single()
        assertTrue(output.bounds.left > 0f && output.bounds.right < 1200f)
        assertTrue(output.bounds.width > 1100f)
        val saved = ByteArrayOutputStream().also { wide.save(it) }
        val restored = BoardSnapshot.load(saved.toByteArray().inputStream())
        assertEquals(wide.pageRatio(0), restored.pageRatio(0), .001f)
        board.undo()
        assertEquals(360f / 760f, board.snapshot().pageRatio(0), .001f)
        board.redo()
        assertEquals(wide.pageRatio(0), board.snapshot().pageRatio(0), .001f)
    }

    @Test fun multiStrokeShapesCommitAndUndoAsOneChangeAndRoundTripAsInk() {
        val board = board(740, 540)
        fun drag(start: Vec, end: Vec) {
            board.send(MotionEvent.ACTION_DOWN, 0, listOf(start))
            board.send(MotionEvent.ACTION_MOVE, 16, listOf((start + end) * .5f))
            board.send(MotionEvent.ACTION_UP, 32, listOf(end))
        }
        for (tool in listOf(InkTool.DASHED_LINE, InkTool.COORDINATE_BOTH, InkTool.CUBE, InkTool.HYPERBOLA_FOCI_ASYMPTOTES,
            InkTool.HEXAGONAL_FRUSTUM, InkTool.SQUARE_PYRAMID, InkTool.POLAR_GRID, InkTool.NUMBER_LINE,
            InkTool.EQUILATERAL_TRIANGLE)) {
            board.tool = tool
            drag(Vec(100f, 100f), Vec(260f, 210f))
            if (tool.needsSecondDrag) {
                assertEquals(tool, board.tool)
                assertTrue(board.exportStrokes().isEmpty())
                assertFalse(board.canUndo)
                drag(Vec(180f, 128f), Vec(240f, 160f))
            }
            assertEquals(InkTool.PEN, board.tool)
            val strokes = board.exportStrokes()
            assertTrue("Expected separated paths for $tool", strokes.size > 1)
            assertTrue(strokes.all { it.shape && it.samples.all { point -> point.pos.valid() } })
            val bytes = ByteArrayOutputStream().also { board.save(it) }.toByteArray()
            val tablet = board(1024, 720)
            tablet.load(bytes.inputStream())
            assertEquals(strokes, tablet.exportStrokes())
            board.undo()
            assertTrue(board.exportStrokes().isEmpty())
            assertFalse(board.canUndo)
            board.redo()
            assertEquals(strokes, board.exportStrokes())
            board.undo()
        }
    }

    @Test fun regularPolygonsHaveEqualEdgesEvenInARectangularDrag() {
        for (sides in 3..16) {
            val points = shapePaths(InkTool.POLYGON, Vec(5f, 20f), Vec(235f, 110f), 3f, polygonSides = sides).single()
            assertEquals(sides + 1, points.size)
            assertEquals(points.first(), points.last())
            val edge = points[0].distance(points[1])
            assertTrue(points.zipWithNext().all { (a, b) -> kotlin.math.abs(a.distance(b) - edge) < .001f })
        }
    }

    @Test fun selectingOneDashMovesAndCopiesTheCompoundShapeWithoutChangingItsSource() {
        val board = board(740, 540)
        board.armShape(InkTool.DASHED_LINE, repeat = false)
        board.send(MotionEvent.ACTION_DOWN, 0, listOf(Vec(100f, 130f)))
        board.send(MotionEvent.ACTION_UP, 32, listOf(Vec(260f, 130f)))
        val original = board.exportStrokes()
        assertTrue(original.size > 1)
        val source = checkNotNull(original.first().source)
        assertEquals("inkcanvas.shape", source.provider)
        assertTrue(original.all { it.source == source })
        assertTrue(board.editor.selectPoint(original.first().samples.first().pos, 4f))
        assertEquals(original.size, board.editor.selection.size)

        val offset = Vec(20f, 30f)
        board.editor.transformSelection(Affine.translate(offset))
        val moved = board.exportStrokes()
        assertTrue(moved.zip(original).all { (after, before) ->
            after.source == source && after.samples.first().pos == before.samples.first().pos + offset
        })
        board.duplicateSelection()
        val withCopy = board.editor.page.ordered.filterIsInstance<Stroke>()
        val copied = withCopy.drop(moved.size)
        val copiedSource = checkNotNull(copied.first().source)
        assertNotEquals(source.group, copiedSource.group)
        assertEquals(source.definition, copiedSource.definition)
        assertTrue(copied.all { it.source == copiedSource })

        val bytes = ByteArrayOutputStream().also { board.save(it) }.toByteArray()
        val reopened = board(740, 540)
        reopened.load(bytes.inputStream())
        assertEquals(withCopy.map { it.source }, reopened.exportStrokes().map { it.source })
        board.deleteSelection()
        assertEquals(moved, board.exportStrokes())
    }

    @Test fun continuousShapesSurviveCommitsAndSwitchingResetsTheTwoStepDraft() {
        val board = board(740, 540)
        fun drag(start: Vec, end: Vec) {
            board.send(MotionEvent.ACTION_DOWN, 0, listOf(start))
            board.send(MotionEvent.ACTION_UP, 32, listOf(end))
        }
        val a = Vec(100f, 100f)
        val b = Vec(240f, 210f)
        board.fingerDraw = false
        board.armShape(InkTool.RECTANGLE, repeat = true)
        repeat(2) { drag(a, b) }
        assertEquals(2, board.exportStrokes().size)
        assertEquals(InkTool.RECTANGLE, board.tool)
        assertTrue(board.repeatShape)
        board.armShape(InkTool.CUBE, repeat = false)
        drag(a, b)
        assertEquals(2, board.exportStrokes().size)
        board.armShape(InkTool.CUBE, repeat = false)
        drag(a, b)
        assertEquals(2, board.exportStrokes().size)
        board.tool = InkTool.ERASER
        board.armShape(InkTool.CUBE, repeat = true)
        drag(a, b)
        assertEquals(2, board.exportStrokes().size)
        board.inkColor = 0xffd13438.toInt()
        board.penWidth = 8f
        drag(a, Vec(143f, 136f))
        assertTrue(board.exportStrokes().size > 2)
        assertTrue(board.exportStrokes().drop(2).all { it.style.color == board.inkColor && it.style.width == board.penWidth })
        assertEquals(InkTool.CUBE, board.tool)
        board.undo()
        assertEquals(2, board.exportStrokes().size)
    }

    @Test
    @Config(sdk = [29, 35], qualifiers = "mdpi")
    fun rotatingTheCanvasRespectsContentAndGesturePivotsWithoutEditingInk() {
        val board = board(800, 600)
        val prefs = board.context.getSharedPreferences("workspace", 0)
        val content = Vec(175f, 450f)
        val canvas = Vec(400f, 300f)
        val fingers = Vec(200f, 200f)
        board.editor.append(Stroke(shapeSamples(listOf(Vec(150f, 450f), Vec(200f, 450f)), 4f), InkStyle()))
        val original = board.editor.page.elements
        val revision = board.revision
        val start = listOf(Vec(150f, 200f), Vec(250f, 200f))
        val end = listOf(Vec(200f, 100f), Vec(200f, 300f))
        for ((index, pivot) in listOf(canvas, content, fingers).withIndex()) {
            board.resetView()
            prefs.edit().putBoolean("gesture.twoFingerRotate", true)
                .putBoolean("gesture.twoFingerTranslate", false)
                .putBoolean("gesture.twoFingerRotateSelection", false)
                .putInt("gesture.matrixTransformCenterPoint", index).commit()
            board.send(MotionEvent.ACTION_DOWN, 0, start.take(1))
            board.send(MotionEvent.ACTION_POINTER_DOWN or (1 shl 8), 10, start)
            board.send(MotionEvent.ACTION_MOVE, 25, end)
            board.send(MotionEvent.ACTION_POINTER_UP or (1 shl 8), 30, end)
            board.send(MotionEvent.ACTION_UP, 35, end.take(1))
            assertEquals(2f, board.zoom, .001f)
            assertTrue(pivot.distance(board.worldToScreen(pivot)) < .001f)
            assertTrue((pivot + Vec(0f, 50f)).distance(board.worldToScreen(pivot + Vec(25f, 0f))) < .001f)
            assertEquals(original, board.editor.page.elements)
            assertEquals(revision, board.revision)
        }
        board.resetView()
        board.undo()
        assertTrue(board.editor.page.elements.isEmpty())
    }

    @Test
    @Config(sdk = [29, 35], qualifiers = "mdpi")
    fun backDuringPenPinchOrTwoStageShapeNeverNavigatesOrCommitsTheDraft() {
        val board = board(800, 600)
        val start = listOf(Vec(150f, 200f), Vec(250f, 200f))
        val end = listOf(Vec(180f, 150f), Vec(410f, 240f))
        board.send(MotionEvent.ACTION_DOWN, 0, start.take(1))
        board.send(MotionEvent.ACTION_MOVE, 40, end.take(1))
        assertTrue(board.cancelGestureForBack())
        board.send(MotionEvent.ACTION_UP, 50, end.take(1))
        assertFalse(board.cancelGestureForBack())
        board.send(MotionEvent.ACTION_DOWN, 60, start.take(1))
        board.send(MotionEvent.ACTION_POINTER_DOWN or (1 shl 8), 65, start)
        board.send(MotionEvent.ACTION_MOVE, 80, end)
        assertNotEquals(Affine.IDENTITY, board.editor.page.view)
        assertTrue(board.cancelGestureForBack())
        assertEquals(Affine.IDENTITY, board.editor.page.view)
        board.send(MotionEvent.ACTION_UP, 90, end.take(1))
        board.armShape(InkTool.CUBOID, false)
        board.send(MotionEvent.ACTION_DOWN, 100, start.take(1))
        board.send(MotionEvent.ACTION_MOVE, 130, end.takeLast(1))
        board.send(MotionEvent.ACTION_UP, 160, end.takeLast(1))
        assertTrue(board.cancelGestureForBack())
        assertFalse(board.cancelGestureForBack())
        assertFalse(board.canUndo)
        assertTrue(board.editor.page.elements.isEmpty())
    }

    @Test fun secondFingerTakesOverBeforeInkCommitAndKeepsPinchCenterFixed() {
        val board = board(800, 600)
        val a = Vec(300f, 300f)
        val b = Vec(500f, 300f)
        val pair = listOf(Vec(200f, 300f), Vec(600f, 300f))
        board.send(MotionEvent.ACTION_DOWN, 0, listOf(a))
        board.send(MotionEvent.ACTION_POINTER_DOWN or (1 shl 8), 10, listOf(a, b))
        board.send(MotionEvent.ACTION_MOVE, 25, pair)
        board.send(MotionEvent.ACTION_POINTER_UP or (1 shl 8), 30, pair)
        board.send(MotionEvent.ACTION_UP, 35, listOf(pair[0]))
        assertTrue(board.exportStrokes().isEmpty())
        assertEquals(2f, board.zoom, .001f)
        assertEquals(Vec(400f, 300f), board.worldToScreen(Vec(400f, 300f)))
        assertFalse(board.canUndo)
    }

    @Test fun canceledGesturesAndLaserNeverAlterTheDocument() {
        val board = board()
        val a = Vec(10f, 10f)
        val b = Vec(300f, 350f)
        board.send(MotionEvent.ACTION_DOWN, 0, listOf(a))
        board.send(MotionEvent.ACTION_MOVE, 10, listOf(b))
        board.send(MotionEvent.ACTION_CANCEL, 20, listOf(b))
        assertFalse(board.dirty)
        board.tool = InkTool.LASER
        board.send(MotionEvent.ACTION_DOWN, 0, listOf(a))
        board.send(MotionEvent.ACTION_UP, 30, listOf(b))
        assertTrue(board.exportStrokes().isEmpty())
        board.tool = InkTool.LINE
        board.send(MotionEvent.ACTION_DOWN, 0, listOf(a))
        board.send(MotionEvent.ACTION_UP, 30, listOf(b))
        val revision = board.revision
        board.tool = InkTool.ERASER
        board.send(MotionEvent.ACTION_DOWN, 0, listOf(a))
        board.send(MotionEvent.ACTION_CANCEL, 20, listOf(b))
        assertEquals(revision, board.revision)
        assertTrue(board.exportStrokes().single().shape)
    }

    @Test fun backgroundBatchStaysLockedAndSnapshotExportsInPdfPixelCoordinates() {
        val board = board()
        val png = java.util.Base64.getDecoder().decode(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=")
        val data = """[{"Color":4278190080,"Width":0.25,"InkLayerIndex":2,"Points":[[0.5,0.5,0.6,0.25,1]]}]"""
        assertTrue(board.addBackgroundPages(listOf(png, png), listOf(data, "[]")))
        assertEquals(2, board.pageCount)
        assertEquals(3, board.layerCount)
        assertEquals(1f, board.snapshot().pageRatio(0), .001f)
        board.selectAll()
        assertFalse(board.hasSelection)
        board.selectLayer(2)
        board.selectAll()
        assertTrue(board.hasSelection)
        val snap = board.snapshot()
        board.clearPage()
        assertTrue((board.editor.page.elements.single() as BoardObject).locked)
        val json = JSONArray(snap.exportStrokes(0, 1200f, 600f)).getJSONObject(0)
        assertEquals(2, json.getInt("InkLayerIndex"))
        val point = json.getJSONArray("Points").getJSONArray(0)
        assertEquals(600.0, point.getDouble(0), .01)
        assertEquals(300.0, point.getDouble(1), .01)
        board.undo()
        board.undo()
        assertEquals(1, board.pageCount)
        assertTrue(board.editor.page.elements.isEmpty())
    }
}
