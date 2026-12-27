package hehs.inkcanvas.qiqi.classroom

import kotlin.math.ceil

internal enum class ClockState { READY, RUNNING, PAUSED, FINISHED }

internal data class CountdownTick(val display: Int, val ring: Double, val finished: Boolean)

/** Mirrors CountdownEngine.ts, with milliseconds supplied by SystemClock.elapsedRealtime on the UI. */
internal fun countdownInterval(seconds: Int) = when {
    seconds <= 10 -> 20
    seconds <= 60 -> 30
    seconds <= 120 -> 50
    else -> 100
}

internal fun countdownDisplay(seconds: Double) = ceil(seconds).toInt()

internal fun countdownTick(total: Int, elapsed: Double): CountdownTick {
    if (total <= 0 || elapsed >= total) return CountdownTick(0, 0.0, true)
    return CountdownTick(countdownDisplay(total - elapsed), (1.0 - elapsed / total).coerceIn(0.0, 1.0), false)
}

internal data class Lap(val splitMs: Long, val elapsedMs: Long)

/** A clock survives rotation, switching tools and folding the view. Rendering never advances time. */
internal class ClassroomClock(val stopwatch: Boolean = false) {
    companion object {
        const val MAX_SECONDS = 359_999
        const val MAX_LAPS = 512
    }

    var state = ClockState.READY
        private set
    var duration = 60
        private set
    var total = duration
        private set
    var round = 1L
        private set
    var repeat = false
    var sound = true
    private var baseMs = 0L
    private var anchorMs = 0L
    private val records = mutableListOf<Lap>()
    val laps: List<Lap> get() = records
    val running get() = state == ClockState.RUNNING
    val canLap get() = stopwatch && running && records.size < MAX_LAPS

    fun elapsedMs(now: Long): Long = baseMs + if (running) (now - anchorMs).coerceAtLeast(0) else 0

    fun read(now: Long) = countdownTick(total, elapsedMs(now) / 1000.0)

    fun configure(seconds: Int) {
        if (running || stopwatch) return
        duration = seconds.coerceIn(1, MAX_SECONDS)
        reset()
    }

    fun addMinute() {
        if (stopwatch) return
        if (running || state == ClockState.PAUSED) total = (total + 60).coerceAtMost(MAX_SECONDS)
        else configure(duration + 60)
    }

    fun canSubtractMinute(now: Long) = !stopwatch && when (state) {
        ClockState.RUNNING, ClockState.PAUSED -> total * 1000L - elapsedMs(now) > 60_000L
        else -> duration > 60
    }

    fun subtractMinute(now: Long) {
        if (!canSubtractMinute(now)) return
        if (running || state == ClockState.PAUSED) total -= 60
        else configure(duration - 60)
    }

    fun toggle(now: Long) {
        if (running) {
            baseMs = elapsedMs(now)
            state = ClockState.PAUSED
        } else {
            if (state == ClockState.FINISHED) reset()
            anchorMs = now
            state = ClockState.RUNNING
        }
    }

    fun reset() {
        baseMs = 0L
        state = ClockState.READY
        total = duration
        round = 1L
        records.clear()
    }

    fun lap(now: Long) {
        if (!canLap) return
        val elapsed = elapsedMs(now)
        records += Lap(elapsed - (records.lastOrNull()?.elapsedMs ?: 0), elapsed)
    }

    // A late callback can cover many rounds. Advance them all but play at most one chime.
    fun tick(now: Long): Boolean {
        if (!running || stopwatch) return false
        val overrun = elapsedMs(now) - total * 1000L
        if (overrun < 0L) return false
        if (repeat) {
            total = duration
            round += 1 + overrun / (duration * 1000L)
            baseMs = overrun % (duration * 1000L)
            anchorMs = now
        } else {
            baseMs = total * 1000L
            state = ClockState.FINISHED
        }
        return true
    }
}
