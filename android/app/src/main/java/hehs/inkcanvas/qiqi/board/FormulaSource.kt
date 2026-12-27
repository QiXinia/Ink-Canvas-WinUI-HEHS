package hehs.inkcanvas.qiqi.board

/** Editing and display budgets are independent from the original ICINK payload. */
internal object FormulaSource {
    const val MAX_EDITABLE = FormulaSymbols.MAX_EDITABLE

    fun preview(text: String, limit: Int = 240): String {
        if (text.length <= limit) return text
        require(limit > 0)
        val end = if (text[limit - 1].isHighSurrogate() && text[limit].isLowSurrogate()) limit - 1 else limit
        return text.substring(0, end) + "…"
    }
}
