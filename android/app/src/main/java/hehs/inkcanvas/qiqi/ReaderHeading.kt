package hehs.inkcanvas.qiqi

import android.graphics.Color
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import hehs.inkcanvas.qiqi.features.PagePreview

internal val BoardLayout.paperInset get() = when {
    readerHeight < 350 -> 2
    tablet -> 9
    else -> 5
}

internal val BoardLayout.readerTopCommands get() = tablet && readerWidth >= 736 && readerHeight >= 480

/** One document identity and annotation entry for PDF, Word and slides. */
internal class ReaderHeading(private val host: FeatureHost) {
    private val ui = host.ui
    private fun dp(value: Int) = host.activity.dp(value)
    private val badge = ui.label("", 12f, Color.WHITE, true).apply {
        gravity = Gravity.CENTER
        maxLines = 1
        setPadding(dp(8), dp(3), dp(8), dp(3))
        importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
    }
    private val annotation = FrameLayout(host.activity)
    private val sizing = ui.row().apply { visibility = View.GONE }
    val expanded get() = host.layout.tablet && host.layout.readerWidth >= 600 &&
        host.layout.readerHeight >= 352 && host.activity.resources.configuration.fontScale < 1.5f

    fun attach(header: LinearLayout, title: TextView) {
        header.addView(badge, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginEnd = dp(10) })
        header.addView(title, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginEnd = dp(8) })
        header.addView(sizing, LinearLayout.LayoutParams(WRAP_CONTENT, dp(48)).apply { marginEnd = dp(8) })
        header.addView(annotation, dp(48), dp(48))
    }

    fun update(kind: String, action: InkChoice?, showCompact: Boolean = false, readOnly: Boolean = false,
               wordPage: PagePreview? = null) {
        val wide = expanded
        sizing.visibility = if (wordPage != null && wide) View.VISIBLE else View.GONE
        if (sizing.visibility == View.VISIBLE && wordPage != null) {
            sizing.removeAllViews()
            sizing.addView(ui.action(host.str("modules.pdf.toolbar.fitPage"), "FitPage",
                caption = false, enabled = action?.enabled == true, action = wordPage::resetZoom), dp(48), dp(48))
            sizing.addView(ui.action(host.str("modules.pdf.toolbar.fitWidth"), "FitWidth",
                caption = false, enabled = action?.enabled == true, action = wordPage::fitWidth), dp(48), dp(48))
        }
        badge.visibility = if (wide && kind.isNotBlank()) View.VISIBLE else View.GONE
        if (badge.text != kind) {
            badge.text = kind
            badge.background = ui.round(when (kind) {
                "PDF" -> 0xffb42318.toInt()
                "PPT" -> 0xffb3441f.toInt()
                else -> 0xff185abd.toInt()
            }, 4)
        }
        annotation.removeAllViews()
        val visible = (wide || showCompact) && (action != null || readOnly)
        annotation.visibility = if (visible) View.VISIBLE else View.GONE
        if (!visible) return
        val caption = wide && host.activity.toolbarLabelsEnabled
        val width = dp(if (caption || wide && readOnly) 102 else 48)
        if (annotation.layoutParams.width != width)
            annotation.layoutParams = annotation.layoutParams.apply { this.width = width }
        if (readOnly) {
            val label = host.str("modules.pdf.status.readOnly")
            val view = ui.label(label, if (wide) 13f else 11f, ui.secondary, true).apply {
                gravity = Gravity.CENTER
                maxLines = 2
                tooltipText = host.str("modules.pdf.file.viewOnly")
                background = ui.round(ui.card, 6)
            }
            annotation.addView(view, FrameLayout.LayoutParams(MATCH_PARENT, dp(36), Gravity.CENTER))
        } else if (action != null) {
            val title = if (action.selected) host.str("modules.geometry.workbench.done") else action.title
            val button = ui.action(title, action.glyph, caption = caption, selected = action.selected,
                tinted = wide, enabled = action.enabled, action = action.click)
            button.contentDescription = action.title
            button.tooltipText = action.title
            annotation.addView(button, MATCH_PARENT, MATCH_PARENT)
        }
    }
}
