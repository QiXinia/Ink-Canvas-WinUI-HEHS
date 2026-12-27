package hehs.inkcanvas.qiqi

import android.app.Dialog
import android.graphics.Color
import android.graphics.drawable.ColorDrawable
import android.text.InputType
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.Window
import android.view.WindowManager
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.TextView

internal data class InkChoice(
    val title: String,
    val glyph: String = "",
    val selected: Boolean = false,
    val enabled: Boolean = true,
    val color: Int? = null,
    val click: () -> Unit,
)

/** A bottom sheet on a narrow phone and an anchored palette on a desktop-sized window. */
internal class InkSheet(
    private val ui: InkUi,
    title: String,
    private val layout: BoardLayout,
) {
    private val context = ui.context
    private val dialog = Dialog(context).apply {
        requestWindowFeature(Window.FEATURE_NO_TITLE)
        setCanceledOnTouchOutside(true)
    }
    private var panelWidth = layout.panelWidth
    private var sectionWidth = panelWidth - 24
    private var content = ui.row(vertical = true).apply {
        gravity = Gravity.START or Gravity.TOP
        setPadding(context.dp(12), 0, context.dp(12), context.dp(12))
    }
    private val body = ScrollView(context).apply {
        addView(content)
        clipToPadding = false
    }
    private val root = ui.row(vertical = true).apply {
        gravity = Gravity.TOP
        background = ui.round(ui.surface, 20, ui.border)
        setPadding(0, context.dp(6), 0, context.dp(4))
    }
    var onClose: (() -> Unit)? = null

    init {
        val header = ui.row()
        header.setPaddingRelative(context.dp(18), 0, context.dp(8), context.dp(4))
        val heading = ui.label(title, 18f, bold = true).apply {
            maxLines = 2
            ellipsize = TextUtils.TruncateAt.END
            tooltipText = title
            contentDescription = title
            val largest = (18f * resources.configuration.fontScale).toInt().coerceIn(18, 26)
            setAutoSizeTextTypeUniformWithConfiguration(11, largest, 1, TypedValue.COMPLEX_UNIT_DIP)
        }
        header.addView(heading, LinearLayout.LayoutParams(0, context.dp(if (layout.height < 340) 48 else 58), 1f))
        header.addView(ui.action(ui.tr("dialogs.common.close"), "Cancel", caption = false) { dismiss() },
            context.dp(48), context.dp(48))
        root.addView(header, MATCH_PARENT, WRAP_CONTENT)
        root.addView(body, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT, 1f))
        dialog.setContentView(root)
        dialog.setOnDismissListener { onClose?.invoke() }
        dialog.setTitle(title)
    }

    fun show() {
        val window = requireNotNull(dialog.window)
        window.setBackgroundDrawable(ColorDrawable(Color.TRANSPARENT))
        @Suppress("DEPRECATION")
        if (android.os.Build.VERSION.SDK_INT < 30) {
            window.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        }
        fit(layout)
        dialog.show()
    }

    /** Resize the same editor window so a rotation retains drafts, focus and selection. */
    fun fit(bounds: BoardLayout) {
        val window = requireNotNull(dialog.window)
        window.setDimAmount(if (bounds.tablet) 0.12f else 0.26f)
        window.setGravity(when {
            bounds.side -> Gravity.END or Gravity.CENTER_VERTICAL
            bounds.tablet -> Gravity.CENTER
            else -> Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL
        })
        window.attributes = window.attributes.apply {
            x = if (bounds.side) context.dp(bounds.margin) else 0
            y = if (!bounds.tablet && !bounds.side) context.dp(bounds.margin) else 0
        }
        val width = context.dp(if (panelWidth == layout.panelWidth) bounds.panelWidth
            else minOf(panelWidth, bounds.width - 2 * bounds.margin).coerceAtLeast(1))
        val height = context.dp(bounds.panelHeight)
        root.measure(View.MeasureSpec.makeMeasureSpec(width, View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(height, View.MeasureSpec.AT_MOST))
        window.setLayout(width, root.measuredHeight.coerceAtMost(height))
    }

    fun dismiss() = dialog.dismiss()

    /** Two readable tool columns on a tablet, one scrolling sequence in narrow windows. */
    fun columns(first: InkSheet.() -> Unit, second: InkSheet.() -> Unit) {
        if (layout.width < 760 || !layout.tablet) {
            first()
            second()
            return
        }
        mediaColumns(first, second)
    }

    /** Keep previews beside operations when a rotated phone has little vertical space. */
    fun mediaColumns(first: InkSheet.() -> Unit, second: InkSheet.() -> Unit) {
        if (layout.width < 600 || (!layout.side && !layout.tablet)) {
            first()
            second()
            return
        }
        val parent = content
        val row = ui.row().apply { gravity = Gravity.TOP }
        panelWidth = minOf(748, layout.width - layout.margin * 2)
        sectionWidth = (panelWidth - 24) / 2 - 12
        for (body in listOf(first, second)) {
            val section = ui.row(true).apply {
                gravity = Gravity.TOP
                setPadding(context.dp(6), 0, context.dp(6), 0)
            }
            content = section
            body()
            row.addView(section, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        }
        content = parent
        sectionWidth = panelWidth - 24
        add(row)
    }

    fun section(text: String) {
        content.addView(ui.label(text, 12f, ui.secondary, true).apply {
            setPaddingRelative(context.dp(7), context.dp(12), context.dp(7), context.dp(4))
        })
    }

    fun text(text: String, accent: Boolean = false): TextView =
        ui.label(text, 14f, if (accent) ui.danger else ui.secondary).also {
            it.setPadding(context.dp(6), context.dp(8), context.dp(6), context.dp(8))
            content.addView(it, MATCH_PARENT, WRAP_CONTENT)
        }

    fun input(initial: String, hintText: String = "", singleLine: Boolean = true): EditText {
        val editor = EditText(context).apply {
            setText(initial)
            hint = hintText
            setTextColor(ui.text)
            setHintTextColor(ui.secondary)
            setTextSize(16f)
            isSingleLine = singleLine
            inputType = if (singleLine) InputType.TYPE_CLASS_TEXT else
                InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE
            minLines = if (singleLine) 1 else if (this@InkSheet.layout.height < 360) 2 else 3
            maxLines = if (singleLine) 1 else if (this@InkSheet.layout.height < 360) 3 else 9
            minimumHeight = context.dp(48)
            setSelection(initial.length)
        }
        content.addView(editor, MATCH_PARENT, WRAP_CONTENT)
        return editor
    }

    fun add(view: View) {
        content.addView(view, MATCH_PARENT, WRAP_CONTENT)
    }

    fun choices(vararg actions: InkChoice, columns: Int = 2) = choices(actions.toList(), columns)

    fun choices(actions: List<InkChoice>, columns: Int = 2) {
        val scale = context.resources.configuration.fontScale.coerceIn(1f, 2f)
        val minimum = when {
            actions.any { it.glyph.isNotEmpty() && it.title.isNotBlank() } -> (52 + 62 * scale).toInt()
            actions.any { it.title.length > 3 } -> (32 + 48 * scale).toInt()
            else -> 56
        }
        val count = columns.coerceIn(1, (sectionWidth / minimum).coerceAtLeast(1))
        for (line in actions.chunked(count)) {
            val row = ui.row()
            val margin = context.dp(3)
            repeat(count) { index ->
                val item = line.getOrNull(index)
                val button = if (item == null) View(context) else ui.action(
                    item.title, item.glyph, selected = item.selected, enabled = item.enabled,
                    tinted = true, color = item.color, action = item.click
                )
                val params = LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f)
                params.setMargins(margin, margin, margin, margin)
                row.addView(button, params)
            }
            content.addView(row, MATCH_PARENT, WRAP_CONTENT)
        }
    }

    fun swatches(
        colors: IntArray, selected: Int, hold: ((Int) -> Unit)? = null, click: (Int) -> Unit
    ) {
        val columns = (sectionWidth / 48).coerceIn(1, 8)
        for (line in colors.toList().chunked(columns)) {
            val row = ui.row()
            for (color in line) {
                val button = ui.swatch(color, selected == color) { click(color) }
                if (hold != null) {
                    button.tooltipText = ui.tr("controls.colorPalette.swatchHelp")
                    button.setOnLongClickListener { hold(color); true }
                }
                row.addView(button, LinearLayout.LayoutParams(0, context.dp(48), 1f))
            }
            repeat(columns - line.size) {
                row.addView(View(context), LinearLayout.LayoutParams(0, context.dp(48), 1f))
            }
            content.addView(row, MATCH_PARENT, WRAP_CONTENT)
        }
    }

    fun slider(title: String, value: Int, range: IntRange, changed: (Int) -> Unit) {
        val row = ui.row()
        val current = value.coerceIn(range)
        val number = ui.label(ui.strings.number(current), 14f, ui.accent, true)
        row.addView(ui.label(title, 13f), LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        row.addView(number)
        row.setPadding(context.dp(6), context.dp(10), context.dp(6), 0)
        content.addView(row, MATCH_PARENT, WRAP_CONTENT)
        val slider = SeekBar(context).apply {
            max = range.last - range.first
            progress = current - range.first
            contentDescription = title
            setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                override fun onProgressChanged(seekBar: SeekBar, progress: Int, fromUser: Boolean) {
                    if (!fromUser) return
                    val result = progress + range.first
                    number.text = ui.strings.number(result)
                    changed(result)
                }

                override fun onStartTrackingTouch(seekBar: SeekBar) = Unit
                override fun onStopTrackingTouch(seekBar: SeekBar) = Unit
            })
        }
        content.addView(slider, MATCH_PARENT, context.dp(48))
    }
}
