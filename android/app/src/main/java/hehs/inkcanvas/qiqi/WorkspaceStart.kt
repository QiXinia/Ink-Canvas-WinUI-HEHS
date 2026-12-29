package hehs.inkcanvas.qiqi

import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.ImageView
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.board.InkTool

/** Launcher shortcuts sit in the chrome layer. The board and its exported pixels stay clean. */
internal fun MainActivity.startActions(dismiss: () -> Unit): View {
    val wide = layout.width >= 540
    val panel = ui.row(true)
    val header = ui.row().apply {
        addView(ImageView(this@startActions).apply {
            setImageResource(R.mipmap.ic_launcher)
            importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
        }, dp(44), dp(44))
        addView(ui.label(getString(R.string.app_name), if (wide) 26f else 22f, bold = true).apply {
            setPaddingRelative(dp(14), 0, 0, 0)
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.END
        }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        addView(ui.action(str("dialogs.common.close"), "Cancel", caption = false,
            color = ui.secondary, action = dismiss), dp(48), dp(48))
    }
    panel.addView(header, MATCH_PARENT, dp(52))
    fun command(key: String, glyph: String, accent: Boolean = false, detail: String? = null, run: () -> Unit) =
        ui.row().apply {
            gravity = Gravity.START or Gravity.CENTER_VERTICAL
            background = ui.clickable(if (accent) ui.highlight else ui.surface, 10,
                if (accent) ui.highlight else ui.border)
            setPaddingRelative(dp(if (wide) 18 else 12), dp(6), dp(8), dp(6))
            minimumHeight = dp(if (wide) 74 else 60)
            val label = str(key)
            val color = if (accent) ui.accent else ui.text
            addView(ui.icon(glyph, if (wide) 25f else 21f, if (accent) color else ui.secondary))
            val labels = ui.row(true).apply {
                setPaddingRelative(dp(if (wide) 14 else 8), 0, 0, 0)
                gravity = Gravity.START or Gravity.CENTER_VERTICAL
                addView(ui.label(label, if (wide) 16f else 14f, color, true).apply {
                    maxLines = 2
                    ellipsize = TextUtils.TruncateAt.END
                })
                if (wide && detail != null) addView(ui.label(detail, 12f, ui.secondary).apply {
                    maxLines = 1
                    ellipsize = TextUtils.TruncateAt.END
                })
            }
            labels.importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS
            addView(labels, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            contentDescription = label
            tooltipText = label
            isFocusable = true
            setOnClickListener { dismiss(); run() }
        }
    val commands = InkGrid(this, 2, 108, spacingDp = 10).apply {
        setPadding(0, dp(14), 0, 0)
        addView(command("board.more.openTooltip", "OpenFile", true, "PDF · Word · PowerPoint") { files.openBoard() })
        addView(command("board.canvas.whiteboard", "BoardWpf") { menus.tool(InkTool.PEN) })
        addView(command("app.module.library", "Library") { files.library.open() })
        val scanner = features.actions.firstOrNull { it.id == "scanner" }
        if (scanner != null) addView(command("app.scan.title", "Camera") { scanner.run() })
        else addView(command("modules.other.visualizer.toolbar.capture", "Camera") { capture() })
        val required = if (wide) 492 else 462
        if (layout.height >= required + (120 * (resources.configuration.fontScale - 1f).coerceAtLeast(0f)).toInt()) {
            addView(command("app.desktopToolbar.inkWindowTitle", "PenPalette") { screenInk() })
            addView(command("app.presentation.labTitle", "DialShape3") { features.openLab() })
        }
    }
    panel.addView(commands, MATCH_PARENT, WRAP_CONTENT)
    return panel
}
