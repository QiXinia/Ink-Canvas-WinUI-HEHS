package hehs.inkcanvas.qiqi

import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import hehs.inkcanvas.qiqi.board.AdvancedSelectionMode
import hehs.inkcanvas.qiqi.board.BoardFile
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.Deck
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.plugins.NativePluginRuntime
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.shadows.ShadowDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [29, 35], qualifiers = "w960dp-h640dp-land-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class AdvancedSelectionUiTest {
    private fun View.descendants(): Sequence<View> = sequence {
        yield(this@descendants)
        if (this@descendants is ViewGroup) for (i in 0 until childCount) yieldAll(getChildAt(i).descendants())
    }

    @Test fun previewKeepsInkAndExportIntactAndAppliesOneUndoableEdit() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        val board = activity.board
        val stroke = Stroke(listOf(Sample(Vec(62f, 75f), .32f, 4f, 10L, hasPressure = true),
            Sample(Vec(113f, 105f), .64f, 7f, 40L, hasPressure = true)), InkStyle(width = 6f))
        fun point(world: Vec, action: Int) {
            val screen = board.worldToScreen(world)
            val e = MotionEvent.obtain(15L, if (action == MotionEvent.ACTION_DOWN) 15L else 30L, action, screen.x, screen.y, 0)
            try { assertTrue(board.onTouchEvent(e)) } finally { e.recycle() }
        }
        try {
            val size = View.MeasureSpec.makeMeasureSpec(400, View.MeasureSpec.EXACTLY)
            board.measure(size, size)
            board.layout(0, 0, 400, 400)
            board.editor.load(BoardFile(Deck(listOf(BoardPage(listOf(stroke), viewport = Vec(400f, 400f))))))
            board.selectAll()
            assertTrue(activity.features.nativePlugins.available(NativePluginRuntime.SHAPE_EXPANSION, NativePluginRuntime.SELECTION_TRANSFORMS))
            activity.menus.selectionTransform(widthEditable = false, back = null)
            val rotation = requireNotNull(ShadowDialog.getLatestDialog().window).decorView.descendants().first {
                it.isClickable && it.contentDescription == activity.str("controls.selectionToolbar.advancedRotate")
            }
            assertTrue(rotation.performClick())
            val session = requireNotNull(board.advancedSelection)
            assertEquals(AdvancedSelectionMode.ROTATE, session.transform.mode)
            val pivot = Vec(151f, 174f)
            point(pivot, MotionEvent.ACTION_DOWN)
            point(pivot, MotionEvent.ACTION_UP)
            val reference = requireNotNull(session.transform.first)
            assertTrue(reference.distance(pivot) < .01f)
            session.setAngle(90f)
            board.refreshAdvancedSelection()
            assertTrue(session.canApply)
            assertFalse(board.canUndo)
            assertEquals(stroke, board.snapshot().document.page.elements.single())
            val expected = session.transform.matrix
            activity.menus.applyAdvancedSelection()
            assertNull(board.advancedSelection)
            val transformed = board.editor.page.elements.single() as Stroke
            assertEquals(stroke.id, transformed.id)
            for ((before, after) in stroke.samples.zip(transformed.samples)) {
                assertTrue(expected(before.pos).distance(after.pos) < .01f)
                assertEquals(before.width, after.width, 0f)
                assertEquals(before.pressure, after.pressure, 0f)
                assertEquals(before.time, after.time)
                assertEquals(before.hasPressure, after.hasPressure)
            }
            board.undo()
            assertFalse(board.canUndo)
            assertEquals(stroke, board.editor.page.elements.single())
            assertEquals(setOf(stroke.id), board.editor.selection)
            board.redo()
            assertEquals(transformed, board.editor.page.elements.single())
        } finally {
            ShadowDialog.getLatestDialog()?.dismiss()
            controller.pause().stop().destroy()
        }
    }

    @Test fun disablingTheExtensionCancelsItsPreviewAndKeepsOrdinarySelection() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        val board = activity.board
        val stroke = Stroke(listOf(Sample(Vec(50f, 60f), width = 3f), Sample(Vec(120f, 90f), width = 3f)), InkStyle())
        val runtime = activity.features.nativePlugins
        try {
            board.editor.load(BoardFile(Deck(listOf(BoardPage(listOf(stroke))))))
            board.selectAll()
            assertTrue(activity.menus.startAdvancedSelection(AdvancedSelectionMode.AXIS_REFLECTION))
            activity.menus.pluginDirectory()
            val name = activity.str("app.module.shapeExpansion")
            val directory = requireNotNull(ShadowDialog.getLatestDialog().window).decorView
            val row = directory.descendants().first { it.isClickable && it.contentDescription == name }
            assertTrue(row.descendants().filterIsInstance<TextView>().any { it.text.toString() == "\uF6B7" })
            assertTrue(runtime.setEnabled(NativePluginRuntime.SHAPE_EXPANSION, false))
            assertNull(board.advancedSelection)
            assertEquals(listOf(stroke), board.editor.page.elements)
            assertEquals(setOf(stroke.id), board.editor.selection)
            assertFalse(activity.menus.startAdvancedSelection(AdvancedSelectionMode.ROTATE))
            assertFalse(board.canUndo)
            board.rotateSelection(15f)
            assertTrue(board.canUndo)
            assertEquals(stroke.id, board.editor.page.elements.single().id)
        } finally {
            runtime.setEnabled(NativePluginRuntime.SHAPE_EXPANSION, true)
            ShadowDialog.getLatestDialog()?.dismiss()
            controller.pause().stop().destroy()
        }
    }
}
