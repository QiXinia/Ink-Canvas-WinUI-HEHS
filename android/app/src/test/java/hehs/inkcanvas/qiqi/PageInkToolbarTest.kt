package hehs.inkcanvas.qiqi

import android.view.View
import android.widget.HorizontalScrollView
import android.widget.LinearLayout
import android.widget.TextView
import hehs.inkcanvas.qiqi.features.PagePreview
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w360dp-h640dp-port-mdpi")
class PageInkToolbarTest {
    @Test fun labelsLeaveAllSevenPhoneAnnotationCommandsVisibleAtFullTouchSize() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        val host = object : FeatureHost by activity {
            override val layout = BoardLayout.forSize(360, 640)
        }
        val ink = PageInkSession(host, PagePreview(activity) {})
        val toolbar = ink.toolbar as HorizontalScrollView
        val row = toolbar.getChildAt(0) as LinearLayout
        fun measure(): List<LinearLayout> {
            toolbar.measure(View.MeasureSpec.makeMeasureSpec(host.layout.readerWidth, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED))
            toolbar.layout(0, 0, toolbar.measuredWidth, toolbar.measuredHeight)
            return (0 until row.childCount).map { row.getChildAt(it) as LinearLayout }.also { buttons ->
                assertEquals(7, buttons.size)
                for (button in buttons) {
                    assertTrue(button.contentDescription.toString(), button.width >= 48 && button.height >= 48)
                    assertTrue(button.contentDescription.toString(), button.left >= 0 && button.right <= toolbar.width)
                }
            }
        }
        try {
            activity.toolbarLabelsEnabled = false
            ink.showPage(0)
            ink.toggle()
            val pan = activity.str("board.more.oneFingerPan")
            val defaultPan = measure().last()
            assertEquals(pan, defaultPan.contentDescription)
            assertEquals(48, defaultPan.height)
            assertEquals(1, defaultPan.childCount)

            activity.toolbarLabelsEnabled = true
            ink.layoutChanged()
            val labelled = measure()
            assertTrue(labelled.last().height > defaultPan.height)
            assertEquals(pan, (labelled.last().getChildAt(1) as TextView).text.toString())
            val eraser = activity.str("board.toolbar.eraser")
            assertTrue(labelled.single { it.contentDescription == eraser }.performClick())
            assertEquals(pan, measure().last().contentDescription)
        } finally {
            ink.close()
            controller.pause().stop().destroy()
        }
    }
}
