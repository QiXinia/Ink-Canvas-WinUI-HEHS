package hehs.inkcanvas.qiqi

import android.content.Context
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.widget.Switch
import hehs.inkcanvas.qiqi.board.InkTool
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w360dp-h740dp-port-mdpi")
class WritingToolsParityTest {
    @Test fun writingSettingsOpenDedicatedEditorsWithoutChangingTheActiveTool() {
        val activity = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = activity.get()
        try {
            host.board.tool = InkTool.LASSO
            host.menus.settings()
            tap(host.str("settings.nav.writing"))
            assertTrue(host.board.usePenTilt)
            val toggle = views().filterIsInstance<Switch>().single { it.text == host.str("settings.writing.penTilt.title") }
            assertTrue(toggle.performClick())
            assertFalse(host.board.usePenTilt)
            assertTrue(host.board.useHardwarePressure)
            assertFalse(host.preferences.getBoolean("usePenTilt", true))

            tap(host.str("controls.boardPenPalette.highlighter"))
            assertTrue(views().any { it.contentDescription == host.str("controls.boardPenPalette.highlighterOpacity") })
            assertEquals(InkTool.LASSO, host.board.tool)
            tap(host.str("dialogs.common.back"))

            val wash = views().single { it.isClickable && it.contentDescription == host.str("settings.writing.section.inkWash") }
            assertTrue(wash.descendants().any { it is InkStrokeIcon })
            tap(host.str("settings.writing.section.inkWash"))
            assertTrue(views().any { it.contentDescription == host.str("settings.writing.inkWashDryness.title") })
            assertEquals(InkTool.LASSO, host.board.tool)
            tap(host.str("dialogs.common.back"))

            tap(host.str("board.toolbar.eraser"))
            val presets = views().filter { it.isClickable && it.contentDescription?.endsWith(" dp") == true }.toList()
            assertEquals(5, presets.size)
            assertTrue(presets.all { it.minimumHeight >= host.dp(48) })
            assertTrue(presets[3].performClick())
            assertTrue(presets[3].isSelected)
            assertEquals(112.5f, host.board.eraserWidth, 0f)
            assertEquals(InkTool.LASSO, host.board.tool)
            tap(host.str("dialogs.common.back"))
            assertEquals(112.5f, host.preferences.getFloat("eraser", 0f), 0f)
        } finally {
            ShadowDialog.getLatestDialog()?.dismiss()
            activity.pause().stop().destroy()
        }
    }

    @Test fun speedOptionIsSharedBySettingsAndAreaEraserAndKeepsTheStoredDiameter() {
        val activity = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = activity.get()
        try {
            val label = host.str("settings.writing.speedEraser.title")
            fun toggle() = views().filterIsInstance<Switch>().single { it.text == label }
            host.board.eraseWholeStroke = false
            host.board.eraserWidth = 112.5f
            host.menus.settings()
            tap(host.str("settings.nav.writing"))
            assertFalse(toggle().isChecked)
            assertTrue(toggle().performClick())
            assertTrue(host.board.speedEraser)
            assertTrue(host.preferences.getBoolean("speedEraser", false))
            host.board.speedEraser = false
            host.menus.restorePreferences()
            assertTrue(host.board.speedEraser)
            host.menus.eraser()
            assertTrue(toggle().isChecked)
            assertTrue(toggle().performClick())
            assertFalse(host.board.speedEraser)
            assertEquals(112.5f, host.board.eraserWidth, 0f)
            host.board.eraseWholeStroke = true
            host.menus.eraser()
            assertFalse(views().filterIsInstance<Switch>().any { it.text == label })
        } finally {
            ShadowDialog.getLatestDialog()?.dismiss()
            activity.pause().stop().destroy()
        }
    }

    @Test fun readerKeepsItsLegacyDiameterAndRetainsFractionalPresets() {
        val context = RuntimeEnvironment.getApplication()
        val prefs = context.getSharedPreferences("reader-ink-tools", Context.MODE_PRIVATE)
        prefs.edit().clear().putInt("eraser-dp", 44).apply()
        val tools = PageInkTools(context)
        assertEquals(44f, tools.eraserWidth, 0f)
        tools.eraserWidth = 112.5f
        tools.save()
        assertEquals(112.5f, PageInkTools(context).eraserWidth, 0f)
        tools.eraserWidth = 162f
        tools.save()
        assertEquals(162f, PageInkTools(context).eraserWidth, 0f)
    }

    @Test fun lassoEraserRemembersItsOwnModeAndLeavesTheOrdinaryAndReaderPreferencesSeparate() {
        val activity = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = activity.get()
        try {
            assertFalse(host.board.eraseLasso)
            host.board.eraseWholeStroke = false
            val reader = PageInkTools(host).apply { wholeStroke = true; save() }
            host.menus.eraser()
            val lasso = views().first { it.contentDescription == host.str("controls.eraserPalette.lasso") }
            assertTrue(lasso.descendants().any { it is SelectionOutline })
            tap(host.str("controls.eraserPalette.lasso"))
            assertTrue(host.board.eraseLasso)
            assertFalse(host.board.eraseWholeStroke)
            assertTrue(host.preferences.getBoolean("lassoErase", false))
            assertFalse(host.preferences.getBoolean("whole", true))
            assertEquals(reader.wholeStroke, PageInkTools(host).wholeStroke)

            host.board.eraseLasso = false
            host.menus.restorePreferences()
            assertTrue(host.board.eraseLasso)
            host.menus.eraser()
            assertTrue(views().any { it.isSelected && it.contentDescription == host.str("controls.eraserPalette.lasso") })
            assertFalse(views().any { it.contentDescription?.endsWith(" dp") == true })
            tap(host.str("controls.eraserPalette.wholeStroke"))
            assertFalse(host.board.eraseLasso)
            assertTrue(host.board.eraseWholeStroke)
            assertFalse(host.preferences.getBoolean("lassoErase", true))
            assertTrue(host.preferences.getBoolean("whole", false))
            assertEquals(reader.wholeStroke, PageInkTools(host).wholeStroke)
        } finally {
            ShadowDialog.getLatestDialog()?.dismiss()
            activity.pause().stop().destroy()
        }
    }

    private fun tap(caption: String) {
        assertTrue(requireNotNull(views().firstOrNull { it.isClickable && it.contentDescription == caption }) { caption }.performClick())
        shadowOf(Looper.getMainLooper()).idle()
    }

    private fun views() = requireNotNull(ShadowDialog.getLatestDialog().window).decorView.descendants()

    private fun View.descendants(): Sequence<View> = sequence {
        yield(this@descendants)
        if (this@descendants is ViewGroup) for (index in 0 until childCount) yieldAll(getChildAt(index).descendants())
    }
}
