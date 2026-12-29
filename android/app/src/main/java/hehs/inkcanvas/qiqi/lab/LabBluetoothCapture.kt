package hehs.inkcanvas.qiqi.lab

import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import org.json.JSONObject

internal interface LabBluetoothDevice {
    val label: String?
    fun connect(events: LabBluetoothLink.Events): LabBluetoothLink?
}

internal interface LabBluetoothLink : AutoCloseable {
    fun discover(): Boolean
    fun select(metric: LabBluetoothMetric): Boolean
    fun read(): Boolean

    interface Events {
        fun connected()
        fun discovered()
        fun value(bytes: ByteArray)
        fun disconnected()
    }
}

/** Owns one foreground run and permits one outstanding GATT read. All events arrive on the main thread. */
internal class LabBluetoothCapture(
    private val permitted: () -> Boolean,
    private val send: (JSONObject) -> Unit,
    private val finished: (LabBluetoothRequest, Boolean) -> Unit,
) : AutoCloseable {
    private enum class Phase { CONNECTING, DISCOVERY, WAITING, READING }

    private val main = Handler(Looper.getMainLooper())
    private var active: Session? = null
    private var closed = false
    val running get() = active != null

    private inner class Session(val request: LabBluetoothRequest) : LabBluetoothLink.Events {
        var link: LabBluetoothLink? = null
        var phase = Phase.CONNECTING
        var origin = 0L
        var lastRead = 0L
        var invalidReadings = 0
        val timeout = Runnable { finish(this, failed = true) }
        val poll = Runnable { readNext(this) }

        override fun connected() {
            if (!allow(this, Phase.CONNECTING)) return
            phase = Phase.DISCOVERY
            if (useLink(this) { it.discover() }) timeoutAfter(this, DISCOVERY_TIMEOUT_MS)
        }

        override fun discovered() {
            if (!allow(this, Phase.DISCOVERY)) return
            if (!useLink(this) { it.select(request.metric) }) return
            main.removeCallbacks(timeout)
            origin = SystemClock.elapsedRealtime()
            phase = Phase.WAITING
            readNext(this)
        }

        override fun value(bytes: ByteArray) {
            if (!allow(this, Phase.READING)) return
            main.removeCallbacks(timeout)
            phase = Phase.WAITING
            val value = request.metric.read(bytes)
            if (value == null) {
                if (++invalidReadings >= INVALID_LIMIT) {
                    finish(this, failed = true)
                    return
                }
            } else {
                invalidReadings = 0
                val seconds = (SystemClock.elapsedRealtime() - origin) / 1_000.0
                send(request.sample(seconds, value))
            }
            if (active === this) main.postDelayed(poll,
                (lastRead + SAMPLE_INTERVAL_MS - SystemClock.elapsedRealtime()).coerceAtLeast(0L))
        }

        override fun disconnected() {
            finish(this, failed = true)
        }
    }

    fun start(request: LabBluetoothRequest, device: LabBluetoothDevice) {
        stop()
        if (closed || !permitted()) {
            finished(request, true)
            return
        }
        val session = Session(request)
        active = session
        val link = runCatching { device.connect(session) }.getOrNull()
        if (active !== session) {
            runCatching { link?.close() }
            return
        }
        session.link = link
        if (link == null) finish(session, failed = true) else timeoutAfter(session, CONNECT_TIMEOUT_MS)
    }

    fun stop(run: Int? = null) {
        active?.takeIf { run == null || it.request.run == run }?.let { finish(it, failed = false) }
    }

    private fun readNext(session: Session) {
        if (!allow(session, Phase.WAITING)) return
        session.phase = Phase.READING
        session.lastRead = SystemClock.elapsedRealtime()
        if (useLink(session) { it.read() }) timeoutAfter(session, READ_TIMEOUT_MS)
    }

    private fun allow(session: Session, phase: Phase): Boolean {
        if (active !== session || session.phase != phase) return false
        if (permitted()) return true
        finish(session, failed = true)
        return false
    }

    private inline fun useLink(session: Session, operation: (LabBluetoothLink) -> Boolean): Boolean {
        val link = session.link
        val accepted = link != null && runCatching { operation(link) }.getOrDefault(false)
        if (!accepted) finish(session, failed = true)
        return accepted && active === session
    }

    private fun timeoutAfter(session: Session, delay: Long) {
        main.removeCallbacks(session.timeout)
        main.postDelayed(session.timeout, delay)
    }

    private fun finish(session: Session, failed: Boolean) {
        if (active !== session) return
        active = null
        main.removeCallbacks(session.timeout)
        main.removeCallbacks(session.poll)
        runCatching { session.link?.close() }
        session.link = null
        finished(session.request, failed)
    }

    override fun close() {
        if (closed) return
        closed = true
        stop()
    }

    private companion object {
        const val SAMPLE_INTERVAL_MS = 1_000L
        const val CONNECT_TIMEOUT_MS = 12_000L
        const val DISCOVERY_TIMEOUT_MS = 8_000L
        const val READ_TIMEOUT_MS = 4_000L
        const val INVALID_LIMIT = 4
    }
}
