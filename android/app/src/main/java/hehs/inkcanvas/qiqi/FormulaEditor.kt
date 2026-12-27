package hehs.inkcanvas.qiqi

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.RectF
import android.graphics.Typeface
import android.text.Editable
import android.text.TextWatcher
import android.view.View
import android.widget.EditText
import hehs.inkcanvas.qiqi.board.BoardObject
import hehs.inkcanvas.qiqi.board.FormulaDrawing
import hehs.inkcanvas.qiqi.board.FormulaSource
import kotlin.math.roundToInt

/** Bounded native preview shared by the editor and the assistant's explicit formula action. */
internal class FormulaPreview(context: Context) : View(context) {
    private var formula: FormulaDrawing? = null
    private val area = RectF()
    private var title = ""
    private var ink = Color.BLACK
    private var hint = Color.GRAY

    constructor(ui: InkUi, heightDp: Int) : this(ui.context) {
        title = ui.tr("modules.geometry.plotWindow.formulaPreview")
        ink = ui.text
        hint = ui.secondary
        minimumHeight = context.dp(heightDp)
        background = ui.round(ui.card, 12, ui.border)
    }

    fun show(source: String, size: Float = 32f, example: Boolean = false) {
        formula = FormulaDrawing(source, size, if (example) hint else ink)
        contentDescription = title + " " + FormulaSource.preview(source)
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val inset = context.dp(9).toFloat()
        area.set(inset, inset, width - inset, height - inset)
        formula?.draw(canvas, area, resources.displayMetrics.density)
    }
}

private data class FormulaKey(val label: String, val prefix: String, val placeholder: String = "", val suffix: String = "") {
    /** Wrap an existing selection, or select the placeholder for immediate typing. */
    fun insert(field: EditText) {
        val text = field.text
        val start = minOf(field.selectionStart, field.selectionEnd).coerceIn(0, text.length)
        val end = maxOf(field.selectionStart, field.selectionEnd).coerceIn(start, text.length)
        val middle = if (placeholder.isEmpty() || end == start) placeholder else text.substring(start, end)
        val value = prefix + middle + suffix
        if (text.length - end + start + value.length > FormulaSource.MAX_EDITABLE) {
            field.error = "≤ ${FormulaSource.MAX_EDITABLE}"
            return
        }
        text.replace(start, end, value)
        field.requestFocus()
        val from = start + prefix.length
        if (start == end && middle.isNotEmpty()) field.setSelection(from, from + middle.length)
        else field.setSelection(start + value.length)
    }
}

private val formulaKeys = listOf(
    FormulaKey("a⁄b", "\\frac{", "a", "}{b}"), FormulaKey("√x", "\\sqrt{", "x", "}"),
    FormulaKey("x²", "{", "x", "}^{2}"), FormulaKey("xᵢ", "{", "x", "}_{i}"),
    FormulaKey("π", "\\pi "), FormulaKey("θ", "\\theta "), FormulaKey("±", "\\pm "), FormulaKey("≤", "\\leq "),
    FormulaKey("∑", "\\sum_{i=1}^{n} ", "i"), FormulaKey("∫", "\\int_0^1 ", "x", "\\,dx"),
    FormulaKey("( )", "\\left(", "x", "\\right)"),
    FormulaKey("2×2", "\\begin{bmatrix}", "a", "&b\\\\c&d\\end{bmatrix}")
)

internal fun BoardMenus.formulaEditor(editing: BoardObject? = null) {
    val title = tr(if (editing == null) "modules.infinite.objects.insertFormula" else "modules.infinite.objects.editFormula")
    host.sheet(title) {
        var size = editing?.textSize ?: 32f
        val compact = host.layout.height < 410 || (host.layout.compact && host.layout.height < 620)
        val preview = FormulaPreview(ui, when {
            compact -> 72
            host.layout.tablet -> 132
            else -> 100
        })
        val original = editing?.text.orEmpty()
        val oversized = original.length > FormulaSource.MAX_EDITABLE
        val label = tr("board.object.latexHeader")
        val example = "\\frac{a}{b}"
        lateinit var field: EditText
        fun refresh() {
            val value = field.text.toString()
            when {
                oversized && value.isEmpty() -> preview.show(original, size)
                value.isBlank() -> preview.show(example, size, example = true)
                else -> preview.show(value, size)
            }
        }
        mediaColumns({
            add(preview)
            if (oversized) section("$label · ${original.length} / ${FormulaSource.MAX_EDITABLE}")
            else if (!compact) section(label)
            val hint = if (oversized) tr("dialogs.common.replace") else example
            field = input(if (oversized) "" else original, hint, singleLine = false).apply {
                contentDescription = label
                minLines = if (compact) 1 else 2
                maxLines = 4
                typeface = Typeface.MONOSPACE
                textDirection = View.TEXT_DIRECTION_LTR
                addTextChangedListener(object : TextWatcher {
                    override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) = Unit
                    override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) = Unit
                    override fun afterTextChanged(s: Editable?) = refresh()
                })
            }
            refresh()
            val confirm = tr(if (oversized) "dialogs.common.replace" else "board.common.confirm")
            choices(InkChoice(confirm, "CheckMark", selected = true) {
                val value = field.text.toString()
                when {
                    value.isBlank() -> field.error = tr("board.aiCard.emptyLatex")
                    value.length > FormulaSource.MAX_EDITABLE -> field.error = "${value.length} / ${FormulaSource.MAX_EDITABLE}"
                    board.putFormula(value, size, editing) -> dismiss()
                    else -> field.error = tr("modules.infinite.objects.saveFailed", tr("board.aiCard.latexLabel"))
                }
            }, columns = 1)
        }, {
            choices(formulaKeys.map { key -> InkChoice(key.label) { key.insert(field) } }, columns = 4)
            slider(tr("board.object.fontSize"), size.roundToInt(), 8..maxOf(96, size.roundToInt())) {
                size = it.toFloat()
                refresh()
            }
        })
    }
}
