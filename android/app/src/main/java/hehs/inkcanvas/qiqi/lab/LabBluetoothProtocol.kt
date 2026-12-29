package hehs.inkcanvas.qiqi.lab

import java.util.UUID
import org.json.JSONArray
import org.json.JSONObject

internal const val LAB_BLUETOOTH_SOURCE = "bluetooth"
internal val LAB_ENVIRONMENT_SERVICE: UUID = UUID.fromString("0000181a-0000-1000-8000-00805f9b34fb")

internal enum class LabBluetoothMetric(
    val key: String, val label: String, characteristic: String, private val length: Int,
) {
    TEMPERATURE("temperature", "app.presentation.labBluetoothTemperature", "2a6e", 2),
    HUMIDITY("humidity", "app.presentation.labBluetoothHumidity", "2a6f", 2),
    PRESSURE("pressure", "app.presentation.labBluetoothPressure", "2a6d", 4);

    val characteristic: UUID = UUID.fromString("0000$characteristic-0000-1000-8000-00805f9b34fb")

    fun read(data: ByteArray): Double? {
        if (data.size != length) return null
        var raw = 0L
        for ((index, byte) in data.withIndex()) raw = raw or ((byte.toLong() and 255L) shl (8 * index))
        return when (this) {
            TEMPERATURE -> raw.toShort().toInt().takeIf { it >= -27_315 }?.div(100.0)
            HUMIDITY -> raw.takeIf { it <= 10_000L }?.div(100.0)
            PRESSURE -> raw.takeUnless { it == 0xffff_ffffL }?.div(1_000.0)
        }
    }

    companion object {
        fun fromKey(key: Any?): LabBluetoothMetric? = entries.firstOrNull { it.key == key }
    }
}

internal data class LabBluetoothRequest(val run: Int, val metric: LabBluetoothMetric) {
    fun sample(seconds: Double, quantity: Double): JSONObject =
        JSONObject().put("type", "samples").put("run", run).put("source", LAB_BLUETOOTH_SOURCE)
            .put("bleMetric", metric.key).put("rows", JSONArray().put(JSONArray().put(seconds).put(quantity)))

    fun stopped(): JSONObject =
        JSONObject().put("type", "stopped").put("run", run).put("source", LAB_BLUETOOTH_SOURCE)
}
