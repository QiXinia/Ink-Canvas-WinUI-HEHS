package hehs.inkcanvas.qiqi.board

import java.io.File
import kotlin.math.abs
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class SmartScriptCrossbarsTest {
    private val fixture = JSONObject(File(projectRoot(), "shared/mobile/ink-crossbars.json").readText())

    @Test fun openCrossbarsStayWithTheirGlyphWhileSpacingStillMovesNeighborsApart() {
        for (source in listOf("strokes", "deviceStrokes")) verify(source)
    }

    @Test fun onlyAUniqueOpenBarOfMatchingPenCanJoinTheAttachedStem() {
        fun body(id: String) = SmartGlyph(stroke("$id-vertical", Vec(30f, 10f), Vec(30f, 64f))).apply {
            add(stroke("$id-top", Vec(0f, 10f), Vec(60f, 10f)))
        }
        fun bar(id: String, height: Float, layer: Int = 0, color: Int = 0xff102030.toInt()) =
            SmartGlyph(stroke(id, Vec(0f, height), Vec(60f, height), layer, color))

        val anchored = body("before")
        val open = bar("open", 73f)
        val otherLayer = bar("layer", 73f, layer = 1)
        val otherColor = bar("color", 73f, color = 0xffae3114.toInt())
        val unambiguous = mutableListOf(otherLayer, open, anchored, otherColor)
        SmartScriptCrossbars.merge(unambiguous)
        assertTrue(open !in unambiguous)
        assertTrue(otherLayer in unambiguous && otherColor in unambiguous)
        assertEquals(3, anchored.strokes.size)

        for (reverse in listOf(false, true)) {
            val main = body("main")
            val bars = listOf(bar("one", 73f), bar("two", 73.4f), main)
            val closeAlternatives = (if (reverse) bars.reversed() else bars).toMutableList()
            SmartScriptCrossbars.merge(closeAlternatives)
            assertEquals(3, closeAlternatives.size)
            assertEquals(2, main.strokes.size)

            val stems = listOf(body("left"), bar("shared", 73f), body("right"))
            val competingStems = (if (reverse) stems.reversed() else stems).toMutableList()
            SmartScriptCrossbars.merge(competingStems)
            assertEquals(3, competingStems.size)
        }
    }

    @Test fun clearlyOverlappingGlyphBoxesKeepTheirGapWhileOtherGapsStillWiden() {
        for (manual in listOf(false, true)) {
            val first = stroke("left", Vec(0f, 10f), Vec(44f, 10f))
            val second = stroke("overlapping", Vec(29f, 14f), Vec(75f, 14f))
            val third = stroke("separate", Vec(80f, 12f), Vec(122f, 12f))
            val glyphs = listOf(first, second, third).map(::SmartGlyph)
            val line = SmartLine(first, 0).apply {
                cell = 50f
                spacingGlyphs = glyphs
            }
            val gap = glyphs[1].bounds.left - glyphs[0].bounds.right
            val before = glyphs[2].bounds.left
            SmartScriptSpacing.characters(line, 1.8f, 1f, 1f, manual)
            assertEquals(gap, glyphs[1].bounds.left - glyphs[0].bounds.right, .001f)
            assertTrue(glyphs[2].bounds.left > before)
        }
    }

    private fun verify(source: String) {
        for (scale in fixture.getJSONArray("scales").floats()) for (reverse in listOf(false, true)) {
            val strokes = strokes(source, scale, reverse)
            val before = strokes.associateBy(Stroke::id)
            val presets = fixture.getJSONArray("characterSpacing").floats()
            val positions = presets.map { spacing ->
                val owners = HashMap<String, String>()
                val changes = SmartScriptEngine.adjustSpacing(strokes, spacing, null, true, owners)
                val edits = SmartScriptTopology.preserve(strokes, changes, spacingTargets = before.keys, glyphOwners = owners)
                for ((a, b) in fixture.getJSONArray("withinGlyph").pairs()) {
                    val actual = distance(before, edits, a, b) / scale
                    val baseline = distance(before, emptyMap(), a, b) / scale
                    assertEquals("$source $scale $reverse $spacing relative $a $b owners=$owners", baseline, actual,
                        fixture.getDouble("maxInternalDrift").toFloat())
                }
                edits
            }
            for ((a, b) in fixture.getJSONArray("betweenGlyphs").pairs()) {
                val response = (distance(before, positions.last(), a, b) - distance(before, positions.first(), a, b)) / scale
                assertTrue("$source $scale $reverse $a $b: $response", response >= fixture.getDouble("minSpacingResponse"))
            }
        }
    }

    private fun strokes(source: String, scale: Float, reverse: Boolean): List<Stroke> {
        val samples = fixture.getJSONArray(source)
        val style = InkStyle(width = fixture.getDouble("baseWidth").toFloat() * scale, taper = InkTaper.NONE)
        val result = List(samples.length()) { index ->
            val xy = samples.getJSONArray(index)
            val points = List(xy.length() / 2) { i ->
                val at = if (reverse) xy.length() / 2 - i - 1 else i
                Sample(Vec(xy.getDouble(at * 2).toFloat() * scale, xy.getDouble(at * 2 + 1).toFloat() * scale),
                    width = style.width, time = 12L * i)
            }
            Stroke(points, style, id = "$index", order = index.toLong())
        }
        return if (reverse) result.reversed() else result
    }

    private fun distance(before: Map<String, Stroke>, after: Map<String, Stroke>, a: Int, b: Int): Float {
        fun x(index: Int) = (after["$index"] ?: before.getValue("$index")).bounds.center.x
        return abs(x(a) - x(b))
    }

    private fun stroke(id: String, start: Vec, end: Vec, layer: Int = 0,
                       color: Int = 0xff102030.toInt()): SmartScriptStroke {
        val positions = List(13) { i -> mix(start, end, i / 12f) }
        val style = InkStyle(color, width = 2.5f, taper = InkTaper.NONE)
        val source = Stroke(positions.map { Sample(it, width = style.width) }, style, layer = layer, id = id)
        return SmartScriptStroke(source, positions.toMutableList(), micro = false)
    }

    private fun JSONArray.floats() = List(length()) { getDouble(it).toFloat() }
    private fun JSONArray.pairs() = List(length()) { getJSONArray(it).let { pair -> pair.getInt(0) to pair.getInt(1) } }
}
