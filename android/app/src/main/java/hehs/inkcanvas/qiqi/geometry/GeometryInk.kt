package hehs.inkcanvas.qiqi.geometry

import hehs.inkcanvas.qiqi.board.*
import kotlin.math.min

internal data class EditableShape(
    val group: String, val style: InkStyle, val construction: Construction? = null,
    val plot: PlotDefinition? = null, val plotPlacement: Placement? = null
)

internal object GeometryInk {
    /** Shape definitions stay in local coordinates. Selection transforms are applied once on reopening. */
    fun editable(engine: BoardEngine): EditableShape? {
        if (engine.selection.isEmpty()) return null
        val strokes = engine.exportStrokes(activeLayerOnly = true)
        val first = strokes.firstOrNull() ?: return null
        val source = first.source ?: return null
        if (engine.selection.size != strokes.size || strokes.any { it.source != source }) return null
        val frame = first.frame?.transform
        return when (source.provider) {
            CONSTRUCTION_PROVIDER -> EditableShape(source.group, first.style,
                construction = Construction.parse(source.definition, frame))
            PLOT_PROVIDER -> EditableShape(source.group, first.style,
                plot = PlotDefinition.parse(source.definition), plotPlacement = frame?.let(Placement::from))
            else -> null
        }
    }

    private fun stroke(path: List<Point>, matrix: Placement, style: InkStyle,
                       source: ShapeSource, frame: ObjectFrame? = null): Stroke {
        val samples = path.map { Sample(matrix(it).vec(), width = style.width) }
        return Stroke(samples, style, shape = true, source = source, frame = frame)
    }

    fun geometry(model: Construction, target: Box, style: InkStyle, group: String): List<Stroke> {
        val scene = model.scene
        val paths = ArrayList<List<Point>>()
        for (item in model.nodes) {
            if (!item.point && item.visible) paths.addAll(scene.contours[item.label].orEmpty())
        }
        for (item in model.nodes) {
            if (item.point && item.visible) scene.points[item.label]?.let { paths += listOf(it) }
        }
        if (paths.isEmpty()) return emptyList()
        var bounds = scene.bounds
        for (path in paths) for (p in path) bounds = bounds.include(p, 0.0)
        val placement = model.placement ?: Placement.fit(bounds, target, .68, true)
        require(placement.valid())
        val definition = model.copy(placement = placement).json()
        require(definition.length <= MAX_DEFINITION)
        val source = ShapeSource(group, CONSTRUCTION_PROVIDER, definition)
        return paths.map { stroke(it, placement, style, source) }
    }

    fun plot(definition: PlotDefinition, mesh: PlotMesh, target: Box, style: InkStyle, group: String,
             original: Placement? = null): List<Stroke> {
        if (mesh.empty || mesh.limited) return emptyList()
        val placement = original ?: Placement.fit(PlotDefinition.frame, target, .78, false)
        val frame = ObjectFrame(Box(0f, 0f, 640f, 480f), placement.affine())
        require(placement.valid() && frame.transform.valid())
        val source = ShapeSource(group, PLOT_PROVIDER, definition.json())
        val curve = style.copy(taper = InkTaper.NONE, elliptical = false, highlighter = false)
        val axis = curve.copy(color = 0xff7d858f.toInt(), width = min(1f, curve.width))
        return mesh.paths.map { stroke(it, placement, curve, source, frame) } +
            definition.axes().map { stroke(it, placement, axis, source, frame) }
    }
}
