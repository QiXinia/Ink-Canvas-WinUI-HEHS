package hehs.inkcanvas.qiqi.features

import android.app.Dialog
import android.graphics.Color
import android.graphics.drawable.ColorDrawable
import android.os.Build
import android.view.Window
import android.view.WindowInsets
import android.view.WindowManager
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.dp

/** Common host for full-page tools that stay open while the board window resizes. */
internal class FeatureWindow(
    private val host: FeatureHost, title: String, private val requestClose: () -> Unit
) : Dialog(host.activity) {
    val panel = host.ui.row(true)
    private var keyboardOverlap = 0

    init {
        requestWindowFeature(Window.FEATURE_NO_TITLE)
        setTitle(title)
        setCanceledOnTouchOutside(false)
        setContentView(panel)
        window?.apply {
            setBackgroundDrawable(ColorDrawable(Color.TRANSPARENT))
            setDimAmount(.32f)
        }
    }

    // Predictive Back may cancel a Dialog directly. A listener after dismissal is too late
    // to ask about pending edits. Owners call dismiss() once closing is safe.
    override fun cancel() = requestClose()

    /** Floating windows receive their own insets. Only pad the overlap left inside this window. */
    fun followKeyboard() {
        if (Build.VERSION.SDK_INT < 30) {
            @Suppress("DEPRECATION")
            window?.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
            return
        }
        panel.setOnApplyWindowInsetsListener { _, insets ->
            val overlap = insets.getInsets(WindowInsets.Type.ime()).bottom
            if (overlap != keyboardOverlap) {
                keyboardOverlap = overlap
                applyPadding()
            }
            insets
        }
        panel.requestApplyInsets()
    }

    private fun applyPadding() {
        val pad = host.activity.dp(if (host.layout.tablet) 12 else 5)
        panel.setPadding(pad, pad, pad, pad + keyboardOverlap)
    }

    fun fit() {
        val layout = host.layout
        val margin = if (layout.tablet) 28 else 0
        applyPadding()
        panel.background = host.ui.round(host.ui.surface, if (layout.tablet) 16 else 0, host.ui.border)
        window?.setLayout(host.activity.dp((layout.width - margin).coerceAtLeast(1)),
            host.activity.dp((layout.height - margin).coerceAtLeast(1)))
    }
}
