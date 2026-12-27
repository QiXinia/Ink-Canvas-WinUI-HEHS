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
import hehs.inkcanvas.qiqi.board.BrushDynamics
import hehs.inkcanvas.qiqi.board.InkBoard
import hehs.inkcanvas.qiqi.board.InkPainter
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import kotlin.math.PI
import kotlin.math.min
import kotlin.math.sin

internal fun hexColor(value: Int) = "#%06X".format(java.util.Locale.ROOT, value and 0xFFFFFF)

internal fun parseInkColor(value: String): Int? {
    val digits = value.trim().removePrefix("#")
    if (digits.length != 6 || digits.any { it !in "0123456789abcdefABCDEF" }) return null
    return digits.toInt(16) or 0xff000000.toInt()
}

/** Real brush filtering, taper and Ink Wash geometry rendered at the selected nib size. */
internal class InkSamplePreview(context: Context) : View(context) {
    private val painter = InkPainter()
    private var sample: Stroke? = null
    private var style = InkStyle()

    fun refresh(board: InkBoard) {
        style = board.style(board.tool).copy(seed = 411)
        sample = null
        invalidate()
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        setMeasuredDimension(MeasureSpec.getSize(widthMeasureSpec), resolveSize(context.dp(78), heightMeasureSpec))
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) { sample = null }

    private fun create(width: Float, height: Float): Stroke {
        val pen = BrushDynamics(style)
        val inset = min(width * .18f, 15f + style.width * .5f)
        val amplitude = (height - style.width).coerceAtLeast(10f) * .29f
        for (i in 0..132) {
            val t = i / 132f
            val y = height / 2f + amplitude * sin(4.3 * PI * t + .6).toFloat()
            pen.add(Sample(Vec(inset + t * (width - inset * 2), y), time = 6L * i))
        }
        return Stroke(pen.samples, style, id = "brush-preview")
    }

    override fun onDraw(canvas: Canvas) {
        if (width <= 0 || height <= 0) return
        val scale = min(resources.displayMetrics.density, height / (style.width * 1.55f))
        val stroke = sample ?: create(width / scale, height / scale).also { sample = it }
        canvas.drawColor(if (Color.luminance(style.color) > .64f && !style.highlighter) 0xff202937.toInt()
            else 0xfff5f7fa.toInt())
        val state = canvas.save()
        canvas.scale(scale, scale)
        painter.draw(canvas, stroke)
        canvas.restoreToCount(state)
    }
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
    host.chrome.refresh()
}

internal fun BoardMenus.editColor(original: Int? = null) {
    val colors = customColors().toMutableList()
    val initial = original ?: board.inkColor
    host.sheet(tr("dialogs.color.header")) {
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
            InkChoice(tr("board.common.cancel")) { dismiss() },
            InkChoice(tr("board.common.confirm"), "CheckMark", color = ui.accent) {
                val color = parseInkColor(input.text.toString())
                if (color == null) { input.error = "#RRGGBB"; return@InkChoice }
                if (original == null) colors.add(0, color) else colors[colors.indexOf(original)] = color
                storeColors(colors)
                inkColor(color)
                dismiss()
            }
        )
        if (original != null) choices(
            InkChoice(tr("controls.colorPalette.deleteCustom"), "Delete", color = ui.danger) {
                colors.remove(original)
                storeColors(colors)
                dismiss()
            }, columns = 1
        )
    }
}
