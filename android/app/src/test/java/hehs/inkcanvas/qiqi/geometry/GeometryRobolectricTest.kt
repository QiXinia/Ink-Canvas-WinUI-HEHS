package hehs.inkcanvas.qiqi.geometry

import android.graphics.Bitmap
import android.graphics.Canvas
import android.net.Uri
import android.os.Looper
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import hehs.inkcanvas.qiqi.*
import hehs.inkcanvas.qiqi.features.FeatureWindow
import java.io.File
import java.util.concurrent.TimeUnit
import kotlin.math.min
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
@Config(sdk = [35], qualifiers = "w390dp-h840dp-port-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class GeometryRobolectricTest {
    private class Host(val owner: MainActivity) : FeatureHost by owner {
        override var layout = BoardLayout.forSize(390, 840)
        val messages = mutableListOf<String>()
        var picks = 0
        override fun message(text: String) { messages += text }
        override fun pick(mimes: List<String>, result: (Uri?) -> Unit) {
            picks++
            result(null)
        }
    }

    private fun settle() = shadowOf(Looper.getMainLooper()).idleFor(50, TimeUnit.MILLISECONDS)
    private fun waitFor(check: () -> Boolean) {
        val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(10)
        while (System.nanoTime() < deadline) {
            settle()
            if (check()) return
            Thread.sleep(10)
        }
        fail("The plot was not ready")
    }

    private fun session(test: (Host, GeometryTools, FeatureWindow) -> Unit) {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        try {
            val activity = controller.get()
            activity.preferences.edit().putString("locale", "zh-Hans").commit()
            activity.reloadAppearance()
            settle()
            val host = Host(activity)
            host.board.newDocument()
            GeometryTools(host).use { tools ->
                tools.open()
                settle()
                test(host, tools, ShadowDialog.getLatestDialog() as FeatureWindow)
            }
        } finally { controller.pause().stop().destroy() }
    }

    private fun View.walk(): Sequence<View> = sequence {
        if (visibility != View.VISIBLE) return@sequence
        yield(this@walk)
        if (this@walk is ViewGroup) for (i in 0 until childCount) yieldAll(getChildAt(i).walk())
    }
    private fun View.button(text: String) = walk().first { it.contentDescription == text && it.isClickable }
    private fun View.tap(text: String) {
        val target = button(text)
        assertTrue("Disabled $text", target.isEnabled)
        assertTrue(target.performClick())
        settle()
    }

    private fun render(window: FeatureWindow, name: String): GeometrySurface {
        val p = window.panel
        val attrs = window.window!!.attributes
        p.measure(View.MeasureSpec.makeMeasureSpec(attrs.width, View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(attrs.height, View.MeasureSpec.EXACTLY))
        p.layout(0, 0, attrs.width, attrs.height)
        val stage = p.walk().filterIsInstance<GeometrySurface>().single()
        assertTrue(stage.height >= 130 && stage.width >= 230)
        val bitmap = Bitmap.createBitmap(p.width, p.height, Bitmap.Config.ARGB_8888)
        try {
            p.draw(Canvas(bitmap))
            System.getProperty("ink.evidence")?.let { root ->
                val folder = File(root)
                check(folder.isDirectory || folder.mkdirs())
                File(folder, "$name.png").outputStream().use {
                    check(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it))
                }
            }
        } finally { bitmap.recycle() }
        return stage
    }

    private fun GeometrySurface.send(action: Int, x: Double, y: Double) {
        val event = MotionEvent.obtain(0, 0, action, x.toFloat(), y.toFloat(), 0)
        try { assertTrue(onTouchEvent(event)) } finally { event.recycle() }
    }

    @Test fun phoneDragCancelUndoRotateAndReopenOnTablet() = session { host, tools, window ->
        val panel = window.panel
        val stage = render(window, "geometry-phone")
        panel.tap(host.str("app.construction.importGgb"))
        assertEquals(1, host.picks)
        val unit = min(stage.width, stage.height) * .75 / 5
        val x = stage.width / 2.0 - 2 * unit
        val y = stage.height / 2.0 + 1.5 * unit
        stage.send(MotionEvent.ACTION_DOWN, x, y)
        stage.send(MotionEvent.ACTION_MOVE, x + unit, y)
        stage.send(MotionEvent.ACTION_CANCEL, x + unit, y)
        assertFalse(panel.button(host.str("board.toolbar.undo")).isEnabled)
        stage.send(MotionEvent.ACTION_DOWN, x, y)
        stage.send(MotionEvent.ACTION_MOVE, x + unit, y)
        stage.send(MotionEvent.ACTION_UP, x + unit, y)
        panel.tap(host.str("board.toolbar.undo"))
        panel.tap(host.str("board.toolbar.redo"))
        host.layout = BoardLayout.forSize(800, 350)
        tools.layoutChanged()
        render(window, "geometry-landscape")
        host.layout = BoardLayout.forSize(1200, 820)
        tools.layoutChanged()
        render(window, "geometry-tablet")
        panel.tap(host.str("app.construction.insertBoard"))
        assertFalse(window.isShowing)
        val saved = GeometryInk.editable(host.board.editor)!!.construction!!
        assertEquals(-1.0, saved.scene.points.getValue("A").x, .01)
        assertEquals(.5, saved.scene.points.getValue("M").x, .01)
        tools.open()
        settle()
        val reopened = ShadowDialog.getLatestDialog() as FeatureWindow
        assertTrue(reopened.panel.button(host.str("modules.geometry.plotWindow.updateSelectedShape")).isEnabled)
    }

    @Test fun nativeFormulaEditAndSelectionReplacement() = session { host, tools, window ->
        val panel = window.panel
        panel.tap(host.str("app.menu.formulaPlot"))
        val insert = host.str("app.construction.insertBoard")
        waitFor { panel.button(insert).isEnabled }
        render(window, "plot-phone")
        panel.tap(host.str("modules.geometry.plotWindow.formula"))
        val sheet = ShadowDialog.getLatestDialog().window!!.decorView
        val input = sheet.walk().filterIsInstance<EditText>().first()
        input.setText("x²+y²=25")
        sheet.tap(host.str("controls.selectionToolbar.apply"))
        waitFor { panel.button(insert).isEnabled }
        host.layout = BoardLayout.forSize(1152, 760)
        tools.layoutChanged()
        render(window, "plot-tablet")
        panel.tap(insert)
        assertEquals("x²+y²=25", GeometryInk.editable(host.board.editor)!!.plot!!.formula)
        tools.open()
        settle()
        val next = ShadowDialog.getLatestDialog() as FeatureWindow
        val apply = host.str("modules.geometry.plotWindow.updateSelectedShape")
        waitFor { next.panel.button(apply).isEnabled }
        next.panel.tap(host.str("modules.geometry.plotWindow.insertAxes"))
        waitFor { next.panel.button(apply).isEnabled }
        next.panel.tap(apply)
        assertFalse(GeometryInk.editable(host.board.editor)!!.plot!!.axes)
        host.board.undo()
        host.board.selectAll()
        assertTrue(GeometryInk.editable(host.board.editor)!!.plot!!.axes)
    }
}
