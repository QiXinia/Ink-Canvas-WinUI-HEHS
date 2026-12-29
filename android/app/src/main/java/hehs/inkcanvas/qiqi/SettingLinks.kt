package hehs.inkcanvas.qiqi

/** Search routes lead to the existing editor and never activate a tool or change a setting. */
internal enum class WritingEditor(val title: String, val glyph: String) {
    PRESSURE("settings.writing.pressureCurve.title", "Pen"),
    SCRIPT("settings.writing.smartScript.title", "Assistant"),
    PEN("controls.boardPenPalette.inkOptionsTitle", "PenPalette"),
    WASH("settings.writing.section.inkWash", "InkWashStroke"),
    MARKER("controls.boardPenPalette.highlighter", "Highlight"),
    ERASER("board.toolbar.eraser", "EraseTool"),
}

internal enum class WritingSetting(val editor: WritingEditor, val key: String) {
    SENSITIVITY(WritingEditor.PRESSURE, "settings.writing.pressureSensitivity.title"),
    MINIMUM(WritingEditor.PRESSURE, "settings.writing.pressureMin.title"),
    MAXIMUM(WritingEditor.PRESSURE, "settings.writing.pressureMax.title"),
    STYLE(WritingEditor.SCRIPT, "settings.writing.smartScript.style"),
    CHARACTER_SPACING(WritingEditor.SCRIPT, "settings.writing.smartScript.characterSpacing"),
    LINE_SPACING(WritingEditor.SCRIPT, "settings.writing.smartScript.lineSpacing"),
    OPTIMIZE_CJK(WritingEditor.SCRIPT, "settings.writing.smartScript.optimizeCjk"),
    STRAIGHTEN(WritingEditor.SCRIPT, "settings.writing.smartScript.straightenStrokes"),
    ALIGN_LINES(WritingEditor.SCRIPT, "settings.writing.smartScript.alignLines"),
    PEN_WIDTH(WritingEditor.PEN, "controls.boardPenPalette.penWidth"),
    PEN_COLOR(WritingEditor.PEN, "controls.colorPalette.penColors"),
    WASH_WIDTH(WritingEditor.WASH, "settings.writing.inkWashWidth.title"),
    WASH_COLOR(WritingEditor.WASH, "settings.writing.inkWashColor.title"),
    WASH_DRYNESS(WritingEditor.WASH, "settings.writing.inkWashDryness.title"),
    WASH_FLATNESS(WritingEditor.WASH, "settings.writing.inkWashFlatness.title"),
    WASH_ANGLE(WritingEditor.WASH, "settings.writing.inkWashAngle.title"),
    MARKER_WIDTH(WritingEditor.MARKER, "controls.boardPenPalette.highlighterWidth"),
    MARKER_OPACITY(WritingEditor.MARKER, "controls.boardPenPalette.highlighterOpacity"),
    STROKE_ERASE(WritingEditor.ERASER, "controls.eraserPalette.wholeStroke"),
    AREA_ERASE(WritingEditor.ERASER, "controls.eraserPalette.area"),
    LASSO_ERASE(WritingEditor.ERASER, "controls.eraserPalette.lasso"),
}

internal data class SettingLink(
    val label: String,
    val parent: String,
    val glyph: String,
    val index: String,
    val nested: Boolean,
    val open: () -> Unit,
) {
    val normalized = label.settingsText()
}

/** Localize once per settings session. Filtering as the user types only compares normalized strings. */
internal fun BoardMenus.settingLinks(
    rows: List<SettingsRow>,
    showRow: (SettingsRow) -> Unit,
    showChild: (WritingSetting) -> Unit,
): List<SettingLink> {
    val links = rows.map { row ->
        val label = tr(row.title)
        val page = tr(row.page.title)
        SettingLink(label, page, row.page.glyph, "$label ${row.id} ${row.terms} $page".settingsText(), false) {
            showRow(row)
        }
    }
    val writing = tr(SettingsPage.WRITING.title)
    return links + WritingSetting.entries.map { setting ->
        val label = tr(setting.key)
        val parent = tr(setting.editor.title)
        val index = "$label ${setting.key} $parent $writing".settingsText()
        SettingLink(label, parent, setting.editor.glyph, index, true) { showChild(setting) }
    }
}
