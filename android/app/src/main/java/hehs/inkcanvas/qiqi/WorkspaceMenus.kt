package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.BoardBackground
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.MAX_LAYERS
import hehs.inkcanvas.qiqi.board.MAX_PAGES
import kotlin.math.roundToInt

internal fun BoardMenus.file() {
    host.sheet(tr("board.more.file")) {
        choices(
            option("mobile.quickNote", "Edit") { files.newBoard() },
            option("board.common.save", "Save") { files.export(OutputKind.BOARD) },
            option("board.more.openTooltip", "OpenFile") { files.openBoard() },
            option("app.module.library", "Library") { files.library.open() },
            option("controls.boardLibrary.historySnapshots", "History") { files.library.open(true) },
            option("mobile.share", "Share") { share() }
        )
        if (!host.layout.tablet && host.layout.phoneHeaderSlots().pageWidth == 0)
            choices(option("board.more.pageManagement", "Pages") { pages() }, columns = 1)
        section(tr("modules.infinite.command.insert"))
        choices(
            option("modules.other.visualizer.toolbar.capture", "Camera") { host.capture() },
            option("board.more.insertImage", "ImageExport") { files.chooseImage() },
            option("board.file.insertPdf", "PDF") { files.choosePdf() },
            option("board.file.insertVideo", "Video") { files.chooseVideo() }
        )
        extensionsFor(this)
        section(tr("dialogs.common.export"))
        choices(
            option("mobile.exportImage", "ImageExport") { files.export(OutputKind.IMAGE) },
            InkChoice("PDF", "PDF") { dismiss(); files.export(OutputKind.PDF) }
        )
    }
}

internal fun BoardMenus.share() {
    host.sheet(tr("mobile.share")) {
        choices(
            option("board.image.pngFileType", "ImageExport") { files.export(OutputKind.IMAGE, share = true) },
            InkChoice("PDF", "PDF") { dismiss(); files.export(OutputKind.PDF, share = true) },
            InkChoice("Ink Canvas (.icink)", "Handwriting") {
                dismiss()
                files.export(OutputKind.BOARD, share = true)
            },
            columns = 1
        )
    }
}

private fun BoardMenus.extensionsFor(sheet: InkSheet) {
    val actions = host.features.actions
    if (actions.isNotEmpty()) {
        sheet.section(tr("board.more.subjectsAndExtensions"))
        sheet.choices(actions.map { action ->
            val glyph = when (action.id) {
                "courseware" -> "Document"
                "assistant" -> "Contact"
                "scanner" -> "Camera"
                "geometry" -> "Shapes"
                "classroom" -> "People"
                "cloud" -> "SyncFolder"
                "uink" -> "Handwriting"
                else -> "SyncFolder"
            }
            InkChoice(action.title, glyph) { sheet.dismiss(); action.run() }
        })
    }
}

internal fun BoardMenus.more() {
    host.sheet(tr("board.more.title")) {
        if (!host.layout.tablet) {
            choices(
                option("mobile.quickNote", "Edit") { files.newBoard() },
                option("board.more.insertImage", "ImageExport") { files.chooseImage() },
                option("modules.other.visualizer.toolbar.capture", "Camera") { host.capture() },
                option("board.file.insertPdf", "PDF") { files.choosePdf() }
            )
        }
        if (!host.layout.tablet && (host.layout.barCapacity < 6 || host.layout.compactSelection && board.hasSelection)) {
            choices(
                option("board.dock.pen", "PenPalette", writing) { pickPen() },
                option("controls.boardPenPalette.highlighter", "Highlight", board.tool == InkTool.HIGHLIGHTER) { pickHighlighter() },
                option("board.toolbar.eraser", "EraseTool", board.tool == InkTool.ERASER) { pickEraser() },
                option("board.more.pageManagement", "Pages") { pages() }
            )
        }
        section(tr("board.more.quickTools"))
        choices(
            option("board.toolbar.shape", "DialShape3") { shapes() },
            option("app.courseware.text", "KeyboardClassic") { textEditor() },
            option("modules.infinite.objects.insertFormula", "∑") { formulaEditor() },
            option("board.toolbar.select", "Click", selecting) { selection() },
            option("board.more.laser", "Laser", board.tool == InkTool.LASER) { tool(InkTool.LASER) },
            option("board.toolbar.undo", "Undo", enabled = board.canUndo) { board.undo() },
            option("board.toolbar.redo", "Redo", enabled = board.canRedo) { board.redo() }
        )
        extensionsFor(this)
        section(tr("board.more.canvasAndView"))
        choices(
            option("board.more.file", "Folder") { file() },
            option("board.more.pageManagement", "ViewAll") { pages() },
            option("board.more.canvasPaper", "BackgroundToggle") { canvas() },
            option("app.module.inkLayers", "MapLayers") { layers() },
            option("board.more.sideBoard", "TVMonitor", board.isSideBoard) { board.toggleSideBoard() },
            option("modules.infinite.command.pan", "Move", board.tool == InkTool.HAND) { tool(InkTool.HAND) },
            option("board.toolbar.collapse", "FoldWpf") { host.chrome.toggleChrome() },
            option("board.more.settings", "Settings") { settings() },
            option("board.toolbar.clear", "Delete", color = ui.danger) { clear() },
            option("board.more.exit", "PowerButton") {
                host.replaceDocument { host.savedOrReplaced(); host.finish() }
            }
        )
    }
}

internal fun BoardMenus.pages() {
    host.sheet(tr("board.more.pageManagement")) {
        val page = board.pageIndex
        val count = board.pageCount
        val current = board.pageName.ifEmpty { tr("mobile.page", page + 1) }
        text(current + "  ·  " + tr("board.pageNavigator.pageCount", count))
        choices(
            option("board.toolbar.previousPage", "ChevronLeft", enabled = page > 0) { board.goToPage(page - 1) },
            option("board.toolbar.nextPage", "ChevronRight", enabled = page < count - 1) { board.goToPage(page + 1) },
            option("board.toolbar.addPage", "Add", enabled = count < MAX_PAGES) { board.addPage() },
            option("board.pageNavigator.duplicatePage", "Copy", enabled = count < MAX_PAGES) { board.duplicatePage() },
            option("controls.pdfOrganizer.moveUp", "ChevronUp", enabled = page > 0) { board.movePage(page - 1) },
            option("controls.pdfOrganizer.moveDown", "ChevronDown", enabled = page < count - 1) { board.movePage(page + 1) },
            option("board.page.renameTitle", "Edit") { renamePage() },
            option("board.page.deleteTitle", "Delete", enabled = count > 1, color = ui.danger) {
                host.confirm(tr("board.page.deleteTitle"), tr("dialogs.common.delete"), board::deletePage)
            }
        )
        if (count > 1) {
            choices(option("board.pageNavigator.overview", "ViewAll") {
                val snapshot = board.snapshot()
                host.pagePicker(page, count, pageTitle = { index ->
                    snapshot.document.deck.pages[index].name.ifBlank { tr("mobile.page", index + 1) }
                }, thumbnail = { index, edge ->
                    val size = rasterSize(snapshot.pageRatio(index), edge)
                    snapshot.exportPageBitmap(index, size.width, size.height)
                }, choose = board::goToPage)
            }, columns = 1)
        }
    }
}

private fun BoardMenus.renamePage() {
    host.sheet(tr("board.page.renameTitle")) {
        val editor = input(board.pageName, tr("board.page.namePlaceholder"))
        choices(InkChoice(tr("board.common.confirm"), "CheckMark") {
            dismiss()
            board.pageName = editor.text.toString().trim()
        }, columns = 1)
    }
}

internal fun BoardMenus.layers() {
    host.sheet(tr("app.module.inkLayers")) {
        val count = board.layerCount
        val layer = board.layerIndex
        text(tr("app.board.layerLabel", layer + 1, count))
        choices(
            option("app.board.newLayer", "Add", enabled = count < MAX_LAYERS) { board.addLayer() },
            option("dialogs.common.delete", "Delete", enabled = count > 1, color = ui.danger) {
                host.confirm(tr("app.board.layerLabel", layer + 1, count), tr("dialogs.common.delete"), board::deleteLayer)
            }
        )
        choices((0 until count).map { index ->
            InkChoice(ui.strings.number(index + 1), "MapLayers", selected = layer == index) {
                dismiss()
                board.selectLayer(index)
            }
        }, columns = 3)
        choices(
            option("board.toolbar.clear", "EraseTool") {
                host.confirm(tr("app.shell.clearInkConfirm"), tr("board.toolbar.clear"), board::clearLayer)
            }, columns = 1
        )
    }
}

internal fun BoardMenus.canvas() {
    host.sheet(tr("board.more.canvasAndView")) {
        section(tr("board.more.canvasPaper"))
        val papers = mapOf(
            BoardBackground.WHITE to "board.canvas.whiteboard", BoardBackground.BLACK to "board.canvas.blackboard",
            BoardBackground.GREEN to "board.canvas.greenBoard", BoardBackground.CREAM to "board.canvas.creamPaper",
            BoardBackground.GRID to "board.canvas.gridPaper", BoardBackground.DOTS to "modules.infinite.paper.dotted",
            BoardBackground.RULED to "board.canvas.linedPaper", BoardBackground.COORDINATE to "board.canvas.coordinatePaper"
        )
        choices(papers.map { (paper, title) ->
            option(title, selected = board.backgroundStyle == paper) { board.backgroundStyle = paper }
        })
        if (board.backgroundStyle in listOf(BoardBackground.DOTS, BoardBackground.GRID,
                BoardBackground.COORDINATE, BoardBackground.RULED)) {
            slider(tr("board.canvas.gridSpacing"), board.gridSpacing.roundToInt(), 8..160) {
                board.gridSpacing = it.toFloat()
            }
        }
        section("${(board.zoom * 100).roundToInt()}%")
        choices(
            option("modules.infinite.command.zoomOut", "ZoomOut") { board.zoomBy(.8f) },
            option("modules.infinite.command.zoomIn", "ZoomIn") { board.zoomBy(1.25f) },
            option("modules.infinite.command.fitContent", "FitPage") { board.fitAll() },
            option("board.more.resetCanvas", "Refresh") { board.resetView() },
            option("board.more.minimap", "ViewAll", host.navigator.shown) { host.navigator.toggle() }
        )
    }
}

internal fun BoardMenus.settings() {
    host.sheet(tr("board.more.settings")) {
        section(tr("board.toolbar.gesture"))
        choices(
            option("board.more.oneFingerPan", "Move", !board.fingerDraw) { board.fingerDraw = false },
            option("controls.boardPenPalette.writingInk", "PenPalette", board.fingerDraw) { board.fingerDraw = true }
        )
        section("Fluent System Icons")
        val filled = host.preferences.getBoolean("filled", false)
        choices(listOf("Regular", "Filled").mapIndexed { index, name ->
            InkChoice(name, "TVMonitor", filled == (index == 1)) {
                dismiss()
                host.preferences.edit().putBoolean("filled", index == 1).apply()
                host.reloadAppearance()
            }
        })
        section(tr("settings.appearance.language.title"))
        val chosen = host.preferences.getString("locale", null)
        fun language(name: String, value: String?) = InkChoice(name, selected = chosen == value) {
            dismiss()
            host.preferences.edit().putString("locale", value).apply()
            host.reloadAppearance()
        }
        choices(listOf(language(tr("settings.appearance.language.auto"), null)) +
            ui.strings.languages.map { language(it.name, it.tag) })
    }
}
