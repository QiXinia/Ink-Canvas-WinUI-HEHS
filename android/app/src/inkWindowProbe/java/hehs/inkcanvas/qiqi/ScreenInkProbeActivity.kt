package hehs.inkcanvas.qiqi

import android.os.Bundle
import android.view.Gravity
import android.widget.FrameLayout
import android.widget.LinearLayout

/** Only in the offline probe. A same-activity panel can test gestures without granting any app ops. */
internal class ScreenInkProbeActivity : MainActivity() {
    private var panel: ScreenInkOverlay? = null

    override fun onCreate(state: Bundle?) {
        getSharedPreferences("workspace", MODE_PRIVATE).edit().putString("locale", "zh-Hans").apply()
        super.onCreate(state)
        if (intent.getBooleanExtra("workspace", false)) return
        val page = ui.row(true)
        page.setBackgroundColor(ui.surface)
        page.gravity = Gravity.CENTER
        val title = ui.label("Ink Canvas", 25f, bold = true)
        val counter = ui.label("0", 32f, ui.accent, true)
        var taps = 0
        page.addView(title)
        page.addView(counter)
        val button = ui.action("Touch", "PointerHand", tinted = true) { counter.text = (++taps).toString() }
        page.addView(button, dp(180), dp(60))
        page.addView(ui.action("Panel", "PenPalette") {
            closePanel()
            panel = ScreenInkOverlay(ui, preferences, ::closePanel).also { it.show(page.windowToken) }
        }, LinearLayout.LayoutParams(dp(180), dp(54)).apply { topMargin = dp(20) })
        page.addView(ui.action(str("app.desktopToolbar.inkWindowTitle"), "Edit") { screenInk() },
            dp(180), dp(54))
        addContentView(page, FrameLayout.LayoutParams(-1, -1))
    }

    private fun closePanel() {
        panel?.close()
        panel = null
    }

    override fun onStop() {
        closePanel()
        super.onStop()
    }
}
