package hehs.inkcanvas.qiqi

import android.Manifest
import android.app.Activity
import android.content.ComponentName
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.os.Looper
import android.provider.MediaStore
import hehs.inkcanvas.qiqi.board.BoardImages
import hehs.inkcanvas.qiqi.board.BoardObject
import hehs.inkcanvas.qiqi.board.ObjectKind
import hehs.inkcanvas.qiqi.plugins.PackageSource
import hehs.inkcanvas.qiqi.plugins.VisualizerPackageRequest
import hehs.inkcanvas.qiqi.plugins.VisualizerPackages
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
import java.util.concurrent.TimeUnit

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w390dp-h840dp-port-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class LiveScanHostTest {
    @Suppress("DEPRECATION")
    @Test fun privateScannerNeedsNoGrantAndCancelledCaptureNeverRelaunches() {
        val owner = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = owner.get()
        val activity = shadowOf(host)
        try {
            val manifest = host.packageManager.getPackageInfo(host.packageName, PackageManager.GET_PERMISSIONS)
            assertTrue(Manifest.permission.CAMERA in manifest.requestedPermissions.orEmpty())
            assertNull(activity.lastRequestedPermission)
            assertFalse(host.hasLivePresentation())
            val component = ComponentName(Contract.HOST, "${Contract.PLUGIN}.LiveScanActivity")
            assertFalse(host.packageManager.getActivityInfo(component, 0).exported)
            assertTrue(host.hasLiveScan())
            val results = mutableListOf<File?>()
            val before = host.board.revision
            host.captureLiveScan { results.add(it) }
            val request = activity.nextStartedActivityForResult.intent
            assertEquals(component, request.component)
            val pending = requireNotNull(Contract.validate(request) { true })
            val target = ExchangeProvider.file(host, pending.output)
            assertTrue(target.isFile && target.length() == 0L)
            assertEquals(0, request.flags)
            activity.receiveResult(request, Activity.RESULT_CANCELED, null)
            assertEquals(1, results.size)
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

            shadowOf(host.application).grantPermissions(Manifest.permission.CAMERA)
            host.capturePhoto { results.add(it) }
            val system = activity.nextStartedActivityForResult.intent
            assertEquals(MediaStore.ACTION_IMAGE_CAPTURE, system.action)
            activity.receiveResult(system, Activity.RESULT_CANCELED, null)
            assertNull(results.last())
            assertNull(activity.nextStartedActivityForResult)
            assertNull(activity.lastRequestedPermission)
        } finally { owner.pause().stop().destroy() }
    }

    @Test fun refusedCameraDoesNotStartACapture() = verifyRefusal(false)

    @Test fun refusedPairingDoesNotStartACapture() = verifyRefusal(true)

    private fun verifyRefusal(pairing: Boolean) {
        val owner = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = owner.get()
        val shadow = shadowOf(host)
        try {
            shadowOf(host.application).denyPermissions(Manifest.permission.CAMERA)
            val revision = host.board.revision
            var answers = 0
            run {
                if (pairing) host.scanPairingPhoto { assertNull(it); answers++ }
                else host.capturePhoto { assertNull(it); answers++ }
                val prompt = requireNotNull(shadow.lastRequestedPermission)
                assertArrayEquals(arrayOf(Manifest.permission.CAMERA), prompt.requestedPermissions)
                assertEquals("android.content.pm.action.REQUEST_PERMISSIONS", shadow.nextStartedActivityForResult.intent.action)
                host.onRequestPermissionsResult(prompt.requestCode, prompt.requestedPermissions,
                    intArrayOf(PackageManager.PERMISSION_DENIED))
                assertNull(shadow.nextStartedActivityForResult)
            }
            assertEquals(1, answers)
            assertEquals(revision, host.board.revision)
        } finally { owner.pause().stop().destroy() }
    }

    @Test fun liveLabelsAreAvailableInEveryHostLanguage() {
        val assets = org.robolectric.RuntimeEnvironment.getApplication().assets
        val base = InkStrings(assets, null, Locale.US)
        val output = android.net.Uri.parse("content://hehs.inkcanvas.qiqi.exchange/8954b779-2b1a-4840-a151-fe7e856959e8.jpg")
        for (language in base.languages) {
            val strings = InkStrings(assets, language.tag, Locale.US)
            val requests = listOf(Contract.request(output) { strings.text(it) },
                Contract.requestVisualizer(output, { strings.text(it) }))
            for (intent in requests) requireNotNull(Contract.validate(intent) { true }).labels.forEach { (key, value) ->
                assertNotEquals("$key in ${language.tag}", key, value)
            }
        }
    }

    @Suppress("DEPRECATION")
    @Test fun visualizerCanShareOrInsertTheFrozenJpegWithSeparateResults() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            val activity = shadowOf(host)
            val data = VisualizerPackageRequest().read(host, PackageSource.BUNDLED)
            VisualizerPackages.install(host, PackageSource.BUNDLED, data)
            assertTrue(host.hasLivePresentation())
            assertNull(activity.lastRequestedPermission)
            fun capture(send: (File?) -> Unit): Pair<Intent, File> {
                host.openVisualizer(send)
                val launch = requireNotNull(activity.nextStartedActivityForResult)
                val grant = requireNotNull(Contract.validate(launch.intent) { true })
                assertTrue(grant.visualizer)
                val file = ExchangeProvider.file(host, grant.output)
                val fixture = Bitmap.createBitmap(3000, 1200, Bitmap.Config.ARGB_8888)
                try {
                    file.outputStream().use { assertTrue(fixture.compress(Bitmap.CompressFormat.JPEG, 95, it)) }
                } finally { fixture.recycle() }
                return launch.intent to file
            }

            val before = host.board.revision
            var shared = false
            val (shareRequest, outgoing) = capture { still ->
                assertEquals(255, requireNotNull(still).inputStream().use { it.read() })
                assertTrue(still.delete())
                shared = true
            }
            activity.receiveResult(shareRequest, Contract.REQUEST_SHARE_STILL, null)
            assertTrue(shared)
            assertFalse(outgoing.exists())
            assertEquals(before, host.board.revision)
            val (insertRequest, staged) = capture { fail("Insert does not request a Windows connection") }
            activity.receiveResult(insertRequest, Activity.RESULT_OK, null)
            val until = System.nanoTime() + TimeUnit.SECONDS.toNanos(3)
            while (host.board.snapshot().document.deck.pages.single().elements.isEmpty() && System.nanoTime() < until) {
                shadowOf(Looper.getMainLooper()).idleFor(20, TimeUnit.MILLISECONDS)
                Thread.sleep(5)
            }
            val page = host.board.snapshot().document.deck.pages.single()
            assertEquals(1, page.elements.size)
            assertFalse(staged.exists())
            assertEquals(1, host.board.pageCount)
            val image = page.elements.single() as BoardObject
            assertEquals(ObjectKind.IMAGE, image.kind)
            assertEquals(3000f, BoardImages.inspect(requireNotNull(image.data)).size.x)
        } finally { controller.pause().stop().destroy() }
    }
}
