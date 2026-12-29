package hehs.inkcanvas.qiqi.board

import kotlin.math.abs
import org.junit.Assert.*
import org.junit.Test

class SmartScriptStraighteningTest {
    @Test fun alignsNearHorizontalAndVerticalInBothDirectionsWithoutHooks() {
        val horizontal = List(11) { i -> Vec(100f + i * 15, 180f - i * 2.4f) }
        val vertical = horizontal.map { Vec(it.y, it.x) }
        for ((source, minor) in listOf(horizontal to Vec::y, vertical to Vec::x)) {
            for (input in listOf(source, source.reversed())) {
                val output = SmartScriptGeometry.refine(input, 3f, 1f, straighten = true, cjk = true)
                val start = minor(input.first())
                val end = minor(input.last())
                val movedStart = minor(output.first())
                val movedEnd = minor(output.last())
                assertEquals(.35f * abs(start - end), abs(movedStart - movedEnd), .002f)
                val step = (movedEnd - movedStart) / output.lastIndex
                assertTrue(output.zipWithNext().all { (a, b) -> abs(minor(b) - minor(a) - step) < .002f })
            }
        }
    }

    @Test fun doesNotStraightenShortDotsDiagonalsOrBacktracksHiddenByTwoCorners() {
        val line = List(11) { i -> Vec(i * 12f, i * 4f) }
        val dot = List(7) { i -> Vec(i * .2f, i * .02f) }
        val backtrack = listOf(0f, 25f, 50f, 75f, 52f, 25f, 40f, 65f, 88f, 100f).map { Vec(it, it * .12f) }
        for (trace in listOf(line, dot, backtrack, backtrack.reversed())) {
            val normal = SmartScriptGeometry.refine(trace, 3f, 1f, straighten = true, cjk = true)
            val disabled = SmartScriptGeometry.refine(trace, 3f, 1f, straighten = false, cjk = true)
            assertEquals(disabled, normal)
            assertEquals(trace.first(), normal.first())
            assertEquals(trace.last(), normal.last())
        }
    }
}
