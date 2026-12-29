package hehs.inkcanvas.qiqi

import android.graphics.Insets
import android.graphics.Rect
import android.view.View
import android.view.ViewGroup
import android.view.WindowInsets
import hehs.inkcanvas.qiqi.board.InkTool
import java.util.Locale
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class SelectionControlsTest {
    @Test fun modeButtonsSelectInPlaceAndExposeTheirNames() {
        val context = RuntimeEnvironment.getApplication()
        val ui = InkUi(context, InkStrings(context.assets, "en-US", Locale.US), false)
        val choices = mutableListOf<InkTool>()
        val controls = selectionModeControls(ui, "Rectangle selection", "Lasso selection", InkTool.SELECT) {
            choices.add(it)
        } as ViewGroup
        val rectangle = controls.getChildAt(0)
        val lasso = controls.getChildAt(1)
        assertEquals("Rectangle selection", rectangle.contentDescription)
        assertEquals("Lasso selection", lasso.contentDescription)
        assertTrue(rectangle.isSelected)
        assertTrue(lasso.performClick())
        assertEquals(listOf(InkTool.LASSO), choices)
        assertTrue(lasso.isSelected)
        assertFalse(rectangle.isSelected)
        assertTrue(rectangle.performClick())
        assertEquals(listOf(InkTool.LASSO, InkTool.SELECT), choices)
        assertTrue(rectangle.isSelected)
    }

    @Test fun compactCommandsShareOneRowWithFullTouchTargets() {
        val context = RuntimeEnvironment.getApplication()
        val ui = InkUi(context, InkStrings(context.assets, "en-US", Locale.US), false)
        val actions = listOf("Select all", "Move", "Duplicate", "Deselect", "Delete")
            .zip(listOf("SelectAll", "Move", "Copy", "Cancel", "Delete"))
            .map { (name, glyph) -> InkChoice(name, glyph) {} }
        val strip = selectionActionStrip(ui, actions)
        strip.measure(View.MeasureSpec.makeMeasureSpec(context.dp(280), View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED))
        strip.layout(0, 0, strip.measuredWidth, strip.measuredHeight)
        assertEquals(5, strip.childCount)
        assertEquals(0, strip.getChildAt(4).top)
        for (index in 0 until strip.childCount) {
            val button = strip.getChildAt(index)
            assertTrue(button.width >= context.dp(48) && button.height >= context.dp(48))
            assertTrue(button.left >= 0 && button.right <= strip.width)
            assertTrue(button.isClickable)
        }
    }

    @Test fun gestureMarginsRespectPositionOfFoldPanesAndKeepWritingControlsWithinTheBudget() {
        val window = Rect(0, 0, 1440, 1000)
        val hinge = listOf(WorkspaceFold(Rect(705, 0, 735, 1000), vertical = true))
        val safeEdges = SafeEdges(18, 34, 18, 29)
        val gestures = SafeEdges(50, 15, 50, 42)
        val left = workspaceRegion(window.width(), window.height(), safeEdges, hinge, rtl = false)
        val right = workspaceRegion(window.width(), window.height(), safeEdges, hinge, rtl = true)
        assertEquals(SafeEdges(32, 0, 0, 13), toolbarGestureMargins(window, left, gestures))
        assertEquals(SafeEdges(0, 0, 32, 13), toolbarGestureMargins(window, right, gestures))
        val insetWindow = Rect(110, 200, 1130, 920)
        val inside = Rect(125, 220, 1120, 909)
        assertEquals(SafeEdges(35, 0, 40, 31), toolbarGestureMargins(insetWindow, inside, gestures))
        assertEquals(SafeEdges(), toolbarGestureMargins(insetWindow, Rect(0, 0, 1200, 960), SafeEdges()))

        val base = BoardLayout.forSize(650, 480)
        assertEquals(WritingHeaderSlots(2, true), base.compactWritingSlots(showShape = true))
        val tightened = base.copy(width = 610)
        assertEquals(WritingHeaderSlots(1, true), tightened.compactWritingSlots(showShape = true))
        val narrow = base.copy(width = 580)
        assertEquals(WritingHeaderSlots(0, true), narrow.compactWritingSlots(showShape = true))
        for (layout in listOf(base, tightened, narrow)) {
            val slots = layout.compactWritingSlots(showShape = true)
            val buttons = 7 + slots.swatches + if (slots.pageTurns) 2 else 0
            assertTrue(buttons * MobileSizing.TOOL + 66 + 15 + 2 * (layout.margin + MobileSizing.RAIL_PADDING) <= layout.width)
        }
    }

    @Test fun cutoutAndGestureBandsReserveOnlyTheUncoveredPartForTheToolbar() {
        val windowInsets = WindowInsets.Builder()
            .setInsets(WindowInsets.Type.displayCutout(), Insets.of(71, 22, 0, 0))
            .setInsets(WindowInsets.Type.navigationBars(), Insets.of(0, 0, 0, 32))
            .setInsets(WindowInsets.Type.mandatorySystemGestures(), Insets.of(0, 0, 0, 34))
            .setInsets(WindowInsets.Type.systemGestures(), Insets.of(52, 0, 52, 48))
            .build()
        val root = Rect(0, 0, 1200, 800)
        val pane = workspaceRegion(root.width(), root.height(), windowInsets.workspaceEdges(), emptyList(), rtl = false)
        assertEquals(Rect(71, 22, 1200, 766), pane)
        assertEquals(SafeEdges(0, 0, 52, 14), toolbarGestureMargins(root, pane, windowInsets.workspaceGestureEdges()))
    }
}
