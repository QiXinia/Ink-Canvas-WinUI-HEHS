package hehs.inkcanvas.qiqi.plugins

import android.graphics.Bitmap
import android.graphics.Color
import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewTreeObserver
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.dp
import hehs.inkcanvas.qiqi.features.FeatureWindow

internal class InkCastProjectWindow(host: FeatureHost, stop: () -> Unit) {
    private val ui = host.ui
    private val context = host.activity
    private val title = host.str("app.presentation.viewWindows")
    private val dialog = FeatureWindow(host, title, stop).apply { document = true }
    private val image = ImageView(context).apply { scaleType = ImageView.ScaleType.FIT_CENTER }
    private val pending = ui.label(host.str("app.presentation.noData"), 16f, Color.WHITE).apply {
        gravity = Gravity.CENTER
        accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
    }

    init {
        val header = ui.row().apply {
            gravity = Gravity.CENTER_VERTICAL
            addView(ui.action(host.str("app.presentation.stop"), "ChevronLeft", caption = false, action = stop),
                context.dp(48), context.dp(48))
            addView(ui.label(title, 16f, bold = true).apply {
                maxLines = 1
                ellipsize = TextUtils.TruncateAt.END
                if (android.os.Build.VERSION.SDK_INT >= 28) isAccessibilityHeading = true
            }, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f))
        }
        val viewport = FrameLayout(context).apply {
            setBackgroundColor(Color.BLACK)
            addView(image, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
            addView(pending, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
        }
        dialog.panel.addView(header, MATCH_PARENT, context.dp(48))
        dialog.panel.addView(viewport, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        dialog.show()
        fit()
    }

    fun fit() = dialog.fit()

    fun present(bitmap: Bitmap, drawn: () -> Unit) {
        val observer = image.viewTreeObserver
        observer.addOnPreDrawListener(object : ViewTreeObserver.OnPreDrawListener {
            override fun onPreDraw(): Boolean {
                if (observer.isAlive) observer.removeOnPreDrawListener(this)
                image.post { if (dialog.isShowing) drawn() }
                return true
            }
        })
        image.setImageBitmap(bitmap)
        pending.visibility = View.GONE
    }

    fun close() {
        image.setImageDrawable(null)
        dialog.dismiss()
    }
}
