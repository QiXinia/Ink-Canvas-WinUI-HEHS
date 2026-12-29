package hehs.inkcanvas.qiqi.board

import java.io.File
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class SmartScriptPreviewTest {
    private val fixture = JSONObject(File(projectRoot(), "shared/mobile/ink-morph.json").readText())
    private var time = 0L
    private var enabled = true
    private var invalidations = 0
    private val preview = SmartScriptPreview({ invalidations++ }, { time }, { enabled })

    @Test fun retargetsFromWhatWasDrawnWithoutAlteringCommittedGeometryOrMetadata() {
        val original = stroke("from")
        val editor = BoardEngine()
        assertTrue(editor.append(original))
        val first = editor.exportStrokes(false).single()
        val target = withGeometry(first, "target")
        assertTrue(editor.replaceHandwriting(mapOf(first.id to target), automatic = true) {
            preview.begin(it, mapOf(first.id to target), automatic = true)
        })
        assertSame(target, editor.exportStrokes(false).single())
        assertPositions("from", current(target))
        time = fixture.getLong("onlineMs") / 2
        assertPositions("onlineHalf", current(target))
        val retarget = withGeometry(target, "retarget")
        assertTrue(editor.replaceHandwriting(mapOf(first.id to retarget), automatic = false) {
            preview.begin(it, mapOf(first.id to retarget), automatic = false)
        })
        assertSame(retarget, editor.exportStrokes(false).single())
        assertPositions("onlineHalf", current(retarget))
        val previewBounds = preview.frame()?.selectionBounds?.invoke(editor.page.elements, setOf(retarget.id))
        assertNotNull(previewBounds)
        assertNotEquals(retarget.bounds, previewBounds)
        assertTrue(points("onlineHalf").all { it in requireNotNull(previewBounds) })
        assertTrue(current(retarget).zip(retarget.samples).all { (frame, end) -> frame.copy(pos = end.pos) == end })
        time += fixture.getLong("selectionMs") / 2
        assertPositions("selectionHalf", current(retarget))
        editor.undo()
        assertSame(target, editor.exportStrokes(false).single())
        assertNull(preview.frame()?.samples?.invoke(target))
        editor.redo()
        assertSame(retarget, editor.exportStrokes(false).single())
        time += fixture.getLong("selectionMs") / 2
        assertNull(preview.frame())
    }

    @Test fun independentStrokesRetainTheirOwnClockAndExpireSeparately() {
        val from = stroke("from")
        val target = withGeometry(from, "target")
        preview.begin(listOf(from), mapOf(from.id to target), automatic = true)
        time = 75L
        val second = from.copy(id = "another", order = 2L, layer = 1)
        val next = withGeometry(second, "retarget")
        preview.begin(listOf(second), mapOf(second.id to next), automatic = false)
        time = 95L
        assertPositions("onlineHalf", current(target))
        assertNotEquals(next.samples, current(next))
        time = 190L
        assertNull(preview.frame()?.samples?.invoke(target))
        assertNotEquals(next.samples, current(next))
        time = 295L
        assertNull(preview.frame())
    }

    @Test fun styleWidthOnlyInterpolatesAndRetargetsWithoutChangingPressure() {
        val original = stroke("from")
        fun widen(factor: Float) = original.copy(samples = original.samples.map { it.copy(width = it.width * factor) })
        val wider = widen(2f)
        preview.begin(listOf(original), mapOf(original.id to wider), automatic = false)
        assertEquals(original.samples, current(wider))
        time = fixture.getLong("selectionMs") / 2
        val halfway = current(wider)
        for (i in halfway.indices) {
            assertEquals(original.samples[i].width * 1.875f, halfway[i].width, .0002f)
            assertEquals(wider.samples[i], halfway[i].copy(width = wider.samples[i].width))
        }
        val narrower = widen(.5f)
        preview.begin(listOf(wider), mapOf(original.id to narrower), automatic = false)
        assertEquals(halfway, current(narrower))
        time += fixture.getLong("selectionMs")
        assertNull(preview.frame())
    }

    @Test fun disabledAnimationsAndLargeSelectionsUseCommittedInkWithoutFrameWork() {
        val from = stroke("from")
        val target = withGeometry(from, "target")
        enabled = false
        preview.begin(listOf(from), mapOf(from.id to target), automatic = true)
        assertNull(preview.frame())
        assertEquals(0, invalidations)
        enabled = true
        val large = (0 until 13).map { from.copy(id = it.toString()) }
        preview.begin(large, large.associate { it.id to withGeometry(it, "target") }, automatic = false)
        assertNull(preview.frame())
        assertEquals(0, invalidations)
        preview.begin(listOf(from), mapOf(from.id to target), automatic = true)
        assertNotNull(preview.frame())
        preview.clear()
        assertNull(preview.frame())
    }

    @Test fun resamplesUnevenPathsAndKeepsTheirOriginalEndsInTheFirstFrame() {
        val previous = stroke("from")
        val target = previous.copy(samples = withGeometry(previous, "target").samples.let { it + it.last() })
        preview.begin(listOf(previous), mapOf(previous.id to target), automatic = false)
        val samples = current(target)
        assertEquals(target.samples.size, samples.size)
        assertEquals(previous.samples.first().pos, samples.first().pos)
        assertEquals(previous.samples.last().pos, samples.last().pos)
        assertTrue(previous.samples.all { it.pos in requireNotNull(preview.frame()?.bounds?.invoke(target)) })
    }

    private fun stroke(name: String): Stroke {
        val points = points(name).mapIndexed { i, point ->
            Sample(point, pressure = fixture.getJSONArray("pressure").getDouble(i).toFloat(),
                width = fixture.getJSONArray("width").getDouble(i).toFloat(), time = fixture.getJSONArray("timeMs").getLong(i),
                tiltX = .12f * i, tiltY = -.08f * i, hasPressure = true, subMillisecond = .125f)
        }
        return Stroke(points, InkStyle(0xff344958.toInt()), layer = 2, order = 12L, id = "morph-test")
    }

    private fun withGeometry(stroke: Stroke, name: String): Stroke {
        val positions = points(name)
        return stroke.copy(samples = stroke.samples.mapIndexed { i, point -> point.copy(pos = positions[i]) })
    }

    private fun points(name: String): List<Vec> = fixture.getJSONArray(name).let { array ->
        List(array.length() / 2) { i -> Vec(array.getDouble(i * 2).toFloat(), array.getDouble(i * 2 + 1).toFloat()) }
    }

    private fun current(stroke: Stroke) = requireNotNull(preview.frame()?.samples?.invoke(stroke))

    private fun assertPositions(name: String, samples: List<Sample>) {
        points(name).zip(samples).forEach { (point, sample) ->
            assertEquals(point.x, sample.pos.x, .0002f)
            assertEquals(point.y, sample.pos.y, .0002f)
        }
    }
}
