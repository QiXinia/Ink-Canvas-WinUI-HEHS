package hehs.inkcanvas.qiqi.classroom

import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.LinearLayout
import android.widget.ScrollView
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkSheet
import hehs.inkcanvas.qiqi.dp
import hehs.inkcanvas.qiqi.features.FeatureWindow

/** Common in-app presentation window, with the same menu, hit targets and colors as the board. */
internal abstract class ClassroomPage(protected val host: FeatureHost) : AutoCloseable {
    protected val ui get() = host.ui
    protected val layout get() = host.layout
    protected val activity get() = host.activity
    private var dialog: FeatureWindow? = null
    private var sheet: InkSheet? = null
    protected val visible get() = dialog?.isShowing == true
    protected val active get() = !activity.isFinishing && !activity.isDestroyed
    protected abstract val title: String

    protected fun dp(value: Int) = activity.dp(value)
    protected fun tr(key: String, vararg args: Any) = host.str(key, *args)
    protected fun number(value: Int) = ui.strings.number(value)

    protected fun present() {
        if (!active || visible) return
        val window = FeatureWindow(host, title, ::back)
        dialog = window
        window.setOnKeyListener { _, key, event ->
            when (key) {
                KeyEvent.KEYCODE_ESCAPE -> {
                    if (event.action == KeyEvent.ACTION_UP) back()
                    true
                }
                else -> shortcut(key, event)
            }
        }
        window.show()
        layoutChanged()
    }

    protected open fun shortcut(key: Int, event: KeyEvent) = false
    protected open fun back() = dismiss()

    protected open fun dismiss() {
        sheet?.dismiss()
        sheet = null
        dialog?.dismiss()
        dialog = null
    }

    override fun close() = dismiss()

    open fun layoutChanged() {
        val window = dialog ?: return
        window.fit()
        val panel = window.panel
        panel.layoutDirection = ui.strings.direction
        panel.removeAllViews()
        window.setTitle(title)
        render(panel)
    }

    protected abstract fun render(panel: LinearLayout)

    protected fun header(vararg tools: View): LinearLayout = ui.row().apply {
        val backIcon = if (ui.strings.direction == View.LAYOUT_DIRECTION_RTL) "ChevronRight" else "ChevronLeft"
        addView(icon("dialogs.common.back", backIcon, ::back), dp(48), dp(48))
        val heading = ui.label(title, 18f, bold = true).apply {
            maxLines = 2
            setAutoSizeTextTypeUniformWithConfiguration(11, 18, 1, TypedValue.COMPLEX_UNIT_SP)
            ellipsize = TextUtils.TruncateAt.END
            setPaddingRelative(dp(4), 0, dp(4), 0)
        }
        addView(heading, across(height = dp(48)))
        for (tool in tools) addView(tool, dp(48), dp(48))
    }

    protected fun icon(key: String, glyph: String, action: () -> Unit) =
        ui.action(tr(key), glyph, caption = false, action = action)

    protected fun across(weight: Float = 1f, inset: Int = 0, height: Int = WRAP_CONTENT) =
        LinearLayout.LayoutParams(0, height, weight).apply {
            val pad = dp(inset)
            setMargins(pad, pad, pad, pad)
        }

    protected fun down(weight: Float = 1f) = LinearLayout.LayoutParams(MATCH_PARENT, 0, weight)

    protected fun scroll(view: View) = ScrollView(activity).apply {
        isFillViewport = true
        addView(view, MATCH_PARENT, WRAP_CONTENT)
    }

    protected fun caption(text: String) = ui.label(text, 14f, ui.secondary).apply {
        gravity = Gravity.CENTER
        setPadding(dp(4), dp(4), dp(4), dp(4))
    }

    protected fun sheet(title: String, block: InkSheet.() -> Unit) {
        sheet?.dismiss()
        val next = InkSheet(ui, title, layout)
        sheet = next
        next.block()
        val cleanup = next.onClose
        next.onClose = {
            if (sheet === next) sheet = null
            cleanup?.invoke()
        }
        next.show()
    }

    protected fun insert(value: String) {
        if (value.isBlank()) return
        if (value.length > 20_000 || !host.board.insertText(value)) {
            host.message(tr("modules.infinite.assistant.emptyContent"))
        } else dismiss()
    }
}
