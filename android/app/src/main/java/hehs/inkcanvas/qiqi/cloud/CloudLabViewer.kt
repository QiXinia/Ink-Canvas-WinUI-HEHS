package hehs.inkcanvas.qiqi.cloud

import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.LinearLayout
import android.widget.ScrollView
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.dp
import hehs.inkcanvas.qiqi.features.FeatureWindow
import hehs.inkcanvas.qiqi.lab.LabSeries
import java.text.DecimalFormat
import java.text.DecimalFormatSymbols
import java.text.NumberFormat
import java.util.Locale
import kotlin.math.abs

/** A transient, read-only viewport. Closing it releases the frame and all sample views. */
internal class CloudLabViewer(private val host: FeatureHost, private val title: String, private val back: () -> Unit) {
    private val ui = host.ui
    private val context = host.activity
    private val window = FeatureWindow(host, title, ::navigateBack)
    private val plot = Plot()
    private val body = ui.row(true)
    private val axis = ui.label("", 13f, ui.secondary)
    private val status = ui.label(host.str("app.presentation.noData"), 14f, ui.secondary)
    private val legend = ui.row(true)
    private val chart = ui.row(true)
    private val tableButton = ui.action(host.str("app.presentation.viewSamples"), "ViewAll", caption = false) {
        if (frame != null) {
            snapshot = if (snapshot == null) frame else null
            page = 0
            render()
        }
    }.apply { isEnabled = false }
    private var frame: LabSeries? = null
    private var snapshot: LabSeries? = null
    private var page = 0
    private val locale = Locale.forLanguageTag(ui.strings.tag)
    private val number = NumberFormat.getNumberInstance(locale).apply {
        isGroupingUsed = false
        maximumFractionDigits = 6
    }
    private val scientific = DecimalFormat("0.#####E0", DecimalFormatSymbols.getInstance(locale))

    private fun numeric(value: Double) = if (value != 0.0 && (abs(value) < 1e-6 || abs(value) >= 1e7))
        scientific.format(value) else number.format(value)

    private fun chartHeight() = context.dp(if (host.layout.tablet) (host.layout.height - 190).coerceIn(320, 520) else 230)

    fun show() {
        window.document = true
        val header = ui.row()
        val side = context.dp(48)
        header.addView(ui.action(host.str("dialogs.common.back"), "ChevronLeft", caption = false, action = ::navigateBack), side, side)
        header.addView(ui.label(title, 18f, bold = true).apply {
            maxLines = 2
            gravity = Gravity.CENTER_VERTICAL
        }, LinearLayout.LayoutParams(0, side, 1f))
        header.addView(tableButton, side, side)
        window.panel.addView(header, MATCH_PARENT, WRAP_CONTENT)
        window.panel.addView(status, MATCH_PARENT, WRAP_CONTENT)
        window.panel.addView(ScrollView(context).apply { addView(body, MATCH_PARENT, WRAP_CONTENT) },
            LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        chart.addView(plot, MATCH_PARENT, chartHeight())
        chart.addView(axis, MATCH_PARENT, WRAP_CONTENT)
        chart.addView(legend, MATCH_PARENT, WRAP_CONTENT)
        render()
        window.show()
        window.fit()
    }

    fun layoutChanged() {
        plot.layoutParams = plot.layoutParams.apply { height = chartHeight() }
        window.fit()
    }

    private fun navigateBack() {
        if (snapshot == null) back() else {
            snapshot = null
            render()
        }
    }

    fun showFrame(series: LabSeries) {
        frame = series
        tableButton.isEnabled = true
        status.text = host.str(if (series.json.getBoolean("running")) "app.presentation.labRunning" else "app.presentation.labPaused")
        if (snapshot == null) render()
    }

    private fun label(name: String, unit: String) = if (unit.isBlank()) name else "$name ($unit)"

    private fun render() {
        val tableLabel = host.str(if (snapshot == null) "app.presentation.viewSamples" else "app.presentation.viewChart")
        tableButton.contentDescription = tableLabel
        tableButton.tooltipText = tableLabel
        body.removeAllViews()
        val series = snapshot ?: frame ?: return
        val json = series.json
        val channels = json.getJSONArray("channels")
        val x = json.getJSONArray("x")
        val xLabel = label(json.getString("xName"), json.getString("xUnit"))
        val labels = List(channels.length()) { i -> channels.getJSONObject(i).let { label(it.getString("name"), it.getString("unit")) } }
        if (snapshot == null) {
            val xValues = (0 until x.length()).map(x::getDouble)
            axis.text = "$xLabel · ${numeric(xValues.min())} – ${numeric(xValues.max())}"
            legend.removeAllViews()
            labels.forEachIndexed { i, name -> legend.addView(ui.label(name, 14f, plot.color(i), true)) }
            plot.series = series
            plot.contentDescription = listOf(title, xLabel, labels.joinToString(", ")).joinToString(" · ")
            body.addView(chart, MATCH_PARENT, WRAP_CONTENT)
            return
        }
        val rows = 8
        page = page.coerceIn(0, (series.sampleCount - 1) / rows)
        val start = page * rows
        val end = (start + rows).coerceAtMost(series.sampleCount)
        body.addView(ui.label(host.str("app.presentation.chartDataRows", start + 1, end, series.sampleCount), 14f, bold = true))
        for (i in start until end) {
            val text = buildList {
                add("$xLabel  ${numeric(x.getDouble(i))}")
                for ((index, name) in labels.withIndex()) {
                    val values = channels.getJSONObject(index).getJSONArray("values")
                    add("$name  ${numeric(values.getDouble(i))}")
                }
            }.joinToString("   ·   ")
            body.addView(ui.label(text, 14f).apply {
                setPadding(context.dp(8), context.dp(12), context.dp(8), context.dp(12))
                if (i % 2 == 0) setBackgroundColor(ui.card)
            }, MATCH_PARENT, WRAP_CONTENT)
        }
        val actionBar = ui.row()
        actionBar.addView(ui.action(host.str("app.courseware.previousPage"), "ChevronLeft", caption = false,
            enabled = page > 0) { page--; render() }, context.dp(48), context.dp(48))
        actionBar.addView(ui.action(host.str("app.courseware.nextPage"), "ChevronRight", caption = false,
            enabled = end < series.sampleCount) { page++; render() }, context.dp(48), context.dp(48))
        body.addView(actionBar)
    }

    fun close() {
        frame = null
        snapshot = null
        plot.series = null
        body.removeAllViews()
        window.dismiss()
    }

    private inner class Plot : View(context) {
        private val colors = if (ui.dark) intArrayOf(0xff78c5ff.toInt(), 0xffffaa75.toInt(), 0xff76dbbe.toInt(),
            0xffdcb5ff.toInt(), 0xfff4d166.toInt(), 0xffff9abb.toInt()) else intArrayOf(0xff126bba.toInt(),
            0xffa84419.toInt(), 0xff0a795d.toInt(), 0xff7744aa.toInt(), 0xff80600b.toInt(), 0xffa83564.toInt())
        private val pen = Paint(Paint.ANTI_ALIAS_FLAG)
        private val path = Path()
        var series: LabSeries? = null
            set(value) { field = value; invalidate() }

        fun color(index: Int) = colors[index]

        override fun onDraw(canvas: Canvas) {
            super.onDraw(canvas)
            val data = series ?: return
            val samples = data.sampleCount
            val x = data.json.getJSONArray("x")
            val channels = data.json.getJSONArray("channels")
            val values = List(channels.length()) { channel -> channels.getJSONObject(channel).getJSONArray("values") }
            val xs = DoubleArray(samples) { x.getDouble(it) }
            val ys = values.map { points -> DoubleArray(samples) { points.getDouble(it) } }
            val xMin = xs.min()
            val low = ys.minOf { it.min() }
            val high = ys.maxOf { it.max() }
            val flatMargin = if (high == low) maxOf(.01, abs(high) * .05) else 0.0
            val yMin = low - flatMargin
            val xSpan = (xs.max() - xMin).takeIf { it > 0 } ?: 1.0
            val ySpan = high + flatMargin - yMin
            val pad = context.dp(14).toFloat()
            pen.textSize = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, 12f, resources.displayMetrics)
            val ticks = List(5) { numeric(yMin + (4 - it) * ySpan / 4) }
            val left = (ticks.maxOf(pen::measureText) + 2 * pad).coerceAtMost(width * .36f)
            val w = (width - left - pad).coerceAtLeast(1f)
            val h = (height - 2 * pad).coerceAtLeast(1f)
            canvas.drawColor(ui.card)
            pen.strokeWidth = context.dp(1).toFloat()
            for ((i, label) in ticks.withIndex()) {
                val y = pad + i * h / 4
                pen.color = ui.border
                canvas.drawLine(left, y, left + w, y, pen)
                pen.color = ui.secondary
                canvas.drawText(label, pad * .5f, y - (pen.ascent() + pen.descent()) / 2, pen)
            }
            for ((channel, points) in ys.withIndex()) {
                path.reset()
                pen.color = color(channel)
                pen.strokeWidth = context.dp(2).toFloat()
                for (i in points.indices) {
                    val px = left + ((xs[i] - xMin) / xSpan).toFloat() * w
                    val py = pad + (1 - (points[i] - yMin) / ySpan).toFloat() * h
                    if (i == 0) path.moveTo(px, py) else path.lineTo(px, py)
                    if (samples <= 3) {
                        pen.style = Paint.Style.FILL
                        canvas.drawCircle(px, py, context.dp(3).toFloat(), pen)
                    }
                }
                pen.style = Paint.Style.STROKE
                canvas.drawPath(path, pen)
            }
            pen.style = Paint.Style.FILL
        }
    }
}
