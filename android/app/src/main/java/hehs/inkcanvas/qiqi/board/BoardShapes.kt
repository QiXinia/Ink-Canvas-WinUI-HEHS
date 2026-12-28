package hehs.inkcanvas.qiqi.board

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.asin
import kotlin.math.ceil
import kotlin.math.cos
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.sign
import kotlin.math.sin
import kotlin.math.sqrt

internal val InkTool.isShape get() = shapeLabel != null
internal val InkTool.isHyperbola get() = this in InkTool.HYPERBOLA..InkTool.HYPERBOLA_FOCI_ASYMPTOTES
internal val InkTool.needsSecondDrag get() = isHyperbola || this == InkTool.CUBE || this == InkTool.CUBOID || isPolygonSolid
private val InkTool.isPolygonSolid get() = this in InkTool.TRIANGULAR_PRISM..InkTool.HEXAGONAL_FRUSTUM
internal val POLYGON_SIDES = 3..16
internal const val DEFAULT_POLYGON_SIDES = 5

// Indexes are the on-wire Windows ShapeKind values, not the Android enum order.
private val windowsShapeLabels = listOf(
    "line", "dashedLine", "dottedLine", "arrow", "parallelLine", "coordinateBoth",
    "coordinateXOneWay", "coordinateYOneWay", "coordinateFirstQuadrant", "coordinate3D", "rectangle", "centerRectangle",
    "ellipse", "circle", "centerEllipse", "ellipseWithFoci", "dashedCircle", "hyperbola",
    "hyperbolaWithFoci", "parabolaHorizontal", "parabolaHorizontalWithFocus", "parabolaVertical", "cylinder", "cone",
    "cuboid", "centerCircle", "centerDashedCircle", "hyperbolaWithAsymptotes", "hyperbolaWithFociAndAsymptotes", "centerEllipseWithFoci",
    "parabolaVerticalWithFocus", "tetrahedron", "square", "triangle", "rightTriangle", "diamond",
    "parallelogram", "trapezoid", "cube", "sphere", "hemisphere", "triangularPrism",
    "pentagonalPrism", "hexagonalPrism", "squarePyramid", "coneFrustum", "coordinateTwoPoint", "polygon",
    "sector", "squareFrustum", "roundedRectangle", "superRoundedRectangle", "roundedRectangleRing", "triangularFrustum",
    "pentagonalFrustum", "hexagonalFrustum", "grid", "ruledLines", "table", "polarGrid",
    "numberLine", "isoscelesTriangle", "equilateralTriangle", "rightTrapezoid", "circularArc", "circularSegment",
)

internal fun compoundShapeSource(tool: InkTool): ShapeSource? {
    val kind = windowsShapeLabels.indexOf(tool.shapeLabel ?: return null)
    if (kind < 0) return null
    // ShapeConstruction.Contours keeps the saved points authoritative on both platforms.
    val definition = """{"Kind":$kind,"Construction":4,"Parameters":[0,0,0,0]}"""
    return ShapeSource(newId(), "inkcanvas.shape", definition)
}

private const val DASH_LENGTH = 5f
private const val DASH_PERIOD = 13.8f
private const val FULL_TURN = (2 * PI).toFloat()
private const val HALF_TURN = PI.toFloat()

/** Each disconnected path becomes one ordinary editable stroke in the same undo operation. */
internal fun shapePaths(
    tool: InkTool, from: Vec, to: Vec, width: Float, second: Vec? = null, polygonSides: Int = DEFAULT_POLYGON_SIDES
): List<List<Vec>> {
    if (!from.valid() || !to.valid() || from == to || second?.valid() == false) return emptyList()
    val bounds = Box.between(from, to)
    val drag = to - from
    val centered = Box.between(from - drag, to)
    val square = Box.between(from, squareCorner(from, to))
    val result = when (tool) {
        InkTool.LINE -> listOf(listOf(from, to))
        InkTool.DASHED_LINE -> dashedLine(from, to)
        InkTool.DOTTED_LINE -> dashedLine(from, to, dots = true)
        InkTool.PARALLEL_LINES -> {
            val offset = Vec(-drag.y, drag.x) * (min(drag.length() * .18f, 16f) / drag.length())
            listOf(listOf(from, to), listOf(from + offset, to + offset))
        }
        InkTool.ARROW -> listOf(arrow(from, to, max(12f, width * 4)))
        InkTool.COORDINATE_BOTH, InkTool.COORDINATE_X, InkTool.COORDINATE_Y,
        InkTool.COORDINATE_FIRST_QUADRANT, InkTool.COORDINATE_3D, InkTool.COORDINATE_TWO_POINT -> coordinate(tool, from, drag)
        InkTool.RECTANGLE -> listOf(bounds.corners().closed())
        InkTool.SQUARE -> listOf(square.corners().closed())
        InkTool.CENTER_RECTANGLE -> listOf(centered.corners().closed())
        InkTool.ELLIPSE -> listOf(ellipse(bounds))
        InkTool.CENTER_ELLIPSE -> listOf(ellipse(centered))
        InkTool.ELLIPSE_FOCI -> ellipseAndFoci(bounds)
        InkTool.CENTER_ELLIPSE_FOCI -> ellipseAndFoci(centered)
        InkTool.CIRCLE -> listOf(ellipse(square))
        InkTool.CENTER_CIRCLE -> listOf(ellipse(circle(from, drag.length())))
        InkTool.DASHED_CIRCLE -> dashedEllipse(square)
        InkTool.CENTER_DASHED_CIRCLE -> dashedEllipse(circle(from, drag.length()))
        InkTool.TRIANGLE -> listOf(listOf(Vec(bounds.center.x, bounds.top), Vec(bounds.right, bounds.bottom),
            Vec(bounds.left, bounds.bottom)).closed())
        InkTool.RIGHT_TRIANGLE -> listOf(listOf(from, Vec(from.x, to.y), to).closed())
        InkTool.DIAMOND -> listOf(listOf(Vec(bounds.center.x, bounds.top), Vec(bounds.right, bounds.center.y),
            Vec(bounds.center.x, bounds.bottom), Vec(bounds.left, bounds.center.y)).closed())
        InkTool.PARALLELOGRAM -> listOf(listOf(from + Vec(drag.x / 4, 0f), Vec(to.x, from.y),
            to - Vec(drag.x / 4, 0f), Vec(from.x, to.y)).closed())
        InkTool.TRAPEZOID -> listOf(listOf(from + Vec(drag.x / 4, 0f), Vec(to.x - drag.x / 4, from.y),
            to, Vec(from.x, to.y)).closed())
        InkTool.ROUNDED_RECTANGLE, InkTool.SUPER_ROUNDED_RECTANGLE, InkTool.ROUNDED_RECTANGLE_RING -> rounded(tool, bounds)
        InkTool.SECTOR -> listOf(sector(from, drag))
        InkTool.HYPERBOLA, InkTool.HYPERBOLA_FOCI, InkTool.HYPERBOLA_ASYMPTOTES,
        InkTool.HYPERBOLA_FOCI_ASYMPTOTES -> hyperbola(tool, from, to, second)
        InkTool.PARABOLA_VERTICAL, InkTool.PARABOLA_VERTICAL_FOCUS -> parabola(from, drag, tool == InkTool.PARABOLA_VERTICAL_FOCUS)
        InkTool.PARABOLA_HORIZONTAL, InkTool.PARABOLA_HORIZONTAL_FOCUS ->
            parabola(Vec(from.y, from.x), Vec(drag.y, drag.x), tool == InkTool.PARABOLA_HORIZONTAL_FOCUS)
                .map { path -> path.map { Vec(it.y, it.x) } }
        InkTool.CUBOID -> cuboid(bounds, second)
        InkTool.CUBE -> projectedPolygonSolid(tool, square, second)
        InkTool.CYLINDER, InkTool.CONE -> roundSolid(tool, bounds)
        InkTool.CONE_FRUSTUM, InkTool.SPHERE, InkTool.HEMISPHERE -> roundStudySolid(tool, bounds, drag.y < 0)
        InkTool.TETRAHEDRON -> tetrahedron(bounds)
        InkTool.TRIANGULAR_PRISM, InkTool.PENTAGONAL_PRISM, InkTool.HEXAGONAL_PRISM, InkTool.SQUARE_PYRAMID,
        InkTool.TRIANGULAR_FRUSTUM, InkTool.SQUARE_FRUSTUM, InkTool.PENTAGONAL_FRUSTUM, InkTool.HEXAGONAL_FRUSTUM ->
            projectedPolygonSolid(tool, bounds, second)
        InkTool.SQUARE_GRID, InkTool.RULED_LINES, InkTool.TABLE_GRID, InkTool.POLAR_GRID -> grid(tool, bounds)
        InkTool.NUMBER_LINE -> numberLine(from, to)
        InkTool.ISOSCELES_TRIANGLE, InkTool.EQUILATERAL_TRIANGLE -> markedTriangle(tool, from, to, bounds)
        InkTool.RIGHT_TRAPEZOID -> rightTrapezoid(from, to, drag)
        InkTool.CIRCULAR_ARC, InkTool.CIRCULAR_SEGMENT -> circularArc(tool, from, drag)
        InkTool.POLYGON -> polygon(bounds, polygonSides)
        else -> emptyList()
    }
    return if (result.all { path -> path.isNotEmpty() && path.all(Vec::valid) }) result else emptyList()
}

internal fun shapeSamples(path: List<Vec>, width: Float): List<Sample> =
    path.mapIndexed { index, point -> Sample(point, width = width, time = index * 8L) }

internal fun previewShape(tool: InkTool, polygonSides: Int = DEFAULT_POLYGON_SIDES): List<List<Vec>> {
    val origin = Vec(0f, 0f)
    val paths = when {
        tool.isHyperbola -> shapePaths(tool, origin, Vec(65f, 49f), 2f, Vec(60f, 32f))
        tool.needsSecondDrag -> shapePaths(tool, origin, Vec(72f, 50f), 2f, Vec(22f, -18f))
        tool in InkTool.COORDINATE_BOTH..InkTool.COORDINATE_3D || tool == InkTool.COORDINATE_TWO_POINT ->
            shapePaths(tool, origin, Vec(66f, -54f), 2f)
        tool in listOf(InkTool.LINE, InkTool.DASHED_LINE, InkTool.DOTTED_LINE, InkTool.PARALLEL_LINES, InkTool.ARROW) ->
            shapePaths(tool, Vec(0f, 52f), Vec(74f, 0f), 2f)
        tool == InkTool.PARABOLA_VERTICAL || tool == InkTool.PARABOLA_VERTICAL_FOCUS ->
            shapePaths(tool, origin, Vec(60f, -55f), 2f)
        tool == InkTool.SECTOR -> shapePaths(tool, origin, Vec(51f, -43f), 2f)
        tool == InkTool.SQUARE_GRID || tool == InkTool.RULED_LINES -> shapePaths(tool, origin, Vec(128f, 96f), 2f)
        tool == InkTool.NUMBER_LINE -> shapePaths(tool, origin, Vec(117f, 0f), 2f)
        tool == InkTool.CIRCULAR_ARC || tool == InkTool.CIRCULAR_SEGMENT ->
            shapePaths(tool, origin, Vec(-63f, -39f), 2f)
        tool == InkTool.POLYGON -> shapePaths(tool, origin, Vec(65f, 65f), 2f, polygonSides = polygonSides)
        else -> shapePaths(tool, origin, Vec(82f, 56f), 2f)
    }
    return if (tool in listOf(InkTool.CENTER_RECTANGLE, InkTool.CENTER_CIRCLE, InkTool.CENTER_ELLIPSE,
            InkTool.CENTER_DASHED_CIRCLE, InkTool.CENTER_ELLIPSE_FOCI)) paths + listOf(listOf(origin)) else paths
}

private fun List<Vec>.closed() = this + first()

private fun squareCorner(from: Vec, to: Vec): Vec {
    val size = max(abs(to.x - from.x), abs(to.y - from.y))
    return from + Vec(if (to.x < from.x) -size else size, if (to.y < from.y) -size else size)
}

private fun circle(center: Vec, radius: Float) = Box.between(center - Vec(radius, radius), center + Vec(radius, radius))

private fun ellipseAndFoci(bounds: Box): List<List<Vec>> {
    val a = bounds.width / 2
    val b = bounds.height / 2
    val distance = sqrt(abs(a * a - b * b))
    val offset = if (a > b) Vec(distance, 0f) else Vec(0f, distance)
    val foci = if (distance > .01f) listOf(listOf(bounds.center - offset), listOf(bounds.center + offset)) else emptyList()
    return listOf(ellipse(bounds)) + foci
}

private fun sector(center: Vec, radial: Vec): List<Vec> {
    val heading = atan2(radial.y, radial.x)
    return listOf(center) + ellipse(circle(center, radial.length()), heading, heading + HALF_TURN / 2, 18) + center
}

private fun ellipse(bounds: Box, from: Float = 0f, to: Float = FULL_TURN, stepCount: Int = 72): List<Vec> {
    val center = bounds.center
    val halfWidth = max(.5f, bounds.width / 2)
    val halfHeight = max(.5f, bounds.height / 2)
    return List(stepCount + 1) { i ->
        val angle = from + (to - from) * i / stepCount
        center + Vec(cos(angle) * halfWidth, sin(angle) * halfHeight)
    }
}

private fun dashedEllipse(bounds: Box, from: Float = 0f, to: Float = FULL_TURN): List<List<Vec>> {
    val count = ((to - from) / FULL_TURN * 12).toInt().coerceAtLeast(1)
    val period = (to - from) / count
    return List(count) { index ->
        val start = from + index * period
        ellipse(bounds, start, start + period * .6f, 6)
    }
}

private fun dashedLine(from: Vec, to: Vec, dots: Boolean = false): List<List<Vec>> {
    val delta = to - from
    val length = delta.length()
    if (length < .01f) return emptyList()
    // Bound the number of independent ink strokes on deeply zoomed boards.
    val count = ceil(length / DASH_PERIOD).toInt().coerceIn(1, 128)
    val stride = max(DASH_PERIOD, length / count)
    val direction = delta * (1f / length)
    return List(count) { i ->
        val start = stride * i
        val point = from + direction * start
        if (dots) listOf(point) else listOf(point, from + direction * min(length, start + stride * DASH_LENGTH / DASH_PERIOD))
    }
}

private fun arrow(from: Vec, to: Vec, head: Float = 20f): List<Vec> {
    val delta = to - from
    val distance = max(.01f, delta.length())
    val back = delta * min(.4f, head / distance)
    val wing = Vec(-back.y, back.x) * .48f
    return listOf(from, to, to - back + wing, to, to - back - wing)
}

private fun coordinate(tool: InkTool, origin: Vec, drag: Vec): List<List<Vec>> {
    if (tool == InkTool.COORDINATE_3D) {
        val depth = (abs(drag.x) + abs(drag.y)) * .284f
        return listOf(arrow(origin, origin + Vec(abs(drag.x), 0f)), arrow(origin, origin - Vec(0f, abs(drag.y))),
            arrow(origin, origin + Vec(-depth, depth)))
    }
    val (x, y) = drag
    if (abs(x) < .01f || abs(y) < .01f) return emptyList()
    if (tool == InkTool.COORDINATE_TWO_POINT)
        return listOf(arrow(origin, origin + Vec(x, 0f)), arrow(origin, origin + Vec(0f, y)))
    val first = tool == InkTool.COORDINATE_FIRST_QUADRANT
    val xTail = if (first || tool == InkTool.COORDINATE_X) -sign(x) * min(25f, abs(x) / 3) else -x
    val yTail = if (first || tool == InkTool.COORDINATE_Y) -sign(y) * min(25f, abs(y) / 3) else -y
    return listOf(arrow(origin + Vec(xTail, 0f), origin + Vec(x, 0f)),
        arrow(origin + Vec(0f, yTail), origin + Vec(0f, y)))
}

private fun rounded(tool: InkTool, box: Box): List<List<Vec>> {
    val half = min(box.width, box.height) / 2
    if (half < .005f) return emptyList()
    val smooth = tool == InkTool.SUPER_ROUNDED_RECTANGLE
    val radius = half * if (smooth) .75f else .48f
    fun outline(bounds: Box, r: Float): List<Vec> {
        val centers = listOf(Vec(bounds.right - r, bounds.top + r), Vec(bounds.right - r, bounds.bottom - r),
            Vec(bounds.left + r, bounds.bottom - r), Vec(bounds.left + r, bounds.top + r))
        fun point(value: Float) = if (smooth) sign(value) * abs(value).pow(.5f) else value
        return centers.flatMapIndexed { corner, center ->
            List(13) { step ->
                val angle = (corner - 1 + step / 12f) * HALF_TURN / 2
                center + Vec(point(cos(angle)) * r, point(sin(angle)) * r)
            }
        }.closed()
    }
    return if (tool == InkTool.ROUNDED_RECTANGLE_RING) {
        val inset = half * .24f
        listOf(outline(box, radius), outline(box.inflated(-inset), radius - inset))
    } else listOf(outline(box, radius))
}

private fun hyperbola(tool: InkTool, center: Vec, to: Vec, second: Vec?): List<List<Vec>> {
    val direction = to - center
    if (abs(direction.x) < .01f || abs(direction.y) < .01f) return emptyList()
    fun guides() = dashedLine(center - direction, to) +
        dashedLine(center + Vec(-direction.x, direction.y), center + Vec(direction.x, -direction.y))
    if (second == null) return guides()
    val k = abs(direction.y / direction.x).coerceIn(.02f, 50f)
    val dx = abs(second.x - center.x)
    val dy = abs(second.y - center.y)
    val horizontal = dy < dx * k
    val edge = if (horizontal) dx else dy
    val rise = if (horizontal) dy / k else dx * k
    val a = sqrt(max(0f, edge * edge - rise * rise))
    if (a < .01f || edge <= a || !a.isFinite()) return emptyList()
    val ratio = if (horizontal) k else 1 / k
    val paths = listOf(1f, -1f).map { side ->
        List(101) { i ->
            val t = (i - 50) / 50f
            val axis = a + (edge - a) * t * t
            val y = ratio * sqrt(max(0f, axis * axis - a * a)) * sign(t)
            center + if (horizontal) Vec(axis * side, y) else Vec(y, axis * side)
        }
    }
    val foci = if (tool == InkTool.HYPERBOLA_FOCI || tool == InkTool.HYPERBOLA_FOCI_ASYMPTOTES) {
        val distance = a * sqrt(1 + ratio * ratio)
        val offset = if (horizontal) Vec(distance, 0f) else Vec(0f, distance)
        listOf(listOf(center - offset), listOf(center + offset))
    } else emptyList()
    val dashed = if (tool == InkTool.HYPERBOLA_ASYMPTOTES || tool == InkTool.HYPERBOLA_FOCI_ASYMPTOTES) guides() else emptyList()
    return paths + foci + dashed
}

private fun parabola(from: Vec, delta: Vec, focus: Boolean): List<List<Vec>> {
    if (abs(delta.x) < .01f || abs(delta.y) < .01f) return emptyList()
    val curve = List(101) { i ->
        val t = (i - 50) / 50f
        from + Vec(delta.x * t, delta.y * t * t)
    }
    return if (focus) listOf(curve, listOf(from + Vec(0f, delta.x * delta.x / (4 * delta.y)))) else listOf(curve)
}

private fun cuboid(bounds: Box, offset: Vec?): List<List<Vec>> {
    val corners = bounds.corners()
    if (offset == null) return listOf(corners.closed())
    val length = offset.length()
    if (length < .01f || min(bounds.width, bounds.height) < .01f) return emptyList()
    val secondIsNear = offset.y > 0 || (offset.y == 0f && offset.x < 0)
    val near = if (secondIsNear) offset else offset * -1f
    val hidden = if (near.y >= 0) { if (near.x >= 0) 2 else 3 } else { if (near.x >= 0) 1 else 0 }
    val back = corners.map { it + offset }
    fun edges(points: List<Vec>, far: Boolean) = points.indices.flatMap { i ->
        val j = (i + 1) % points.size
        if (far && (i == hidden || j == hidden)) dashedLine(points[i], points[j]) else listOf(listOf(points[i], points[j]))
    }
    return edges(corners, secondIsNear) + edges(back, !secondIsNear) + corners.indices.flatMap { i ->
        if (i == hidden) dashedLine(corners[i], back[i]) else listOf(listOf(corners[i], back[i]))
    }
}

private fun roundSolid(tool: InkTool, box: Box): List<List<Vec>> {
    val rim = min(box.width * .22f, box.height * .17f)
    val base = Box(box.left, box.bottom - rim * 2, box.right, box.bottom)
    val left = Vec(box.left, base.center.y)
    val right = Vec(box.right, base.center.y)
    val body = if (tool == InkTool.CYLINDER) {
        val top = Box(box.left, box.top, box.right, box.top + rim * 2)
        listOf(ellipse(top), listOf(left, Vec(box.left, top.center.y)), listOf(right, Vec(box.right, top.center.y)))
    } else listOf(listOf(left, Vec(box.center.x, box.top), right))
    return body + listOf(ellipse(base, 0f, HALF_TURN)) + dashedEllipse(base, HALF_TURN, FULL_TURN)
}

private fun roundStudySolid(tool: InkTool, box: Box, inverted: Boolean): List<List<Vec>> {
    if (min(box.width, box.height) < .01f) return emptyList()
    val radius = min(box.width, box.height) / 2
    val midX = box.center.x
    fun rim(center: Vec, rx: Float, ry: Float) =
        Box.between(center - Vec(rx, ry), center + Vec(rx, ry))

    if (tool == InkTool.SPHERE || tool == InkTool.HEMISPHERE) {
        val sphere = tool == InkTool.SPHERE
        val rx = if (sphere) radius else box.width / 2
        val ry = if (sphere) radius else box.height / 1.3f
        val center = if (sphere) box.center else Vec(midX,
            if (inverted) box.top + ry * .3f else box.bottom - ry * .3f)
        val outline = rim(center, rx, ry)
        val half = rim(center, rx, ry * .3f)
        val contour = if (sphere) ellipse(outline) else if (inverted) ellipse(outline, 0f, HALF_TURN)
            else ellipse(outline, HALF_TURN, FULL_TURN)
        return listOf(contour, ellipse(half, 0f, HALF_TURN)) + dashedEllipse(half, HALF_TURN, FULL_TURN)
    }

    val topScale = .55f
    val rx = box.width / 2
    val ry = min(rx / 2.646f, box.height / 4)
    val base = Vec(midX, if (inverted) box.top + ry else box.bottom - ry)
    val top = Vec(midX, if (inverted) box.bottom - ry * topScale else box.top + ry * topScale)
    val angle = asin(((1 - topScale) * ry / (top.y - base.y)).coerceIn(-1f, 1f))
    val large = rim(base, rx, ry)
    val small = rim(top, rx * topScale, ry * topScale)
    val near = if (inverted) large else small
    val far = if (inverted) small else large
    val sides = listOf(angle, HALF_TURN - angle).map { tangent ->
        val offset = Vec(rx * cos(tangent), ry * sin(tangent))
        listOf(base + offset, top + offset * topScale)
    }
    return listOf(ellipse(near), ellipse(far, angle, HALF_TURN - angle)) +
        dashedEllipse(far, HALF_TURN - angle, FULL_TURN + angle) + sides
}

private data class ProjectionPoint(val position: Vec, val depth: Float)

private fun projectedPolygonSolid(tool: InkTool, box: Box, dragOffset: Vec?): List<List<Vec>> {
    if (min(box.width, box.height) < .01f) return emptyList()
    val count = when (tool) {
        InkTool.TRIANGULAR_PRISM, InkTool.TRIANGULAR_FRUSTUM -> 3
        InkTool.PENTAGONAL_PRISM, InkTool.PENTAGONAL_FRUSTUM -> 5
        InkTool.HEXAGONAL_PRISM, InkTool.HEXAGONAL_FRUSTUM -> 6
        else -> 4
    }
    val unit = List(count) { index ->
        val angle = FULL_TURN * index / count - HALF_TURN / 2
        Vec(cos(angle), sin(angle))
    }
    val unitBox = unit.map(Box::at).reduce(Box::union)
    val base = if (tool == InkTool.CUBE) box.corners() else unit.map { point ->
        Vec(box.left + (point.x - unitBox.left) / unitBox.width * box.width,
            box.top + (point.y - unitBox.top) / unitBox.height * box.height)
    }
    if (dragOffset == null) return listOf(base.closed())
    val length = dragOffset.length()
    if (length < .01f) return emptyList()
    val offset = if (tool == InkTool.CUBE) dragOffset * (box.width * .55f / length) else dragOffset

    val pyramid = tool == InkTool.SQUARE_PYRAMID
    val scale = if (tool in InkTool.TRIANGULAR_FRUSTUM..InkTool.HEXAGONAL_FRUSTUM) .55f else 1f
    val top = if (pyramid) listOf(box.center) else base.map { box.center + (it - box.center) * scale }
    val vertices = base.map { ProjectionPoint(it, 0f) } + top.map { ProjectionPoint(it, 1f) }
    val near = if (offset.y > 0 || offset.y == 0f && offset.x < 0) 1 else -1
    val edges = linkedMapOf<Pair<Int, Int>, Boolean>()
    fun face(indices: List<Int>) {
        val origin = vertices[indices[0]]
        val b = vertices[indices[1]]
        val c = vertices[indices[2]]
        val u = b.position - origin.position
        val v = c.position - origin.position
        val z1 = b.depth - origin.depth
        val z2 = c.depth - origin.depth
        val normalX = u.y * z2 - z1 * v.y
        val normalY = z1 * v.x - u.x * z2
        val normalZ = u.x * v.y - u.y * v.x
        val visible = (-offset.x * normalX - offset.y * normalY + normalZ) * near > .00001f
        for (index in indices.indices) {
            val a = indices[index]
            val d = indices[(index + 1) % indices.size]
            val key = min(a, d) to max(a, d)
            edges[key] = visible || edges[key] == true
        }
    }
    face((count - 1 downTo 0).toList())
    if (!pyramid) face((count until count * 2).toList())
    for (index in base.indices) {
        val next = (index + 1) % count
        face(if (pyramid) listOf(index, next, count) else listOf(index, next, next + count, index + count))
    }
    fun project(index: Int) = vertices[index].let { it.position + offset * it.depth }
    return edges.flatMap { (edge, visible) ->
        val start = project(edge.first)
        val end = project(edge.second)
        if (start.distance(end) < .01f) emptyList() else if (visible) listOf(listOf(start, end)) else dashedLine(start, end)
    }
}

private fun grid(tool: InkTool, box: Box): List<List<Vec>> {
    if (min(box.width, box.height) < .01f) return emptyList()
    if (tool == InkTool.POLAR_GRID) {
        val radius = min(box.width, box.height) / 2
        val circles = (1..5).map { ring -> ellipse(circle(box.center, radius * ring / 5)) }
        return circles + List(12) { index ->
            val angle = FULL_TURN * index / 12
            listOf(box.center, box.center + Vec(cos(angle), sin(angle)) * radius)
        }
    }

    val spacing = max(32f, max(box.width, box.height) / 96)
    val horizontal = when (tool) {
        InkTool.RULED_LINES -> {
            val rowSpacing = max(32f, box.height / 96)
            val first = min(rowSpacing, box.height) / 2
            (0..95).map { first + rowSpacing * it }.takeWhile { it < box.height }
        }
        InkTool.TABLE_GRID -> (1..3).map { box.height * it / 4 }
        else -> (1..95).map { spacing * it }.takeWhile { it < box.height - .001f }
    }.map { y -> listOf(Vec(box.left, box.top + y), Vec(box.right, box.top + y)) }
    if (tool == InkTool.RULED_LINES) return horizontal
    val vertical = if (tool == InkTool.TABLE_GRID) (1..4).map { box.width * it / 5 }
        else (1..95).map { spacing * it }.takeWhile { it < box.width - .001f }
    return listOf(box.corners().closed()) + horizontal +
        vertical.map { x -> listOf(Vec(box.left + x, box.top), Vec(box.left + x, box.bottom)) }
}

private fun numberLine(start: Vec, end: Vec): List<List<Vec>> {
    val delta = end - start
    val length = delta.length()
    if (length < 8f) return emptyList()
    val axis = delta * (1f / length)
    val normal = Vec(-axis.y, axis.x)
    val arrowSize = (length / 9).coerceIn(5f, 18f)
    val arrowBase = end - axis * arrowSize
    val arrowSide = normal * (arrowSize * .45f)
    val spacing = max(24f, length / 64)
    val middle = (start + end) * .5f
    val tickCount = (length / 2 / spacing).toInt()
    val ticks = (-tickCount..tickCount).map { index ->
        val point = middle + axis * (index * spacing)
        val size = if (index == 0) 7f else 4f
        listOf(point - normal * size, point + normal * size)
    }
    return listOf(listOf(start, end), listOf(arrowBase + arrowSide, end, arrowBase - arrowSide)) + ticks
}

private fun markedTriangle(tool: InkTool, start: Vec, end: Vec, box: Box): List<List<Vec>> {
    val equilateral = tool == InkTool.EQUILATERAL_TRIANGLE
    val rise = if (equilateral) box.width / 2 * sqrt(3f) else box.height
    val apex = Vec(box.center.x, end.y - Math.copySign(rise, end.y - start.y))
    val a = Vec(start.x, end.y)
    val b = end
    val edges = listOf(apex to a, apex to b) + if (equilateral) listOf(a to b) else emptyList()
    val marks = edges.mapNotNull { (from, to) ->
        val delta = to - from
        val length = delta.length()
        if (length < 3f) null else {
            val mark = Vec(-delta.y, delta.x) * ((length * .07f).coerceIn(3f, 8f) / length)
            val point = (from + to) * .5f
            listOf(point - mark, point + mark)
        }
    }
    return listOf(listOf(apex, a, b, apex)) + marks
}

private fun rightTrapezoid(start: Vec, end: Vec, delta: Vec): List<List<Vec>> {
    val corner = Vec(start.x, end.y)
    val mark = Vec(Math.copySign(min(abs(delta.x) / 6, 12f), delta.x),
        -Math.copySign(min(abs(delta.y) / 6, 12f), delta.y))
    return listOf(listOf(start, start + Vec(delta.x * .65f, 0f), end, corner, start),
        listOf(corner + Vec(mark.x, 0f), corner + mark, corner + Vec(0f, mark.y)))
}

private fun circularArc(tool: InkTool, center: Vec, delta: Vec): List<List<Vec>> {
    val radius = delta.length()
    if (radius < 2f) return emptyList()
    val sweep = atan2(delta.y, delta.x)
    val angle = if (abs(sweep) < .035f) Math.copySign(.035f, sweep) else sweep
    val points = ellipse(circle(center, radius), 0f, angle, ceil(abs(angle) * 20).toInt().coerceIn(5, 64))
    return listOf(if (tool == InkTool.CIRCULAR_SEGMENT) points.closed() else points)
}

private fun polygon(box: Box, sides: Int): List<List<Vec>> {
    val radius = min(box.width, box.height) / 2
    if (radius < .005f) return emptyList()
    val count = sides.coerceIn(POLYGON_SIDES)
    val phase = if (count == 4) -3 * HALF_TURN / 4 else -HALF_TURN / 2
    val vertices = List(count) { index ->
        val angle = phase + FULL_TURN * index / count
        box.center + Vec(cos(angle), sin(angle)) * radius
    }
    return listOf(vertices.closed())
}

private fun tetrahedron(box: Box): List<List<Vec>> {
    val apex = Vec(box.center.x, box.top)
    val left = Vec(box.left, box.bottom - box.height / 5)
    val right = Vec(box.right, box.bottom - box.height / 5)
    val front = Vec(box.center.x, box.bottom)
    return listOf(listOf(apex, left, front, right, apex), listOf(apex, front)) + dashedLine(left, right)
}
