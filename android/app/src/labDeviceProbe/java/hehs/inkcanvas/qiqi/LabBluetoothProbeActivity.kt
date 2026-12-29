package hehs.inkcanvas.qiqi

import android.content.Context
import android.content.res.Configuration
import android.net.Uri
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import hehs.inkcanvas.qiqi.board.BoardObject
import hehs.inkcanvas.qiqi.lab.LabBridgeProtocol
import hehs.inkcanvas.qiqi.lab.LabBluetoothAccess
import hehs.inkcanvas.qiqi.lab.LabBluetoothDevice
import hehs.inkcanvas.qiqi.lab.LabBluetoothLink
import hehs.inkcanvas.qiqi.lab.LabBluetoothMetric
import hehs.inkcanvas.qiqi.lab.LabSeries
import hehs.inkcanvas.qiqi.lab.LabSharing
import hehs.inkcanvas.qiqi.lab.LabWorkspace
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

/** Uses the production lab and chooser with a local synthetic device. This variant has no Bluetooth permission. */
internal open class LabBluetoothProbeActivity : MainActivity() {
    private var workspace: LabWorkspace? = null

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        window.decorView.post {
            if (isFinishing || isDestroyed) return@post
            val source = SyntheticEnvironment(
                File(filesDir, "ble-probe.json"),
                granted = !intent.getBooleanExtra("deny-ble", false),
                listed = !intent.getBooleanExtra("no-ble-device", false),
                delayed = intent.getBooleanExtra("delayed-ble", false),
            )
            workspace = LabWorkspace(this, null, sharing = source, bluetoothEnvironment = source) {
                val inserted = board.snapshot().document.page.elements.filterIsInstance<BoardObject>()
                    .lastOrNull { LabBridgeProtocol.looksLikeChart(it.metadata) }
                source.recordBoardResult(inserted)
                workspace = null
            }.also { it.open() }
        }
    }

    override fun onResume() {
        super.onResume()
        workspace?.resume()
    }

    override fun onPause() {
        workspace?.pause()
        super.onPause()
    }

    override fun onDestroy() {
        workspace?.close()
        super.onDestroy()
    }

    override fun pick(mimes: List<String>, result: (Uri?) -> Unit) {
        if (!intent.getBooleanExtra("rates-file", false)) return super.pick(mimes, result)
        result(File(filesDir, "rates-input.phyphox").takeIf(File::isFile)?.let(Uri::fromFile))
    }

    override fun saveAs(name: String, mime: String, result: (Uri?) -> Unit) {
        if (!intent.getBooleanExtra("rates-file", false)) return super.saveAs(name, mime, result)
        val extension = name.substringAfterLast('.').takeIf { it in setOf("csv", "json", "phyphox") }
        result(extension?.let { Uri.fromFile(File(filesDir, "rates-output.$it")) })
    }
}

/** Keeps the test theme local to this activity and leaves the device theme unchanged. */
internal class LabDarkThemeProbeActivity : LabBluetoothProbeActivity() {
    override fun attachBaseContext(newBase: Context) {
        val configuration = Configuration(newBase.resources.configuration)
        configuration.uiMode = (configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK.inv()) or
            Configuration.UI_MODE_NIGHT_YES
        super.attachBaseContext(newBase.createConfigurationContext(configuration))
    }
}

private class SyntheticEnvironment(
    private val evidence: File, private val granted: Boolean, private val listed: Boolean, private val delayed: Boolean,
) : LabBluetoothAccess, LabSharing {
    private val main = Handler(Looper.getMainLooper())
    private val trace = JSONArray()
    private var presenting = false
    private var firstFrame = true
    override val supported = true
    override val permissionGranted get() = granted

    init { record("ready") }

    override fun available() = true

    override fun start(frame: LabSeries, state: (Boolean) -> Unit) {
        presenting = true
        firstFrame = true
        recordFrame("presentationStarted", frame)
        state(true)
    }

    override fun frame(frame: LabSeries) {
        if (presenting && firstFrame) {
            firstFrame = false
            recordFrame("presentationUpdated", frame)
        }
    }

    override fun stop() {
        if (!presenting) return
        presenting = false
        record("presentationStopped")
    }

    override fun pairedDevices(): List<LabBluetoothDevice> {
        check(granted)
        record("choose")
        return if (!listed) emptyList() else listOf(object : LabBluetoothDevice {
            override val label: String? = null
            override fun connect(events: LabBluetoothLink.Events): LabBluetoothLink =
                SyntheticLink(events).also {
                    record("connect")
                    main.postDelayed(it.connected, if (delayed) 9_000L else 200L)
                }
        })
    }

    fun recordBoardResult(element: BoardObject?) {
        val chart = element?.metadata?.let(LabBridgeProtocol::decodeMetadata)
        val event = JSONObject().put("stage", "workspaceClosed").put("insertedSamples", chart?.frame?.sampleCount ?: 0)
            .put("insertedPngBytes", element?.data?.size ?: 0).put("frame", chart?.frame?.json)
        trace.put(event)
        evidence.writeText(trace.toString())
    }

    private fun record(stage: String, metric: LabBluetoothMetric? = null, value: Double? = null) {
        trace.put(JSONObject().put("stage", stage).put("metric", metric?.key).put("value", value))
        evidence.writeText(trace.toString())
    }

    private fun recordFrame(stage: String, frame: LabSeries) {
        trace.put(JSONObject().put("stage", stage).put("sampleCount", frame.sampleCount).put("frame", frame.json))
        evidence.writeText(trace.toString())
    }

    private inner class SyntheticLink(private val events: LabBluetoothLink.Events) : LabBluetoothLink {
        private var metric: LabBluetoothMetric? = null
        private var index = 0
        val connected = Runnable(events::connected)
        private val discovery = Runnable(events::discovered)
        private val reading = Runnable {
            val chosen = checkNotNull(metric)
            val raw = when (chosen) {
                LabBluetoothMetric.TEMPERATURE -> intArrayOf(2250, 2375, 2440, 2525)[index++ % 4]
                LabBluetoothMetric.HUMIDITY -> intArrayOf(4423, 4650, 4800, 4990)[index++ % 4]
                LabBluetoothMetric.PRESSURE -> intArrayOf(1_013_250, 1_013_450, 1_012_886, 1_014_200)[index++ % 4]
            }
            val bytes = ByteArray(if (chosen == LabBluetoothMetric.PRESSURE) 4 else 2) { i ->
                (raw ushr (8 * i)).toByte()
            }
            record("sample", chosen, checkNotNull(chosen.read(bytes)))
            events.value(bytes)
        }

        override fun discover(): Boolean {
            record("discover")
            return main.postDelayed(discovery, 90L)
        }

        override fun select(metric: LabBluetoothMetric): Boolean {
            this.metric = metric
            record("select", metric)
            return true
        }

        override fun read(): Boolean = main.postDelayed(reading, 30L)

        override fun close() {
            main.removeCallbacks(connected)
            main.removeCallbacks(discovery)
            main.removeCallbacks(reading)
            record("close", metric)
            events.disconnected()
        }
    }
}
