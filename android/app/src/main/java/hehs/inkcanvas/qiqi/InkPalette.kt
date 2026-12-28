package hehs.inkcanvas.qiqi

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Shader
import android.text.Editable
import android.text.InputFilter
import android.text.TextWatcher
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.board.BrushDynamics
import hehs.inkcanvas.qiqi.board.InkPainter
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.InkTaper
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import kotlin.math.PI
import kotlin.math.min
import kotlin.math.roundToInt
import kotlin.math.roundToLong
import kotlin.math.sin

internal fun hexColor(value: Int) = "#%06X".format(java.util.Locale.ROOT, value and 0xFFFFFF)

internal fun parseInkColor(value: String): Int? {
    val digits = value.trim().removePrefix("#")
    if (digits.length != 6 || digits.any { it !in "0123456789abcdefABCDEF" }) return null
    return digits.toInt(16) or 0xff000000.toInt()
}

/** Matches the Windows sample geometry and uses the same brush as handwriting. */
internal class InkSamplePreview(context: Context, private val dark: Boolean, private val marker: Boolean = false,
                                private val devicePressure: Boolean = false) : View(context) {
    private val painter = InkPainter()
    private val checks = Paint()
    private var sample: Stroke? = null
    private var style = InkStyle()

    fun refresh(brush: InkStyle) {
        val updated = brush.copy(seed = 137)
        if (style == updated) return
        style = updated
        sample = null
        postInvalidateOnAnimation()
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        setMeasuredDimension(MeasureSpec.getSize(widthMeasureSpec), resolveSize(context.dp(if (marker) 80 else 60), heightMeasureSpec))
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) { sample = null }

    private fun create(width: Float, height: Float): Stroke {
        val pen = BrushDynamics(style, filterPositions = false)
        val inset = (style.width / 2f + 4).coerceIn(0f, width * .35f).coerceAtLeast(min(8f, width * .35f))
        val amplitude = (height / 2f - style.width / 2f - 8).coerceIn(0f, 12f)
        var time = 0f
        var previous: Vec? = null
        for (i in 0..40) {
            val t = i / 40f
            val point = Vec(inset + (width - inset * 2) * t, height / 2f + amplitude * sin(2 * PI * t).toFloat())
            previous?.let { time += point.distance(it) / (.08f + 2.5f * t * t) }
            pen.add(Sample(point, pressure = if (devicePressure) .12f + .8f * t else .5f,
                time = time.roundToLong(), hasPressure = devicePressure))
            previous = point
        }
        pen.complete()
        return Stroke(pen.samples, style, id = "brush-preview")
    }

    override fun onDraw(canvas: Canvas) {
        if (width <= 0 || height <= 0) return
        val scale = min(resources.displayMetrics.density, height / (style.width * 1.55f))
        val stroke = sample ?: create(width / scale, height / scale).also { sample = it }
        val luminance = Color.luminance(style.color)
        val darkChecks = luminance > .64f || dark && luminance > .08f
        canvas.drawColor(if (darkChecks) 0xff2b333f.toInt() else 0xffe7ebf2.toInt())
        checks.color = if (darkChecks) 0xff3b4553.toInt() else 0xffd2d9e4.toInt()
        val size = context.dp(12).coerceAtLeast(1)
        for (top in 0 until height step size) {
            for (left in (top % (size * 2)) until width step (size * 2)) {
                canvas.drawRect(left.toFloat(), top.toFloat(), (left + size).toFloat(), (top + size).toFloat(), checks)
            }
        }
        val state = canvas.save()
        canvas.scale(scale, scale)
        painter.draw(canvas, stroke)
        canvas.restoreToCount(state)
    }
}

/** The 96 × 32 icons from the Windows picker are strokes, including the layered ink-wash sample. */
internal class InkStrokeIcon(context: Context, taper: InkTaper, tint: Int, elliptical: Boolean? = null) : View(context) {
    private val painter = InkPainter()
    private var ink = sample(taper, tint, elliptical)

    init { importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO }

    fun tint(color: Int) {
        if (ink.style.color == color) return
        ink = ink.copy(style = ink.style.copy(color = color))
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        val scale = min(width / 96f, height / 32f)
        val saved = canvas.save()
        canvas.translate((width - 96 * scale) / 2f, (height - 32 * scale) / 2f)
        canvas.scale(scale, scale)
        painter.draw(canvas, ink)
        canvas.restoreToCount(saved)
    }

    private fun sample(taper: InkTaper, color: Int, elliptical: Boolean?): Stroke {
        val style = InkStyle(color, if (elliptical == null) 8f else 23f, taper,
            elliptical = elliptical == true, seed = 137)
        val samples = if (elliptical != null) listOf(Sample(Vec(48f, 16f), width = style.width)) else {
            val brush = BrushDynamics(style, filterPositions = false)
            var time = 0f
            for (index in 0..32) {
                val t = index / 32f
                time += 20 - 17 * t
                brush.add(Sample(Vec(6 + 84 * t, 16 + sin(2 * PI * t).toFloat() * 6), time = time.roundToLong()))
            }
            brush.samples
        }
        return Stroke(samples, style, id = "ink-picker-preview")
    }
}

private val inkStyleKeys = listOf(
    InkTaper.TAIL to "tail", InkTaper.VELOCITY to "velocity", InkTaper.NONE to "none",
    InkTaper.SMOOTH to "smooth", InkTaper.SOFT to "soft", InkTaper.NATURAL to "natural",
    InkTaper.CALLIGRAPHY to "calligraphy", InkTaper.INK_WASH to "inkWash"
)

internal fun InkSheet.strokeStyles(ui: InkUi, current: InkTaper, select: (InkTaper) -> Unit) {
    section(ui.tr("controls.penPalette.inkStyle"))
    add(strokePicker(ui, inkStyleKeys.map { (taper, key) -> taper to ui.tr("settings.inkOptions.style.$key") },
        current, 4, 64, tooltip = { _, index -> ui.tr("controls.penStylePicker.desc$index") },
        icon = { taper -> InkStrokeIcon(ui.context, taper, ui.text) }, select = select))
}

internal fun InkSheet.nibStyles(ui: InkUi, elliptical: Boolean, select: (Boolean) -> Unit): View {
    val group = ui.row(true).apply {
        addView(ui.label(ui.tr("controls.penPalette.nib"), 12f, ui.secondary, true).apply {
            setPaddingRelative(ui.context.dp(7), ui.context.dp(12), ui.context.dp(7), ui.context.dp(4))
        }, MATCH_PARENT, WRAP_CONTENT)
        addView(strokePicker(ui,
            listOf(false to ui.tr("controls.penPalette.round"), true to ui.tr("controls.penPalette.slantedEllipse")),
            elliptical, 2, 84, tooltip = { _, _ -> "" },
            icon = { slanted -> InkStrokeIcon(ui.context, InkTaper.NONE, ui.text, slanted) }, select = select),
            MATCH_PARENT, WRAP_CONTENT)
    }
    add(group)
    return group
}

private fun <T> strokePicker(
    ui: InkUi, items: List<Pair<T, String>>, current: T, columns: Int, cell: Int,
    tooltip: (T, Int) -> String, icon: (T) -> InkStrokeIcon, select: (T) -> Unit
): View {
    val context = ui.context
    val fontScale = context.resources.configuration.fontScale.coerceIn(1f, 2f)
    val grid = InkGrid(context, columns, (cell * fontScale).roundToInt(), spacingDp = 4).apply {
        layoutDirection = ui.strings.direction
    }
    val update = linkedMapOf<T, (Boolean) -> Unit>()
    var selected = current
    for ((index, item) in items.withIndex()) {
        val (option, name) = item
        val graphic = icon(option)
        val label = ui.label(name, 11f).apply {
            gravity = android.view.Gravity.CENTER
            maxLines = 2
            ellipsize = android.text.TextUtils.TruncateAt.END
            importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
        }
        val button = ui.row(true).apply {
            minimumHeight = context.dp(52)
            setPadding(context.dp(4), context.dp(4), context.dp(4), context.dp(4))
            contentDescription = name
            tooltipText = listOf(name, tooltip(option, index)).filter { it.isNotEmpty() }.joinToString("\n")
            importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_YES
            isFocusable = true
            addView(graphic, MATCH_PARENT, context.dp(22))
            addView(label, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
            setOnClickListener {
                if (option != selected) {
                    update.getValue(selected)(false)
                    update.getValue(option)(true)
                    selected = option
                    select(option)
                }
            }
        }
        update[option] = { active ->
            button.isSelected = active
            val selectedFill = if (ui.dark) 0xff176aaf.toInt() else ui.accent
            button.background = ui.clickable(if (active) selectedFill else ui.card, 6,
                if (active) selectedFill else ui.border)
            val color = if (active) Color.WHITE else ui.text
            graphic.tint(color)
            label.setTextColor(color)
        }
        update.getValue(option)(option == current)
        grid.addView(button)
    }
    return grid
}

/** Saturation/value plane and a separate hue rail. The hex field provides keyboard access. */
internal class InkColorField(context: Context) : View(context) {
    private val hsv = floatArrayOf(0f, 1f, 1f)
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val padding = context.dp(10).toFloat()
    private val trackHeight = context.dp(24).toFloat()
    private val fieldBottom get() = height - trackHeight - padding * 3
    private var hueDrag = false
    private val spectrum = IntArray(7) { Color.HSVToColor(floatArrayOf(it * 60f, 1f, 1f)) }
    private var saturation: LinearGradient? = null
    private var brightness: LinearGradient? = null
    private var hueScale: LinearGradient? = null
    var changed: (Int) -> Unit = {}

    private fun updateHue() {
        val end = width - padding
        if (end <= padding) return
        val hue = Color.HSVToColor(floatArrayOf(hsv[0], 1f, 1f))
        saturation = LinearGradient(padding, 0f, end, 0f, Color.WHITE, hue, Shader.TileMode.CLAMP)
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        if (w <= 2 * padding || fieldBottom <= padding) return
        updateHue()
        brightness = LinearGradient(0f, padding, 0f, fieldBottom, Color.TRANSPARENT, Color.BLACK, Shader.TileMode.CLAMP)
        hueScale = LinearGradient(padding, 0f, w - padding, 0f, spectrum, null, Shader.TileMode.CLAMP)
    }

    fun select(color: Int) {
        Color.colorToHSV(color, hsv)
        updateHue()
        invalidate()
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        setMeasuredDimension(MeasureSpec.getSize(widthMeasureSpec), resolveSize(context.dp(212), heightMeasureSpec))
    }

    override fun onDraw(canvas: Canvas) {
        val y = fieldBottom
        val end = width - padding
        if (end <= padding || y <= padding) return
        paint.style = Paint.Style.FILL
        paint.shader = saturation
        canvas.drawRect(padding, padding, end, y, paint)
        paint.shader = brightness
        canvas.drawRect(padding, padding, end, y, paint)
        val bottom = height - padding
        paint.shader = hueScale
        canvas.drawRoundRect(padding, bottom - trackHeight, end, bottom, 8f, 8f, paint)
        paint.shader = null
        paint.style = Paint.Style.STROKE
        val span = end - padding
        fun marker(x: Float, yy: Float) {
            paint.color = Color.BLACK
            paint.strokeWidth = context.dp(4).toFloat()
            canvas.drawCircle(x, yy, context.dp(7).toFloat(), paint)
            paint.color = Color.WHITE
            paint.strokeWidth = context.dp(2).toFloat()
            canvas.drawCircle(x, yy, context.dp(7).toFloat(), paint)
        }
        marker(padding + hsv[1] * span, padding + (1f - hsv[2]) * (y - padding))
        marker(padding + hsv[0] * span / 360f, bottom - trackHeight / 2f)
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (width <= 2 * padding || fieldBottom <= padding) return false
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                parent?.requestDisallowInterceptTouchEvent(true)
                hueDrag = event.y > fieldBottom + padding
            }
            MotionEvent.ACTION_UP -> { parent?.requestDisallowInterceptTouchEvent(false); performClick() }
            MotionEvent.ACTION_CANCEL -> { parent?.requestDisallowInterceptTouchEvent(false); return true }
            MotionEvent.ACTION_MOVE -> Unit
            else -> return true
        }
        val x = ((event.x - padding) / (width - 2 * padding)).coerceIn(0f, 1f)
        if (hueDrag) {
            hsv[0] = 359.99f * x
            updateHue()
        } else {
            hsv[1] = x
            hsv[2] = 1f - ((event.y - padding) / (fieldBottom - padding)).coerceIn(0f, 1f)
        }
        changed(Color.HSVToColor(hsv))
        invalidate()
        return true
    }

    override fun performClick(): Boolean { super.performClick(); return true }
}

internal fun BoardMenus.customColors(): List<Int> = host.preferences.getString("customInk", "")
    .orEmpty().split(',').mapNotNull(::parseInkColor).distinct().take(9)

private fun BoardMenus.storeColors(values: List<Int>) {
    host.preferences.edit().putString("customInk", values.distinct().take(9).joinToString(",", transform = ::hexColor)).apply()
}

internal fun BoardMenus.inkColor(color: Int) {
    board.inkColor = color
    if (drawingShape) board.invalidate()
    host.chrome.refresh()
}

internal fun BoardMenus.editColor(
    original: Int? = null,
    initialColor: Int = board.inkColor,
    back: (() -> Unit)? = null,
    applyColor: (Int) -> Unit = ::inkColor
) {
    val colors = customColors().toMutableList()
    val initial = original ?: initialColor
    host.sheet(tr("dialogs.color.header")) {
        parent(back)
        val field = InkColorField(host).apply {
            contentDescription = tr("dialogs.color.accessible")
            select(initial)
        }
        add(field)
        val chip = ui.label(hexColor(initial), bold = true).apply {
            gravity = android.view.Gravity.CENTER
            minimumHeight = host.dp(48)
        }
        fun updateChip(color: Int) {
            chip.text = hexColor(color)
            chip.background = ui.round(color, 9, ui.border)
            chip.setTextColor(if (Color.luminance(color) > .35f) Color.BLACK else Color.WHITE)
        }
        updateChip(initial)
        add(chip)
        val input = input(hexColor(initial), "#RRGGBB").apply {
            filters = arrayOf(InputFilter.LengthFilter(7))
            selectAll()
        }
        var picking = false
        field.changed = {
            picking = true
            input.setText(hexColor(it))
            input.setSelection(input.length())
            picking = false
        }
        input.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) = Unit
            override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) = Unit
            override fun afterTextChanged(s: Editable?) {
                val color = parseInkColor(s.toString()) ?: return
                input.error = null
                if (!picking) field.select(color)
                updateChip(color)
            }
        })
        choices(
            InkChoice(tr("board.common.cancel")) { dismiss(); back?.invoke() },
            InkChoice(tr("board.common.confirm"), "CheckMark", color = ui.accent) {
                val color = parseInkColor(input.text.toString())
                if (color == null) { input.error = "#RRGGBB"; return@InkChoice }
                if (original == null) colors.add(0, color) else colors[colors.indexOf(original)] = color
                storeColors(colors)
                applyColor(color)
                dismiss()
                back?.invoke()
            }
        )
        if (original != null) choices(
            InkChoice(tr("controls.colorPalette.deleteCustom"), "Delete", color = ui.danger) {
                colors.remove(original)
                storeColors(colors)
                dismiss()
                back?.invoke()
            }, columns = 1
        )
    }
}
