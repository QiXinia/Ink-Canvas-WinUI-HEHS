package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.Color
import hehs.inkcanvas.qiqi.board.AdvancedSelectionMode
import hehs.inkcanvas.qiqi.board.Affine
import hehs.inkcanvas.qiqi.board.BoardSelectionImage
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.SelectionLayerOrder
import hehs.inkcanvas.qiqi.features.target
import hehs.inkcanvas.qiqi.plugins.NativePluginRuntime
import java.io.File
import java.io.FileNotFoundException
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.concurrent.CompletableFuture
import java.util.concurrent.TimeUnit
import kotlin.math.roundToInt

internal enum class SelectionToolbarSection { CLONE, STYLE, TRANSFORM, LAYERS, DELETE }

internal fun BoardMenus.selectionToolbarAction(section: SelectionToolbarSection, back: (() -> Unit)? = null) = when (section) {
    SelectionToolbarSection.CLONE -> InkChoice(tr("controls.selectionToolbar.clone"), "Copy", click = board::duplicateSelection)
    SelectionToolbarSection.STYLE -> InkChoice(tr("controls.selectionToolbar.style"), "Color") { selectionStyle(back) }
    SelectionToolbarSection.TRANSFORM -> InkChoice(tr("controls.selectionToolbar.transform"), "Rotate") {
        selectionTransform(widthEditable = false, back = back)
    }
    SelectionToolbarSection.LAYERS -> InkChoice(tr("controls.selectionToolbar.layers"), "MapLayers",
        enabled = board.editor.selectionLayerOrders().isNotEmpty()) { selectionArrange(back) }
    SelectionToolbarSection.DELETE -> InkChoice(tr("dialogs.common.delete"), "Delete", color = ui.danger,
        click = board::deleteSelection)
}

internal fun BoardMenus.selectionTransform(widthEditable: Boolean, back: (() -> Unit)? = { selection() }) {
    fun apply(change: Affine) {
        val center = board.editor.selectionBounds?.center ?: return
        board.editor.transformSelection(Affine.about(center, change), scaleWidth = false)
    }
    host.sheet(tr("controls.selectionToolbar.transform")) {
        if (back != null) parent(back)
        choices(
            InkChoice(tr("controls.selectionToolbar.enlarge"), "ZoomIn") { apply(Affine.scale(1.25f)) },
            InkChoice(tr("controls.selectionToolbar.shrink"), "ZoomOut") { apply(Affine.scale(.8f)) },
        )
        section(tr("controls.selectionToolbar.rotationAngle"))
        add(InkGrid(host, 3, 84, spacingDp = 4).apply {
            layoutDirection = ui.strings.direction
            for (angle in listOf(-15, -45, -90, 15, 45, 90)) {
                val glyph = if (angle < 0) "Recent" else "Rotate"
                val sign = if (angle > 0) "+$angle" else angle.toString()
                addView(ui.action(tr("controls.selectionToolbar.angleFormat", sign), glyph, tinted = true) {
                    apply(Affine.rotate(Math.toRadians(angle.toDouble()).toFloat()))
                })
            }
        })
        val mirrors = InkGrid(host, 2, 126, spacingDp = 6).apply {
            layoutDirection = ui.strings.direction
            addView(ui.action(tr("controls.selectionToolbar.flipHorizontal"), "Switch", tinted = true) {
                apply(Affine(a = -1f))
            })
            addView(ui.action(tr("controls.selectionToolbar.flipVertical"), "Switch", tinted = true) {
                apply(Affine(d = -1f))
            }.apply { getChildAt(0).rotation = 90f })
        }
        add(mirrors)
        if (canAdvanceSelection()) choices(
            InkChoice(tr("controls.selectionToolbar.advancedRotate"), "Rotate") {
                if (startAdvancedSelection(AdvancedSelectionMode.ROTATE)) dismiss()
            },
            InkChoice(tr("controls.selectionToolbar.symmetry"), "LRSwitch") {
                selectionSymmetry { selectionTransform(widthEditable, back) }
            },
        )
        if (widthEditable) {
            divider()
            choices(
                InkChoice(tr("controls.selectionToolbar.thicker"), "Add") { board.adjustSelectionWidth(1.25f) },
                InkChoice(tr("controls.selectionToolbar.thinner"), "ChromeMinimize") { board.adjustSelectionWidth(.8f) },
            )
        }
    }
}

private fun BoardMenus.canAdvanceSelection() = selecting && board.hasSelection &&
    host.features.nativePlugins.available(NativePluginRuntime.SHAPE_EXPANSION, NativePluginRuntime.SELECTION_TRANSFORMS)

internal fun BoardMenus.startAdvancedSelection(mode: AdvancedSelectionMode) =
    canAdvanceSelection() && board.beginAdvancedSelection(mode)

internal fun BoardMenus.applyAdvancedSelection() {
    if (canAdvanceSelection()) board.applyAdvancedSelection() else board.cancelAdvancedSelection()
}

private fun BoardMenus.selectionSymmetry(back: () -> Unit) {
    host.sheet(tr("controls.selectionToolbar.symmetry")) {
        parent(back)
        choices(
            InkChoice(tr("controls.selectionToolbar.pointSymmetry"), "SelectionTarget") {
                if (startAdvancedSelection(AdvancedSelectionMode.POINT_REFLECTION)) dismiss()
            },
            InkChoice(tr("controls.selectionToolbar.axisSymmetry"), "LRSwitch") {
                if (startAdvancedSelection(AdvancedSelectionMode.AXIS_REFLECTION)) dismiss()
            },
        )
    }
}

internal fun BoardMenus.advancedSelectionAngle() {
    val session = board.advancedSelection?.takeIf { it.transform.mode == AdvancedSelectionMode.ROTATE } ?: return
    host.sheet(tr("controls.selectionToolbar.rotationAngle")) {
        slider(tr("controls.selectionToolbar.rotationAngle"), session.transform.degrees.roundToInt(), -180..180, "°") {
            if (board.advancedSelection === session && canAdvanceSelection()) {
                session.setAngle(it.toFloat())
                board.refreshAdvancedSelection()
            }
        }
        command(InkChoice(tr("modules.geometry.workbench.done"), "CheckMark") { dismiss() })
    }
}

internal fun BoardMenus.selectionArrange(back: (() -> Unit)? = null) {
    host.sheet(tr("controls.selectionToolbar.layers")) {
        if (back != null) parent(back)
        val available = board.editor.selectionLayerOrders()
        fun action(key: String, icon: String, order: SelectionLayerOrder) =
            InkChoice(tr("controls.selectionToolbar.$key"), icon, enabled = order in available) {
                board.editor.arrangeSelection(order)
                selectionArrange(back)
            }
        choices(
            action("bringToFront", "PositionToFront", SelectionLayerOrder.TO_FRONT),
            action("moveForward", "PositionForward", SelectionLayerOrder.FORWARD),
            action("moveBackward", "PositionBackward", SelectionLayerOrder.BACKWARD),
            action("sendToBack", "PositionToBack", SelectionLayerOrder.TO_BACK),
        )
    }
}

private fun BoardMenus.selectionColor(colors: IntArray, back: () -> Unit) {
    host.sheet(tr("controls.colorPalette.editColors")) {
        parent(back)
        swatches(colors, Color.TRANSPARENT) { color -> board.recolorSelection(color) }
    }
}

internal fun BoardMenus.selectionStyle(back: (() -> Unit)? = null) {
    fun reopen() = selectionStyle(back)
    host.sheet(tr("controls.selectionToolbar.style")) {
        if (back != null) parent(back)
        if (board.canRecolorSelection) {
            command(InkChoice(tr("controls.colorPalette.editColors"), "Color") {
                selectionColor(palette + customColors(), ::reopen)
            }, opensMenu = true)
        }
        if (board.canAdjustSelectionWidth) choices(
            InkChoice(tr("controls.selectionToolbar.thicker"), "Add") { board.adjustSelectionWidth(1.25f) },
            InkChoice(tr("controls.selectionToolbar.thinner"), "ChromeMinimize") { board.adjustSelectionWidth(.8f) },
            InkChoice(tr("controls.selectionToolbar.resetThickness"), "Restart", click = ::restoreSelectionWidth),
        )
    }
}

internal fun BoardMenus.selectionToolbarMore(overflow: List<SelectionToolbarSection>) {
    fun reopen() = selectionToolbarMore(overflow)
    host.sheet(tr("controls.selectionToolbar.more")) {
        for (section in overflow) {
            val item = selectionToolbarAction(section, back = ::reopen)
            when (section) {
                SelectionToolbarSection.CLONE, SelectionToolbarSection.DELETE -> command(item.copy(click = {
                    dismiss()
                    item.click()
                }))
                else -> command(item, opensMenu = true)
            }
        }
        if (board.hasHandwritingSelection) {
            command(InkChoice(tr("controls.selectionToolbar.smartScript"), "Assistant") {
                smartScript(selected = true, back = ::reopen)
            }, opensMenu = true)
        }
        command(InkChoice(tr("controls.selectionToolbar.saveAsImage"), "SaveCopy") {
            dismiss()
            selectionImage()
        })
        val selectionGlyph = if (board.tool == InkTool.LASSO) "LassoSelect" else "Select"
        command(InkChoice(tr("board.toolbar.selectionOptions"), selectionGlyph, click = ::selection), opensMenu = true)
        command(InkChoice(tr("controls.selectionToolbar.deselect"), "Cancel") {
            dismiss()
            board.deselect()
        })
    }
}

internal fun BoardMenus.selectionMore(reorder: Boolean, colors: IntArray?) {
    fun reopen() = selectionMore(reorder, colors)
    host.sheet(tr("controls.selectionToolbar.more")) {
        parent(::selection)
        if (reorder) command(InkChoice(tr("controls.selectionToolbar.layers"), "MapLayers") {
            selectionArrange(::reopen)
        }, opensMenu = true)
        if (colors != null) command(InkChoice(tr("controls.colorPalette.editColors"), "Color") {
            selectionColor(colors, ::reopen)
        }, opensMenu = true)
        command(InkChoice(tr("controls.selectionToolbar.saveAsImage"), "SaveCopy") {
            dismiss()
            selectionImage()
        })
    }
}

private fun BoardMenus.selectionImage() {
    val page = board.editor.page
    val selected = board.editor.selection
    if (selected.isEmpty()) return
    val target = host.target()
    fun current() = !host.isFinishing && !host.isDestroyed && host.target() == target &&
        board.editor.selection === selected && board.editor.page.layer == page.layer
    fun changed() = host.message(tr("modules.other.visualizer.export.boardChanged"))
    val stamp = LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss"))
    val name = tr("app.shell.exportSelectionName", stamp) + ".png"
    host.saveAs(name, "image/png") { uri ->
        if (uri == null) return@saveAs
        if (!current()) {
            changed()
            return@saveAs
        }
        host.task("dialogs.toast.saveFailed", {
            val selection = requireNotNull(BoardSelectionImage.capture(page, selected))
            val temporary = File.createTempFile("ink-selection-", ".png", host.cacheDir)
            try {
                val bitmap = selection.render()
                try {
                    temporary.outputStream().buffered().use { check(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)) }
                } finally { bitmap.recycle() }
                val valid = CompletableFuture<Boolean>()
                host.runOnUiThread { valid.complete(current()) }
                if (!valid.get(10, TimeUnit.SECONDS)) return@task false
                val stream = try { host.contentResolver.openOutputStream(uri, "wt") }
                    catch (_: FileNotFoundException) { host.contentResolver.openOutputStream(uri, "w") }
                checkNotNull(stream).use { output -> temporary.inputStream().buffered().use { it.copyTo(output) } }
                true
            } finally { temporary.delete() }
        }) { saved ->
            if (saved) host.message(tr("modules.other.visualizer.export.saved", name)) else changed()
        }
    }
}
