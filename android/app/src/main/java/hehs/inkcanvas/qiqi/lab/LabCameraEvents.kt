package hehs.inkcanvas.qiqi.lab

import hehs.inkcanvas.qiqi.plugins.livescan.LabCameraContract as Camera
import org.json.JSONArray
import org.json.JSONObject

/** Turn the companion's validated numeric payload into offline lab events. */
internal object LabCameraEvents {
    fun stopped(request: Camera.Request): JSONObject = JSONObject().put("type", "stopped")
        .put("run", request.run).put("source", request.source.key)

    fun reading(request: Camera.Request, reading: Camera.Reading): JSONObject {
        val values = reading.values
        val exposure = reading.exposure
        val details = JSONObject()
        exposure.iso?.let { details.put("iso", it) }
        exposure.aperture?.let { details.put("aperture", it) }
        exposure.shutterSpeed?.let { details.put("shutterSpeed", it) }
        return when (request.source) {
            Camera.Source.LIGHT -> {
                details.put("redLinearMean", values[7]).put("greenLinearMean", values[8]).put("blueLinearMean", values[9])
                LabSampleBatch().apply { add(JSONArray().put(reading.time).apply {
                    repeat(7) { index -> put(values[index]) }
                }, details) }.event(request.source.key, request.run)
            }
            Camera.Source.SPECTRUM -> {
                val fields = listOf("positions", "redLinear", "greenLinear", "blueLinear")
                val size = values.size / fields.size
                fields.forEachIndexed { index, field ->
                    details.put(field, JSONArray().apply { repeat(size) { put(values[index * size + it]) } })
                }
                details.put("type", "spectrum").put("run", request.run).put("t", reading.time)
            }
        }
    }
}
