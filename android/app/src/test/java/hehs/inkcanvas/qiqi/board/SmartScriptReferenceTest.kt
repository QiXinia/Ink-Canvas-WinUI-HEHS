package hehs.inkcanvas.qiqi.board

import java.io.File
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class SmartScriptReferenceTest {
    private val vector by lazy {
        val name = "shared/mobile/ink-reference.json"
        JSONObject(listOf(File(name), File("../../$name")).first(File::isFile).readText()).getJSONObject("smartScript")
    }

    @Test fun windowsCornerGeometryMatchesAtEverySample() {
        val cases = vector.getJSONArray("geometry")
        for (i in 0 until cases.length()) {
            val reference = cases.getJSONObject(i)
            fun points(key: String) = reference.getJSONArray(key).let { array ->
                List(array.length()) { j -> array.getJSONArray(j).vector() }
            }
            val expected = points("expected")
            val refined = SmartScriptGeometry.refine(points("input"), reference.numeric("baseWidth", 3f),
                reference.numeric("strength", .9f), reference.getBoolean("straightenStrokes"),
                reference.getBoolean("optimizeCjk"))
            assertEquals(expected.size, refined.size)
            for (j in refined.indices) coordinate(reference.getString("id") + " point $j", expected[j], refined[j])
        }
    }

    @Test fun windowsManualAndOnlineVectorsPreserveOriginalIdentitiesAndSampleMetadata() {
        val cases = vector.getJSONArray("cases")
        for (i in 0 until cases.length()) {
            val reference = cases.getJSONObject(i)
            val id = reference.getString("id")
            val entries = reference.getJSONArray("strokes")
            val original = List(entries.length()) { index -> entries.getJSONObject(index).stroke() }
            val cjk = reference.optBoolean("optimizeCjk", true)
            val settings = SmartScriptSettings(SmartScriptMode.entries[reference.optInt("mode", 0)],
                reference.numeric("characterSpacing", 1f), reference.numeric("lineSpacing", 1f),
                reference.optBoolean("straightenStrokes", true), reference.optBoolean("alignLines", true), cjk)
            val changes = when (val operation = reference.getString("operation")) {
                "selection" -> SmartScriptEngine.refine(original, settings.options())
                "adjustSpacing" -> SmartScriptEngine.adjustSpacing(original,
                    reference.optDouble("characterSpacing").toFloat(), reference.optDouble("lineSpacing").toFloat(), cjk)
                "online" -> {
                    val recent = reference.getJSONArray("recentIndices")
                    SmartScriptEngine.online(original[reference.getInt("latestIndex")],
                        List(recent.length()) { original[recent.getInt(it)] }, settings.options())
                }
                else -> error("Unknown SmartScript reference $operation")
            }
            val expected = reference.getJSONArray("expected")
            assertEquals(id, expected.length(), changes.size)
            for (j in 0 until expected.length()) {
                val replacement = expected.getJSONObject(j)
                val before = original[replacement.getInt("index")]
                val after = requireNotNull(changes[before.id]) { "$id did not refine stroke ${replacement.getInt("index")}" }
                val sample = replacement.getJSONObject("stroke").stroke()
                assertTrue(replacement.getBoolean("idPreserved"))
                assertEquals(before.id, after.id)
                assertEquals(sample.style, after.style)
                assertEquals(sample.layer, after.layer)
                assertEquals(sample.order, after.order)
                assertEquals(sample.samples.size, after.samples.size)
                for (k in sample.samples.indices) {
                    val actual = after.samples[k]
                    val expectedPoint = sample.samples[k]
                    coordinate("$id stroke $j point $k", expectedPoint.pos, actual.pos)
                    assertEquals("$id stroke $j point $k width", expectedPoint.width, actual.width, .002f)
                    assertEquals(expectedPoint.copy(pos = actual.pos, width = actual.width), actual)
                }
            }
        }
    }

    @Test fun windowsHandwritingStylesMatchOnExplicitSelectedStrokes() {
        val name = "shared/mobile/ink-styles.json"
        val cases = JSONObject(listOf(File(name), File("../../$name")).first(File::isFile).readText()).getJSONArray("cases")
        val mismatches = mutableListOf<String>()
        for (i in 0 until cases.length()) {
            val reference = cases.getJSONObject(i)
            val raw = reference.getJSONArray("strokes")
            val originals = List(raw.length()) { raw.getJSONObject(it).stroke() }
            val indices = reference.getJSONArray("selectedIndices")
            val selected = List(indices.length()) { originals[indices.getInt(it)] }
            val config = SmartScriptSettings(mode = SmartScriptMode.entries[reference.getInt("mode")],
                straighten = reference.getBoolean("straightenStrokes"), alignLines = reference.getBoolean("alignLines"),
                optimizeCjk = reference.getBoolean("optimizeCjk"))
            val styles = reference.getJSONArray("styles")
            assertEquals(SmartScriptStyle.entries.size, styles.length())
            for (j in 0 until styles.length()) {
                val style = styles.getJSONObject(j)
                val caption = "${reference.getString("id")} ${style.getString("name")}"
                try {
                    val changes = SmartScriptEngine.refine(selected, config.copy(style = SmartScriptStyle.entries[style.getInt("style")]).options())
                    val expected = style.getJSONArray("expected")
                    assertTrue(changes.keys.all { id -> selected.any { it.id == id } })
                    assertEquals(caption, expected.length(), changes.size)
                    for (k in 0 until expected.length()) {
                        val replacement = expected.getJSONObject(k)
                        val before = originals[replacement.getInt("index")]
                        val after = requireNotNull(changes[before.id]) { "$caption did not refine stroke $k" }
                        val vector = replacement.getJSONObject("stroke").stroke()
                        assertTrue(replacement.getBoolean("idPreserved"))
                        assertEquals(before.copy(samples = after.samples), after)
                        assertEquals(vector.samples.size, after.samples.size)
                        for (point in after.samples.indices) {
                            val expectedPoint = vector.samples[point]
                            val actual = after.samples[point]
                            coordinate("$caption stroke $k point $point", expectedPoint.pos, actual.pos)
                            assertEquals("$caption stroke $k point $point width", expectedPoint.width, actual.width, .002f)
                            assertEquals(before.samples[point].copy(pos = actual.pos, width = actual.width), actual)
                        }
                    }
                } catch (mismatch: AssertionError) {
                    mismatches += mismatch.message.orEmpty()
                }
            }
        }
        assertTrue(mismatches.joinToString("\n"), mismatches.isEmpty())
    }

    private fun coordinate(label: String, expected: Vec, actual: Vec) {
        assertEquals("$label x", expected.x, actual.x, .002f)
        assertEquals("$label y", expected.y, actual.y, .002f)
    }

    private fun JSONArray.vector() = Vec(number(0), number(1))

    private fun JSONObject.stroke(): Stroke {
        val points = getJSONArray("points")
        val samples = List(points.length()) { index ->
            val point = points.getJSONArray(index)
            Sample(point.vector(), point.number(2), point.number(3), point.getLong(4),
                point.number(6), point.number(7), point.getBoolean(5))
        }
        val style = InkStyle(getLong("color").toInt(), numeric("baseWidth", 3f), InkTaper.NONE,
            getBoolean("isHighlighter"), getInt("highlighterAlpha"))
        return Stroke(samples, style, getInt("layer"), getBoolean("recognized"),
            order = (opt("layerOrder") as? Number)?.toLong())
    }
}
