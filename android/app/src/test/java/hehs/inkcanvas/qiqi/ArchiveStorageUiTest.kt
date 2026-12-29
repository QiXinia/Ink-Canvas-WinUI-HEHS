package hehs.inkcanvas.qiqi

import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import java.io.File
import java.nio.file.FileAlreadyExistsException
import java.util.concurrent.TimeUnit
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowDialog

@RunWith(org.robolectric.RobolectricTestRunner::class)
@Config(sdk = [35])
class ArchiveStorageUiTest {
    private fun View.walk(): Sequence<View> = sequence {
        yield(this@walk)
        if (this@walk is ViewGroup) for (index in 0 until childCount) yieldAll(getChildAt(index).walk())
    }

    private fun waitForText(text: String): View {
        val timeout = System.nanoTime() + TimeUnit.SECONDS.toNanos(10)
        while (System.nanoTime() < timeout) {
            shadowOf(Looper.getMainLooper()).idle()
            val dialog = ShadowDialog.getLatestDialog()
            val view = dialog?.takeIf { it.isShowing }?.window?.decorView
            if (view?.walk()?.filterIsInstance<TextView>()?.any { it.text.toString().contains(text) } == true) return view
            Thread.sleep(12)
        }
        throw AssertionError("Missing text $text")
    }

    private fun View.tap(label: String) {
        val view = walk().firstOrNull { it.contentDescription?.toString() == label && it.isClickable }
        assertNotNull(label, view)
        assertTrue(view!!.isEnabled)
        assertTrue(view.performClick())
    }

    @Test fun cleanupRequiresConfirmationAndOnlyRemovesEligibleTemporaryShares() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            val copy = ExchangeProvider.file(host, ExchangeProvider.create(host, "png"))
            val camera = ExchangeProvider.file(host, ExchangeProvider.create(host, "jpg"))
            listOf(copy, camera).forEach { file ->
                file.writeBytes(ByteArray(200))
                assertTrue(file.setLastModified(System.currentTimeMillis() - 2 * ExchangeCopies.LIFETIME_MS))
            }
            val recovery = File(host.noBackupFilesDir, "reader-ink/protected.bin")
            requireNotNull(recovery.parentFile).mkdirs()
            recovery.writeText("fixture")
            val shares = host.str("settings.storage.mobileShareCopies.title")
            val clean = host.str("settings.storage.clean.action")
            val cancel = host.str("board.common.cancel")
            val size = android.text.format.Formatter.formatShortFileSize(host, 200L)
            val scope = host.str("settings.storage.mobileShareCleanup.confirm", 1, size)
            assertNotEquals("settings.storage.mobileShareCleanup.confirm", scope)

            host.menus.storageUsage({})
            waitForText(shares).tap(clean)
            waitForText(scope).tap(cancel)
            waitForText(shares).tap(clean)
            assertTrue(copy.exists())
            waitForText(scope).tap(clean)
            waitForText(host.str("settings.storage.clean.done", size, 1, 0))
            assertFalse(copy.exists())
            assertTrue(camera.exists())
            assertEquals("fixture", recovery.readText())
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun archiveScreenShowsBothLastSuccessAndLaterFailure() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            val library = LocalBoardStore(host.filesDir)
            val snapshot = host.board.snapshot()
            library.saveCopy("Archive example", snapshot)
            assertThrows(FileAlreadyExistsException::class.java) { library.saveCopy("Archive example", snapshot) }
            host.menus.archiveStatus {}
            waitForText("Archive example.icink")
            waitForText(host.str("modules.library.store.nameConflict"))
        } finally { controller.pause().stop().destroy() }
    }
}
