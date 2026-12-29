package hehs.inkcanvas.qiqi.board

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.ceil
import kotlin.math.cos
import kotlin.math.floor
import kotlin.math.sin
import kotlin.math.sqrt

internal val enbShapeTypes = setOf("StraightLine", "Arrow", "DottedLine", "WavyLine", "Polygon", "Rectangle",
    "Parallelogram", "Trapezoidal", "IsoscelesTriangle", "RightTriangle", "Ellipse")

internal fun enbShapePaths(
    type: String, data: Map<String, String>, width: Float, pointLimit: Int, elementLimit: Int,
): List<List<Vec>> {
    if (type == "Ellipse") {
        val start = enbPoint(data["StartPoint"], width, false)?.pos ?: return emptyList()
        val end = enbPoint(data["EndPoint"], width, false)?.pos ?: return emptyList()
        val center = (start + end) * .5f
        val rx = abs(end.x - start.x) * .5f
        val ry = abs(end.y - start.y) * .5f
        if (rx == 0f && ry == 0f) return emptyList()
        val count = ceil(2 * PI * sqrt(maxOf(rx, ry) * .5f)).toInt().coerceIn(24, 512)
        require(count + 1 <= pointLimit) { "Too many ENB ellipse points" }
        val matrix = enbMatrix(data["Transform"])
        val points = List(count) { index ->
            val angle = 2 * PI * index / count
            matrix(Vec(center.x + rx * cos(angle).toFloat(), center.y + ry * sin(angle).toFloat()))
        }
        return listOf(points + points.first())
    }
    val points = enbSamples(data["Points"], width, pointLimit, false).map(Sample::pos)
    if (points.size < 2) return emptyList()
    val start = points.first()
    val end = points.last()
    return when (type) {
        "Arrow", "DottedLine", "WavyLine" -> enbDecoratedLine(type, start, end, width, pointLimit, elementLimit)
        "StraightLine" -> listOf(points)
        else -> {
            val closed = data["IsClosed"]?.trim()
            val close = closed.equals("true", true) || !closed.equals("false", true) && type != "Polygon"
            if (close && points.size >= 3 && start != end) {
                require(points.size < pointLimit) { "Too many ENB shape points" }
                listOf(points + start)
            } else listOf(points)
        }
    }
}

private fun enbDecoratedLine(
    type: String, start: Vec, end: Vec, width: Float, pointLimit: Int, elementLimit: Int,
): List<List<Vec>> {
    val delta = end - start
    val length = delta.length()
    if (length < .0001f) return emptyList()
    val direction = delta * (1f / length)
    val normal = Vec(-direction.y, direction.x)
    fun position(along: Float, across: Float) = start + direction * along + normal * across
    val line = listOf(start, end)
    return when (type) {
        "Arrow" -> {
            if (pointLimit < 5 || elementLimit < 2) return listOf(line)
            val unit = sqrt(34f)
            val size = minOf(length, unit * width * .5f, if (length < unit * 4f) width * length / 8f else length)
            val base = length - size * 5f / unit
            val side = size * 3f / unit
            listOf(line, listOf(position(base, -side), end, position(base, side)))
        }
        "DottedLine" -> {
            val period = width * 4f
            val count = ceil(length / period).toInt()
            if (period < .5f || count > minOf(10_000, pointLimit / 2, elementLimit)) return listOf(line)
            List(count) { index ->
                val leading = index * period
                listOf(position(leading, 0f), position(minOf(length, leading + width), 0f))
            }
        }
        else -> {
            val diameter = width * 2f
            val arcs = floor(length / diameter).toLong() + 1
            val steps = 8
            if (diameter < .5f || 1L + arcs * steps > pointLimit) return listOf(line)
            val wave = ArrayList<Vec>(1 + arcs.toInt() * steps)
            wave.add(start)
            repeat(arcs.toInt()) { index ->
                val center = index * diameter + width
                val sign = if (index % 2 == 0) 1f else -1f
                for (step in 1..steps) {
                    val angle = PI * (1.0 - step.toDouble() / steps)
                    wave.add(position(center + width * cos(angle).toFloat(), sign * width * sin(angle).toFloat()))
                }
            }
            listOf(wave)
        }
    }
}
