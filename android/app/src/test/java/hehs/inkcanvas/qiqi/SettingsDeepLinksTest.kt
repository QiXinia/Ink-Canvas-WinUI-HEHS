package hehs.inkcanvas.qiqi

import android.app.Dialog
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Rect
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.ScrollView
import android.widget.Switch
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.shadows.ShadowDialog
import java.io.File
import java.util.concurrent.TimeUnit

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [29, 35])
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class SettingsDeepLinksTest {
    private fun settle() = shadowOf(Looper.getMainLooper()).idleFor(100, TimeUnit.MILLISECONDS)
    private fun dialog(): Dialog = requireNotNull(ShadowDialog.getLatestDialog()).also { assertTrue(it.isShowing) }

    private fun View.walk(): Sequence<View> = sequence {
        yield(this@walk)
        if (this@walk is ViewGroup) for (index in 0 until childCount) yieldAll(getChildAt(index).walk())
    }

    private fun measured(): ViewGroup {
        val window = requireNotNull(dialog().window)
        val view = window.decorView as ViewGroup
        val params = window.attributes
        view.measure(View.MeasureSpec.makeMeasureSpec(params.width, View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(params.height, View.MeasureSpec.EXACTLY))
        view.layout(0, 0, params.width, params.height)
        settle()
        return view
    }

    private fun shot(name: String) {
        val folder = System.getProperty("ink.evidence")?.let(::File) ?: return
        check(folder.isDirectory || folder.mkdirs())
        val view = measured()
        val bitmap = Bitmap.createBitmap(view.width, view.height, Bitmap.Config.ARGB_8888)
        try {
            view.draw(Canvas(bitmap))
            File(folder, "$name.png").outputStream().use { check(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)) }
        } finally { bitmap.recycle() }
    }

    private fun withSettings(width: Int, height: Int, language: String, block: (MainActivity) -> Unit) {
        val orientation = if (width > height) "land" else "port"
        RuntimeEnvironment.setQualifiers("w${width}dp-h${height}dp-$orientation-mdpi")
        val owner = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = owner.get()
        try {
            host.preferences.edit().putString("locale", language).apply()
            host.reloadAppearance()
            host.menus.restorePreferences()
            settle()
            host.menus.settings()
            settle()
            block(host)
        } finally {
            ShadowDialog.getLatestDialog()?.dismiss()
            owner.pause().stop().destroy()
        }
    }

    private fun search(): EditText = measured().walk().filterIsInstance<EditText>().single { it.isShown }

    private fun open(host: MainActivity, target: WritingSetting, query: String = host.str(target.key)): View {
        search().setText(query)
        settle()
        val label = host.str(target.key) + ", " + host.str(target.editor.title)
        val entry = measured().walk().singleOrNull { it.isShown && it.contentDescription == label }
        assertNotNull("Missing result: $label", entry)
        assertTrue(entry!!.performClick())
        settle()
        val root = measured()
        val hit = root.walk().singleOrNull { it.isShown && it.tag == target.key }
        assertNotNull("Missing control: $target", hit)
        val bounds = Rect(0, 0, hit!!.width, hit.height)
        root.offsetDescendantRectToMyCoords(hit, bounds)
        assertTrue("$target offscreen: $bounds in ${root.width} x ${root.height}",
            bounds.intersects(0, 0, root.width, root.height))
        assertTrue(hit.background != null || hit.foreground != null)
        return hit
    }

    @Suppress("DEPRECATION")
    @Test fun searchTargetsEveryChildWithoutChangingTheCurrentToolAndBackRestoresTheQuery() =
        withSettings(360, 725, "zh-Hans") { host ->
            val tool = host.board.tool
            val revision = host.board.revision
            val original = host.board.writingOptions
            val eraser = host.menus.eraserModeKey
            val script = host.board.smartScriptSettings
            for ((index, target) in WritingSetting.entries.withIndex()) {
                val query = host.str(target.key)
                open(host, target)
                when (target) {
                    WritingSetting.SENSITIVITY -> shot("phone-search-pressure")
                    WritingSetting.WASH_COLOR -> shot("phone-search-wash-color")
                    WritingSetting.LASSO_ERASE -> shot("phone-search-lasso-erase")
                    else -> Unit
                }
                if (index % 2 == 0) dialog().onBackPressed() else {
                    assertTrue(measured().walk().first { it.isClickable &&
                        it.contentDescription == host.str("dialogs.common.back") }.performClick())
                }
                settle()
                assertEquals(query, search().text.toString())
                assertEquals(tool, host.board.tool)
                assertEquals(revision, host.board.revision)
                assertEquals(original, host.board.writingOptions)
                assertEquals(eraser, host.menus.eraserModeKey)
                assertEquals(script, host.board.smartScriptSettings)
            }
        }

    @Suppress("DEPRECATION")
    @Test fun tabletDirectResultUpdatesRealPreferencesAndReturnsToTheSameSearchPosition() =
        withSettings(1040, 725, "en-US") { host ->
            val target = WritingSetting.ALIGN_LINES
            val before = host.board.smartScriptSettings.alignLines
            search().setText("Ｓｍａｒｔ  Script")
            settle()
            assertTrue(measured().walk().any { it.isClickable &&
                it.contentDescription == host.str(target.key) + ", " + host.str(target.editor.title) })
            shot("tablet-search-script-results")
            val query = "Ｗｒｉｔｉｎｇ"
            search().setText(query)
            settle()
            val root = measured()
            val row = root.walk().first { it.isShown && it.contentDescription ==
                host.str(target.key) + ", " + host.str(target.editor.title) }
            val rail = generateSequence(row.parent) { it.parent }.filterIsInstance<ScrollView>().first()
            rail.scrollTo(0, (row.top - 90).coerceAtLeast(120))
            val offset = rail.scrollY
            assertTrue("The test needs a scrolled result list", offset > 0)
            assertTrue(row.performClick())
            settle()
            val field = measured().walk().first { it.tag == target.key }.walk().filterIsInstance<Switch>().single()
            assertTrue(field.performClick())
            assertEquals(!before, host.board.smartScriptSettings.alignLines)
            shot("tablet-search-script-toggle")
            dialog().onBackPressed()
            settle()
            assertEquals(query, search().text.toString())
            val restored = measured().walk().first { it.contentDescription == row.contentDescription && it.isClickable }
            val parent = generateSequence(restored.parent) { it.parent }.filterIsInstance<ScrollView>().first()
            assertEquals(offset, parent.scrollY)
            host.menus.restorePreferences()
            assertEquals(!before, host.board.smartScriptSettings.alignLines)
            open(host, WritingSetting.MAXIMUM)
            shot("tablet-search-pressure")
        }

    @Test fun shortLandscapeFindsTheLocalizedSliderInADeepSheet() =
        withSettings(640, 320, "zh-Hans") { host ->
            val control = open(host, WritingSetting.LINE_SPACING, "行间距")
            assertTrue(control.walk().any { it.isShown && it is android.widget.SeekBar })
            shot("short-search-line-spacing")
        }
}
