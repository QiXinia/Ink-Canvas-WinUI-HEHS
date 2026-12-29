package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.SettingsPage.*
import hehs.inkcanvas.qiqi.board.BoardTransformCenter

/** Every listed setting has an Android implementation or opens the relevant native editor. */
internal fun BoardMenus.settingsRows(state: SettingsState, reopen: () -> Unit) = buildList {
    val prefs = host.preferences
    fun row(page: SettingsPage, key: String, id: String = key.removePrefix("settings.").removeSuffix(".title"),
            terms: String = "", group: String? = null, render: InkSheet.() -> Unit) {
        add(SettingsRow(page, key, id, terms, group, render))
    }
    fun link(page: SettingsPage, key: String, glyph: String, detail: () -> String = { "" },
             group: String? = null, open: () -> Unit) {
        row(page, key, group = group) { command(option(key, glyph, click = open), detail(), opensMenu = true) }
    }
    fun preference(page: SettingsPage, key: String, value: String, default: Boolean, id: String = value) {
        row(page, key, id) {
            toggle(tr(key), prefs.getBoolean(value, default)) { prefs.edit().putBoolean(value, it).apply() }
        }
    }

    preference(GENERAL, "settings.general.confirmExit.title", "confirmExit", false, "general.confirmExit")
    link(GENERAL, "app.desktopToolbar.inkWindowTitle", "PenPalette") { host.screenInk(reopen) }
    link(GENERAL, "settings.about.guide.shortcuts.title", "KeyboardClassic") {
        state.page = SHORTCUTS
        state.target = null
        reopen()
    }

    val tools = "settings.writing.section.pen"
    link(WRITING, "controls.boardPenPalette.inkOptionsTitle", "PenPalette", group = tools) { penOptions(reopen) }
    link(WRITING, "controls.boardPenPalette.highlighter", "Highlight", group = tools) { highlighterSettings(reopen) }
    link(WRITING, "settings.writing.section.inkWash", "InkWashStroke", group = tools) { inkWashSettings(reopen) }
    row(WRITING, "board.toolbar.eraser", terms = tr("settings.writing.eraserMode.title") + " " +
        tr("settings.writing.eraserDiameter.title"), group = tools) {
        command(option("board.toolbar.eraser", "EraseTool") { eraserOptions(reopen) }, tr(eraserModeKey), opensMenu = true)
    }
    val dynamics = "settings.writing.section.dynamics"
    link(WRITING, "settings.writing.pathMode.title", "DialShape3", { tr(board.writingOptions.path.label) }, group = dynamics) {
        pathModeSettings(reopen)
    }
    row(WRITING, "settings.writing.hardwarePressure.title", group = dynamics) {
        toggle(tr("settings.writing.hardwarePressure.title"), board.useHardwarePressure) {
            board.useHardwarePressure = it
            savePreferences()
        }
        text(tr("app.smartScript.mobilePressureHint")).textSize = 12f
    }
    link(WRITING, "settings.writing.pressureCurve.title", "Pen", { tr(board.writingOptions.curve.label) }, group = dynamics) {
        pressureSettings(reopen)
    }
    row(WRITING, "settings.writing.penTilt.title", group = dynamics) {
        toggle(tr("settings.writing.penTilt.title"), board.usePenTilt) {
            board.usePenTilt = it
            savePreferences()
        }
    }
    row(WRITING, "settings.writing.speedEraser.title", group = dynamics) {
        toggle(tr("settings.writing.speedEraser.title"), board.speedEraser) {
            board.speedEraser = it
            savePreferences()
        }
        text(tr("settings.writing.speedEraser.note")).textSize = 12f
    }
    link(WRITING, "settings.writing.smartScript.title", "Assistant", { tr(board.smartScriptSettings.mode.label) }, group = dynamics) {
        smartScript(back = reopen)
    }

    row(CANVAS, "settings.canvas.fullRegion.title") {
        toggle(tr("settings.canvas.fullRegion.title"), board.requireFullRegionSelection) {
            board.requireFullRegionSelection = it
            prefs.edit().putBoolean("requireFullRegionSelection", it).apply()
        }
        text(tr("settings.canvas.fullRegion.note")).textSize = 12f
    }
    link(CANVAS, "board.more.canvasPaper", "BackgroundToggle") { canvasMenu(reopen) }
    link(CANVAS, "app.module.inkLayers", "MapLayers") { layerMenu(reopen) }
    addAll(shapeSettingsRows())
    addAll(palmSettingsRows(reopen))

    row(TOUCH, "app.shell.fingerMode", "gesture.fingerMode", tr("board.more.oneFingerPan")) {
        section(tr("app.shell.fingerMode"))
        fun finger(draw: Boolean) {
            setFingerDraw(draw)
            dismiss()
            reopen()
        }
        segments(
            InkChoice(tr("board.more.oneFingerPan"), "Move", !board.fingerDraw) { finger(false) },
            InkChoice(tr("controls.boardPenPalette.writingInk"), "PenPalette", board.fingerDraw) { finger(true) }
        )
    }
    val pivotKey = "gesture.matrixTransformCenterPoint"
    val pivotTitle = "settings.touch.transformCenter.title"
    val twoFinger = "settings.touch.section.twoFinger"
    fun gestureSwitch(key: String, default: Boolean) {
        val name = "gesture.$key"
        val title = "settings.touch.$key.title"
        row(TOUCH, title, name, group = twoFinger) {
            toggle(tr(title), prefs.getBoolean(name, default)) {
                prefs.edit().putBoolean(name, it).apply()
            }
            if (key == "twoFingerRotateSelection") text(tr("settings.touch.twoFingerRotateSelection.note")).textSize = 12f
        }
    }
    gestureSwitch("twoFingerZoom", true)
    gestureSwitch("twoFingerTranslate", true)
    gestureSwitch("twoFingerRotate", false)
    row(TOUCH, pivotTitle, pivotKey, BoardTransformCenter.entries.joinToString(" ") { tr(it.title) }, group = twoFinger) {
        val current = BoardTransformCenter.from(prefs.getInt(pivotKey, 0))
        command(option(pivotTitle, "FitPage") {
            host.sheet(tr(pivotTitle)) {
                parent(reopen)
                anchor = SheetAnchor.SETTINGS
                for (center in BoardTransformCenter.entries) {
                    command(InkChoice(tr(center.title), selected = center == current) {
                        prefs.edit().putInt(pivotKey, center.code).apply()
                        dismiss()
                        reopen()
                    })
                }
            }
        }, subtitle = tr(current.title), opensMenu = true)
    }
    gestureSwitch("twoFingerRotateSelection", true)

    link(APPEARANCE, "settings.appearance.language.title", "KeyboardClassic", {
        val locale = prefs.getString("locale", null)
        ui.strings.languages.firstOrNull { it.tag == locale }?.name ?: tr("settings.appearance.language.auto")
    }) { chooseLanguage(reopen) }
    link(APPEARANCE, "settings.appearance.toolbar.layout", "FitWidth", { tr(host.chrome.tabletWritingLayout.label) }) {
        host.sheet(tr("settings.appearance.toolbar.layout")) {
            parent(reopen)
            anchor = SheetAnchor.SETTINGS
            choices(TabletWritingLayout.entries.map { mode ->
                InkChoice(tr(mode.label), mode.glyph, selected = host.chrome.tabletWritingLayout == mode) {
                    host.chrome.tabletWritingLayout = mode
                    dismiss()
                    reopen()
                }
            }, columns = 1)
        }
    }
    row(APPEARANCE, "settings.appearance.floatBarText.title") {
        state.toolbarLabels = toggle(tr("settings.appearance.floatBarText.title"), host.chrome.showToolLabels) {
            host.chrome.showToolLabels = it
        }
    }
    row(APPEARANCE, "settings.appearance.regularIcons.title") {
        toggle(tr("settings.appearance.regularIcons.title"), !prefs.getBoolean("filled", false)) {
            prefs.edit().putBoolean("filled", !it).apply()
            host.reloadAppearance()
            reopen()
        }
    }

    fun shortcut(id: String, title: String, chord: String) {
        row(SHORTCUTS, title, "shortcuts.$id", chord) {
            val line = ui.row().apply {
                minimumHeight = host.dp(48)
                setPaddingRelative(host.dp(10), host.dp(4), host.dp(10), host.dp(4))
                addView(ui.label(tr(title), 14f), android.widget.LinearLayout.LayoutParams(0, -2, 1f))
                addView(ui.label(chord, 13f, ui.secondary, true).apply {
                    setPadding(host.dp(9), host.dp(5), host.dp(9), host.dp(5))
                    background = ui.round(ui.card, 6, ui.border)
                    textDirection = android.view.View.TEXT_DIRECTION_LTR
                })
            }
            add(line)
        }
    }
    shortcut("undo", "board.toolbar.undo", "Ctrl+Z")
    shortcut("redo", "board.toolbar.redo", "Ctrl+Y / Ctrl+Shift+Z")
    shortcut("selectAll", "controls.selectionPalette.selectAll", "Ctrl+A")
    shortcut("delete", "dialogs.common.delete", "Del")
    shortcut("new", "mobile.quickNote", "Ctrl+N")
    shortcut("open", "board.more.openTooltip", "Ctrl+O")
    shortcut("save", "board.common.save", "Ctrl+S")
    shortcut("library", "app.module.library", "Ctrl+L")
    shortcut("resetView", "modules.infinite.command.resetView", "Ctrl+0")
    shortcut("previousPage", "board.toolbar.previousPage", "Page Up")
    shortcut("nextPage", "board.toolbar.nextPage", "Page Down")
    shortcut("back", "dialogs.common.back", "Esc")
    shortcut("findSettings", "settings.search.placeholder", "Ctrl+F")

    link(PRESENTATION, "app.module.visualizer", "Video") { host.features.showVisualizer(reopen) }
    link(PRESENTATION, "app.inkCast.title", "Share") { host.features.actions.first { it.id == "inkcast" }.run() }
    link(PRESENTATION, "app.presentation.cloud", "Slideshow") {
        host.features.actions.first { it.id == "cloud-presentation" }.run()
    }

    val lottery = host.features.lottery
    row(LOTTERY, "settings.lottery.drawCount.title") {
        slider(tr("settings.lottery.drawCount.title"), lottery.drawCount, 1..lottery.maxCount, changed = lottery::setCount)
    }
    row(LOTTERY, "settings.lottery.noRepeat.title") {
        toggle(tr("settings.lottery.noRepeat.title"), lottery.noRepeat) { lottery.noRepeat = it }
    }
    link(LOTTERY, "settings.lottery.openPanel.title", "People") { lottery.open() }

    addAll(pluginRows(reopen))

    preference(ARCHIVE, "settings.archive.clearSaveInk.title", "clearSaveInk", false, "archive.clearSaveInk")
    link(ARCHIVE, "settings.archive.backupNow.title", "SaveCopy") { files.library.createSnapshot() }
    link(ARCHIVE, "controls.boardLibrary.historySnapshots", "History") { files.library.open(true) }
    link(ARCHIVE, "modules.infinite.command.saveAs", "Save") { files.export(OutputKind.BOARD) }
    link(ARCHIVE, "settings.archive.state.title", "History") { archiveStatus(reopen) }
    val automatic = "settings.archive.section.boardAutoSave"
    fun autoToggle(key: String, preference: String, default: Boolean) {
        row(ARCHIVE, key, group = automatic) {
            toggle(tr(key), prefs.getBoolean(preference, default)) { prefs.edit().putBoolean(preference, it).apply() }
        }
    }
    autoToggle("settings.archive.autoSave.title", AutomaticArchivePolicy.PERIODIC, false)
    autoToggle("settings.archive.saveOnExit.title", AutomaticArchivePolicy.ON_EXIT, false)
    row(ARCHIVE, "settings.archive.interval.title", group = automatic) {
        slider(tr("settings.archive.interval.title"), AutomaticArchivePolicy.read(prefs).minutes,
            AutomaticArchivePolicy.MINUTES_RANGE) { prefs.edit().putInt(AutomaticArchivePolicy.MINUTES, it).apply() }
    }
    autoToggle("settings.archive.onlyChanged.title", AutomaticArchivePolicy.ONLY_CHANGED, true)
    autoToggle("settings.archive.skipEmpty.title", AutomaticArchivePolicy.SKIP_EMPTY, true)
    link(ARCHIVE, "settings.archive.mobileList.title", "Folder", group = automatic) { automaticArchiveList(reopen) }
    link(ARCHIVE, "settings.archive.mobileRetention.title", "Delete", group = automatic) { automaticArchiveRetention(reopen) }

    link(STORAGE, "app.module.library", "Library") { files.library.open() }
    link(STORAGE, "settings.storage.refresh.title", "Folder") { storageUsage(reopen) }

    row(ABOUT, "settings.about.section.version", "about.version") {
        @Suppress("DEPRECATION")
        val version = host.packageManager.getPackageInfo(host.packageName, 0).versionName.orEmpty()
        text(tr("settings.about.currentVersion", version))
    }
    row(ABOUT, "settings.about.section.license", "about.license") {
        section(tr("settings.about.section.license"))
        text(tr("settings.about.license.text"))
        for (name in listOf("LICENSE", "FluentSystemIcons.txt")) {
            command(InkChoice(if (name == "LICENSE") "GNU GPL v3" else "Fluent System Icons", "Document") {
                val license = host.assets.open("licenses/$name").bufferedReader().use { it.readText() }
                host.sheet(name) { parent(reopen); text(license).setTextIsSelectable(true) }
            }, opensMenu = true)
        }
    }
}
