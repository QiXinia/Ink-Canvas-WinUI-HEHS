package hehs.inkcanvas.qiqi.lab

import android.graphics.Insets
import android.view.WindowInsets
import hehs.inkcanvas.qiqi.SafeEdges
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class LabWindowInsetsTest {
    @Test
    fun landscapeCutoutAndKeyboardUseTheirOwnInsetsWithoutAddingTheNavigationBarTwice() {
        val insets = WindowInsets.Builder()
            .setInsets(WindowInsets.Type.statusBars(), Insets.of(0, 28, 0, 0))
            .setInsets(WindowInsets.Type.navigationBars(), Insets.of(0, 0, 0, 22))
            .setInsets(WindowInsets.Type.mandatorySystemGestures(), Insets.of(4, 0, 8, 24))
            .setInsets(WindowInsets.Type.displayCutout(), Insets.of(52, 0, 0, 0))
        assertEquals(SafeEdges(52, 28, 8, 24), insets.build().labContentEdges())
        insets.setInsets(WindowInsets.Type.ime(), Insets.of(0, 0, 0, 280))
        assertEquals(SafeEdges(52, 28, 8, 280), insets.build().labContentEdges())
    }

}
