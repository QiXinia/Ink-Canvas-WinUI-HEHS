package hehs.inkcanvas.qiqi

import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.SmartScriptMode
import hehs.inkcanvas.qiqi.board.SmartScriptStyle
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import java.util.concurrent.TimeUnit
import hehs.inkcanvas.qiqi.board.HandwritingSpacing
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w360dp-h780dp-port-mdpi")
class SmartScriptStyleUiTest {
    @Test fun globalStylePersistsAndSelectionStyleOnlyEditsTheSelectedInk() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            assertEquals(SmartScriptStyle.NATURAL, host.board.smartScriptSettings.style)
            host.menus.smartScript()
            var controls = controls(host)
            assertTrue(controls.getValue(SmartScriptStyle.NATURAL).isSelected)
            assertTrue(controls.getValue(SmartScriptStyle.SOFT_BRUSH).performClick())
            assertTrue(controls.getValue(SmartScriptStyle.SOFT_BRUSH).isSelected)
            assertEquals(SmartScriptMode.OFF, host.board.smartScriptSettings.mode)
            assertEquals(SmartScriptStyle.SOFT_BRUSH.name, host.preferences.getString("smartScriptStyle", null))
            ShadowDialog.getLatestDialog().dismiss()

            val samples = List(20) { i -> Sample(Vec(44f + i * 4f, 64f + i * .41f), width = 3f, time = i * 8L) }
            val ink = Stroke(samples, InkStyle())
            val other = ink.transformed(hehs.inkcanvas.qiqi.board.Affine.translate(Vec(120f, 0f))).copy(id = "style-other")
            host.board.commitInk(ink)
            host.board.commitInk(other)
            host.board.editor.selectRegion(full = true) { it.id == ink.id }
            host.menus.smartScript(selected = true)
            controls = controls(host)
            assertTrue(controls.values.none(View::isSelected))
            assertTrue(controls.getValue(SmartScriptStyle.ROUNDED).performClick())
            val selected = controls.getValue(SmartScriptStyle.ROUNDED)
            val looper = shadowOf(Looper.getMainLooper())
            repeat(100) {
                if (!selected.isSelected) {
                    looper.idleFor(10, TimeUnit.MILLISECONDS)
                    Thread.sleep(4)
                }
            }
            assertTrue(selected.isSelected)
            assertEquals(setOf(ink.id), host.board.editor.selection)
            assertNotEquals(samples, host.board.editor.page.elements.filterIsInstance<Stroke>().first().samples)
            assertEquals(other.samples, host.board.editor.page.elements.filterIsInstance<Stroke>().last().samples)
            assertEquals(SmartScriptStyle.SOFT_BRUSH, host.board.smartScriptSettings.style)

            host.board.smartScriptSettings = host.board.smartScriptSettings.copy(style = SmartScriptStyle.NATURAL)
            host.menus.restorePreferences()
            assertEquals(SmartScriptStyle.SOFT_BRUSH, host.board.smartScriptSettings.style)
        } finally {
            ShadowDialog.getLatestDialog()?.dismiss()
            controller.pause().stop().destroy()
        }
    }

    @Test fun selectionSpacingUsesRatiosAndKeepsTheOtherAxisAndCurrentPanel() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            val board = host.board
            repeat(2) { line ->
                repeat(3) { column ->
                    val samples = List(17) { index ->
                        val x = 46f + column * 84f + index * 2f
                        val y = 60f + line * 105f + (if (index <= 8) index else 16 - index) * 4f
                        Sample(Vec(x, y), width = 3f, time = index * 16L)
                    }
                    board.commitInk(Stroke(samples, InkStyle()))
                }
            }
            board.selectAll()
            val original = board.editor.page.elements
            val selection = board.editor.selection
            host.menus.smartScript(selected = true)
            val dialog = ShadowDialog.getLatestDialog()
            val root = requireNotNull(dialog.window).decorView
            fun button(key: String): View {
                val title = host.str("controls.selectionToolbar.$key")
                return root.descendants().first {
                    it.isClickable && it.contentDescription?.startsWith("$title · ") == true
                }
            }
            fun choose(key: String, expected: HandwritingSpacing) {
                val button = button(key)
                assertTrue(button.performClick())
                repeat(100) {
                    if (!button.isSelected) {
                        shadowOf(Looper.getMainLooper()).idleFor(10, TimeUnit.MILLISECONDS)
                        Thread.sleep(4)
                    }
                }
                assertTrue("$key marked selected", button.isSelected)
                assertTrue(dialog.isShowing)
                assertSame(dialog, ShadowDialog.getLatestDialog())
                assertEquals(expected, board.handwritingSpacing())
                assertEquals(selection, board.editor.selection)
            }
            for ((key, ratio) in mapOf("charTighter" to 85, "charStandard" to 100, "charWider" to 120,
                "lineTighter" to 88, "lineStandard" to 100, "lineWider" to 118)) {
                val control = button(key)
                val texts = control.descendants().filterIsInstance<TextView>().map { it.text.toString() }.toList()
                assertTrue(texts.first().contains(ratio.toString()))
                assertEquals(host.str("controls.selectionToolbar.$key"), texts.last())
                assertEquals(ratio == 100, control.isSelected)
            }
            choose("charWider", HandwritingSpacing(characters = 1.20f))
            assertFalse(button("charStandard").isSelected)
            choose("lineWider", HandwritingSpacing(1.20f, 1.18f))
            assertTrue(button("charWider").isSelected)
            choose("charStandard", HandwritingSpacing(lines = 1.18f))
            choose("lineStandard", HandwritingSpacing.STANDARD)
            assertEquals(original, board.editor.page.elements)
        } finally {
            ShadowDialog.getLatestDialog()?.dismiss()
            controller.pause().stop().destroy()
        }
    }

    private fun controls(host: MainActivity): Map<SmartScriptStyle, View> {
        val root = requireNotNull(ShadowDialog.getLatestDialog().window).decorView
        return SmartScriptStyle.entries.associateWith { style ->
            requireNotNull(root.descendants().firstOrNull { it.contentDescription == host.str(style.label) && it.isClickable })
        }
    }

    private fun View.descendants(): Sequence<View> = sequence {
        yield(this@descendants)
        if (this@descendants is ViewGroup) for (i in 0 until childCount) yieldAll(getChildAt(i).descendants())
    }
}
