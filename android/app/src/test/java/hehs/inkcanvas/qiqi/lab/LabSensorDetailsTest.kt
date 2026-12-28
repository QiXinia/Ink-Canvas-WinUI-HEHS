package hehs.inkcanvas.qiqi.lab

import android.hardware.SensorManager
import android.location.Location
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class LabSensorDetailsTest {
    private val validGga = "\$GPGGA,123519,4807.038,N,01131.000,E,1,08,0.9,545.4,M,46.9,M,,*47"

    @Test fun reportsCalibratedAndroidMagnetometerStatusWithoutTreatingUnreliableAsRaw() {
        val states = listOf(SensorManager.SENSOR_STATUS_UNRELIABLE, SensorManager.SENSOR_STATUS_NO_CONTACT,
            SensorManager.SENSOR_STATUS_ACCURACY_LOW, SensorManager.SENSOR_STATUS_ACCURACY_MEDIUM,
            SensorManager.SENSOR_STATUS_ACCURACY_HIGH)
        assertEquals(listOf(-1, -1, 1, 2, 3), states.map { LabSensorDetails.magnetic(it)?.getInt("accuracy") })
        assertNull(LabSensorDetails.magnetic(999))
    }

    @Test fun ggaOnlyMatchesCurrentValidCoordinatesAndTime() {
        val parsed = requireNotNull(LabGnssFix.read(validGga))
        val time = (12 * 3600 + 35 * 60 + 19) * 1000L + 86_400_000L
        assertTrue(parsed.matches(time, 48.1173, 11.5166666667))
        assertTrue(parsed.matches(time + 500, 48.1173, 11.5166666667))
        assertFalse(parsed.matches(time + 501, 48.1173, 11.5166666667))
        assertFalse(parsed.matches(time, 48.1183, 11.5166666667))
        assertNull(LabGnssFix.read(validGga.replace("545.4", "545.5")))
        assertNull(LabGnssFix.read(validGga + "\n\$GPGGA,malformed"))
        val longitudeBoundary = parsed.copy(utcSeconds = 86_399.9, longitude = -179.99999)
        assertTrue(longitudeBoundary.matches(86_400_100L, parsed.latitude, 179.99999))
    }

    @Test fun withoutNativeMslUsesOnlyExplicitSeaLevelOrEllipsoidMeasurements() {
        val fix = Location("gps").apply { latitude = 48.1173; longitude = 11.5166666667 }
        val absent = LabSensorDetails.location(fix, precise = true, gga = null, used = null)
        assertEquals(setOf("status"), absent.keys().asSequence().toSet())
        val gga = requireNotNull(LabGnssFix.read(validGga))
        val derived = LabSensorDetails.location(fix, precise = true, gga = gga, used = 9)
        assertEquals(545.4, derived.getDouble("z"), .0001)
        assertEquals(592.3, derived.getDouble("zwgs84"), .0001)
        assertEquals(8, derived.getInt("satellites"))
        fix.altitude = 591.2
        fix.bearing = 0f
        fix.verticalAccuracyMeters = 2.2f
        val native = LabSensorDetails.location(fix, precise = true, gga = null, used = 7)
        assertFalse(native.has("z"))
        assertEquals(591.2, native.getDouble("zwgs84"), .0001)
        assertEquals(0.0, native.getDouble("dir"), 0.0)
        assertEquals(2.2, native.getDouble("zAccuracy"), .0001)
        assertEquals(7, native.getInt("satellites"))
        assertEquals(setOf("status"), LabSensorDetails.location(fix, precise = false, gga = gga, used = 7).keys().asSequence().toSet())
    }

    @Test fun nativeMslAndEllipsoidHeightsKeepTheirOwnReferences() {
        val fix = Location("gps").apply {
            altitude = 591.2
            mslAltitudeMeters = 544.3
        }
        val gga = requireNotNull(LabGnssFix.read(validGga))
        val values = LabSensorDetails.location(fix, precise = true, gga = gga, used = null)
        assertEquals(544.3, values.getDouble("z"), .0001)
        assertEquals(591.2, values.getDouble("zwgs84"), .0001)
        fix.setMock(true)
        assertEquals(setOf("status"), LabSensorDetails.location(fix, true, gga, null).keys().asSequence().toSet())
    }

    @Test fun batchesKeepExistingColumnsAndAlignOnlyAvailableSensorDetails() {
        val batch = LabSampleBatch()
        val base = JSONArray().put(0.0).put(1.0).put(2.0).put(3.0)
        batch.add(base, null)
        assertFalse(batch.event("magnetic", 1).has("details"))
        batch.add(JSONArray().put(1.0).put(4.0).put(5.0).put(6.0), JSONObject().put("accuracy", 3))
        batch.add(JSONArray().put(2.0).put(7.0).put(8.0).put(9.0), null)
        val event = batch.event("magnetic", 1)
        val rows = event.getJSONArray("rows")
        val details = event.getJSONArray("details")
        assertEquals(3, rows.length())
        assertEquals(rows.length(), details.length())
        for (i in 0 until rows.length()) assertEquals(4, rows.getJSONArray(i).length())
        assertEquals(0, details.getJSONObject(0).length())
        assertEquals(3, details.getJSONObject(1).getInt("accuracy"))
        assertEquals(0, details.getJSONObject(2).length())
    }
}
