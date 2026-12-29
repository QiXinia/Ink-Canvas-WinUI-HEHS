package hehs.inkcanvas.qiqi.livescan

import android.content.ComponentName
import android.content.pm.ApplicationInfo
import android.content.pm.PackageInfo
import android.content.pm.Signature
import android.os.Binder
import android.os.IBinder
import android.os.Looper
import android.os.ResultReceiver
import hehs.inkcanvas.qiqi.plugins.livescan.LabCameraContract as Camera
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract
import java.util.concurrent.TimeUnit
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class LabCameraActivityTest {
    private val request = Camera.Request(1, Camera.Source.SPECTRUM, 5)
    private val labels = Camera.Labels("Camera spectrum", "Point the center at a light source", "Start camera", "Stop")

    @Test fun rejectsUnverifiedCallerBeforeShowingOrRequestingCamera() {
        val controller = Robolectric.buildActivity(LabCameraActivity::class.java, Camera.intent(request, labels, ResultReceiver(null)))
        try {
            controller.create()
            assertTrue(controller.get().isFinishing)
        } finally { controller.destroy() }
    }

    @Test fun unfinishedConsentClosesOnLeavingAndDoesNotSurviveTheDeadline() {
        confirmedHost().let { controller ->
            try {
                controller.create().start().resume()
                assertFalse(controller.get().isFinishing)
                controller.pause()
                assertTrue(controller.get().isFinishing)
            } finally { controller.destroy() }
        }
        confirmedHost().let { controller ->
            try {
                controller.create().start().resume()
                assertFalse(controller.get().isFinishing)
                shadowOf(Looper.getMainLooper()).idleFor(31, TimeUnit.SECONDS)
                assertTrue(controller.get().isFinishing)
            } finally { controller.pause().stop().destroy() }
        }
    }

    @Test fun aDeadMainAppClosesTheCompanionAndUnregistersTheWatcher() {
        var death: IBinder.DeathRecipient? = null
        val lifetime = object : Binder() {
            override fun linkToDeath(recipient: IBinder.DeathRecipient, flags: Int) { death = recipient }
            override fun unlinkToDeath(recipient: IBinder.DeathRecipient, flags: Int): Boolean {
                assertSame(death, recipient)
                death = null
                return true
            }
        }
        val controller = confirmedHost(lifetime)
        try {
            controller.create().start().resume()
            assertFalse(controller.get().isFinishing)
            requireNotNull(death).binderDied()
            shadowOf(Looper.getMainLooper()).idle()
            assertTrue(controller.get().isFinishing)
        } finally { controller.pause().stop().destroy() }
        assertNull(death)
    }

    @Suppress("DEPRECATION")
    private fun confirmedHost(lifetime: IBinder = Binder()) = Robolectric.buildActivity(LabCameraActivity::class.java,
        Camera.intent(request, labels, ResultReceiver(null), lifetime)).apply {
        val activity = get()
        val pm = shadowOf(activity.packageManager)
        val signer = Signature(byteArrayOf(5, 11, 2))
        val companion = activity.packageManager.getPackageInfo(LiveScanContract.PLUGIN, 0)
        companion.signatures = arrayOf(signer)
        pm.installPackage(companion)
        pm.installPackage(PackageInfo().apply {
            packageName = LiveScanContract.HOST
            applicationInfo = ApplicationInfo().apply { packageName = LiveScanContract.HOST; enabled = true }
            signatures = arrayOf(signer)
        })
        shadowOf(activity).setCallingActivity(ComponentName(LiveScanContract.HOST, "${LiveScanContract.HOST}.MainActivity"))
    }
}
