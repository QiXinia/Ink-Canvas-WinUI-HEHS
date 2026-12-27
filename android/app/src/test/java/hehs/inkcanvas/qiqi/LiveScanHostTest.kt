package hehs.inkcanvas.qiqi

import android.Manifest
import android.app.Activity
import android.content.ComponentName
import android.content.Intent
import android.content.pm.PackageManager
import android.content.pm.Signature
import android.provider.MediaStore
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract as Contract
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File
import java.util.Locale

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w390dp-h840dp-port-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class LiveScanHostTest {
    @Suppress("DEPRECATION")
    @Test fun pluginIsOptionalSignedAndCancelledCaptureNeverRelaunches() {
        val owner = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = owner.get()
        val activity = shadowOf(host)
        try {
            val pm = shadowOf(host.packageManager)
            val manifest = host.packageManager.getPackageInfo(host.packageName, PackageManager.GET_PERMISSIONS)
            assertFalse(Manifest.permission.CAMERA in manifest.requestedPermissions.orEmpty())
            assertNull(activity.lastRequestedPermission)
            assertFalse(host.hasLiveScan())
            val component = ComponentName(Contract.PLUGIN, "${Contract.PLUGIN}.LiveScanActivity")
            val info = pm.addActivityIfNotPresent(component).apply { exported = true }
            val signature = Signature(byteArrayOf(1, 2, 3))
            pm.getInternalMutablePackageInfo(Contract.HOST).signatures = arrayOf(signature)
            val plugin = pm.getInternalMutablePackageInfo(Contract.PLUGIN)
            plugin.signatures = arrayOf(Signature(byteArrayOf(3, 2, 1)))
            assertFalse(host.hasLiveScan())
            val results = mutableListOf<File?>()
            host.captureLiveScan { results.add(it) }
            assertEquals(listOf<File?>(null), results)
            assertNull(activity.nextStartedActivityForResult)
            plugin.signatures = arrayOf(signature)
            info.exported = false
            assertFalse(host.hasLiveScan())
            info.exported = true
            assertTrue(host.hasLiveScan())
            val before = host.board.revision
            host.captureLiveScan { results.add(it) }
            val request = activity.nextStartedActivityForResult.intent
            assertEquals(component, request.component)
            val pending = requireNotNull(Contract.validate(request) { true })
            val target = ExchangeProvider.file(host, pending.output)
            assertTrue(target.isFile && target.length() == 0L)
            assertEquals(Intent.FLAG_GRANT_WRITE_URI_PERMISSION, request.flags)
            activity.receiveResult(request, Activity.RESULT_CANCELED, null)
            assertEquals(2, results.size)
            assertNull(results.last())
            assertFalse(target.exists())
            assertNull(activity.nextStartedActivityForResult)
            assertEquals(before, host.board.revision)

            host.captureLiveScan { results.add(it) }
            val next = activity.nextStartedActivityForResult.intent
            val uri = requireNotNull(Contract.validate(next) { true }).output
            val photo = ExchangeProvider.file(host, uri)
            assertNotEquals(target, photo)
            photo.writeBytes(byteArrayOf(-1, -40, -1, -39))
            activity.receiveResult(next, Activity.RESULT_OK, Intent().setData(pending.output))
            assertEquals(photo, results.last())
            photo.delete()

            host.capturePhoto { results.add(it) }
            val system = activity.nextStartedActivityForResult.intent
            assertEquals(MediaStore.ACTION_IMAGE_CAPTURE, system.action)
            activity.receiveResult(system, Activity.RESULT_CANCELED, null)
            assertNull(results.last())
            assertNull(activity.nextStartedActivityForResult)
            assertNull(activity.lastRequestedPermission)
        } finally { owner.pause().stop().destroy() }
    }

    @Test fun liveLabelsAreAvailableInEveryHostLanguage() {
        val assets = org.robolectric.RuntimeEnvironment.getApplication().assets
        val base = InkStrings(assets, null, Locale.US)
        val output = android.net.Uri.parse("content://hehs.inkcanvas.qiqi.exchange/8954b779-2b1a-4840-a151-fe7e856959e8.jpg")
        for (language in base.languages) {
            val strings = InkStrings(assets, language.tag, Locale.US)
            val intent = Contract.request(output) { strings.text(it) }
            val pending = requireNotNull(Contract.validate(intent) { true })
            pending.labels.forEach { (key, value) -> assertNotEquals("$key in ${language.tag}", key, value) }
        }
    }
}
