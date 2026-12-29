package hehs.inkcanvas.qiqi.livescan

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.view.Gravity
import android.view.View
import android.widget.HorizontalScrollView
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.dp
import hehs.inkcanvas.qiqi.plugins.VisualizerPackage
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract as Contract
import java.util.Locale

/** One thumb-sized strip, shared by portrait, landscape and tablet inspection. */
internal class VisualizerPalette(context: Context, labels: Map<String, String>, pack: VisualizerPackage) :
    HorizontalScrollView(context) {
    private val row = LinearLayout(context).apply { gravity = Gravity.CENTER }
    private val colors = mutableListOf<View>()
    private val sizes = mutableListOf<View>()
    private val compactWidth = Sample(null, null)
    var color = pack.palette.first()
        private set
    var weight = pack.strokeWidths[pack.strokeWidths.size / 2]
        private set

    init {
        isHorizontalScrollBarEnabled = false
        isFillViewport = true
        setBackgroundColor(0xff20242b.toInt())
        addView(row, LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.MATCH_PARENT))
        for (entry in pack.palette) {
            val chip = Sample(entry, null).apply {
                contentDescription = labels.getValue(Contract.COLOR) + " " + String.format(Locale.ROOT, "#%06X", entry and 0xffffff)
                isSelected = entry == color
                setOnClickListener {
                    color = entry
                    colors.forEach { it.isSelected = it === this }
                    sizes.forEach { it.invalidate() }
                    compactWidth.invalidate()
                }
            }
            colors.add(chip)
            row.addView(chip, context.dp(44), context.dp(48))
        }
        row.addView(View(context).apply { setBackgroundColor(0x50ffffff) },
            LinearLayout.LayoutParams(context.dp(1), context.dp(24)).apply {
                marginStart = context.dp(3)
                marginEnd = context.dp(3)
            })
        for (width in pack.strokeWidths) {
            val chip = Sample(null, width).apply {
                contentDescription = labels.getValue(Contract.WIDTH) + " " + width
                isSelected = width == weight
                setOnClickListener {
                    weight = width
                    compactWidth.contentDescription = labels.getValue(Contract.WIDTH) + " " + weight
                    compactWidth.invalidate()
                    sizes.forEach { it.isSelected = it === this }
                }
            }
            sizes.add(chip)
            row.addView(chip, context.dp(44), context.dp(48))
        }
        compactWidth.apply {
            isSelected = true
            contentDescription = labels.getValue(Contract.WIDTH) + " " + weight
            setOnClickListener { sizes[(pack.strokeWidths.indexOf(weight) + 1) % sizes.size].performClick() }
        }
        row.addView(compactWidth, context.dp(48), context.dp(48))
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val compact = MeasureSpec.getSize(widthMeasureSpec) < context.dp(359)
        sizes.forEach { it.visibility = if (compact) GONE else VISIBLE }
        compactWidth.visibility = if (compact) VISIBLE else GONE
        super.onMeasure(widthMeasureSpec, heightMeasureSpec)
    }

    fun setInteractive(active: Boolean) {
        compactWidth.isEnabled = active
        for (chip in colors + sizes) chip.isEnabled = active
    }

    private inner class Sample(private val sample: Int?, private val sampleWidth: Int?) : View(context) {
        private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply { strokeCap = Paint.Cap.ROUND }
        init { isFocusable = true }
        override fun drawableStateChanged() { super.drawableStateChanged(); invalidate() }
        override fun onDraw(canvas: Canvas) {
            val x = width / 2f
            val y = height / 2f
            paint.style = Paint.Style.FILL
            paint.color = if (isPressed || isSelected || isFocused) 0xff3f4856.toInt() else Color.TRANSPARENT
            val radius = context.dp(18).toFloat()
            canvas.drawCircle(x, y, radius, paint)
            if (isSelected || isFocused) {
                paint.color = if (isFocused) Color.WHITE else 0xff79caff.toInt()
                paint.style = Paint.Style.STROKE
                paint.strokeWidth = context.dp(2).toFloat()
                canvas.drawCircle(x, y, radius, paint)
                paint.style = Paint.Style.FILL
            }
            paint.color = sample ?: color
            if (sample != null) canvas.drawCircle(x, y, context.dp(12).toFloat(), paint)
            else {
                paint.strokeWidth = context.dp(sampleWidth ?: weight).toFloat()
                canvas.drawLine(x - context.dp(9), y, x + context.dp(9), y, paint)
            }
        }
    }
}
