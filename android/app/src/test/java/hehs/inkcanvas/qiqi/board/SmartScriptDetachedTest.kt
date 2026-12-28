package hehs.inkcanvas.qiqi.board

import java.io.File
import kotlin.math.abs
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class SmartScriptDetachedTest {
    private val fixture by lazy {
        val path = "shared/mobile/ink-detached.json"
        JSONObject(listOf(File(path), File("../../$path")).first(File::isFile).readText())
    }

    @Test fun explicitCharacterSpacingPreservesDetachedPartsAndMovesWholeMixedScriptCharacters() {
        val failures = mutableListOf<String>()
        val scales = fixture.getJSONArray("scales")
        val spacing = fixture.getJSONArray("characterSpacing").let { widths ->
            List(widths.length()) { widths.getDouble(it).toFloat() }
        }
        val modes = fixture.getJSONArray("modes")
        for (index in 0 until scales.length()) {
            val scale = scales.getDouble(index).toFloat()
            val original = handwriting(scale)
            val formats = buildMap {
                for (preset in 0 until modes.length()) {
                    val mode = SmartScriptMode.entries[modes.getInt(preset)]
                    put(mode.name, spacing.map { apply(original, mode, it) })
                }
                put("SPACING_ONLY", spacing.map { manualSpacing(original, it) })
            }
            for ((mode, results) in formats) {
                val inside = fixture.getJSONArray("withinGlyph")
                for (pair in 0 until inside.length()) {
                    val indices = inside.getJSONArray(pair)
                    val before = distance(original, indices.getInt(0), indices.getInt(1))
                    for ((column, after) in results.withIndex()) {
                        val drift = (distance(after, indices.getInt(0), indices.getInt(1)) - before) / scale
                        if (abs(drift) > fixture.getDouble("maxInternalDrift")) {
                            failures += "$mode $scale spacing=${spacing[column]} $indices drift=$drift"
                        }
                    }
                }
                val between = fixture.getJSONArray("betweenGlyphs")
                for (pair in 0 until between.length()) {
                    val indices = between.getJSONArray(pair)
                    val growth = (distance(results.last(), indices.getInt(0), indices.getInt(1)) -
                        distance(results.first(), indices.getInt(0), indices.getInt(1))) / scale
                    if (growth < fixture.getDouble("minSpacingResponse")) {
                        failures += "$mode $scale $indices inter-character growth=$growth"
                    }
                }
            }
        }
        assertTrue(failures.joinToString("\n"), failures.isEmpty())
    }

    @Test fun englishWordBoundaryAndLettersRemainSeparateAtWideSpacing() {
        val word = handwriting(1f).drop(7)
        val phrase = word + word.map { stroke ->
            stroke.copy(id = "next-${stroke.id}", samples = stroke.samples.map { sample ->
                sample.copy(pos = sample.pos + Vec(180f, 0f))
            })
        }
        val compact = apply(phrase, SmartScriptMode.STRONG, .6f)
        val wide = apply(phrase, SmartScriptMode.STRONG, 1.8f)
        for ((left, right) in listOf(1 to 3, 3 to 4, 8 to 10, 10 to 11)) {
            assertTrue("English spacing between strokes $left and $right",
                distance(wide, left, right) - distance(compact, left, right) >= 2f)
        }
        for (formatted in listOf(compact, wide)) {
            val wordGap = formatted.drop(word.size).minOf { it.bounds.left } - formatted.take(word.size).maxOf { it.bounds.right }
            assertTrue("The two English words remain distinct at both spacing settings", wordGap > 28f)
        }
    }

    @Test fun mixedScriptSpacingProgressesThroughAll25SliderSteps() {
        val pairs = fixture.getJSONArray("betweenGlyphs").let { entries ->
            List(entries.length()) { index -> entries.getJSONArray(index).let { it.getInt(0) to it.getInt(1) } }
        }
        val failures = mutableListOf<String>()
        for (scale in listOf(.5f, 1f, 2f)) {
            val original = handwriting(scale)
            for (mode in listOf(SmartScriptMode.BALANCED, SmartScriptMode.STRONG, null)) {
                val distances = (60..180 step 5).map { percentage ->
                    val spacing = percentage / 100f
                    val result = if (mode == null) manualSpacing(original, spacing) else apply(original, mode, spacing)
                    pairs.map { (left, right) -> distance(result, left, right) / scale }
                }
                for ((index, pair) in pairs.withIndex()) {
                    val values = distances.map { it[index] }
                    val regressions = values.zipWithNext().mapIndexedNotNull { step, (previous, next) ->
                        if (next >= previous - .002f) null else "${60 + step * 5}%→${65 + step * 5}%: $previous→$next"
                    }
                    if (regressions.isNotEmpty()) failures += "$scale ${mode ?: "Spacing only"} $pair: ${regressions.joinToString()}"
                }
            }
        }
        assertTrue(failures.joinToString("\n"), failures.isEmpty())
    }

    @Test fun capitalLetterBarsStayInTheStemGlyphAtThreeScales() {
        for (scale in listOf(.5f, 1f, 2f)) {
            val original = handwriting(scale)
            for (mode in listOf(SmartScriptMode.BALANCED, SmartScriptMode.STRONG, null)) {
                val owners = HashMap<String, String>()
                if (mode == null) SmartScriptEngine.adjustSpacing(original, 1.4f, null, true, owners)
                else SmartScriptEngine.refine(original, SmartScriptSettings(mode, characterSpacing = 1.4f).options(), owners)
                val stem = owners.getValue("sample-8")
                assertEquals("$scale ${mode ?: "Spacing only"}", setOf("sample-7", "sample-8", "sample-9"),
                    owners.filterValues { it == stem }.keys)
            }
        }
    }

    @Test fun aDetachedHookUsesItsNearestBodyRegardlessOfOrderAndDoesNotJoinOnATie() {
        val contest = fixture.getJSONObject("contest")
        val hook = contest.getInt("hook")
        val shape = contest.getJSONArray("strokes")
        val shifts = contest.getJSONArray("proposalDx")
        val cases = contest.getJSONArray("cases")
        for (scale in listOf(.5f, 1f, 2f)) for (index in 0 until cases.length()) {
            val test = cases.getJSONObject(index)
            val width = fixture.getDouble("baseWidth").toFloat() * scale
            val original = List(shape.length()) { stroke ->
                val rows = shape.getJSONArray(stroke)
                val offset = if (stroke == hook) test.getDouble("shift").toFloat() else 0f
                val samples = List(rows.length() / 2) { point ->
                    val x = rows.getDouble(point * 2).toFloat() + offset
                    val y = rows.getDouble(point * 2 + 1).toFloat()
                    Sample(Vec(x, y) * scale, width = width, time = point * 12L)
                }
                Stroke(samples, InkStyle(width = width, taper = InkTaper.NONE), id = "contest-$stroke")
            }
            val target = original.mapIndexedNotNull { i, stroke ->
                val move = shifts.getDouble(i).toFloat() * scale
                if (move == 0f) null else stroke.id to stroke.copy(samples = stroke.samples.map { it.copy(pos = it.pos + Vec(move, 0f)) })
            }.toMap()
            for (order in listOf(original, original.asReversed())) {
                val result = SmartScriptTopology.preserve(order, target, limitShift = true, joinDetached = true)
                val before = original[hook]
                val after = result[before.id] ?: before
                val delta = after.bounds.center.x - before.bounds.center.x
                assertEquals("$scale / $test / ${order.first().id}", test.getDouble("expectedDx").toFloat() * scale, delta, .002f)
            }
        }
    }

    private fun handwriting(scale: Float): List<Stroke> {
        val width = fixture.getDouble("baseWidth").toFloat() * scale
        return handwritingSample().mapIndexed { index, coordinates ->
            val samples = List(coordinates.size / 2) { i ->
                Sample(Vec(coordinates[i * 2], coordinates[i * 2 + 1]) * scale, width = width, time = i * 16L)
            }
            Stroke(samples, InkStyle(width = width, taper = InkTaper.NONE), order = index.toLong(), id = "sample-$index")
        }
    }

    private fun apply(original: List<Stroke>, mode: SmartScriptMode, spacing: Float): List<Stroke> {
        val options = SmartScriptSettings(mode, characterSpacing = spacing).options()
        val owners = if (options.tracksGlyphs) HashMap<String, String>() else null
        val changes = SmartScriptTopology.preserve(original, SmartScriptEngine.refine(original, options, owners),
            limitShift = !options.adjustsSpacing, glyphOwners = owners.orEmpty(), joinDetached = options.optimizeCjk)
        return original.map { changes[it.id] ?: it }
    }

    private fun manualSpacing(original: List<Stroke>, spacing: Float): List<Stroke> {
        if (spacing == 1f) return original
        val selected = original.mapTo(HashSet(), Stroke::id)
        val owners = HashMap<String, String>()
        val changes = SmartScriptEngine.adjustSpacing(original, spacing, null, true, owners)
        val safe = SmartScriptTopology.preserve(original, changes, spacingTargets = selected, glyphOwners = owners)
        return original.map { safe[it.id] ?: it }
    }

    private fun distance(strokes: List<Stroke>, left: Int, right: Int) =
        strokes[right].bounds.center.x - strokes[left].bounds.center.x
}
