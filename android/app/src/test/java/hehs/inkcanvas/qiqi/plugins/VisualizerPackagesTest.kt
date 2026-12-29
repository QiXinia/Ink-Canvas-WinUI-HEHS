package hehs.inkcanvas.qiqi.plugins

import android.graphics.Color
import android.net.Uri
import java.io.ByteArrayInputStream
import java.io.File
import java.io.IOException
import java.io.InterruptedIOException
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [29, 35])
class VisualizerPackagesTest {
    private val context get() = RuntimeEnvironment.getApplication()
    private val bytes get() = context.assets.open(VisualizerRelease.path).use { it.readBytes() }

    @Test fun releaseIsPinnedAndRemainsIndependentFromNativePreferences() {
        val verified = VisualizerPackageRequest().read(context, PackageSource.BUNDLED)
        assertArrayEquals(bytes, verified)
        assertNull(VisualizerPackages.current(context))
        for (source in PackageSource.entries) {
            val installed = VisualizerPackages.install(context, source, verified)
            assertEquals(source, installed.source)
            assertEquals(listOf("switch", "torch", "zoomOut", "zoomIn", "freeze", "capture"), installed.live)
            assertEquals(listOf("resume", "rotate", "mirror", "annotate", "undo", "insert", "share"), installed.frozen)
            assertEquals(listOf(2, 4, 7), installed.strokeWidths)
            assertEquals(Color.parseColor("#27AE60"), installed.palette[2])
            assertEquals(installed, VisualizerPackages.current(context))
            assertTrue(NativePluginRuntime.isEnabled(context, NativePluginRuntime.VISUALIZER))
            assertThrows(IllegalArgumentException::class.java) {
                VisualizerPackages.install(context, PackageSource.LOCAL, bytes.apply { this[49] = 0 })
            }
            assertEquals(installed, VisualizerPackages.current(context))
        }
        VisualizerPackages.remove(context)
        assertNull(VisualizerPackages.current(context))
    }

    @Test fun malformedLocalRecordAndUntrustedInputsFailClosed() {
        val item = File(context.filesDir, "visualizer-package.bin")
        for (data in listOf(byteArrayOf(), byteArrayOf(17) + bytes, byteArrayOf(1) + bytes + byteArrayOf(10))) {
            item.writeBytes(data)
            assertNull(VisualizerPackages.current(context))
        }
        assertThrows(IOException::class.java) {
            VisualizerPackages.read(ByteArrayInputStream(bytes.copyOf(bytes.size - 1)))
        }
        assertThrows(IllegalArgumentException::class.java) {
            VisualizerPackages.read(ByteArrayInputStream(bytes + ByteArray(50_000)))
        }
        assertThrows(IllegalArgumentException::class.java) {
            VisualizerPackageRequest().read(context, PackageSource.LOCAL, Uri.parse("https://example.invalid/visualizer.icplugin"))
        }
        VisualizerPackages.remove(context)
        assertFalse(item.exists())
    }

    @Test fun approvedMirrorIsUsedOnlyWhenTheFirstReleaseFailsValidation() {
        val valid = bytes
        val seen = mutableListOf<String>()
        val request = VisualizerPackageRequest()
        val received = request.fromRepository { url ->
            seen += url
            if (url == VisualizerRelease.url) "<html>Not found</html>".toByteArray() else valid
        }
        assertArrayEquals(valid, received)
        assertEquals(listOf(VisualizerRelease.url, VisualizerRelease.mirrorUrl), seen)
        seen.clear()
        request.fromRepository { seen += it; valid }
        assertEquals(listOf(VisualizerRelease.url), seen)
        assertThrows(IOException::class.java) {
            request.fromRepository { ByteArray(VisualizerRelease.size) }
        }
        assertNull(VisualizerPackages.current(context))
    }

    @Test fun cancellationDuringPrimaryRequestDoesNotInstallOrContactTheMirror() {
        val original = VisualizerPackages.install(context, PackageSource.LOCAL, bytes)
        val request = VisualizerPackageRequest()
        val seen = mutableListOf<String>()
        assertThrows(InterruptedIOException::class.java) {
            request.fromRepository {
                seen += it
                request.cancel()
                bytes
            }
        }
        assertEquals(listOf(VisualizerRelease.url), seen)
        assertThrows(InterruptedIOException::class.java) { request.read(context, PackageSource.BUNDLED) }
        assertEquals(original, VisualizerPackages.current(context))
    }
}
