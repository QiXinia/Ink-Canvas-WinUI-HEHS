package hehs.inkcanvas.qiqi.geometry

internal enum class GeoTool(val key: String, val icon: String, val count: Int = 2) {
    MOVE("moveSelect", "Cursor", 0), POINT("point", "ConstructionPoint", 0), SEGMENT("segment", "ConstructionSegment"),
    LINE("line", "ConstructionLine"), RAY("ray", "ConstructionRay"), VECTOR("vector", "ConstructionVector"),
    POLYGON("polygon", "ConstructionPolygon", 128), POLYLINE("polyline", "ConstructionPolyline", 128),
    MIDPOINT("midpoint", "ConstructionMidpoint"), CIRCLE("circle", "ConstructionCircle"),
    CIRCUMCIRCLE("threePointCircle", "ConstructionThreePointCircle", 3), INTERSECTION("intersect", "ConstructionIntersection"),
    BISECTOR("perpendicularBisector", "ConstructionPerpendicularBisector"), PARALLEL("parallel", "ConstructionParallel"),
    PERPENDICULAR("perpendicular", "ConstructionPerpendicular"), ANGLE_BISECTOR("angleBisector", "ConstructionAngleBisector", 3),
    CLOSEST("closestPoint", "ConstructionClosestPoint"), REFLECT_LINE("reflectLine", "ConstructionReflectLine"),
    REFLECT_POINT("reflectPoint", "ConstructionReflectPoint"), TRANSLATE("translateByVector", "ConstructionTranslate"),
    ROTATE("rotateAngle", "ConstructionRotate"), DILATE("dilate", "ConstructionDilate");

    val multi get() = this == POLYGON || this == POLYLINE
    val parameter get() = this == ROTATE || this == DILATE
}

internal enum class PickResult { SELECTED, PENDING, ADDED, INVALID }

/** Points tapped on blank space while constructing a shape are provisional until the shape is valid. */
internal class ConstructionEditor(initial: Construction = Construction.triangle()) {
    val history = GeometryHistory(initial)
    var tool = GeoTool.MOVE
        private set
    var parameter = 0.0
        private set
    var selected: String? = null
        private set
    private val inputs = mutableListOf<String>()
    val picked: List<String> get() = inputs
    private var preview: Construction? = null
    val model get() = preview ?: history.value
    val canFinish get() = when (tool) {
        GeoTool.POLYGON -> inputs.size >= 3
        GeoTool.POLYLINE -> inputs.size >= 2
        else -> false
    }

    fun selectTool(value: GeoTool, number: Double = 0.0) {
        tool = value
        parameter = number
        clearPick()
    }

    fun clearPick() {
        inputs.clear()
        preview = null
        selected = null
    }

    fun reset(next: Construction) {
        history.reset(next)
        selectTool(GeoTool.MOVE)
    }

    fun undo() {
        if (picked.isEmpty()) history.undo()
        clearPick()
    }

    fun redo() {
        history.redo()
        clearPick()
    }

    fun change(next: Construction): Boolean {
        if (next.nodes.size > 1500 || next.json().length > MAX_DEFINITION - 160) return false
        clearPick()
        history.commit(next)
        return true
    }

    fun drag(label: String, pos: Point) {
        if (tool != GeoTool.MOVE || history.value.names[label]?.free != true) return
        preview = history.value.move(label, pos)
        selected = label
    }

    fun releaseDrag(commit: Boolean): Boolean {
        val value = preview ?: return false
        preview = null
        if (!commit || value == history.value) return false
        val label = selected
        if (!change(value)) return false
        selected = label
        return true
    }

    fun acceptsPoint() = when (tool) {
        GeoTool.INTERSECTION -> false
        GeoTool.CLOSEST -> inputs.isNotEmpty()
        GeoTool.PERPENDICULAR, GeoTool.PARALLEL, GeoTool.REFLECT_LINE, GeoTool.TRANSLATE -> inputs.isEmpty()
        else -> true
    }

    fun acceptsPath(path: GeoPath) = when (tool) {
        GeoTool.MOVE -> true
        GeoTool.MIDPOINT -> inputs.isEmpty() && (path.kind == "segment" || path.kind == "circle" || path.kind == "polygon")
        GeoTool.BISECTOR -> inputs.isEmpty() && path.kind == "segment"
        GeoTool.PERPENDICULAR, GeoTool.PARALLEL, GeoTool.REFLECT_LINE -> inputs.isNotEmpty() && path.linear
        GeoTool.INTERSECTION -> path.linear || path.kind == "circle"
        GeoTool.TRANSLATE -> inputs.isNotEmpty() && path.kind == "vector"
        GeoTool.CLOSEST -> inputs.isEmpty() && (path.linear || path.kind == "circle")
        else -> false
    }

    fun pick(name: String?, pos: Point): PickResult {
        if (tool == GeoTool.MOVE) {
            selected = name
            return PickResult.SELECTED
        }
        if (tool == GeoTool.POINT && name != null) {
            selected = name
            return PickResult.SELECTED
        }
        if (tool.multi && name != null && name == inputs.firstOrNull() && canFinish) return finish()
        if (!pos.valid() || name in inputs) return PickResult.INVALID

        var next = model
        val chosen = if (name == null) {
            if (!acceptsPoint()) return PickResult.INVALID
            val label = next.nextLabel(true)
            next = next.copy(nodes = next.nodes + GeoItem(label, "point", pos = pos))
            if (tool == GeoTool.POINT) {
                if (!change(next)) return PickResult.INVALID
                selected = label
                return PickResult.ADDED
            }
            label
        } else {
            val path = next.scene.paths[name]
            if (path != null) {
                if (!acceptsPath(path)) return PickResult.INVALID
            } else if (next.scene.points[name] == null || !acceptsPoint()) return PickResult.INVALID
            name
        }
        val args = inputs + chosen
        val single = args.size == 1 && chosen in next.scene.paths &&
            (tool == GeoTool.MIDPOINT || tool == GeoTool.BISECTOR)
        if (single || args.size == tool.count) return create(next, args)
        if (next.json().length > MAX_DEFINITION - 160) return PickResult.INVALID
        inputs += chosen
        preview = next
        selected = chosen
        return PickResult.PENDING
    }

    fun finish() = if (canFinish) create(model, inputs.toList()) else PickResult.INVALID

    private fun create(base: Construction, args: List<String>): PickResult {
        val kind = when (tool) {
            GeoTool.INTERSECTION -> "intersection"
            GeoTool.CLOSEST -> "closest"
            GeoTool.MIDPOINT -> when (base.scene.paths[args[0]]?.kind) {
                "circle" -> "center"
                "polygon" -> "centroid"
                else -> "midpoint"
            }
            GeoTool.CIRCUMCIRCLE -> "circle"
            GeoTool.BISECTOR -> "bisector"
            GeoTool.REFLECT_LINE, GeoTool.REFLECT_POINT -> "reflect"
            GeoTool.TRANSLATE -> "translate"
            GeoTool.ROTATE -> "rotate"
            else -> tool.key
        }
        val params = if (tool.parameter) listOf(args[0],
            parameter.toString() + if (tool == GeoTool.ROTATE) "°" else "", args[1]) else args
        val point = GeoItem("", kind).point
        val label = base.nextLabel(point)
        val added = GeoItem(label, kind, params)
        var next = base.copy(nodes = base.nodes + added)
        if (tool == GeoTool.INTERSECTION) {
            val second = next.nextLabel(true)
            val both = next.copy(nodes = next.nodes + added.copy(label = second, branch = 1))
            // On a restricted ray or segment only the second root may land on the object.
            if (second in both.scene.points) {
                next = if (label in both.scene.points) both else base.copy(nodes = base.nodes + added.copy(branch = 1))
            }
        }
        val ok = if (point) label in next.scene.points else label in next.scene.paths
        if (!ok || !change(next)) return PickResult.INVALID
        selected = label
        return PickResult.ADDED
    }
}
