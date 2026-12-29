package hehs.inkcanvas.qiqi

import android.net.Uri
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import org.junit.Rule
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.junit.rules.TemporaryFolder
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowDialog

@RunWith(RobolectricTestRunner::class)
class BoardSelectionMenuUiTest {
    @get:Rule val files = TemporaryFolder()

    @Test @Config(sdk = [35], qualifiers = "w360dp-h780dp-port-mdpi")
    fun phoneMenuFeedsTransformLayersColorAndImageFromCompactActions() = verify()

    @Test @Config(sdk = [35], qualifiers = "w960dp-h650dp-land-mdpi")
    fun tabletMenuFeedsTransformLayersColorAndImageFromCompactActions() = verify()

    @Test @Config(sdk = [35], qualifiers = "w360dp-h780dp-port-mdpi")
    fun pickerReturnCannotOverwriteAFileAfterTheSelectionWasRecreated() {
        val controller = Robolectric.buildActivity(SelectionSaveHost::class.java).setup()
        val host = controller.get()
        try {
            val board = host.board
            board.commitInk(Stroke(listOf(Sample(Vec(23f, 30f), width = 4f)), InkStyle()))
            board.selectAll()
            val original = board.editor.selection
            val version = board.revision
            host.menus.selectionMore(reorder = false, colors = null)
            val decor = requireNotNull(ShadowDialog.getLatestDialog().window).decorView
            val export = decor.descendants().first { it.contentDescription == host.str("controls.selectionToolbar.saveAsImage") && it.isClickable }
            assertTrue(export.performClick())
            assertNotNull(host.pickResult)
            board.deselect()
            board.selectAll()
            assertEquals(original, board.editor.selection)
            assertNotSame(original, board.editor.selection)
            assertEquals(version, board.revision)

            val destination = files.newFile("selected.png")
            val unchanged = byteArrayOf(41, 23, 99, 8)
            destination.writeBytes(unchanged)
            requireNotNull(host.pickResult).invoke(Uri.fromFile(destination))
            shadowOf(Looper.getMainLooper()).idle()
            assertArrayEquals(unchanged, destination.readBytes())
            assertEquals(host.str("modules.other.visualizer.export.boardChanged"), host.notices.last())
        } finally {
            ShadowDialog.getLatestDialog()?.dismiss()
            controller.pause().stop().destroy()
        }
    }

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
            val handwriting = requireNotNull(target("controls.selectionToolbar.smartScript"))
            val transform = requireNotNull(target("controls.selectionToolbar.transform"))
            val more = requireNotNull(target("controls.selectionToolbar.more"))
            assertSame(handwriting.parent, transform.parent)
            assertSame(handwriting.parent, more.parent)
            assertEquals(host.str("controls.selectionPalette.selectAll"), target("controls.selectionPalette.selectAll")?.tooltipText)
            assertEquals(host.str("controls.selectionToolbar.clone"), target("controls.selectionToolbar.clone")?.tooltipText)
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

internal class SelectionSaveHost : MainActivity() {
    var pickResult: ((Uri?) -> Unit)? = null
    val notices = mutableListOf<String>()

    override fun saveAs(name: String, mime: String, result: (Uri?) -> Unit) {
        assertEquals("image/png", mime)
        pickResult = result
    }

    override fun message(text: String) {
        notices += text
    }
}
