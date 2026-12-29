package hehs.inkcanvas.qiqi.lab

import android.content.ComponentName
import android.content.Intent
import android.content.pm.ActivityInfo
import android.content.pm.ApplicationInfo
import android.content.pm.PackageInfo
import android.content.pm.PackageManager
import android.content.pm.Signature
import android.net.Uri
import android.os.Bundle
import android.os.Parcel
import android.os.ResultReceiver
import hehs.inkcanvas.qiqi.plugins.livescan.LabCameraContract as Camera
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class LabCameraEventsTest {
    private val light = Camera.Request(42, Camera.Source.LIGHT, 10)
    private val spectrum = Camera.Request(43, Camera.Source.SPECTRUM, 5)
    private val lightValues = doubleArrayOf(.24, .7, .3, .2, 270.0, .6, .7, .4, .12, .03)
    private val spectrumValues = doubleArrayOf(40.0, 41.0, .3, .5, .7, .4, .2, .1)
    private val labels = Camera.Labels("Experiment", "Aim at the center", "Start", "Stop")

    @Test fun photoEventsRetainEightColumnsWithAlignedDetailsAndNoFrame() {
        val reading = Camera.Reading(.2, lightValues, Camera.Exposure(iso = 160.0))
        val accepted = requireNotNull(Camera.reading(light, Camera.message(light.run, reading)))
        val event = LabCameraEvents.reading(light, accepted)
        assertEquals(setOf("type", "source", "run", "rows", "details"), event.keys().asSequence().toSet())
        val row = event.getJSONArray("rows").getJSONArray(0)
        assertArrayEquals(doubleArrayOf(.2, .24, .7, .3, .2, 270.0, .6, .7), DoubleArray(8, row::getDouble), 0.0)
        val details = event.getJSONArray("details").getJSONObject(0)
        assertEquals(160.0, details.getDouble("iso"), 0.0)
        assertEquals(.4, details.getDouble("redLinearMean"), 0.0)
        assertFalse(details.has("shutterSpeed"))
        assertEquals("camera", LabCameraEvents.stopped(light).getString("source"))
    }

    @Test fun spectroscopyKeepsRawColumnsExposureAndStopSourceSeparate() {
        val reading = Camera.Reading(.4, spectrumValues, Camera.Exposure(aperture = 2.0, shutterSpeed = .003))
        val accepted = requireNotNull(Camera.reading(spectrum, Camera.message(spectrum.run, reading)))
        val event = LabCameraEvents.reading(spectrum, accepted)
        assertEquals("spectrum", event.getString("type"))
        assertEquals(.003, event.getDouble("shutterSpeed"), 0.0)
        assertEquals(.7, event.getJSONArray("greenLinear").getDouble(0), 0.0)
        assertEquals(41, event.getJSONArray("positions").getInt(1))
        assertFalse(event.has("data"))
        assertEquals("spectroscopy", LabCameraEvents.stopped(spectrum).getString("source"))
    }

    @Test fun companionRejectsGrantsWrongProtocolAndMalformedMeasurements() {
        val intent = Camera.intent(light, labels, ResultReceiver(null))
        assertEquals(light, Camera.validate(intent)?.request)
        assertNull(Camera.validate(Intent(intent).setData(Uri.parse("content://example/exposure"))))
        assertNull(Camera.validate(Intent(intent).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)))
        assertNull(Camera.validate(Intent(intent).setComponent(ComponentName("sample", "sample.OtherActivity"))))
        assertNull(Camera.validate(Camera.intent(spectrum.copy(rate = 6), labels, ResultReceiver(null))))
        fun lightReading(values: DoubleArray, time: Double = .1) = Camera.message(light.run,
            Camera.Reading(time, values, Camera.Exposure()))
        assertNull(Camera.reading(spectrum, lightReading(lightValues)))
        assertNull(Camera.reading(light, lightReading(lightValues, Double.NaN)))
        assertNull(Camera.reading(light, lightReading(lightValues.copyOf().apply { this[4] = 360.0 })))
        assertNull(Camera.reading(light, lightReading(lightValues).apply { putByteArray("frame", byteArrayOf(1, 2, 3)) }))
        fun invalidSpectrum(values: DoubleArray) = Camera.reading(spectrum,
            Camera.message(spectrum.run, Camera.Reading(.05, values, Camera.Exposure())))
        assertNull(invalidSpectrum(DoubleArray(1028)))
        assertNull(invalidSpectrum(spectrumValues.copyOf().apply { this[1] = 39.0 }))
    }

    @Test fun theCameraIntentParcelsOnlyPlatformTypesAcrossApplications() {
        val callback = object : ResultReceiver(null) {
            override fun onReceiveResult(code: Int, result: Bundle?) = Unit
        }
        val camera = Camera.intent(light, labels, callback)
        val parcel = Parcel.obtain()
        val decoded = try {
            camera.writeToParcel(parcel, 0)
            parcel.setDataPosition(0)
            requireNotNull(Camera.validate(Intent.CREATOR.createFromParcel(parcel)))
        } finally { parcel.recycle() }
        assertEquals(ResultReceiver::class.java, decoded.receiver.javaClass)
        assertEquals(light, decoded.request)
        assertTrue(decoded.lifetime.isBinderAlive)
    }

    @Suppress("DEPRECATION")
    @Test fun oldAndDifferentlySignedCompanionsDoNotAdvertiseCameraExperiments() {
        val context = RuntimeEnvironment.getApplication()
        val pm = shadowOf(context.packageManager)
        val host = context.packageManager.getPackageInfo(LiveScanContract.HOST, 0)
        val signer = Signature(byteArrayOf(1, 7, 3))
        host.signatures = arrayOf(signer)
        pm.installPackage(host)
        pm.setSystemFeature(PackageManager.FEATURE_CAMERA_ANY, true)
        val plugin = PackageInfo().apply {
            packageName = LiveScanContract.PLUGIN
            applicationInfo = ApplicationInfo().apply { packageName = LiveScanContract.PLUGIN; enabled = true }
            signatures = arrayOf(signer)
            activities = emptyArray()
        }
        pm.installPackage(plugin)
        assertFalse(Camera.available(context))
        plugin.activities = arrayOf(ActivityInfo().apply {
            packageName = LiveScanContract.PLUGIN
            name = "${LiveScanContract.PLUGIN}.LabCameraActivity"
            applicationInfo = plugin.applicationInfo
            enabled = true
            exported = true
        })
        plugin.signatures = arrayOf(Signature(byteArrayOf(2, 9, 5)))
        pm.installPackage(plugin)
        assertFalse(Camera.available(context))
        plugin.signatures = arrayOf(signer)
        pm.installPackage(plugin)
        assertTrue(Camera.available(context))
        pm.setSystemFeature(PackageManager.FEATURE_CAMERA_ANY, false)
        assertFalse(Camera.available(context))
    }
}
