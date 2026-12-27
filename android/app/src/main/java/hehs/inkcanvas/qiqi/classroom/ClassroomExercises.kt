package hehs.inkcanvas.qiqi.classroom

import java.math.BigDecimal
import java.math.MathContext

/** Decimal, offline arithmetic shared with HarmonyOS through shared/classroom/examples.json. */
internal object ClassroomCalculator {
    const val MAX_LENGTH = 128

    fun evaluate(input: String): String? {
        if (input.length !in 1..MAX_LENGTH) return null
        return try {
            Parser(input).evaluate().round(MathContext.DECIMAL64).stripTrailingZeros().toPlainString()
        } catch (_: ArithmeticException) {
            null
        } catch (_: IllegalArgumentException) {
            null
        }
    }

    private class Parser(val input: String) {
        private var offset = 0
        private val math = MathContext.DECIMAL128

        fun evaluate(): BigDecimal = sum(0).also {
            skipSpace()
            require(offset == input.length)
        }

        private fun skipSpace() {
            while (offset < input.length && input[offset].isWhitespace()) offset++
        }

        private fun next(options: String): Char? {
            skipSpace()
            return input.getOrNull(offset)?.takeIf { it in options }?.also { offset++ }
        }

        private fun sum(depth: Int): BigDecimal {
            var result = product(depth)
            while (true) {
                when (next("+-−")) {
                    '+' -> result = result.add(product(depth), math)
                    null -> return result
                    else -> result = result.subtract(product(depth), math)
                }
            }
        }

        private fun product(depth: Int): BigDecimal {
            var result = factor(depth)
            while (true) {
                when (next("*×/÷")) {
                    '*', '×' -> result = result.multiply(factor(depth), math)
                    null -> return result
                    else -> result = result.divide(factor(depth), math)
                }
            }
        }

        private fun factor(depth: Int): BigDecimal {
            var negative = false
            while (true) {
                when (next("+-−")) {
                    null -> break
                    '-', '−' -> negative = !negative
                }
            }
            var value = if (next("(") != null) {
                require(depth < 16)
                sum(depth + 1).also { require(next(")") != null) }
            } else {
                val start = offset
                while (offset < input.length && input[offset] in "0123456789.") offset++
                BigDecimal(input.substring(start, offset), math)
            }
            if (next("%") != null) value = value.movePointLeft(2)
            return if (negative) value.negate() else value
        }
    }
}

internal data class Team(val name: String = "", val points: Int = 0)

/** Snapshots include labels and team count, so reducing the count and resetting are undoable. */
internal class Scoreboard(count: Int = 2) {
    private val history = ArrayDeque<List<Team>>()
    var teams = List(count.coerceIn(2, 8)) { Team() }
        private set
    val canUndo get() = history.isNotEmpty()

    fun update(index: Int, delta: Int) {
        if (index !in teams.indices || delta !in -1..1) return
        val original = teams[index]
        replace(teams.toMutableList().apply {
            set(index, original.copy(points = (original.points + delta).coerceIn(-9999, 9999)))
        })
    }

    fun edit(names: List<String>) {
        if (names.size !in 2..8) return
        replace(names.mapIndexed { index, name ->
            Team(name.trim().take(32), teams.getOrNull(index)?.points ?: 0)
        })
    }

    fun reset() = replace(teams.map { it.copy(points = 0) })

    fun undo() {
        if (canUndo) teams = history.removeLast()
    }

    private fun replace(next: List<Team>) {
        if (next == teams) return
        if (history.size == 64) history.removeFirst()
        history.addLast(teams)
        teams = next
    }
}
