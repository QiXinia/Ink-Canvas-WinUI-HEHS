package hehs.inkcanvas.qiqi.features

import android.app.Dialog
import android.graphics.Color
import android.graphics.drawable.ColorDrawable
import android.os.Build
import android.view.Gravity
import android.view.View
import android.view.Window
import android.view.WindowInsets
import android.view.WindowInsetsController
import android.view.WindowManager
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.dp
import hehs.inkcanvas.qiqi.readerInset

/** Common host for full-page tools that stay open while the board window resizes. */
internal class FeatureWindow(
    private val host: FeatureHost, title: String, private val requestClose: () -> Unit
) : Dialog(host.activity) {
    private val ui = host.ui
    val panel = ui.row(true)
    var document = false
    private var keyboardOverlap = 0
    var immersive = false
        set(value) {
            if (field == value) return
            field = value
            updateSystemBars()
        }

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

    override fun onStart() {
        super.onStart()
        ui.showPanel(panel)
    }

    override fun onStop() {
        ui.hidePanel(panel)
        super.onStop()
    }

    // Android 10 can restore the status bar when a pen palette or slide picker takes focus.
    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus && immersive) updateSystemBars()
    }

    @Suppress("DEPRECATION")
    private fun updateSystemBars() {
        val current = window ?: return
        if (Build.VERSION.SDK_INT >= 30) {
            current.insetsController?.apply {
                if (immersive) {
                    systemBarsBehavior = WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
                    hide(WindowInsets.Type.systemBars())
                } else {
                    show(WindowInsets.Type.systemBars())
                }
            }
        } else {
            if (immersive) current.addFlags(WindowManager.LayoutParams.FLAG_FULLSCREEN)
            else current.clearFlags(WindowManager.LayoutParams.FLAG_FULLSCREEN)
            val mask = View.SYSTEM_UI_FLAG_FULLSCREEN or View.SYSTEM_UI_FLAG_HIDE_NAVIGATION or
                View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
            val decor = current.decorView
            decor.systemUiVisibility = if (immersive) decor.systemUiVisibility or mask
                else decor.systemUiVisibility and mask.inv()
        }
        if (!immersive) host.ui.styleSystemBars(current)
    }

    /** Floating windows receive their own insets. Only pad the overlap left inside this window. */
    fun followKeyboard() {
        @Suppress("DEPRECATION")
        window?.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        if (Build.VERSION.SDK_INT < 30) {
            return
        }
        panel.setOnApplyWindowInsetsListener { _, insets ->
            val keyboard = insets.getInsets(WindowInsets.Type.ime()).bottom
            panel.post {
                val origin = IntArray(2).also(panel::getLocationOnScreen)
                val bottom = host.activity.windowManager.currentWindowMetrics.bounds.bottom
                val overlap = if (keyboard == 0) 0 else
                    (origin[1] + panel.height - (bottom - keyboard)).coerceIn(0, keyboard)
                if (overlap != keyboardOverlap) {
                    keyboardOverlap = overlap
                    applyPadding()
                }
            }
            insets
        }
        panel.requestApplyInsets()
    }

    private fun applyPadding() {
        val pad = host.activity.dp(host.layout.readerInset)
        val vertical = if (document) host.activity.dp(4) else pad
        panel.setPadding(pad, vertical, pad, vertical + keyboardOverlap)
    }

    fun fit() {
        val layout = host.layout
        val margin = if (layout.tablet && !document) 28 else 0
        window?.let {
            // Android 10 forces light status icons for a dimming window even with dimAmount = 0.
            if (document) it.clearFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND)
            else it.addFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND)
            it.setDimAmount(if (document) 0f else .32f)
            host.ui.styleSystemBars(it)
            it.setGravity(Gravity.CENTER)
            val offset = host.ui.workspaceOffset(Gravity.CENTER)
            it.attributes = it.attributes.apply { x = offset.x; y = offset.y }
        }
        applyPadding()
        panel.background = if (document) ColorDrawable(host.ui.surface)
            else host.ui.round(host.ui.surface, if (layout.tablet) 16 else 0, host.ui.border)
        window?.setLayout(host.activity.dp((layout.width - margin).coerceAtLeast(1)),
            host.activity.dp((layout.height - margin).coerceAtLeast(1)))
    }
}
