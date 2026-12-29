package hehs.inkcanvas.qiqi

import android.os.Looper
import android.os.SystemClock
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.SeekBar
import java.io.File
import java.util.concurrent.TimeUnit
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class AutomaticArchiveUiTest {
    private fun View.walk(): Sequence<View> = sequence {
        yield(this@walk)
        if (this@walk is ViewGroup) for (index in 0 until childCount) yieldAll(getChildAt(index).walk())
    }

    private fun await(ready: () -> Boolean) {
        val timeout = System.nanoTime() + TimeUnit.SECONDS.toNanos(10)
        while (System.nanoTime() < timeout) {
            shadowOf(Looper.getMainLooper()).idle()
            if (ready()) return
            Thread.sleep(12)
        }
        throw AssertionError("Automatic archive action did not complete")
    }

    private fun tap(label: String) {
        val root = checkNotNull(ShadowDialog.getLatestDialog()?.window?.decorView)
        val target = root.walk().firstOrNull { it.isClickable && it.contentDescription?.toString() == label }
        assertNotNull(label, target)
        assertTrue(target!!.performClick())
        shadowOf(Looper.getMainLooper()).idle()
    }

    private fun targetVisible(label: String): Boolean = ShadowDialog.getLatestDialog()?.takeIf { it.isShowing }
        ?.window?.decorView?.walk()?.any { it.isClickable && it.contentDescription?.toString() == label } == true

    private fun touch(host: MainActivity, action: Int) {
        val now = SystemClock.uptimeMillis()
        val event = MotionEvent.obtain(now, now, action, 30f, 30f, 0)
        try { host.boardArchive.touch(event) } finally { event.recycle() }
    }

    @Test fun timerWaitsUntilTouchEndsAndStopsInBackgroundWithoutDuplicateArchives() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup().windowFocusChanged(true)
        val host = controller.get()
        val main = shadowOf(Looper.getMainLooper())
        val store = AutomaticBoardStore(host.filesDir)
        try {
            assertNull(host.boardArchive.nextCheck)
            assertTrue(host.board.insertText("Timed fixture"))
            host.preferences.edit().putInt(AutomaticArchivePolicy.MINUTES, 1)
                .putBoolean(AutomaticArchivePolicy.PERIODIC, true).apply()
            touch(host, MotionEvent.ACTION_DOWN)
            main.idleFor(61, TimeUnit.SECONDS)
            assertTrue(store.list().isEmpty())
            touch(host, MotionEvent.ACTION_CANCEL)
            main.idleFor(4, TimeUnit.SECONDS)
            await { store.list().size == 1 && host.boardArchive.nextCheck != null }
            assertTrue(host.board.dirty)
            main.idleFor(120, TimeUnit.SECONDS)
            assertEquals(1, store.list().size)

            assertTrue(host.board.insertText("Background fixture"))
            controller.pause()
            assertNull(host.boardArchive.nextCheck)
            main.idleFor(120, TimeUnit.SECONDS)
            assertEquals(1, store.list().size)
            controller.resume().windowFocusChanged(true)
            main.idleFor(61, TimeUnit.SECONDS)
            await { store.list().size == 2 }
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun exitFailureKeepsTheBoardAndAllowsRetryAndExplicitAlternatives() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            val blocked = File(host.filesDir, "board-automatic").apply { writeText("test failed directory") }
            assertTrue(host.board.insertText("Keep this board"))
            val original = host.board.revision
            host.preferences.edit().putBoolean(AutomaticArchivePolicy.ON_EXIT, true).apply()
            host.exitWorkspace()
            val retry = host.str("app.media.retry")
            await { targetVisible(retry) }
            assertFalse(host.isFinishing)
            assertTrue(host.board.dirty)
            assertEquals(original, host.board.revision)
            assertTrue(targetVisible(host.str("modules.infinite.command.saveAs")))
            assertTrue(targetVisible(host.str("dialogs.common.discardChanges")))
            assertTrue(targetVisible(host.str("board.common.cancel")))
            assertTrue(blocked.delete())
            tap(retry)
            await { host.isFinishing }
            assertEquals(1, AutomaticBoardStore(host.filesDir).list().size)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun smallerRetentionLimitDoesNotTakeEffectWithoutExplicitConfirmation() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            val prefs = host.preferences
            prefs.edit().putBoolean(AutomaticArchivePolicy.RETENTION, true).putInt(AutomaticArchivePolicy.KEEP, 6).apply()
            host.menus.automaticArchiveRetention({})
            val confirm = host.str("board.common.confirm")
            fun chooseFive() {
                val root = checkNotNull(ShadowDialog.getLatestDialog()?.window?.decorView)
                val slider = root.walk().filterIsInstance<SeekBar>().single()
                slider.keyProgressIncrement = 1
                assertTrue(slider.onKeyDown(KeyEvent.KEYCODE_DPAD_LEFT, KeyEvent(KeyEvent.ACTION_DOWN, KeyEvent.KEYCODE_DPAD_LEFT)))
                assertEquals(4, slider.progress)
                tap(confirm)
            }
            chooseFive()
            assertEquals(6, AutomaticArchivePolicy.read(prefs).keep)
            tap(host.str("board.common.cancel"))
            assertEquals(6, AutomaticArchivePolicy.read(prefs).keep)
            chooseFive()
            assertEquals(6, AutomaticArchivePolicy.read(prefs).keep)
            tap(confirm)
            assertEquals(5, AutomaticArchivePolicy.read(prefs).keep)
        } finally { controller.pause().stop().destroy() }
    }
}
