package hehs.inkcanvas.qiqi

import android.app.Service
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Point
import android.graphics.Rect
import android.os.Looper
import android.view.MotionEvent
import hehs.inkcanvas.qiqi.board.InkBoard
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.shadows.ShadowSettings

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [29, 35], qualifiers = "w360dp-h720dp-port-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class ScreenInkTest {
    @Test fun dragRemainsInsideSafeRegionAfterRotationExpansionAndCollapse() {
        val dock = ScreenInkDock()
        val portrait = workspaceRegion(360, 720, SafeEdges(14, 54, 17, 28), emptyList(), false)
        val landscape = workspaceRegion(720, 360, SafeEdges(62, 17, 30, 27), emptyList(), false)
        dock.drag(portrait, 108, 58, 1500, -200)
        assertEquals(Point(235, 54), dock.place(portrait, 108, 58))
        assertEquals(Point(248, 17), dock.place(landscape, 442, 106))
        dock.drag(landscape, 442, 106, -900, 900)
        assertEquals(Point(14, 586), dock.place(portrait, 298, 106))
        assertEquals(Point(14, 634), dock.place(portrait, 108, 58))
    }

    @Test fun noGrantCannotStartOrRestartAnOverlay() {
        ShadowSettings.setCanDrawOverlays(false)
        val controller = Robolectric.buildService(ScreenInkService::class.java).create()
        try {
            val service = controller.get()
            assertEquals(Service.START_NOT_STICKY, service.onStartCommand(Intent(service, ScreenInkService::class.java), 0, 1))
            assertFalse(ScreenInkService.active)
            assertEquals(Service.START_NOT_STICKY, service.onStartCommand(null, 0, 2))
            assertFalse(ScreenInkService.active)
        } finally { controller.destroy() }
    }

    @Test fun foregroundPenIsIdempotentAndScreenOffDiscardsIt() {
        ShadowSettings.setCanDrawOverlays(true)
        val controller = Robolectric.buildService(ScreenInkService::class.java).create()
        try {
            val service = controller.get()
            val intent = Intent(service, ScreenInkService::class.java)
            assertEquals(Service.START_NOT_STICKY, service.onStartCommand(intent, 0, 1))
            assertTrue(ScreenInkService.active)
            assertEquals(Service.START_NOT_STICKY, service.onStartCommand(intent, 0, 2))
            assertTrue(ScreenInkService.active)
            assertTrue(shadowOf(service).lastForegroundNotificationId > 0)
            assertTrue(shadowOf(service).lastForegroundNotification.actions.isNotEmpty())
            service.sendBroadcast(Intent(Intent.ACTION_SCREEN_OFF))
            shadowOf(Looper.getMainLooper()).idle()
            assertFalse(ScreenInkService.active)
            assertTrue(shadowOf(service).isStoppedBySelf)
        } finally {
            controller.destroy()
            ShadowSettings.setCanDrawOverlays(false)
        }
    }

    @Test fun transparentCanvasLeavesTheHostUntouchedAndSupportsUndoClearAndRedo() {
        val context = RuntimeEnvironment.getApplication()
        val view = InkBoard(context)
        view.layout(0, 0, 360, 720)
        val output = Bitmap.createBitmap(360, 720, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(output)
        view.draw(canvas)
        assertEquals(255, Color.alpha(output.getPixel(300, 300)))
        val background = Color.rgb(18, 162, 151)
        fun snapshot() {
            output.eraseColor(background)
            view.draw(canvas)
            assertEquals(background, output.getPixel(300, 300))
        }
        view.useTransparentPaper()
        view.penWidth = 12f
        view.inkColor = Color.RED
        fun finger(action: Int, x: Float, time: Long) {
            val event = MotionEvent.obtain(10, time, action, x, 200f, 0)
            try { assertTrue(view.onTouchEvent(event)) } finally { event.recycle() }
        }
        snapshot()
        finger(MotionEvent.ACTION_DOWN, 30f, 10)
        for (i in 1..23) finger(MotionEvent.ACTION_MOVE, 30f + i * 10, 10L + i * 7)
        finger(MotionEvent.ACTION_UP, 270f, 200)
        snapshot()
        assertEquals(Color.RED, output.getPixel(150, 200))
        view.clearPage()
        snapshot()
        assertEquals(background, output.getPixel(150, 200))
        view.undo()
        snapshot()
        assertEquals(Color.RED, output.getPixel(150, 200))
        view.redo()
        snapshot()
        assertEquals(background, output.getPixel(150, 200))
        output.recycle()
    }
}
