package hehs.inkcanvas.qiqi.classroom

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File

/** Consume the same vectors as the ArkTS runner and C# vector generator; no hand-copied goldens. */
class ClassroomParityTest {
    private fun file(path: String) = sequenceOf(File(path), File("../$path"), File("../../$path"))
        .first { it.isFile }.readText().let(::JSONObject)

    private fun JSONArray.strings() = List(length()) { getString(it) }

    // Android's platform org.json does not expose the desktop library's similar() method.
    private fun plain(value: Any?): Any? = when (value) {
        is JSONObject -> value.keys().asSequence().associateWith { plain(value.get(it)) }
        is JSONArray -> List(value.length()) { plain(value.get(it)) }
        JSONObject.NULL -> null
        else -> value
    }

    private fun JSONArray.randoms(): () -> Double {
        var cursor = 0
        return { optDouble(cursor++, 0.0) }
    }

    private fun vectors(name: String, run: (String, JSONArray, JSONObject) -> Any) {
        val cases = file("parity/vectors/$name.json").getJSONArray("cases")
        assertTrue(cases.length() > 0)
        for (index in 0 until cases.length()) {
            val item = cases.getJSONObject(index)
            val input = item.getJSONArray("input")
            val id = item.getString("id")
            val actual = run(item.getString("fn"), input, item)
            assertEquals(id, plain(item.get("expected")), plain(actual))
        }
    }

    @Test fun countdown() = vectors("countdown") { fn, input, item ->
        when (fn) {
            "countdownInterval" -> countdownInterval(input.getInt(0))
            "countdownDisplay" -> countdownDisplay(input.getDouble(0))
            "countdownTick" -> {
                val tick = countdownTick(input.getInt(0), input.getDouble(1))
                val expected = item.getJSONObject("expected")
                assertEquals(expected.getDouble("Ring"), tick.ring, item.getDouble("tolerance"))
                JSONObject().put("Display", tick.display).put("Ring", expected.get("Ring"))
                    .put("Finished", tick.finished)
            }
            else -> error(fn)
        }
    }

    @Test fun roster() = vectors("roster") { fn, input, _ ->
        require(fn == "rosterProbe")
        val text = input.getString(0)
        val rows = text.trimStart('\uFEFF').lines().filter(String::isNotBlank)
        val delimiter = if ('\t' in rows.firstOrNull().orEmpty()) '\t' else ','
        JSONObject().put("Names", JSONArray(ClassroomRoster.parse(text)))
            .put("FieldCounts", JSONArray(rows.map { ClassroomRoster.fields(it, delimiter).size }))
    }

    private fun lottery(input: JSONArray) = ClassroomLottery().apply {
        setRoster(ClassroomRoster.parse(input.getString(0)), input.getInt(1))
        noRepeat = input.getBoolean(2)
    }

    @Test fun lottery() = vectors("lottery") { fn, input, _ ->
        require(fn == "lotterySequence")
        val lottery = lottery(input)
        val randoms = input.getJSONArray(3)
        JSONArray(List(randoms.length()) { index ->
            lottery.draw(1) { randoms.getDouble(index) }.firstOrNull() ?: JSONObject.NULL
        })
    }

    @Test fun lotteryDraw() = vectors("lottery-draw") { fn, input, _ ->
        require(fn == "drawSequenceProbe")
        val lottery = lottery(input)
        val random = input.getJSONArray(4).randoms()
        val draws = List(2) { lottery.draw(input.getInt(3), random) }
        JSONObject().put("Draws", JSONArray(draws)).put("Remaining", lottery.remaining)
            .put("HistoryCount", lottery.history.size)
    }

    @Test fun lotteryRoll() = vectors("lottery-roll") { fn, input, _ ->
        when (fn) {
            "applyReplaceRules" -> JSONArray(ClassroomRoster.applyRules(
                ClassroomRoster.parse(input.getString(0)), input.getString(1)))
            "lotteryDisplayName" -> ClassroomLottery().apply {
                setRoster(input.getJSONArray(0).strings())
            }.name(input.getInt(1))
            "lotteryFlicker" -> JSONArray(ClassroomLottery().apply {
                setRoster(emptyList(), input.getInt(0))
            }.flicker(input.getJSONArray(1).randoms()))
            "lotteryDrawUnique" -> JSONArray(ClassroomLottery.previewNumbers(
                input.getInt(0), input.getInt(1), input.getJSONArray(2).randoms()))
            "lotterySplitGroups" -> JSONArray(ClassroomLottery.splitGroups(input.getJSONArray(0).strings()))
            else -> error(fn)
        }
    }

    @Test fun calculator() {
        val examples = file("shared/classroom/examples.json").getJSONArray("calculator")
        assertTrue(examples.length() > 0)
        for (index in 0 until examples.length()) {
            val item = examples.getJSONObject(index)
            val input = item.getString("input")
            val actual = ClassroomCalculator.evaluate(input)
            if (item.isNull("expected")) assertNull(input, actual)
            else assertEquals(input, item.getDouble("expected"), requireNotNull(actual).toDouble(), 1e-9)
        }
    }

    @Test fun scoreboard() {
        val examples = file("shared/classroom/examples.json").getJSONArray("scoreboard")
        assertTrue(examples.length() > 0)
        for (index in 0 until examples.length()) {
            val item = examples.getJSONObject(index)
            val scores = Scoreboard(item.getInt("teams"))
            val steps = item.getJSONArray("steps")
            for (i in 0 until steps.length()) {
                when (val step = steps.get(i)) {
                    "undo" -> scores.undo()
                    "reset" -> scores.reset()
                    is JSONArray -> scores.update(step.getInt(0), step.getInt(1))
                    else -> error(step)
                }
            }
            val points = JSONArray(scores.teams.map { it.points })
            assertEquals(item.toString(), plain(item.getJSONArray("expected")), plain(points))
        }
    }
}
