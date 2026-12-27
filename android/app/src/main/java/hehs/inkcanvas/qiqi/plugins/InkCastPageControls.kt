package hehs.inkcanvas.qiqi.plugins

import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkSheet
import hehs.inkcanvas.qiqi.dp

/** Keep the foreground sheet in place during refreshes so focus and touch targets do not move. */
internal class InkCastPageControls(
    host: FeatureHost,
    private val endpoint: String,
    private val request: (Int) -> Unit,
    private val disconnect: () -> Unit
) {
    private val ui = host.ui
    private val context = ui.context
    private val centerCounter = host.layout.panelWidth >= 300
    private val short = host.layout.height < 360
    private val rtl = ui.strings.direction == View.LAYOUT_DIRECTION_RTL
    private val pages = ui.label("", color = ui.accent, bold = true).apply {
        gravity = Gravity.CENTER
        textDirection = View.TEXT_DIRECTION_LTR
        maxLines = 1
        setAutoSizeTextTypeUniformWithConfiguration(11, if (short) 30 else 42, 1, TypedValue.COMPLEX_UNIT_DIP)
        accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
    }
    private val status = ui.label("", 13f, ui.secondary).apply {
        gravity = Gravity.CENTER
        minimumHeight = context.dp(26)
        accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
    }
    private val previous = arrow(-1, "board.toolbar.previousPage")
    private val next = arrow(1, "board.toolbar.nextPage")
    private val refresh = ui.action(ui.tr("modules.library.window.refresh"), "Refresh", caption = false) { request(0) }

    private fun arrow(step: Int, key: String): View {
        val icon = if ((step < 0) xor rtl) "ChevronLeft" else "ChevronRight"
        val title = ui.tr(key)
        return ui.row(vertical = true).apply {
            isFocusable = true
            contentDescription = title
            tooltipText = title
            importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_YES
            background = ui.clickable(ui.highlight, 14)
            setPadding(context.dp(5), context.dp(4), context.dp(5), context.dp(4))
            addView(ui.icon(icon, if (short) 23f else 31f, ui.accent))
            addView(ui.label(title, color = ui.accent, bold = true).apply {
                gravity = Gravity.CENTER
                importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
                maxLines = 2
                setAutoSizeTextTypeUniformWithConfiguration(10, 18, 1, TypedValue.COMPLEX_UNIT_DIP)
            }, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))
            setOnClickListener { request(step) }
        }
    }

    fun attach(sheet: InkSheet) {
        sheet.add(ui.row().apply {
            // Keep the counter centred even when the action is mirrored on RTL devices.
            if (centerCounter) addView(View(context), context.dp(48), 1)
            addView(pages, LinearLayout.LayoutParams(0, context.dp(if (short) 48 else 62), 1f))
            addView(refresh, context.dp(48), context.dp(48))
        })
        sheet.add(status)
        sheet.add(ui.row().apply {
            for (button in listOf(previous, next)) {
                val height = if (short) 62 else 92
                val space = context.dp(4)
                addView(button, LinearLayout.LayoutParams(0, context.dp(height), 1f).apply {
                    setMargins(space, space, space, space)
                })
            }
        })
        sheet.add(ui.action(ui.tr("controls.desktopMcp.disconnect"), "Cancel", color = ui.danger, action = disconnect))
    }

    fun render(state: InkCastPageState, ready: Boolean) {
        val value = ui.strings.number(state.index) + " / " + ui.strings.number(state.count)
        if (pages.text != value) pages.text = value
        val hint = if (state.busy) ui.tr("app.inkCast.pageBusy") else "Windows · $endpoint"
        if (status.text != hint) {
            status.text = hint
            status.setTextColor(if (state.busy) ui.danger else ui.secondary)
        }
        enable(previous, ready && state.permits(-1))
        enable(next, ready && state.permits(1))
        enable(refresh, ready)
    }

    private fun enable(view: View, enabled: Boolean) {
        view.isEnabled = enabled
        view.alpha = if (enabled) 1f else .38f
    }
}
