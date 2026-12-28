package hehs.inkcanvas.qiqi

import android.graphics.Insets
import android.graphics.Rect
import android.view.RoundedCorner
import android.view.WindowInsets
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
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
