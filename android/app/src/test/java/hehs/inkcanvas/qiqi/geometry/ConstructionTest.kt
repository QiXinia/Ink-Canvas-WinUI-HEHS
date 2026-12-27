package hehs.inkcanvas.qiqi.geometry

import hehs.inkcanvas.qiqi.board.*
import java.io.ByteArrayOutputStream
import org.junit.Assert.*
import org.junit.Test

class ConstructionTest {
    @Test fun dragIsOneUndoStepAndRecomputesDependencies() {
        val e = ConstructionEditor()
        val initial = e.model
        repeat(40) { e.drag("A", Point(it.toDouble(), 1.0)) }
        assertEquals(Point(20.5, 0.0), e.model.scene.paths.getValue("CM").end)
        assertFalse(e.history.canUndo)
        assertTrue(e.releaseDrag(true))
        e.drag("M", Point.ZERO)
        assertFalse(e.releaseDrag(true))
        e.drag("B", Point.ZERO)
        assertFalse(e.releaseDrag(false))
        e.undo()
        assertSame(initial, e.model)
        assertFalse(e.history.dirty)
        e.redo()
        assertEquals(Point(20.5, 0.0), e.model.scene.points["M"])
        assertTrue(e.change(e.model.toggle("A")))
        assertNotNull(e.model.scene.paths["CM"])
        assertEquals(setOf("B", "C"), e.model.without("A").names.keys)
    }

    @Test fun polygonTapsAreAtomicAndParametersRecompute() {
        val e = ConstructionEditor(Construction())
        e.selectTool(GeoTool.POLYGON)
        assertEquals(PickResult.PENDING, e.pick(null, Point.ZERO))
        e.undo()
        assertTrue(e.model.nodes.isEmpty())
        for (p in listOf(Point.ZERO, Point(1.0, 0.0), Point(0.0, 1.0))) e.pick(null, p)
        assertTrue(e.canFinish)
        assertEquals(PickResult.ADDED, e.pick("A", Point.ZERO))
        assertEquals(4, e.model.nodes.size)
        e.undo()
        assertTrue(e.model.nodes.isEmpty())
        e.redo()
        e.selectTool(GeoTool.MIDPOINT)
        assertEquals(PickResult.ADDED, e.pick("a", Point.ZERO))
        assertEquals(Point(1.0 / 3, 1.0 / 3), e.model.scene.points["D"])
        e.selectTool(GeoTool.ROTATE, 90.0)
        e.pick("B", Point.ZERO)
        e.pick("A", Point.ZERO)
        assertTrue(e.model.scene.points.getValue("E").distance(Point(0.0, 1.0)) < EPS)
        e.selectTool(GeoTool.DILATE, 2.0)
        e.pick("E", Point.ZERO)
        e.pick("A", Point.ZERO)
        val moved = e.model.move("B", Point(3.0, 0.0))
        assertTrue(moved.scene.points.getValue("F").distance(Point(0.0, 6.0)) < EPS)
    }

    @Test fun restrictedIntersectionsAndForwardReferences() {
        val items = listOf(
            GeoItem("ray", "ray", listOf("A", "B")),
            GeoItem("A", "point"), GeoItem("B", "point", pos = Point(1.0, 0.0)),
            GeoItem("unit", "circle", listOf("A", "1")),
            GeoItem("far", "circle", listOf("B", "1")),
            GeoItem("p1", "intersection", listOf("unit", "far")),
            GeoItem("p2", "intersection", listOf("unit", "far"), branch = 1))
        val e = ConstructionEditor(Construction.parse(Construction(items).json()))
        assertEquals(0, e.model.scene.unresolved)
        assertEquals(0.5, e.model.scene.points.getValue("p1").x, EPS)
        assertEquals(0.0, e.model.scene.points.getValue("p1").y + e.model.scene.points.getValue("p2").y, EPS)
        e.selectTool(GeoTool.INTERSECTION)
        e.pick("ray", Point.ZERO)
        assertEquals(PickResult.ADDED, e.pick("unit", Point.ZERO))
        assertEquals(Point(1.0, 0.0), e.model.scene.points["C"])
        assertEquals(1, e.model.names.getValue("C").branch)
        val moved = e.model.move("B", Point(2.0, 0.0))
        assertNull(moved.scene.points["p2"])
        assertEquals(1, moved.scene.unresolved)
        assertTrue(e.model.move("B", Point.ZERO).scene.unresolved >= 3)
    }

    @Test fun malformedConstructionsAreBoundedAndCyclesUnresolved() {
        val cycle = Construction(listOf(GeoItem("A", "midpoint", listOf("A", "B")), GeoItem("B", "point")))
        assertEquals(1, Construction.parse(cycle.json()).scene.unresolved)
        val valid = Construction.triangle()
        val invalid = listOf("[".repeat(1000), "{\"points\":[]}", valid.copy(nodes = valid.nodes + valid.nodes).json(),
            valid.copy(placement = Placement(1.0, 0.0, 1.0, 0.0, 3.0, 4.0)).json())
        for (json in invalid) assertThrows(Exception::class.java) { Construction.parse(json) }
        for (value in listOf("NaN", "0x10", "1e50", "123,4", "1/0")) assertNull(ConstructionSolver.coordinate(value))
    }

    private val target = Box(0f, 0f, 1024f, 768f)
    private val style = InkStyle(taper = InkTaper.NONE)
    private fun persisted(strokes: List<Stroke>): BoardEngine {
        val e = BoardEngine()
        assertTrue(e.putShapeGroup(strokes, false))
        assertFalse(e.putShapeGroup(strokes, false))
        e.transformSelection(Affine.scale(.75f).then(Affine.rotate(.42f)).then(Affine.translate(Vec(23f, 35f))))
        val output = ByteArrayOutputStream()
        BoardCodec.write(e.file, output)
        e.load(BoardCodec.read(output.toByteArray().inputStream()))
        assertNull(GeometryInk.editable(e))
        e.selectAll()
        return e
    }

    private fun verifyLocations(before: List<Stroke>, after: List<Stroke>) {
        val a = before.flatMap { it.samples }
        val b = after.flatMap { it.samples }
        assertEquals(a.size, b.size)
        a.zip(b).forEach { (l, r) ->
            assertEquals(l.pos.x, r.pos.x, .01f)
            assertEquals(l.pos.y, r.pos.y, .01f)
        }
    }

    @Test fun transformedConstructionReopensAndReplacesInPlace() {
        val e = persisted(GeometryInk.geometry(Construction.triangle(), target, style, "geometry-1"))
        val before = e.file
        val current = GeometryInk.editable(e)!!
        val model = current.construction!!
        verifyLocations(e.exportStrokes(true), GeometryInk.geometry(model, target, current.style, current.group))
        val edited = GeometryInk.geometry(model.move("B", Point(4.0, 1.0)), target, current.style, current.group)
        e.deselect()
        assertFalse(e.putShapeGroup(edited, true))
        e.selectAll()
        assertTrue(e.putShapeGroup(edited, true))
        assertEquals(Point(1.0, 0.0), GeometryInk.editable(e)!!.construction!!.scene.points["M"])
        e.undo()
        assertSame(before, e.file)
        e.redo()
        assertEquals(edited.size, e.page.elements.size)
    }

    @Test fun transformedFunctionReopensWithOriginalViewportAndAxes() {
        val def = PlotDefinition.examples[3]
        val mesh = PlotSampler(def).compute()
        val e = persisted(GeometryInk.plot(def, mesh, target, style, "plot-1"))
        val current = GeometryInk.editable(e)!!
        assertEquals(def, current.plot)
        assertNotNull(current.plotPlacement)
        val strokes = GeometryInk.plot(def, mesh, target, current.style, current.group, current.plotPlacement)
        verifyLocations(e.exportStrokes(true), strokes)
        assertTrue(e.putShapeGroup(strokes, true))
        assertEquals(mesh.paths.size + 2, e.page.elements.size)
    }
}
