package hehs.inkcanvas.qiqi.classroom

import org.junit.Assert.*
import org.junit.Test
import java.io.ByteArrayInputStream
import java.nio.charset.Charset

class ClassroomModelTest {
    @Test fun countdownFreezesAcrossPauseAndSkipsAllElapsedRounds() {
        val timer = ClassroomClock()
        timer.configure(3)
        timer.repeat = true
        timer.toggle(1000)
        timer.configure(9)
        assertEquals(3, timer.total)
        timer.toggle(1750)
        assertEquals(750L, timer.elapsedMs(8500))
        timer.addMinute()
        assertEquals(63, timer.total)
        timer.toggle(8500)
        assertFalse(timer.tick(70_749))
        assertEquals(1, timer.read(70_749).display)
        assertTrue(timer.tick(77_750))
        assertEquals(4L, timer.round)
        assertEquals(1000L, timer.elapsedMs(77_750))
        assertEquals(2, timer.read(77_750).display)
        assertTrue(timer.running)
        assertFalse(timer.tick(77_750))
        timer.repeat = false
        assertTrue(timer.tick(95_000))
        assertEquals(ClockState.FINISHED, timer.state)
        assertFalse(timer.tick(95_001))
        timer.toggle(99_000)
        assertEquals(1L, timer.round)
        assertEquals(3, timer.total)
        timer.reset()
        assertEquals(ClockState.READY, timer.state)
    }

    @Test fun changingTheMinuteWhileRunningCannotMoveTheDeadlineIntoThePast() {
        val clock = ClassroomClock()
        clock.configure(90)
        clock.toggle(1000)
        assertTrue(clock.canSubtractMinute(30_999))
        assertFalse(clock.canSubtractMinute(31_000))
        clock.subtractMinute(31_001)
        assertEquals(90, clock.total)
        clock.addMinute()
        clock.subtractMinute(31_002)
        assertEquals(90, clock.total)
        clock.toggle(31_003)
        assertFalse(clock.canSubtractMinute(120_000))
        clock.reset()
        clock.subtractMinute(120_000)
        assertEquals(30, clock.duration)
    }

    @Test fun stopwatchLapsRecordSplitsAndIgnorePausedTime() {
        val stopwatch = ClassroomClock(true)
        stopwatch.lap(10)
        stopwatch.toggle(1000)
        stopwatch.lap(2020)
        stopwatch.toggle(2300)
        stopwatch.lap(3300)
        stopwatch.toggle(4300)
        stopwatch.lap(5555)
        assertEquals(listOf(Lap(1020, 1020), Lap(1535, 2555)), stopwatch.laps)
        assertFalse(stopwatch.tick(600_000))
        repeat(1024) { stopwatch.lap(600_000L + it) }
        assertEquals(ClassroomClock.MAX_LAPS, stopwatch.laps.size)
        stopwatch.reset()
        assertTrue(stopwatch.laps.isEmpty())
        assertEquals(0L, stopwatch.elapsedMs(780_000))
    }

    @Test fun reapplyingTheSameNamesDoesNotResetTheCurrentRound() {
        val draw = ClassroomLottery()
        draw.noRepeat = true
        val names = listOf("A", "B", "C")
        draw.setRoster(names)
        assertEquals(listOf("A", "B"), draw.draw(2) { 0.0 })
        draw.setRoster(names.toList())
        draw.noRepeat = true
        assertEquals(listOf("C"), draw.draw(2) { 0.0 })
        assertEquals(0, draw.remaining)
        assertTrue(draw.draw(1).isEmpty())
        assertEquals(2, draw.history.size)
        draw.reset()
        assertEquals(3, draw.remaining)
        draw.setRoster(listOf("A", "A"))
        assertEquals(listOf("A", "A"), draw.draw(2))
        draw.noRepeat = false
        repeat(25) { draw.draw(1) }
        assertEquals(20, draw.history.size)
        draw.setRoster(emptyList(), 3)
        assertTrue(draw.history.isEmpty())
        assertEquals(setOf("1", "2", "3"), draw.draw(100) { 0.0 }.toSet())
    }

    @Test fun decodingAndReeditingPreserveActualNames() {
        val names = listOf("Name", "陈,晨", "顾\"佳", "O’Neil", "A\tB")
        assertEquals(names, ClassroomRoster.parse(ClassroomRoster.editable(names)))
        val text = "班级\t姓名\r一班\t李红\r二班\t张艺"
        for (encoding in listOf(Charsets.UTF_8, Charsets.UTF_16, Charset.forName("GB18030"))) {
            assertEquals(listOf("李红", "张艺"), ClassroomRoster.read(
                ByteArrayInputStream(text.toByteArray(encoding))))
        }
        assertThrows(IllegalArgumentException::class.java) { ClassroomRoster.parse("X\u0000Y") }
        assertThrows(IllegalArgumentException::class.java) { ClassroomRoster.parse("a".repeat(129)) }
        assertThrows(IllegalArgumentException::class.java) { ClassroomRoster.parse("A\n".repeat(10_001)) }
        assertThrows(IllegalArgumentException::class.java) {
            ClassroomRoster.read(ByteArrayInputStream(ByteArray(ClassroomRoster.MAX_BYTES + 1)))
        }
    }

    @Test fun replacementRulesAreOrderedAndPreviewNeverDrawsAnyone() {
        assertEquals(listOf("B", "C", "C"), ClassroomRoster.applyRules(
            listOf("A", "B", "C", "D"), "B-->C\nA-->B\nA-->D\nD-->"))
        val lottery = ClassroomLottery()
        lottery.noRepeat = true
        assertEquals(5, lottery.flicker { 0.0 }.toSet().size)
        assertTrue(lottery.history.isEmpty())
        assertEquals(60, lottery.remaining)
    }

    @Test fun scoresCanUndoTeamRemovalAndRemainBounded() {
        val scores = Scoreboard(4)
        scores.update(3, 1)
        scores.edit(listOf("A", "B"))
        assertEquals(2, scores.teams.size)
        scores.undo()
        assertEquals(Team("", 1), scores.teams[3])
        repeat(10_050) { scores.update(0, -1) }
        assertEquals(-9999, scores.teams[0].points)
        repeat(64) { scores.undo() }
        assertFalse(scores.canUndo)
        assertEquals(-9935, scores.teams[0].points)
    }

    @Test fun calculatorProducesDecimalTextAndRejectsOtherSyntax() {
        assertEquals("0.3", ClassroomCalculator.evaluate("0.1+0.2"))
        assertEquals("0", ClassroomCalculator.evaluate("-0"))
        assertEquals("1", ClassroomCalculator.evaluate("(".repeat(16) + "1" + ")".repeat(16)))
        for (input in listOf("2;3", "π", "NaN", "1,000", "1\t.5", "0÷0", "()")) {
            assertNull(input, ClassroomCalculator.evaluate(input))
        }
    }

    @Test fun savedSpotlightsScaleAndWrapAtBothEnds() {
        val focus = FocusSequence()
        val edge = FocusRegion(x = 1f, y = 0f, radius = .2f)
        assertEquals(Aperture(900f, 100f, 100f, 100f), edge.project(1000, 500))
        assertEquals(Aperture(200f, 50f, 50f, 50f), edge.project(250, 500))
        assertTrue(focus.add(edge))
        val rectangle = edge.copy(rectangle = true).scale(3f)
        assertEquals(Aperture(100f, 100f, 100f, 100f), rectangle.project(200, 400))
        assertTrue(focus.add(rectangle))
        assertEquals(edge, focus.step(true))
        assertEquals(rectangle, focus.step(false))
        assertEquals(edge, focus.remove())
        assertNull(focus.remove())
        assertNull(focus.step(true))
        repeat(FocusSequence.MAX) { assertTrue(focus.add(edge)) }
        assertFalse(focus.add(edge))
    }
}
