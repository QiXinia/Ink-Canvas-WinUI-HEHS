package hehs.inkcanvas.qiqi.plugins

import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.TextView
import com.google.zxing.BarcodeFormat
import com.google.zxing.qrcode.QRCodeWriter
import hehs.inkcanvas.qiqi.BoardLayout
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.MainActivity
import hehs.inkcanvas.qiqi.board.Stroke
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.shadows.ShadowDialog
import java.io.File
import java.io.IOException
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

/** Real sheets and input events. The fixture channel never opens a network socket. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w360dp-h780dp-port-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class InkCastPagesUiTest {
    private class Host(val owner: MainActivity) : FeatureHost by owner {
        override var layout = BoardLayout.forSize(320, 640)
        val messages = mutableListOf<String>()
        var camera: (() -> Bitmap?)? = null
        override fun message(text: String) { messages += text }
        override fun scanPairingPhoto(result: (Bitmap?) -> Unit) = result(camera?.invoke())
    }

    private class Link : InkCastLink {
        val allow = CountDownLatch(1)
        val requests = CopyOnWriteArrayList<Int>()
        @Volatile var closed = false
        @Volatile var busy = false
        @Volatile var failNext = false
        @Volatile var hold: CountDownLatch? = null
        private var page = 2
        override fun openPages(peer: InkCastInvitation, onVerify: (String) -> Unit): InkCastPageState {
            check(peer.mode == InkCastMode.PAGES)
            onVerify("013579")
            check(allow.await(10, TimeUnit.SECONDS) && !closed)
            return page(0)
        }
        override fun page(step: Int): InkCastPageState {
            check(!closed)
            requests.add(step)
            hold?.await(10, TimeUnit.SECONDS)
            if (failNext) throw IOException()
            if (!busy) page += step
            return InkCastPageState(page, 3, busy)
        }
        override fun exchange(peer: InkCastInvitation, outgoing: ByteArray?, onVerify: (String) -> Unit): List<Stroke>? =
            error("A page ticket must never transfer ink")
        override fun close() {
            closed = true
            allow.countDown()
            hold?.countDown()
        }
    }

    private lateinit var host: Host
    private lateinit var plugin: InkCastPlugin
    private val link = Link()
    private val dialog get() = ShadowDialog.getLatestDialog()
    private val root get() = dialog.window!!.decorView
    private fun runSheet(block: () -> Unit) {
        val owner = Robolectric.buildActivity(MainActivity::class.java).setup()
        try {
            owner.get().preferences.edit().putString("locale", "zh-Hans").commit()
            owner.get().reloadAppearance()
            host = Host(owner.get())
            plugin = InkCastPlugin(host) { link }
            plugin.open()
            tick()
            block()
        } finally {
            if (::plugin.isInitialized) plugin.close()
            owner.pause().stop().destroy()
        }
    }

    private fun tick(ms: Long = 40) = shadowOf(Looper.getMainLooper()).idleFor(ms, TimeUnit.MILLISECONDS)
    private fun await(predicate: () -> Boolean) {
        val end = System.nanoTime() + TimeUnit.SECONDS.toNanos(8)
        do {
            tick()
            if (predicate()) return
            Thread.sleep(10)
        } while (System.nanoTime() < end)
        fail("InkCast UI timed out")
    }
    private fun View.walk(): Sequence<View> = sequence {
        if (visibility != View.VISIBLE) return@sequence
        yield(this@walk)
        if (this@walk is ViewGroup) for (i in 0 until childCount) yieldAll(getChildAt(i).walk())
    }
    private fun shows(value: String) = root.walk().filterIsInstance<TextView>().any { it.text.toString() == value }
    private fun button(key: String) = root.walk().firstOrNull { it.contentDescription == host.str(key) && it.isClickable }
    private fun tap(key: String) {
        val target = requireNotNull(button(key)) { key }
        assertTrue(key, target.isEnabled && target.performClick())
        tick()
    }
    private fun paste(code: String = invitation()) {
        tap("app.inkCast.pages")
        val editor = root.walk().filterIsInstance<EditText>().single()
        assertFalse(editor.isSaveEnabled)
        editor.setText(code)
        tap("board.common.confirm")
        assertTrue(editor.text.isEmpty())
    }
    private fun connect() {
        await { button("app.inkCast.pageConnect") != null }
        assertTrue(shows(host.str("app.inkCast.pageHint")))
        assertNull(button("controls.assistant.send"))
        assertNull(button("app.inkCast.receive"))
        tap("app.inkCast.pageConnect")
        await { shows("013579") }
        assertTrue(shows(host.str("app.inkCast.pageVerify")))
        assertTrue(link.requests.isEmpty())
    }
    private fun ready() {
        link.allow.countDown()
        await { shows("2 / 3") && button(NEXT)?.isEnabled == true }
        assertFalse(shows("013579"))
        assertEquals(listOf(0), link.requests)
    }

    private fun screenshot(name: String) {
        val view = root
        val attrs = dialog.window!!.attributes
        view.measure(View.MeasureSpec.makeMeasureSpec(attrs.width, View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(attrs.height, View.MeasureSpec.EXACTLY))
        view.layout(0, 0, attrs.width, attrs.height)
        for (key in listOf(PREVIOUS, NEXT, REFRESH, DISCONNECT)) {
            val item = requireNotNull(button(key))
            assertTrue("$key tap target", item.height >= 48 && item.width >= 48)
            val rect = android.graphics.Rect()
            assertTrue("$key reachable", item.getGlobalVisibleRect(rect) && rect.height() == item.height)
        }
        val dir = System.getProperty("ink.evidence")?.let(::File) ?: return
        check(dir.isDirectory || dir.mkdirs())
        val image = Bitmap.createBitmap(view.width, view.height, Bitmap.Config.ARGB_8888)
        try {
            view.draw(Canvas(image))
            File(dir, "inkcast-$name.png").outputStream().use { check(image.compress(Bitmap.CompressFormat.PNG, 100, it)) }
        } finally { image.recycle() }
    }

    private companion object {
        const val PREVIOUS = "board.toolbar.previousPage"
        const val NEXT = "board.toolbar.nextPage"
        const val REFRESH = "modules.library.window.refresh"
        const val DISCONNECT = "controls.desktopMcp.disconnect"
    }

    @Test fun narrowPhoneAndLandscapeKeepOneCommandInFlightAndRespectPageBounds() = runSheet {
        paste()
        connect()
        ready()
        screenshot("phone")
        link.hold = CountDownLatch(1)
        tap(NEXT)
        await { link.requests.size == 2 }
        assertFalse(button(NEXT)!!.isEnabled)
        button(NEXT)!!.performClick()
        button(REFRESH)!!.performClick()
        tick(900)
        assertEquals(listOf(0, 1), link.requests)
        link.hold!!.countDown()
        await { shows("3 / 3") && button(PREVIOUS)?.isEnabled == true }
        assertFalse(button(NEXT)!!.isEnabled)
        host.layout = BoardLayout.forSize(640, 320)
        plugin.layoutChanged()
        tick()
        screenshot("landscape")
        tap(PREVIOUS)
        await { shows("2 / 3") && button(PREVIOUS)?.isEnabled == true }
        tap(PREVIOUS)
        await { shows("1 / 3") && button(NEXT)?.isEnabled == true }
        assertFalse(button(PREVIOUS)!!.isEnabled)
        tap(DISCONNECT)
        tick(20000)
        assertTrue(link.closed)
        assertEquals(listOf(0, 1, -1, -1), link.requests)
    }

    @Config(sdk = [35], qualifiers = "w1024dp-h768dp-land-mdpi")
    @Test fun tabletDisablesBothButtonsWhileBusyAndNeverRetriesAfterLoss() = runSheet {
        host.layout = BoardLayout.forSize(1024, 768)
        paste()
        connect()
        ready()
        link.busy = true
        tick(10000)
        await { shows(host.str("app.inkCast.pageBusy")) && button(REFRESH)?.isEnabled == true }
        assertFalse(button(PREVIOUS)!!.isEnabled)
        assertFalse(button(NEXT)!!.isEnabled)
        screenshot("tablet-busy")
        link.busy = false
        tap(REFRESH)
        await { button(NEXT)?.isEnabled == true }
        link.failNext = true
        tap(NEXT)
        await { link.closed && !dialog.isShowing }
        tick(10000)
        assertEquals(listOf(0, 0, 0, 1), link.requests)
        assertEquals(listOf(host.str("app.inkCast.pageEnded")), host.messages)
    }

    @Test fun cameraPausePrecedesPairingAndBackgroundClosesAnActiveRemote() = runSheet {
        host.camera = {
            plugin.pause()
            val grid = QRCodeWriter().encode(invitation(), BarcodeFormat.QR_CODE, 320, 320)
            val pixels = IntArray(320 * 320) { if (grid[it % 320, it / 320]) -0x1000000 else -1 }
            Bitmap.createBitmap(pixels, 320, 320, Bitmap.Config.ARGB_8888)
        }
        tap("app.inkCast.pages")
        tap("app.inkCast.scan")
        connect()
        ready()
        plugin.pause()
        tick(25000)
        assertTrue(link.closed)
        assertFalse(dialog.isShowing)
        assertEquals(listOf(0), link.requests)
    }

    @Test fun dismissDuringVerificationPreventsLateResults() = runSheet {
        paste()
        connect()
        dialog.cancel()
        await { link.closed }
        tick(20000)
        assertFalse(dialog.isShowing)
        assertTrue(link.requests.isEmpty() && host.messages.isEmpty())
    }

    @Test fun pageShortcutRejectsInkTicketBeforeContact() = runSheet {
        paste(invitation("push"))
        await { host.messages.isNotEmpty() }
        assertFalse(dialog.isShowing)
        assertTrue(link.requests.isEmpty())
        assertFalse(link.closed)
    }

    @Test fun pasteInRegularPairingStillShowsTheReceiveReview() = runSheet {
        tap("app.inkCast.pair")
        val editor = root.walk().filterIsInstance<EditText>().single()
        editor.setText(invitation("pull"))
        tap("board.common.confirm")
        await { button("app.inkCast.receive") != null }
        assertTrue(editor.text.isEmpty())
        assertNull(button("app.inkCast.pageConnect"))
        assertNull(button("controls.assistant.send"))
        plugin.pause()
        tick()
        assertFalse(dialog.isShowing)
        assertTrue(link.requests.isEmpty())
    }

    @Test fun closingAnInFlightTurnCannotReopenControlsOrRetry() = runSheet {
        paste()
        connect()
        ready()
        link.hold = CountDownLatch(1)
        tap(PREVIOUS)
        await { link.requests.size == 2 }
        tap(DISCONNECT)
        plugin.open()
        tick(20000)
        assertTrue(link.closed)
        assertEquals(listOf(0, -1), link.requests)
        assertNotNull(button("app.inkCast.pages"))
        assertNull(button(PREVIOUS))
    }
}
