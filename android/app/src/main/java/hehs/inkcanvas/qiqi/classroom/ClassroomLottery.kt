package hehs.inkcanvas.qiqi.classroom

import kotlin.random.Random

/** A class list stays in memory for the activity only. Reopening a panel keeps the same draw pool. */
internal class ClassroomLottery {
    var names: List<String> = emptyList()
        private set
    var peopleCount = 60
        private set
    var noRepeat = false
        set(value) {
            if (value != field) reset()
            field = value
        }
    private val drawn = mutableSetOf<Int>()
    private val draws = ArrayDeque<List<String>>()
    val history: List<List<String>> get() = draws
    val poolSize get() = names.size.takeIf { it > 0 } ?: peopleCount
    val remaining get() = if (noRepeat) poolSize - drawn.size else poolSize

    fun setRoster(entries: List<String>, numberCount: Int = peopleCount) {
        val count = numberCount.coerceIn(1, 200)
        if (names != entries || entries.isEmpty() && peopleCount != count) {
            names = entries.toList()
            reset()
            draws.clear()
        }
        peopleCount = count
    }

    fun reset() = drawn.clear()

    fun name(number: Int): String = names.getOrNull(number - 1) ?: number.toString()

    /** Partial Fisher-Yates as in LotteryEngine.drawWith. Distinct rows may have the same name. */
    fun draw(count: Int, random: () -> Double = { Random.nextDouble() }): List<String> {
        val take = count.coerceIn(0, remaining)
        if (take == 0) return emptyList()
        val available = (0 until poolSize).filter { !noRepeat || it !in drawn }.toMutableList()
        val result = List(take) { offset ->
            val span = available.size - offset
            val selected = offset + (random() * span).toInt().coerceIn(0, span - 1)
            val index = available[selected]
            available[selected] = available[offset]
            if (noRepeat) drawn += index
            name(index + 1)
        }
        if (draws.size == 20) draws.removeFirst()
        draws.addLast(result)
        return result
    }

    // The animated preview never consumes the actual non-repeat pool or pollutes its history.
    fun flicker(random: () -> Double = { Random.nextDouble() }): List<Int> =
        previewNumbers(poolSize, 5, random)

    companion object {
        fun previewNumbers(pool: Int, count: Int, random: () -> Double): List<Int> {
            val size = maxOf(1, pool)
            val seen = mutableSetOf<Int>()
            return List(count) {
                if (seen.size == size) seen.clear()
                var number: Int
                var tries = 0
                do {
                    number = 1 + (random() * size).toInt().coerceIn(0, size - 1)
                } while (number in seen && ++tries < 32)
                if (number in seen) number = (1..size).first { it !in seen }
                seen += number
                number
            }
        }

        fun splitGroups(results: List<String>): List<String> {
            val count = results.size
            if (count == 0) return emptyList()
            val boundaries = when {
                count <= 5 -> listOf(0, count)
                count <= 10 -> listOf(0, (count + 1) / 2, count)
                else -> listOf(0, (count + 1) / 3, (count + 1) * 2 / 3, count)
            }
            return boundaries.zipWithNext { start, end -> results.subList(start, end).joinToString("\n") }
        }
    }
}
