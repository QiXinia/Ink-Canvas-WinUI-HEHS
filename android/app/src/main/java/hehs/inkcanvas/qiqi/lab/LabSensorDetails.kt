package hehs.inkcanvas.qiqi.lab

import android.hardware.SensorManager
import android.location.Location
import android.os.Build
import kotlin.math.abs
import org.json.JSONArray
import org.json.JSONObject

/** Keep the established sample columns and attach optional measurements by row. */
internal class LabSampleBatch {
    private val rows = JSONArray()
    private var details: JSONArray? = null
    val full get() = rows.length() >= 512

    fun add(row: JSONArray, detail: JSONObject?) {
        check(!full)
        if (details == null && detail != null) {
            details = JSONArray().also { list -> repeat(rows.length()) { list.put(JSONObject()) } }
        }
        rows.put(row)
        details?.put(detail ?: JSONObject())
    }

    fun event(source: String, run: Int): JSONObject = JSONObject().put("type", "samples")
        .put("source", source).put("run", run).put("rows", rows).also { message ->
            details?.let { message.put("details", it) }
        }
}

internal object LabSensorDetails {
    fun magnetic(status: Int): JSONObject? = when (status) {
        SensorManager.SENSOR_STATUS_UNRELIABLE, SensorManager.SENSOR_STATUS_NO_CONTACT -> -1
        SensorManager.SENSOR_STATUS_ACCURACY_LOW -> 1
        SensorManager.SENSOR_STATUS_ACCURACY_MEDIUM -> 2
        SensorManager.SENSOR_STATUS_ACCURACY_HIGH -> 3
        else -> null
    }?.let { JSONObject().put("accuracy", it) }

    @Suppress("DEPRECATION")
    fun location(fix: Location, precise: Boolean, gga: LabGnssFix?, used: Int?): JSONObject {
        val result = JSONObject().put("status", 1)
        val mock = if (Build.VERSION.SDK_INT >= 31) fix.isMock else fix.isFromMockProvider
        if (!precise || mock) return result
        val ellipsoid = (fix.altitude.takeIf { fix.hasAltitude() && it.isFinite() } ?: gga?.ellipsoidHeight)
        val seaLevel = if (Build.VERSION.SDK_INT >= 34 && fix.hasMslAltitude())
            fix.mslAltitudeMeters.takeIf(Double::isFinite) ?: gga?.seaLevelHeight else gga?.seaLevelHeight
        ellipsoid?.let { result.put("zwgs84", it) }
        seaLevel?.let { result.put("z", it) }
        if (fix.hasBearing() && fix.bearing.isFinite() && fix.bearing in 0f..360f) result.put("dir", fix.bearing % 360f)
        if (fix.hasVerticalAccuracy() && fix.verticalAccuracyMeters.isFinite() && fix.verticalAccuracyMeters > 0f) {
            result.put("zAccuracy", fix.verticalAccuracyMeters)
        }
        (gga?.satellites ?: used)?.takeIf { it in 0..999 }?.let { result.put("satellites", it) }
        return result
    }
}

/** Metadata from one valid GNSS fix sentence. The sentence itself is never retained. */
internal data class LabGnssFix(
    val utcSeconds: Double, val latitude: Double, val longitude: Double, val satellites: Int?,
    val seaLevelHeight: Double?, val ellipsoidHeight: Double?,
) {
    fun matches(timeMs: Long, latitude: Double, longitude: Double): Boolean {
        if (timeMs <= 0 || latitude !in -90.0..90.0 || longitude !in -180.0..180.0) return false
        val time = abs(timeMs % 86_400_000L / 1000.0 - utcSeconds)
        val longitudeDelta = abs(longitude - this.longitude)
        return minOf(time, 86_400 - time) <= .5 && abs(latitude - this.latitude) <= .0001 &&
            minOf(longitudeDelta, 360 - longitudeDelta) <= .0001
    }

    companion object {
        private val sentence = Regex("""^\$((?:GP|GN|GL|GA|GB|BD|GQ|GI)GGA,[\x20-\x29\x2B-\x7E]+)\*([0-9a-fA-F]{2})$""")
        private val utc = Regex("""\d{6}(?:\.\d+)?""")
        private val unsigned = Regex("""\d+(?:\.\d+)?""")
        private val signed = Regex("""[+-]?\d+(?:\.\d+)?""")

        fun read(message: String): LabGnssFix? {
            if (message.length > 160) return null
            val match = sentence.matchEntire(message.trim()) ?: return null
            val payload = match.groupValues[1]
            val checksum = payload.fold(0) { sum, character -> sum xor character.code }
            if (checksum != match.groupValues[2].toInt(16)) return null
            val fields = payload.split(',')
            if (fields.size < 13 || fields[6].length != 1 || fields[6][0] !in '1'..'5' || !utc.matches(fields[1])) return null
            val clock = fields[1]
            val hours = clock.substring(0, 2).toInt()
            val minutes = clock.substring(2, 4).toInt()
            val seconds = clock.substring(4).toDouble()
            if (hours >= 24 || minutes >= 60 || seconds >= 60) return null
            val latitude = coordinate(fields[2], 2, 90.0) ?: return null
            val longitude = coordinate(fields[4], 3, 180.0) ?: return null
            if (fields[3] !in setOf("N", "S") || fields[5] !in setOf("E", "W")) return null
            val seaLevel = meters(fields[9], fields[10])
            val geoid = meters(fields[11], fields[12])
            val ellipsoid = if (seaLevel != null && geoid != null) (seaLevel + geoid).takeIf(Double::isFinite) else null
            val satellites = fields[7].takeIf { it.length in 1..3 && it.all(Char::isDigit) }?.toIntOrNull()
            return LabGnssFix(hours * 3600 + minutes * 60 + seconds,
                if (fields[3] == "S") -latitude else latitude, if (fields[5] == "W") -longitude else longitude,
                satellites, seaLevel, ellipsoid)
        }

        private fun coordinate(value: String, degreeDigits: Int, limit: Double): Double? {
            val decimal = value.indexOf('.').takeIf { it >= 0 } ?: value.length
            if (decimal != degreeDigits + 2 || !unsigned.matches(value)) return null
            val minutes = value.substring(degreeDigits).toDoubleOrNull() ?: return null
            val point = value.substring(0, degreeDigits).toDouble() + minutes / 60
            return point.takeIf { minutes < 60 && it <= limit }
        }

        private fun meters(value: String, unit: String) =
            value.takeIf { unit == "M" && signed.matches(it) }?.toDoubleOrNull()?.takeIf(Double::isFinite)
    }
}
