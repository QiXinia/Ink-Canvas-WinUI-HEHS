package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.Looper
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import hehs.inkcanvas.qiqi.board.Affine
import hehs.inkcanvas.qiqi.board.BoardFile
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.Deck
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import java.io.File
import java.time.Duration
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
@Config(sdk = [35], qualifiers = "w960dp-h640dp-land-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class SelectionFloatingBarUiTest {
    private fun View.descendants(): Sequence<View> = sequence {
        yield(this@descendants)
        if (this@descendants is ViewGroup) for (i in 0 until childCount) yieldAll(getChildAt(i).descendants())
    }

    @Test fun toolbarFollowsRealSelectionAndClosesItsPanelsBeforeLeavingTheSelection() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        val board = host.board
        val root = host.chrome.parent as View
        fun layOut() {
            repeat(2) {
                root.measure(View.MeasureSpec.makeMeasureSpec(960, View.MeasureSpec.EXACTLY),
                    View.MeasureSpec.makeMeasureSpec(640, View.MeasureSpec.EXACTLY))
                root.layout(0, 0, 960, 640)
                shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(90))
            }
        }
        fun toolbarAction(key: String) = host.chrome.descendants().firstOrNull {
            it.isShown && it.isClickable && it.contentDescription == host.str(key)
        }
        fun toolbarBounds(): Box {
            val bar = requireNotNull(toolbarAction("controls.selectionPalette.multiSelect")).parent as View
            return Box(bar.x, bar.y, bar.x + bar.width, bar.y + bar.height)
        }
        fun capture(name: String) {
            val folder = System.getProperty("ink.evidence")?.let(::File) ?: return
            check(folder.isDirectory || folder.mkdirs())
            val bitmap = Bitmap.createBitmap(root.width, root.height, Bitmap.Config.ARGB_8888)
            try {
                root.draw(Canvas(bitmap))
                File(folder, "$name.png").outputStream().use { check(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)) }
            } finally { bitmap.recycle() }
        }
        fun input(type: Int, point: Vec) {
            val motion = MotionEvent.obtain(0L, if (type == MotionEvent.ACTION_DOWN) 0L else 16L, type, point.x, point.y, 0)
            try { assertTrue(board.onTouchEvent(motion)) } finally { motion.recycle() }
        }
        try {
            val selected = Stroke(listOf(Sample(Vec(110f, 210f), width = 4f), Sample(Vec(260f, 290f), width = 4f)), InkStyle())
            val neighbor = Stroke(listOf(Sample(Vec(320f, 100f), width = 4f), Sample(Vec(475f, 140f), width = 4f)), InkStyle(), order = 1L)
            board.editor.load(BoardFile(Deck(listOf(BoardPage(listOf(selected, neighbor), viewport = Vec(960f, 640f))))))
            board.tool = InkTool.SELECT
            board.editor.selectRegion(full = false) { it.id == selected.id }
            layOut()
            val initial = toolbarBounds()
            capture("tablet-selection-original")
            for (key in listOf("controls.selectionToolbar.style", "controls.selectionToolbar.transform",
                "controls.selectionToolbar.layers", "controls.selectionToolbar.more", "dialogs.common.delete")) {
                val action = requireNotNull(toolbarAction(key)) { key }
                assertTrue(action.width >= 48 && action.height >= 48)
                assertEquals(host.str(key), action.tooltipText)
            }

            board.editor.transformSelection(Affine.translate(Vec(250f, 140f)))
            board.rotateSelection(22f)
            layOut()
            val moved = toolbarBounds()
            assertNotEquals(initial, moved)
            val handles = requireNotNull(board.selectionToolRegion).handles
            assertTrue(handles.none { moved.intersects(Box.at(it).inflated(14f)) })
            capture("tablet-selection-rotated")

            assertTrue(requireNotNull(toolbarAction("controls.selectionToolbar.transform")).performClick())
            assertTrue(ShadowDialog.getLatestDialog().isShowing)
            host.back()
            assertFalse(ShadowDialog.getLatestDialog().isShowing)
            assertEquals(setOf(selected.id), board.editor.selection)

            val center = requireNotNull(board.selectionToolRegion).bounds.center
            input(MotionEvent.ACTION_DOWN, center)
            layOut()
            assertNull(toolbarAction("controls.selectionPalette.multiSelect"))
            input(MotionEvent.ACTION_CANCEL, center)
            layOut()
            assertNotNull(toolbarAction("controls.selectionPalette.multiSelect"))
        } finally {
            ShadowDialog.getLatestDialog()?.dismiss()
            controller.pause().stop().destroy()
        }
    }
}
