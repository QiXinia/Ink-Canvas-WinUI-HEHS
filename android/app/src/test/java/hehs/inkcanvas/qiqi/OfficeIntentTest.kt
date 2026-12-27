package hehs.inkcanvas.qiqi

import android.content.ClipData
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Looper
import hehs.inkcanvas.qiqi.features.OfficeRoute
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class OfficeIntentTest {
    private val app get() = RuntimeEnvironment.getApplication()
    private val source = Uri.parse("content://lesson.share/document/307")
    private val mime = "application/mspowerpoint"

    private fun view(uri: Uri = source, type: String = mime) =
        Intent(Intent.ACTION_VIEW).setDataAndType(uri, type).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)

    private fun send(type: String = mime) = Intent(Intent.ACTION_SEND).setType(type)
        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)

    @Suppress("DEPRECATION")
    @Test fun manifestAdvertisesEverySupportedOfficeTypeForViewAndSendWithoutClaimingArbitraryStreams() {
        fun handles(intent: Intent) = app.packageManager
            .queryIntentActivities(intent, PackageManager.MATCH_DEFAULT_ONLY)
            .any { it.activityInfo.name == MainActivity::class.java.name }
        for (type in OfficeRoute.mimeTypes) {
            val wanted = type != "application/octet-stream"
            assertEquals("VIEW $type", wanted, handles(view(type = type)))
            assertEquals("SEND $type", wanted, handles(send(type)))
        }
        assertFalse(handles(view(Uri.parse("https://example.invalid/lesson.ppt"))))
        assertFalse(handles(view(Uri.parse("file:///lesson.ppt"))))
    }

    @Test fun incomingFilesNeedAnUnambiguousGrantAndOnlyCarryRecognizedMimeHints() {
        val clip = ClipData.newRawUri("slides", source)
        val expected = IncomingDocument(source, mime)
        assertEquals(expected, app.incomingDocument(view()))
        assertEquals(expected, app.incomingDocument(send().putExtra(Intent.EXTRA_STREAM, source)))
        assertEquals(expected, app.incomingDocument(send().apply { clipData = clip }))
        assertEquals(expected, app.incomingDocument(send().putExtra(Intent.EXTRA_STREAM, source).apply { clipData = clip }))
        assertEquals(IncomingDocument(source, null), app.incomingDocument(view(type = "application/octet-stream")))
        assertNull(app.incomingDocument(view().setFlags(0)))
        assertNull(app.incomingDocument(view().setFlags(Intent.FLAG_GRANT_WRITE_URI_PERMISSION)))
        assertNull(app.incomingDocument(send().putExtra(Intent.EXTRA_STREAM, "broken").apply { clipData = clip }))
        assertNull(app.incomingDocument(send().putExtra(Intent.EXTRA_STREAM, Uri.parse("content://other.share/d"))
            .apply { clipData = clip }))
        clip.addItem(ClipData.Item(source))
        assertNull(app.incomingDocument(send().apply { clipData = clip }))
        for (address in listOf("file:///lesson", "https://example.invalid/lesson", "content:///lesson",
            "content://${app.packageName}.exchange/test", "content://0@${app.packageName}.exchange/test")) {
            assertNull(app.incomingDocument(view(Uri.parse(address))))
        }
    }

    @Test fun lastValidatedRequestWaitsForBackgroundWorkPickerAndResumeAndRunsOnlyOnce() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val owner = controller.get()
        val release = CountDownLatch(1)
        try {
            val read = mutableListOf<Uri>()
            val a = Uri.parse("content://lesson.share/a.png")
            val b = Uri.parse("content://lesson.share/b.png")
            val resolver = shadowOf(owner.contentResolver)
            val input = File("../../shared/courseware/fixtures/slides-mixed.ppt-0.png")
            for (item in listOf(a, b)) resolver.registerInputStreamSupplier(item) {
                synchronized(read) { read += item }
                input.inputStream()
            }
            owner.task("app.board.openFailed", { check(release.await(15, TimeUnit.SECONDS)) }) {
                owner.pick(listOf("application/pdf")) {}
            }
            controller.newIntent(view(a, "image/png"))
            controller.newIntent(view(b, "image/png"))
            controller.newIntent(view(a, "image/png").setFlags(0))
            release.countDown()
            val looper = shadowOf(Looper.getMainLooper())
            fun await(check: () -> Boolean) {
                repeat(400) {
                    looper.idleFor(10, TimeUnit.MILLISECONDS)
                    if (check()) return
                    Thread.sleep(5)
                }
                fail("Activity did not consume the pending document")
            }
            val activity = shadowOf(owner)
            await { activity.peekNextStartedActivityForResult() != null }
            val picker = activity.nextStartedActivityForResult
            controller.pause()
            activity.receiveResult(picker.intent, android.app.Activity.RESULT_CANCELED, null)
            looper.idle()
            assertTrue(synchronized(read) { read.isEmpty() })
            controller.resume()
            await { owner.board.hasSelection }
            controller.pause().resume()
            looper.idle()
            assertEquals(listOf(b), synchronized(read) { read.toList() })
        } finally {
            release.countDown()
            controller.pause().stop().destroy()
        }
    }
}
