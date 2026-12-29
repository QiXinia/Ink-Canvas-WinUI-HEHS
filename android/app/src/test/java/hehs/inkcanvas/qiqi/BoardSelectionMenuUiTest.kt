package hehs.inkcanvas.qiqi

import android.os.Looper
import android.view.View
import android.view.ViewGroup
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowDialog

@RunWith(RobolectricTestRunner::class)
class BoardSelectionMenuUiTest {
    @Test @Config(sdk = [35], qualifiers = "w360dp-h780dp-port-mdpi")
    fun phoneMenuFeedsTransformLayersColorAndImageFromCompactActions() = verify()

    @Test @Config(sdk = [35], qualifiers = "w960dp-h650dp-land-mdpi")
    fun tabletMenuFeedsTransformLayersColorAndImageFromCompactActions() = verify()

    @Suppress("DEPRECATION")
    private fun verify() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        val board = host.board
        fun dialog() = requireNotNull(ShadowDialog.getLatestDialog()).also { assertTrue(it.isShowing) }
        fun action(title: String) = requireNotNull(dialog().window).decorView.descendants()
            .firstOrNull { it.isClickable && it.contentDescription?.toString() == title }
        fun target(key: String) = action(host.str(key))
        fun tap(key: String) {
            assertTrue(requireNotNull(target(key)) { key }.performClick())
            shadowOf(Looper.getMainLooper()).idle()
        }
        fun ink(x: Float) = Stroke(listOf(Sample(Vec(x, 70f), width = 3f), Sample(Vec(x + 30f, 112f), width = 3f)), InkStyle())
        try {
            val active = ink(20f)
            val extra = ink(100f)
            board.commitInk(active)
            board.commitInk(extra)
            board.editor.selectRegion(full = true) { it.id == active.id }
            val selected = board.editor.selection
            host.menus.selection()
            assertNotNull(target("controls.selectionToolbar.smartScript"))
            assertNull(target("controls.selectionToolbar.flipHorizontal"))
            assertNull(target("controls.selectionToolbar.sendToBack"))
            assertNull(target("controls.selectionToolbar.saveAsImage"))
            tap("controls.selectionPalette.lasso")
            assertEquals(InkTool.LASSO, board.tool)
            assertEquals(selected, board.editor.selection)
            tap("controls.selectionPalette.rectangle")
            assertEquals(InkTool.SELECT, board.tool)
            tap("controls.selectionToolbar.transform")
            assertNotNull(action(host.str("controls.selectionToolbar.angleFormat", "-45")))
            assertNotNull(action(host.str("controls.selectionToolbar.angleFormat", "+45")))
            tap("controls.selectionToolbar.flipHorizontal")
            tap("controls.selectionToolbar.flipVertical")
            assertEquals(selected, board.editor.selection)
            assertEquals(active.samples.map(Sample::width), board.exportStrokes().single().samples.map(Sample::width))
            assertEquals(extra.samples, board.editor.page.elements.filterIsInstance<Stroke>().last().samples)
            dialog().onBackPressed()
            tap("controls.selectionToolbar.more")
            assertNotNull(target("controls.selectionToolbar.saveAsImage"))
            tap("controls.selectionToolbar.layers")
            assertNotNull(target("controls.selectionToolbar.bringToFront"))
            tap("controls.selectionToolbar.bringToFront")
            assertEquals(active.id, board.editor.page.ordered.last().id)
            dialog().onBackPressed()
            tap("controls.colorPalette.editColors")
            dialog().onBackPressed()
            assertNotNull(target("controls.selectionToolbar.saveAsImage"))
            dialog().onBackPressed()
            assertNotNull(target("controls.selectionPalette.rectangle"))
            assertEquals(selected, board.editor.selection)
        } finally {
            ShadowDialog.getLatestDialog()?.dismiss()
            controller.pause().stop().destroy()
        }
    }

    private fun View.descendants(): Sequence<View> = sequence {
        yield(this@descendants)
        if (this@descendants is ViewGroup) for (i in 0 until childCount) yieldAll(getChildAt(i).descendants())
    }
}
