package hehs.inkcanvas.qiqi

import android.os.Build
import android.view.Gravity
import android.widget.LinearLayout
import android.widget.SeekBar
import java.text.NumberFormat
import java.util.Locale
import kotlin.math.roundToInt

/** Diameters are in logical screen units and stay the same while zooming the page. */
internal fun InkSheet.eraserDiameterControls(ui: InkUi, initial: Float, range: IntRange, change: (Float) -> Unit) {
    val context = ui.context
    val title = ui.tr("controls.eraserPalette.diameter")
    val format = NumberFormat.getNumberInstance(Locale.forLanguageTag(ui.strings.tag)).apply {
        maximumFractionDigits = 1
        isGroupingUsed = false
    }
    val lower = range.first.toFloat()
    val upper = range.last.toFloat()
    fun text(value: Float) = format.format(value) + " dp"
    val current = initial.takeIf(Float::isFinite)?.coerceIn(lower, upper) ?: lower
    val valueLabel = ui.label(text(current), 14f, ui.accent, true)
    add(ui.row().apply {
        setPaddingRelative(context.dp(6), context.dp(10), context.dp(6), 0)
        addView(ui.label(title, 13f), LinearLayout.LayoutParams(0, -2, 1f))
        addView(valueLabel)
    })
    val slider = SeekBar(context).apply {
        max = (range.last - range.first) * 2
        progress = ((current - lower) * 2f).roundToInt()
        contentDescription = title
        minimumHeight = context.dp(48)
        if (Build.VERSION.SDK_INT >= 30) stateDescription = text(current)
    }
    add(slider)
    val presets = listOf(45f, 72f, 90f, 112.5f, 162f)
    val grid = InkGrid(context, maxColumns = presets.size, minCellDp = 50, spacingDp = 4, balance = true)
    val buttons = presets.map { value ->
        ui.label(format.format(value), 13f, bold = true).apply {
            gravity = Gravity.CENTER
            minimumHeight = context.dp(48)
            isFocusable = true
            contentDescription = text(value)
            tooltipText = text(value)
            grid.addView(this)
        }
    }
    fun show(value: Float) {
        valueLabel.text = text(value)
        if (Build.VERSION.SDK_INT >= 30) slider.stateDescription = text(value)
        buttons.forEachIndexed { index, button ->
            val selected = presets[index] == value
            if (button.background == null || button.isSelected != selected) {
                button.isSelected = selected
                button.setTextColor(if (selected) ui.accent else ui.text)
                button.background = ui.clickable(if (selected) ui.highlight else ui.card)
            }
        }
    }
    fun set(value: Float) {
        show(value)
        change(value)
    }
    buttons.forEachIndexed { index, button ->
        button.setOnClickListener {
            val value = presets[index]
            slider.progress = ((value - lower) * 2f).roundToInt()
            set(value)
        }
    }
    slider.setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
        override fun onProgressChanged(seekBar: SeekBar, progress: Int, fromUser: Boolean) {
            if (fromUser) set(lower + progress / 2f)
        }
        override fun onStartTrackingTouch(seekBar: SeekBar) = Unit
        override fun onStopTrackingTouch(seekBar: SeekBar) = Unit
    })
    show(current)
    add(grid)
}
