package hehs.inkcanvas.qiqi.cloud

import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.Looper
import android.text.InputType
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.TextView
import hehs.inkcanvas.qiqi.BoardLayout
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.LocalBoardStore
import hehs.inkcanvas.qiqi.MainActivity
import java.io.File
import java.util.concurrent.TimeUnit
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.shadows.ShadowDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w390dp-h840dp-port-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class CloudUiTest {
    private class Host(owner: MainActivity) : FeatureHost by owner {
        override var layout = BoardLayout.forSize(390, 840)
        var replacements = 0
        override fun replaceDocument(action: () -> Unit) { replacements++ }
    }

    private val cloud = FakeCloud()
    private fun settle() = shadowOf(Looper.getMainLooper()).idleFor(50, TimeUnit.MILLISECONDS)

    private fun withTools(test: (Host, CloudTools, LocalBoardStore) -> Unit) {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val owner = controller.get()
        owner.preferences.edit().putString("locale", "zh-Hans").commit()
        owner.reloadAppearance()
        settle()
        val host = Host(owner)
        val store = LocalBoardStore(owner.filesDir)
        val tools = CloudTools(host) { cloud.session(owner.cacheDir, store) }
        try {
            tools.open()
            settle()
            test(host, tools, store)
        } finally {
            tools.close()
            settle()
            controller.pause().stop().destroy()
        }
    }

    private fun sheet() = ShadowDialog.getLatestDialog().window!!.decorView

    private fun View.walk(): Sequence<View> = sequence {
        if (visibility != View.VISIBLE) return@sequence
        yield(this@walk)
        if (this@walk is ViewGroup) for (i in 0 until childCount) yieldAll(getChildAt(i).walk())
    }

    private fun editors() = sheet().walk().filterIsInstance<EditText>().toList()
    private fun button(label: String) = sheet().walk().firstOrNull {
        it.isClickable && it.isEnabled && it.contentDescription?.toString()?.contains(label) == true
    }

    private fun await(ready: () -> Boolean) {
        val until = System.nanoTime() + TimeUnit.SECONDS.toNanos(30)
        while (System.nanoTime() < until) {
            settle()
            if (ready()) return
            Thread.sleep(10)
        }
        val visible = sheet().walk().filterIsInstance<TextView>().filterNot { it is EditText }.map { it.text }.toList()
        fail("Cloud sheet did not become ready " + visible + cloud.events.map { it.url.path })
    }

    private fun tap(label: String) {
        val target = requireNotNull(button(label)) { "Missing button $label" }
        assertTrue(target.performClick())
        settle()
    }

    private fun capture(name: String) {
        val attrs = ShadowDialog.getLatestDialog().window!!.attributes
        val view = sheet()
        view.measure(View.MeasureSpec.makeMeasureSpec(attrs.width, View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(attrs.height, View.MeasureSpec.EXACTLY))
        view.layout(0, 0, attrs.width, attrs.height)
        val buttons = view.walk().filter { it.isClickable && it.contentDescription != null && it !is EditText }.toList()
        assertTrue(buttons.isNotEmpty())
        assertTrue(buttons.all { it.height >= 48 && it.width >= 48 })
        val folder = System.getProperty("ink.evidence")?.let(::File) ?: return
        check(folder.isDirectory || folder.mkdirs())
        val bitmap = Bitmap.createBitmap(view.width, view.height, Bitmap.Config.ARGB_8888)
        try {
            view.draw(Canvas(bitmap))
            File(folder, "cloud-$name.png").outputStream().use {
                check(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it))
            }
        } finally { bitmap.recycle() }
    }

    private fun credentials() {
        val fields = editors()
        assertEquals(3, fields.size)
        assertTrue(fields.none { it.isSaveEnabled })
        assertEquals(InputType.TYPE_TEXT_VARIATION_PASSWORD, fields.last().inputType and InputType.TYPE_MASK_VARIATION)
        fields[0].setText(cloud.endpoint)
        fields[1].setText("teacher@example.invalid")
        fields[2].setText("fake-password-123")
    }

    @Test fun phoneLoginAndTabletUploadAreManualAndClosingDropsTheSession() = withTools { host, tools, _ ->
        capture("phone")
        assertTrue(cloud.events.isEmpty())
        credentials()
        host.layout = BoardLayout.forSize(1180, 800)
        tools.layoutChanged()
        settle()
        assertEquals(cloud.endpoint, editors().first().text.toString())
        tap(host.str("controls.boardCloud.signIn"))
        await { button(host.str("controls.boardCloud.uploadCurrent")) != null }
        assertEquals(2, cloud.events.size)
        editors().single().setText("力学课堂")
        capture("tablet")
        tap(host.str("controls.boardCloud.uploadCurrent"))
        await { button("力学课堂") != null }
        assertEquals(1, cloud.events.count { it.requestMethod == "PUT" })
        tap(host.str("dialogs.common.close"))
        tools.open()
        settle()
        assertEquals(3, editors().size)
        assertTrue(editors().all { it.text.isEmpty() })
    }

    @Test fun restoringCreatesAnIndependentCopyBeforeTheHostAsksToReplaceTheCurrentBoard() =
        withTools { host, _, store ->
            val before = host.board.snapshot()
            credentials()
            tap(host.str("controls.boardCloud.signIn"))
            await { button("笔记") != null }
            capture("phone-files")
            tap("笔记")
            await { button(host.str("modules.library.window.openAction")) != null }
            assertEquals(2, store.read(store.list(false).single()).pageCount)
            assertEquals(0, host.replacements)
            assertEquals(before.revision, host.board.snapshot().revision)
            tap(host.str("modules.library.window.openAction"))
            assertEquals(1, host.replacements)
            assertEquals(before.revision, host.board.snapshot().revision)
        }

    @Test fun failedLoginDisplaysALocalizedMessageAndClearsThePassword() = withTools { host, _, _ ->
        cloud.failPath = "auth/login"
        cloud.failCode = 401
        credentials()
        tap(host.str("controls.boardCloud.signIn"))
        await { editors().size == 3 }
        assertEquals("", editors().last().text.toString())
        val texts = sheet().walk().filterIsInstance<TextView>().map { it.text.toString() }.toList()
        assertTrue(host.str(CLOUD + "service.unauthorized") in texts)
        assertTrue(texts.none { it.contains("private server failure") })
    }
}
