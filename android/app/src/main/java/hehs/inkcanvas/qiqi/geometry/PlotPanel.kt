package hehs.inkcanvas.qiqi.geometry

import android.graphics.Typeface
import android.text.InputType
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.SeekBar
import hehs.inkcanvas.qiqi.*
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.roundToInt

internal fun PlotDefinition.display() = if (kind == PlotKind.PARAMETRIC) "$formula  ·  $second" else formula

private fun GeometrySession.plotString(key: String) = str("modules.geometry.plotWindow." + key)
private fun GeometrySession.tableString(key: String) = str("modules.geometry.functionTable." + key)

internal fun GeometrySession.plotOptions() = sheet(str("app.menu.formulaPlot")) {
    val def = plot.value
    choices(InkChoice(plotString("formula"), "Edit") { dismiss(); editFormula(def) },
        InkChoice(plotString("newShape"), "ConstructionPolygon") { dismiss(); examples() },
        InkChoice(plotString("coordinateRange"), "ZoomIn") { dismiss(); editRanges() },
        InkChoice(plotString("parametersABC"), "ParameterSliders") { dismiss(); editParameters() },
        InkChoice(plotString("insertAxes"), "CoordinateAxes", def.axes) { dismiss(); changePlot(def.copy(axes = !def.axes)) },
        InkChoice(str("modules.geometry.contextMenu.showGrid"), "CoordinateGrid", surface.showGrid) {
            surface.showGrid = !surface.showGrid
            surface.invalidate()
            dismiss()
        },
        InkChoice(tableString("tableTitle"), "BulletedList") { dismiss(); valueTable() })
}

internal fun GeometrySession.examples() = sheet(plotString("newShape")) {
    for (kind in PlotKind.entries) {
        section(str("controls.formulaPlot." + kind.key))
        choices(PlotDefinition.examples.filter { it.kind == kind }.map { def ->
            InkChoice(def.display(), selected = plot.value == def) { dismiss(); changePlot(def) }
        }, columns = 1)
    }
}

internal fun GeometrySession.editFormula(def: PlotDefinition) {
    sheet(plotString("formula")) {
        val title = str("controls.formulaPlot." + def.kind.key)
        val first = input(def.formula, title)
        val second = input(def.second, "y(t)")
        for (box in listOf(first, second)) {
            box.inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
            box.typeface = Typeface.MONOSPACE
            box.layoutDirection = View.LAYOUT_DIRECTION_LTR
            box.textDirection = View.TEXT_DIRECTION_LTR
        }
        var kind = def.kind
        second.visibility = if (kind == PlotKind.PARAMETRIC) View.VISIBLE else View.GONE
        val hint = text("")
        fun select(next: PlotKind) {
            kind = next
            second.visibility = if (kind == PlotKind.PARAMETRIC) View.VISIBLE else View.GONE
            hint.text = str("modules.geometry.plotCompiler." + kind.key + "Variables")
        }
        select(kind)
        val row = ui.row()
        fun tabs() {
            row.removeAllViews()
            for (mode in PlotKind.entries) {
                row.addView(ui.action(str("controls.formulaPlot." + mode.key), "", selected = mode == kind) {
                    select(mode)
                    for (i in 0 until row.childCount) row.getChildAt(i).isSelected = i == kind.ordinal
                    row.post { tabs() }
                }, LinearLayout.LayoutParams(0, activity.dp(48), 1f))
            }
        }
        tabs()
        add(row)
        choices(InkChoice(str("controls.selectionToolbar.apply"), "CheckMark") {
            val next = def.copy(kind = kind, formula = first.text.toString().trim(), second = second.text.toString().trim())
            if (runCatching { next.compile() }.isFailure) {
                first.error = str("modules.geometry.plotDefinition.invalidFormula")
            } else { dismiss(); changePlot(next) }
        }, InkChoice(plotString("newShape"), "ConstructionPolygon") { dismiss(); examples() })
        section(plotString("formulaKeyboard"))
        choices(listOf("x", "y", "t", "π", "a", "b", "c", "=", "+", "-", "*", "/", "(", ")", "^", "²",
            "sin(", "cos(", "tan(", "sqrt(", "abs(", "ln(", "exp(", "log(").map { token ->
            InkChoice(token) {
                val input = if (second.isFocused && kind == PlotKind.PARAMETRIC) second else first
                val start = minOf(input.selectionStart, input.selectionEnd).coerceAtLeast(0)
                val end = maxOf(input.selectionStart, input.selectionEnd).coerceAtLeast(start)
                input.requestFocus()
                input.text.replace(start, end, token)
            }
        }, columns = 4)
    }
}

internal fun GeometrySession.editParameters() = sheet(plotString("parametersABC")) {
    val def = plot.value
    val a = field("a", def.a)
    val b = field("b", def.b)
    val c = field("c", def.c)
    choices(InkChoice(str("controls.selectionToolbar.apply"), "CheckMark") {
        val values = listOf(a, b, c).map { input ->
            input.scalar() ?: run {
                input.error = str("modules.geometry.plotDefinition.outOfRange")
                return@InkChoice
            }
        }
        dismiss()
        changePlot(def.copy(a = values[0], b = values[1], c = values[2]))
    }, columns = 1)
}

internal fun GeometrySession.editRanges() = sheet(plotString("coordinateRange")) {
    val def = plot.value
    val titles = listOf("xMin", "xMax", "yMin", "yMax", "tMin", "tMax")
    val values = listOf(def.xMin, def.xMax, def.yMin, def.yMax, def.tMin, def.tMax)
    val count = if (def.kind == PlotKind.CARTESIAN) 4 else 6
    val fields = List(count) { i -> field(plotString(titles[i]), values[i]) }
    choices(InkChoice(str("controls.selectionToolbar.apply"), "CheckMark") {
        val data = values.toMutableList()
        fields.forEachIndexed { i, input ->
            data[i] = input.scalar() ?: run {
                input.error = str("modules.geometry.plotDefinition.outOfRange")
                return@InkChoice
            }
            if (i % 2 == 1 && data[i] - data[i - 1] < 1e-7) {
                input.error = str("modules.geometry.plotDefinition.maxLessThanMin")
                return@InkChoice
            }
        }
        dismiss()
        changePlot(def.copy(xMin = data[0], xMax = data[1], yMin = data[2], yMax = data[3], tMin = data[4], tMax = data[5]))
    }, columns = 1)
}

internal fun GeometrySession.plotInspector(column: LinearLayout, portrait: Boolean) {
    val def = plot.value
    if (!portrait) {
        column.addView(ui.action(def.display(), "Edit", selected = true) { editFormula(def) })
        column.addView(ui.action(plotString("parametersABC"), "Edit") { editParameters() })
    } else if (column.layoutParams.height >= activity.dp(196)) {
        val header = ui.row()
        header.addView(ui.action(plotString("parametersABC"), "Edit", tinted = true) { editParameters() },
            LinearLayout.LayoutParams(0, activity.dp(48), 1f))
        header.addView(ui.action(plotString("coordinateRange"), "ZoomIn") { editRanges() },
            LinearLayout.LayoutParams(0, activity.dp(48), 1f))
        column.addView(header, MATCH_PARENT, activity.dp(48))
    }
    fun slider(name: String, value: Double, next: (Double) -> PlotDefinition) {
        val format = java.text.NumberFormat.getNumberInstance(java.util.Locale.forLanguageTag(ui.strings.tag)).apply {
            isGroupingUsed = false
            maximumFractionDigits = 9
        }
        fun label(v: Double) = listOf(name, format.format(v)).joinToString(" = ")
        val title = ui.label(label(value), 14f, ui.accent)
        val span = max(10.0, abs(value))
        val slider = SeekBar(activity).apply {
            contentDescription = name
            max = 200
            progress = ((1 + value / span) * 100).roundToInt()
            setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                private var tracking = false
                private fun at(n: Int) = (n - 100) * span / 100
                override fun onProgressChanged(view: SeekBar, n: Int, user: Boolean) {
                    if (!user) return
                    title.text = label(at(n))
                    if (!tracking) view.post { if (plot.value == def) changePlot(next(at(n))) }
                }
                override fun onStartTrackingTouch(view: SeekBar) { tracking = true }
                override fun onStopTrackingTouch(view: SeekBar) {
                    tracking = false
                    changePlot(next(at(view.progress)))
                }
            })
        }
        if (portrait) {
            val line = ui.row()
            title.setPaddingRelative(activity.dp(10), 0, 0, 0)
            line.addView(title, activity.dp(94), MATCH_PARENT)
            line.addView(slider, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f))
            column.addView(line, MATCH_PARENT, activity.dp(48))
        } else {
            column.addView(title)
            column.addView(slider, MATCH_PARENT, activity.dp(48))
        }
    }
    slider("a", def.a) { def.copy(a = it) }
    slider("b", def.b) { def.copy(b = it) }
    slider("c", def.c) { def.copy(c = it) }
    if (portrait) return
    column.addView(ui.action(plotString("coordinateRange"), "ZoomIn", tinted = true) { editRanges() })
    column.addView(ui.label("x ∈ [" + number(def.xMin, 6) + ", " + number(def.xMax, 6) + "]"))
    column.addView(ui.label("y ∈ [" + number(def.yMin, 6) + ", " + number(def.yMax, 6) + "]"))
    column.addView(ui.action(tableString("tableTitle"), "BulletedList") { valueTable() })
}

internal fun GeometrySession.valueTable() {
    val def = plot.value
    val values = runCatching { PlotValues(def) }.getOrNull()
    if (values == null) { editFormula(def); return }
    sheet(tableString("tableTitle")) {
        text(def.display())
        val start = field(values.variable + " · " + tableString("start"), values.min)
        val end = field(values.variable + " · " + tableString("end"), values.max)
        val step = field(tableString("step"), (values.max - values.min) / 20)
        val y: EditText? = if (values.implicit) field("y", 0.0) else null
        choices(InkChoice(tableString("valueTable"), "BulletedList") {
            val data = runCatching {
                values.table(checkNotNull(start.scalar()), checkNotNull(end.scalar()),
                    checkNotNull(step.scalar()), if (y == null) 0.0 else checkNotNull(y.scalar()))
            }.getOrNull()
            if (data == null) step.error = tableString("tooManyValues")
            else {
                dismiss()
                sheet(tableString("tableTitle")) {
                    text(def.display())
                    val heading = when {
                        values.implicit -> "x    F(x, y)"
                        values.variable == "t" -> "t    x    y"
                        else -> "x    y"
                    }
                    section(heading)
                    text(data.joinToString("\n") { (n, p) ->
                        val t = if (values.variable == "t") number(n, 6) + "    " else ""
                        t + number(p.x, 7) + "    " + number(p.y, 7)
                    }).apply { typeface = Typeface.MONOSPACE; setTextIsSelectable(true) }
                }
            }
        }, columns = 1)
    }
}
