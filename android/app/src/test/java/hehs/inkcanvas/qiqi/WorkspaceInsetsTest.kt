package hehs.inkcanvas.qiqi

import android.app.Activity
import android.graphics.Insets
import android.graphics.Rect
import android.view.DisplayCutout
import android.view.RoundedCorner
import android.view.View
import android.view.WindowInsets
import android.widget.FrameLayout
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class WorkspaceInsetsTest {
    @Test fun keyboardDoesNotResizeTheDrawingViewport() {
        val insets = WindowInsets.Builder()
            .setInsets(WindowInsets.Type.statusBars(), Insets.of(0, 28, 0, 0))
            .setInsets(WindowInsets.Type.navigationBars(), Insets.of(0, 0, 0, 22))
            .setInsets(WindowInsets.Type.mandatorySystemGestures(), Insets.of(4, 0, 4, 24))
            .setInsets(WindowInsets.Type.ime(), Insets.of(0, 0, 0, 300))
            .build()
        assertEquals(SafeEdges(4, 28, 4, 24), insets.workspaceEdges())
    }

    @Suppress("DEPRECATION")
    @Config(sdk = [29])
    @Test fun android10KeepsStatusAndSideInsetsAfterDecorConsumesStableInsets() {
        val raw = WindowInsets.Builder()
            .setSystemWindowInsets(Insets.of(0, 48, 32, 620))
            .setStableInsets(Insets.NONE)
            .setMandatorySystemGestureInsets(Insets.of(0, 0, 0, 22))
            .setDisplayCutout(DisplayCutout(Insets.of(60, 0, 0, 0), Rect(0, 120, 60, 230), null, null, null))
            .build()
        assertEquals(SafeEdges(60, 48, 32, 22), raw.workspaceEdges())
        val window = Rect(0, 0, 1440, 1000)
        val insetContent = Rect(60, 24, 1440, 978)
        assertEquals(SafeEdges(0, 24, 32, 0), toolbarGestureMargins(window, insetContent, raw.workspaceEdges()))
    }

    @Test fun statusBarFallbackUsesThePaneOriginAndIgnoresKeyboardHeight() {
        val visible = Rect(12, 48, 702, 640)
        assertEquals(SafeEdges(12, 48, 18, 0), legacyVisibleEdges(Rect(0, 0, 720, 1280), visible))
        assertEquals(SafeEdges(), legacyVisibleEdges(Rect(12, 48, 702, 1280), visible))
        assertEquals(SafeEdges(0, 18, 0, 0), legacyVisibleEdges(Rect(100, 30, 560, 900), visible))
        assertEquals(SafeEdges(), legacyVisibleEdges(Rect(720, 0, 1280, 720), visible))
        assertEquals(SafeEdges(), legacyVisibleEdges(Rect(0, 0, 720, 1280), Rect()))
    }

    @Suppress("DEPRECATION")
    @Config(sdk = [29])
    @Test fun cameraHeaderAvoidsTheStatusBarOnItsFirstLayout() {
        val controller = Robolectric.buildActivity(Activity::class.java).setup()
        try {
            val host = controller.get()
            val frame = Rect(0, 48, 720, 1280)
            val root = object : FrameLayout(host) {
                override fun getWindowVisibleDisplayFrame(outRect: Rect) { outRect.set(frame) }
            }
            val header = View(host)
            root.addView(header, 96, 104)
            val insets = WorkspaceInsetsController(host, root)
            root.dispatchApplyWindowInsets(WindowInsets.Builder().setStableInsets(Insets.of(0, 48, 0, 0)).build())
            assertEquals(48, root.paddingTop)
            fun layout() {
                root.measure(View.MeasureSpec.makeMeasureSpec(720, View.MeasureSpec.EXACTLY),
                    View.MeasureSpec.makeMeasureSpec(1280, View.MeasureSpec.EXACTLY))
                root.layout(0, 0, 720, 1280)
            }
            layout()
            assertEquals(48, header.top)
            root.dispatchApplyWindowInsets(WindowInsets.Builder().build())
            layout()
            assertEquals(48, header.top)
            frame.set(0, 0, 720, 600)
            insets.fit()
            layout()
            assertEquals(0, header.top)
            assertEquals(0, root.paddingBottom)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun curvedSidesAndTopCutoutStayClearWhenBarsAreHidden() {
        val cutout = DisplayCutout.Builder()
            .setSafeInsets(Insets.of(0, 62, 0, 0))
            .setBoundingRectTop(Rect(184, 0, 288, 62))
            .setWaterfallInsets(Insets.of(15, 0, 19, 5))
            .build()
        val hidden = WindowInsets.Builder().setDisplayCutout(cutout)
            .setInsets(WindowInsets.Type.systemBars(), Insets.NONE)
            .setInsets(WindowInsets.Type.mandatorySystemGestures(), Insets.of(4, 0, 4, 24))
            .build()
        assertEquals(SafeEdges(15, 62, 19, 24), hidden.workspaceEdges())
    }

    @Test fun roundedDisplayCornersKeepChromeInsideTheVisibleDisplay() {
        val topLeft = RoundedCorner.POSITION_TOP_LEFT
        val builder = WindowInsets.Builder()
        try {
            val insets = builder.setRoundedCorner(topLeft, RoundedCorner(topLeft, 68, 68, 68)).build()
            assertEquals(SafeEdges(20, 20, 0, 0), insets.workspaceEdges())
        } finally {
            builder.setRoundedCorner(topLeft, null)
        }
    }

    @Test fun equalFoldPanesUseTheReadingDirectionAndExcludeObscuredPixels() {
        val hinge = WorkspaceFold(Rect(584, 0, 616, 900), vertical = true)
        val edges = SafeEdges(8, 24, 8, 28)
        assertEquals(Rect(8, 24, 584, 872), workspaceRegion(1200, 900, edges, listOf(hinge), rtl = false))
        assertEquals(Rect(616, 24, 1192, 872), workspaceRegion(1200, 900, edges, listOf(hinge), rtl = true))
        assertEquals(Rect(8, 24, 1192, 872), workspaceRegion(1200, 900, edges, emptyList(), rtl = false))
    }

    @Test fun zeroThicknessTabletopFoldStillSplitsTheUsableWindow() {
        val hinge = WorkspaceFold(Rect(0, 360, 900, 360), vertical = false)
        assertEquals(Rect(0, 360, 900, 976), workspaceRegion(900, 1000, SafeEdges(top = 24, bottom = 24),
            listOf(hinge), rtl = false))
    }
}
