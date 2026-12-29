package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.BoardBackground
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.MAX_LAYERS
import hehs.inkcanvas.qiqi.board.MAX_PAGES
import hehs.inkcanvas.qiqi.board.SmartScriptMode
import kotlin.math.roundToInt

internal fun BoardMenus.file() = fileMenu(null)

private fun BoardMenus.fileMenu(back: (() -> Unit)?) {
    host.sheet(tr("board.more.file")) {
        anchor = SheetAnchor.FILE
        parent(back)
        fun reopen() = fileMenu(back)
        command(option("board.more.openTooltip", "OpenFile") { files.openBoard() })
        command(option("board.common.save", "Save") { files.export(OutputKind.BOARD) })
        command(option("mobile.quickNote", "Edit") { files.newBoard() })
        if (!host.layout.tablet && host.layout.phoneHeaderSlots(board.pageCount > 1).pageWidth == 0)
            command(option("board.more.pageManagement", "Pages") { pageMenu(::reopen) }, opensMenu = true)
        divider()
        command(option("app.module.library", "Library") { files.library.open() }, opensMenu = true)
        command(option("controls.boardLibrary.historySnapshots", "History") { files.library.open(true) }, opensMenu = true)
        host.features.actions.firstOrNull { it.id == "cloud" }?.let { cloud ->
            command(InkChoice(cloud.title, "SyncFolder") { dismiss(); cloud.run() }, opensMenu = true)
        }
        divider()
        shortcuts(
            option("modules.infinite.command.insert", "Add") { insertMenu(::reopen) },
            option("dialogs.common.export", "SaveCopy") { exportMenu(::reopen) },
            option("mobile.share", "Share") { share(::reopen) }
        )
    }
}

private fun BoardMenus.insertMenu(back: () -> Unit) {
    host.sheet(tr("modules.infinite.command.insert")) {
        anchor = SheetAnchor.FILE
        parent(back)
        command(option("modules.other.visualizer.toolbar.capture", "Camera") { host.capture() })
        command(option("app.module.visualizer", "Video") { host.features.showVisualizer { insertMenu(back) } })
        command(option("board.more.insertImage", "ImageExport") { files.chooseImage() })
        command(option("board.file.insertPdf", "PDF") { files.choosePdf() })
        command(option("board.file.insertVideo", "Play") { files.chooseVideo() })
        divider()
        command(option("app.courseware.text", "KeyboardClassic") { textEditor() })
        command(option("modules.infinite.objects.insertFormula", "∑") { formulaEditor() })
    }
}

private fun BoardMenus.exportMenu(back: () -> Unit) {
    host.sheet(tr("dialogs.common.export")) {
        anchor = SheetAnchor.FILE
        parent(back)
        command(option("mobile.exportImage", "ImageExport") { files.export(OutputKind.IMAGE) })
        command(InkChoice("PDF", "PDF") { dismiss(); files.export(OutputKind.PDF) })
        command(InkChoice("EasiNote ENB (.enb)", "Handwriting") { dismiss(); files.exportEnb() })
    }
}

internal fun BoardMenus.share() = share(null)

private fun BoardMenus.share(back: (() -> Unit)?) {
    host.sheet(tr("mobile.share")) {
        if (back != null) {
            anchor = SheetAnchor.FILE
            parent(back)
        }
        command(option("board.image.pngFileType", "ImageExport") { files.export(OutputKind.IMAGE, share = true) })
        command(InkChoice("PDF", "PDF") { dismiss(); files.export(OutputKind.PDF, share = true) })
        command(InkChoice("Ink Canvas (.icink)", "Handwriting") {
            dismiss()
            files.export(OutputKind.BOARD, share = true)
        })
        command(InkChoice("EasiNote ENB (.enb)", "Handwriting") { dismiss(); files.exportEnb(share = true) })
    }
}

private fun BoardMenus.extensionsFor(sheet: InkSheet, back: () -> Unit) {
    val actions = host.features.actions
    sheet.toolTiles(actions.map { action ->
        val glyph = when (action.id) {
            "courseware" -> "Document"
            "assistant" -> "Contact"
            "scanner" -> "Camera"
            "visualizer" -> "Video"
            "geometry" -> "DialShape3"
            "classroom" -> "People"
            "uink" -> "PointerHand"
            "inkcast" -> "Share"
            "lab" -> "Diagnostic"
            "cloud-presentation" -> "Slideshow"
            "plugins" -> "Settings"
            else -> "SyncFolder"
        }
        InkChoice(action.title, glyph) {
            sheet.dismiss()
            when (action.id) {
                "visualizer" -> host.features.showVisualizer(back)
                "plugins" -> pluginDirectory(back)
                else -> action.run()
            }
        }
    }, columns = 3)
}

internal fun BoardMenus.more(extensions: Boolean = host.layout.tablet) {
    host.sheet(tr("board.more.title")) {
        anchor = if (host.chrome.usesTopWriting) SheetAnchor.TOP_TOOLS else SheetAnchor.TOOLS
        var second = extensions
        fun reopen() = more(second)
        tabs(tr("board.more.quickTools"), tr("board.more.subjectsAndExtensions"), extensions, {
            val screen = option("app.desktopToolbar.inkWindowTitle", "PenPalette") { host.screenInk(::reopen) }
            val script = option("settings.writing.smartScript.title", "Assistant") { smartScript(back = ::reopen) }
            val mode = board.smartScriptSettings.mode
            if (host.layout.tablet) {
                choices(screen, script.copy(selected = mode != SmartScriptMode.OFF))
            } else {
                command(screen, opensMenu = true)
                command(script, detail = tr(mode.label), opensMenu = true)
                divider()
            }
            toolTiles(listOf(
                option("modules.other.visualizer.toolbar.capture", "Camera") { host.capture() },
                option("app.module.visualizer", "Video") { host.features.showVisualizer(::reopen) },
                option("board.more.insertImage", "ImageExport") { files.chooseImage() },
                option("board.file.insertPdf", "PDF") { files.choosePdf() },
                option("board.file.insertVideo", "Play") { files.chooseVideo() },
                option("app.courseware.text", "KeyboardClassic") { textEditor() },
                option("modules.infinite.objects.insertFormula", "∑") { formulaEditor() },
                if (host.layout.tablet) option("board.more.pageManagement", "Pages") { pageMenu(::reopen) }
                else option("mobile.quickNote", "Edit") { files.newBoard() }
            ))
            val compact = host.layout.compactSelection && board.hasSelection
            val capacity = host.layout.barCapacity
            if (!host.layout.tablet || host.chrome.usesTopWriting || compact) {
                divider()
                toolTiles(buildList {
                    if (compact || capacity < 6) {
                        add(option("board.dock.pen", "PenPalette", writing) { pickPen() })
                        add(option("controls.boardPenPalette.highlighter", "Highlight",
                            board.tool == InkTool.HIGHLIGHTER) { pickHighlighter() })
                        add(option("board.toolbar.eraser", "EraseTool", board.tool == InkTool.ERASER) { pickEraser() })
                        if (!host.layout.tablet) add(option("board.more.pageManagement", "Pages") { pageMenu(::reopen) })
                    }
                    if (compact || capacity < 6 || host.chrome.usesTopWriting) {
                        add(option("board.toolbar.shape", "DialShape3", drawingShape) { shapes() })
                        add(option("board.toolbar.select", "Click", selecting) { pickSelection() })
                    }
                    add(option("board.more.laser", "Laser", board.tool == InkTool.LASER) { tool(InkTool.LASER) })
                    add(option("modules.infinite.command.pan", "Move", board.tool == InkTool.HAND) { tool(InkTool.HAND) })
                    if (host.chrome.usesTopWriting) {
                        add(option("app.shell.fingerMode", "Touch", !board.fingerDraw) { fingerMode(::reopen) })
                        add(option("board.more.file", "Folder") { fileMenu(::reopen) })
                        add(option("board.toolbar.clear", "Delete") { clear() })
                    } else add(option("board.toolbar.undo", "Undo", enabled = board.canUndo) { board.undo() })
                    add(option("board.toolbar.redo", "Redo", enabled = board.canRedo) { board.redo() })
                })
            }
        }, { extensionsFor(this, ::reopen) }) { second = it }
        actions(top = false) {
            divider()
            shortcuts(
                option("board.more.canvasAndView", "MapLayers") { boardViewMenu(::reopen) },
                option("board.more.settings", "Settings") { settingsMenu(::reopen) },
                option("board.toolbar.collapse", "FoldWpf") { host.chrome.toggleChrome() }
            )
        }
    }
}

private fun BoardMenus.boardViewMenu(back: () -> Unit) {
    host.sheet(tr("board.more.canvasAndView")) {
        anchor = SheetAnchor.TOOLS
        parent(back)
        fun reopen() = boardViewMenu(back)
        command(option("board.more.file", "Folder") { fileMenu(::reopen) }, opensMenu = true)
        command(option("board.more.pageManagement", "ViewAll") { pageMenu(::reopen) }, opensMenu = true)
        command(option("board.more.canvasPaper", "BackgroundToggle") { canvasMenu(::reopen) }, opensMenu = true)
        command(option("app.module.inkLayers", "MapLayers") { layerMenu(::reopen) }, opensMenu = true)
        command(option("board.more.sideBoard", "TVMonitor", board.isSideBoard) { board.toggleSideBoard() })
        divider()
        command(option("board.toolbar.clear", "Delete", color = ui.danger) { clear() })
        command(option("board.more.exit", "PowerButton") {
            host.exitWorkspace()
        })
    }
}

internal fun BoardMenus.pages() = pageMenu(null)

private fun BoardMenus.pageMenu(back: (() -> Unit)?) {
    val page = board.pageIndex
    val count = board.pageCount
    val snapshot = board.snapshot()
    fun previews(inside: InkSheet?) {
        host.pagePicker(page, count, inside = inside, pageTitle = { index ->
            snapshot.document.deck.pages[index].name.ifBlank { tr("mobile.page", index + 1) }
        }, thumbnail = { index, edge ->
            val size = rasterSize(snapshot.pageRatio(index), edge)
            snapshot.exportPageBitmap(index, size.width, size.height)
        }, choose = board::goToPage)
    }
    host.sheet(tr("board.more.pageManagement")) {
        parent(back)
        previews(this)
        if (count > 1) {
            command(option("board.pageNavigator.overview", "ViewAll") { previews(null) },
                detail = tr("board.pageNavigator.pageCount", count), opensMenu = true)
        }
        divider()
        choices(
            option("board.toolbar.addPage", "Add", enabled = count < MAX_PAGES) { board.addPage() },
            option("board.pageNavigator.duplicatePage", "Copy", enabled = count < MAX_PAGES) { board.duplicatePage() }
        )
        if (count > 1) {
            choices(
                option("controls.pdfOrganizer.moveUp", "ChevronUp", enabled = page > 0) { board.movePage(page - 1) },
                option("controls.pdfOrganizer.moveDown", "ChevronDown", enabled = page < count - 1) { board.movePage(page + 1) }
            )
        }
        command(option("board.page.renameTitle", "Edit") { renamePage { pageMenu(back) } }, opensMenu = true)
        if (count > 1) command(option("board.page.deleteTitle", "Delete", color = ui.danger) {
            host.confirm(tr("board.page.deleteTitle"), tr("dialogs.common.delete"), board::deletePage)
        })
    }
}

private fun BoardMenus.renamePage(back: () -> Unit) {
    host.sheet(tr("board.page.renameTitle")) {
        parent(back)
        val editor = input(board.pageName, tr("board.page.namePlaceholder"))
        choices(InkChoice(tr("board.common.confirm"), "CheckMark") {
            dismiss()
            board.pageName = editor.text.toString().trim()
        }, columns = 1)
    }
}

internal fun BoardMenus.layers() = layerMenu(null)

internal fun BoardMenus.layerMenu(back: (() -> Unit)?) {
    host.sheet(tr("app.module.inkLayers")) {
        parent(back)
        anchor = if (back == null) SheetAnchor.SETTINGS else SheetAnchor.TOOLS
        val count = board.layerCount
        val layer = board.layerIndex
        fun openLayers() = layerMenu(back)
        fun confirmLayer(label: String, apply: () -> Unit) {
            host.sheet(tr("app.board.layerLabel", layer + 1, count)) {
                parent(::openLayers)
                choices(
                    InkChoice(tr("board.common.cancel")) { dismiss(); openLayers() },
                    InkChoice(label, color = ui.danger) {
                        dismiss()
                        apply()
                        openLayers()
                    }
                )
            }
        }
        actions {
            shortcuts(
                option("app.board.newLayer", "Add", enabled = count < MAX_LAYERS) {
                    board.addLayer()
                    openLayers()
                },
                option("floatingBar.clear.label", "EraseTool", enabled = board.canClearLayer) {
                    confirmLayer(tr("floatingBar.clear.label"), board::clearLayer)
                },
                option("dialogs.common.delete", "Delete", enabled = count > 1, color = ui.danger) {
                    confirmLayer(tr("dialogs.common.delete"), board::deleteLayer)
                }
            )
            divider()
            section(tr("app.board.layerLabel", layer + 1, count))
        }
        for (index in count - 1 downTo 0) {
            val label = if (index == 0) tr("modules.other.inkLayers.layer.base")
                else tr("modules.other.inkLayers.layer.name", index + 1)
            command(InkChoice(label, "MapLayers", selected = layer == index) {
                dismiss()
                board.selectLayer(index)
            }, revealSelected = true)
        }
    }
}

internal fun BoardMenus.canvas() = canvasMenu(null)

internal fun BoardMenus.canvasMenu(back: (() -> Unit)?) {
    host.sheet(tr("board.more.canvasAndView")) {
        parent(back)
        anchor = if (back == null) SheetAnchor.SETTINGS else SheetAnchor.TOOLS
        section(tr("board.more.canvasPaper"))
        paperChoices(this)
        if (board.backgroundStyle in listOf(BoardBackground.DOTS, BoardBackground.GRID,
                BoardBackground.COORDINATE, BoardBackground.RULED)) {
            slider(tr("board.canvas.gridSpacing"), board.gridSpacing.roundToInt(), 12..160) {
                board.gridSpacing = it.toFloat()
            }
        }
        divider()
        add(ui.row().apply {
            val zoom = ui.label("", 15f, ui.accent, bold = true).apply {
                gravity = android.view.Gravity.CENTER
                background = ui.clickable(ui.highlight)
                contentDescription = tr("board.more.resetCanvas")
                tooltipText = contentDescription
                isFocusable = true
            }
            fun updateZoom() {
                zoom.text = java.text.NumberFormat.getPercentInstance(java.util.Locale.forLanguageTag(ui.strings.tag))
                    .format(board.zoom.toDouble())
            }
            updateZoom()
            addView(ui.action(tr("modules.infinite.command.zoomOut"), "ZoomOut", caption = false) {
                board.zoomBy(.8f)
                updateZoom()
            }, host.dp(48), host.dp(48))
            zoom.setOnClickListener {
                board.resetView()
                updateZoom()
            }
            addView(zoom, host.dp(104), host.dp(48))
            addView(ui.action(tr("modules.infinite.command.zoomIn"), "ZoomIn", caption = false) {
                board.zoomBy(1.25f)
                updateZoom()
            }, host.dp(48), host.dp(48))
        })
        choices(
            option("modules.infinite.command.fitContent", "FitPage") { board.fitAll() },
            option("board.more.minimap", "ViewAll", host.navigator.shown) { host.navigator.toggle() }
        )
    }
}

internal fun BoardMenus.settings() = settingsMenu(null)

internal fun BoardMenus.setFingerDraw(draw: Boolean) {
    board.fingerDraw = draw
    host.preferences.edit().putBoolean("finger", draw).apply()
    host.chrome.refresh(force = true)
}

internal fun BoardMenus.fingerMode(back: (() -> Unit)? = null) {
    host.sheet(tr("app.shell.fingerMode")) {
        if (host.chrome.usesTopWriting) anchor = SheetAnchor.TOP_TOOLS
        parent(back)
        choices(
            option("board.more.oneFingerPan", "Move", !board.fingerDraw) { setFingerDraw(false) },
            option("controls.boardPenPalette.writingInk", "PenPalette", board.fingerDraw) { setFingerDraw(true) },
        )
    }
}

internal fun BoardMenus.chooseLanguage(back: () -> Unit) {
    host.sheet(tr("settings.appearance.language.title")) {
        anchor = SheetAnchor.SETTINGS
        parent(back)
        val chosen = host.preferences.getString("locale", null)
        fun language(name: String, value: String?) = InkChoice(name, selected = chosen == value) {
            dismiss()
            if (chosen != value) {
                host.preferences.edit().putString("locale", value).apply()
                host.reloadAppearance()
            }
            back()
        }
        command(language(tr("settings.appearance.language.auto"), null))
        divider()
        for (locale in ui.strings.languages) command(language(locale.name, locale.tag), revealSelected = true)
    }
}
