package hehs.inkcanvas.qiqi.geometry

import android.text.InputType
import android.widget.EditText
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.*

internal fun InkSheet.field(title: String, value: Double): EditText {
    section(title)
    return input(number(value, 16), title).apply {
        contentDescription = title
        inputType = InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_FLAG_SIGNED or InputType.TYPE_NUMBER_FLAG_DECIMAL
    }
}

internal fun EditText.scalar(): Double? = ConstructionSolver.coordinate(text.toString().replace('−', '-').replace(',', '.'))

internal fun GeometrySession.name(kind: GeoTool) = str("modules.geometry.tools." + kind.key + ".name")

internal fun GeometrySession.help(kind: GeoTool): String {
    val point = name(GeoTool.POINT)
    return when (kind) {
        GeoTool.MOVE -> {
            // The shared desktop help also covers its 3D view. Show only the point gesture here.
            val help = str("modules.geometry.tools.moveSelect.help")
            val end = help.indexOfAny(charArrayOf('。', '.', '।'))
            val drag = if (end >= 0) help.take(end) else str("controls.selectionToolbar.controlPoints")
            drag + "  ·  " + str("controls.gesturePanel.zoom")
        }
        GeoTool.POINT -> str("app.construction.pointHint")
        GeoTool.MIDPOINT -> "$point × 2  /  " + listOf(GeoTool.SEGMENT, GeoTool.CIRCLE, GeoTool.POLYGON).joinToString(" · ") { name(it) }
        GeoTool.PARALLEL, GeoTool.PERPENDICULAR, GeoTool.REFLECT_LINE -> "$point → " + name(GeoTool.LINE)
        GeoTool.ROTATE, GeoTool.DILATE -> name(kind) + "  " + number(editor.parameter) +
            (if (kind == GeoTool.ROTATE) "°" else "×") + "  ·  A → O"
        GeoTool.ANGLE_BISECTOR -> "∠ABC  ·  A → B → C"
        GeoTool.INTERSECTION -> "① ∩ ②  ·  " + name(GeoTool.LINE) + " / " + name(GeoTool.CIRCLE)
        else -> str("modules.geometry.tools." + kind.key + ".help")
    }
}

internal fun GeometrySession.summary(item: GeoItem): String {
    val point = editor.model.scene.points[item.label]
    val coords = if (point == null) "" else " (" + number(point.x) + ", " + number(point.y) + ")"
    val inputs = if (item.inputs.isEmpty()) "" else "  ←  " + item.inputs.joinToString(", ")
    return item.label + coords + inputs
}

internal fun GeometrySession.choose(tool: GeoTool) {
    if (!tool.parameter) {
        editor.selectTool(tool)
        refresh()
        return
    }
    sheet(name(tool)) {
        val rotate = tool == GeoTool.ROTATE
        val value = field(str("modules.geometry.tools." + if (rotate) "inputAngleDegrees" else "inputScaleFactor"),
            if (rotate) 90.0 else 2.0)
        choices(InkChoice(str("controls.selectionToolbar.apply"), "CheckMark") {
            val n = value.scalar()
            if (n == null || (!rotate && n == 0.0)) value.error = str("app.construction.invalid")
            else {
                dismiss()
                editor.selectTool(tool, n)
                refresh()
            }
        }, columns = 1)
    }
}

internal fun GeometrySession.toolsSheet() = sheet(str("modules.geometry.graphics.geometry")) {
    choices(GeoTool.entries.map { tool ->
        InkChoice(name(tool), tool.icon, selected = editor.tool == tool) { dismiss(); choose(tool) }
    })
}

internal fun GeometrySession.geometryOptions() = sheet(str("app.construction.title")) {
    choices(
        InkChoice(str("app.construction.importGgb"), "OpenFile") { dismiss(); pickGgb() },
        InkChoice(str("dialogs.common.export") + " GGB", "Save",
            enabled = editor.picked.isEmpty() && editor.model.nodes.isNotEmpty()) { dismiss(); saveGgb() },
        InkChoice(str("modules.geometry.workbench.newConstruction"), "Add") { dismiss(); newConstruction(Construction()) },
        InkChoice(str("modules.geometry.graphics.geometry"), "ConstructionPolygon") { dismiss(); toolsSheet() },
        InkChoice(str("modules.geometry.graphics.algebra"), "BulletedList") { dismiss(); objectList() }
    )
    section(str("controls.selectionToolbar.properties"))
    fun toggle(key: String, glyph: String, active: Boolean, set: (Boolean) -> Unit) =
        InkChoice(str("modules.geometry.contextMenu." + key), glyph, selected = active) {
            set(!active)
            surface.invalidate()
            dismiss()
        }
    choices(
        toggle("showAxes", "CoordinateAxes", surface.showAxes) { surface.showAxes = it },
        toggle("showGrid", "CoordinateGrid", surface.showGrid) { surface.showGrid = it },
        toggle("showLabel", "ConstructionLabel", surface.showLabel) { surface.showLabel = it },
        InkChoice(str("controls.shape.triangle") + " ABC", "ConstructionPolygon") {
            dismiss(); newConstruction(Construction.triangle())
        }
    )
    val count = editor.model.scene.unresolved + editor.model.skipped
    if (count > 0) text(str("app.construction.skipped", count))
    text(help(editor.tool))
}

internal fun GeometrySession.geometryInspector(column: LinearLayout) {
    val item = editor.model.names[editor.selected]
    if (item != null && editor.picked.isEmpty()) {
        column.addView(ui.action(summary(item), "Edit", selected = true) { editItem(item) })
    }
    column.addView(ui.action(str("modules.geometry.workbench.newConstruction"), "Add", tinted = true) {
        newConstruction(Construction())
    })
    val count = editor.model.skipped + editor.model.scene.unresolved
    if (count > 0) column.addView(ui.label(str("app.construction.skipped", count), 12f, ui.danger))
    for (node in editor.model.nodes) {
        val resolved = node.label in editor.model.scene.points || node.label in editor.model.scene.paths
        val glyph = if (resolved) geometryItemGlyph(node) else "ConstructionUnresolved"
        column.addView(ui.action(summary(node), glyph, selected = node.label in editor.picked || node == item,
            color = if (node.visible) ui.text else ui.secondary) { selectItem(node) })
    }
}

internal fun GeometrySession.objectList() = sheet(str("modules.geometry.graphics.algebra")) {
    choices(InkChoice(str("modules.geometry.workbench.newConstruction"), "Add") { dismiss(); newConstruction(Construction()) },
        InkChoice(str("app.construction.importGgb"), "OpenFile") { dismiss(); pickGgb() },
        InkChoice(str("dialogs.common.export") + " GGB", "Save",
            enabled = editor.picked.isEmpty() && editor.model.nodes.isNotEmpty()) { dismiss(); saveGgb() })
    val count = editor.model.skipped + editor.model.scene.unresolved
    if (count > 0) text(str("app.construction.skipped", count))
    choices(editor.model.nodes.map { node ->
        InkChoice(summary(node), geometryItemGlyph(node), selected = node.label == editor.selected) {
            dismiss()
            selectItem(node)
        }
    }, columns = 1)
}

private fun geometryItemGlyph(item: GeoItem) = when {
    !item.visible -> "HideControl"
    item.point -> "ConstructionPoint"
    else -> "ConstructionPolygon"
}

private fun GeometrySession.selectItem(item: GeoItem) {
    if (editor.tool == GeoTool.MOVE) {
        editor.pick(item.label, item.pos)
        refresh()
        editItem(item)
    } else picked(editor.pick(item.label, item.pos))
}

private fun GeometrySession.applyModel(next: Construction) {
    if (!editor.change(next)) host.message(str("app.construction.invalid"))
    refresh()
}

internal fun GeometrySession.editItem(item: GeoItem) {
    val model = editor.history.value
    if (model.names[item.label] != item) return
    sheet(str("modules.geometry.contextMenu.objectProperties") + " · " + item.label) {
        if (item.free) {
            val x = field(str("app.construction.xAxisPoint", item.label), item.pos.x)
            val y = field(str("app.construction.yAxisPoint", item.label), item.pos.y)
            choices(InkChoice(str("app.construction.applyPoints"), "CheckMark") {
                val a = x.scalar()
                val b = y.scalar()
                if (a == null || b == null) (if (a == null) x else y).error = str("app.construction.invalid")
                else { dismiss(); applyModel(model.move(item.label, Point(a, b))) }
            }, columns = 1)
        } else {
            text(summary(item))
            text(str("app.construction.dependsOn", item.inputs.joinToString(", ")))
            val dependencies = item.inputs.mapNotNull { model.names[it] }
            choices(dependencies.map { dependency -> InkChoice(dependency.label, "Edit") {
                dismiss()
                editItem(dependency)
            } })
        }
        choices(InkChoice(str("modules.geometry.contextMenu.showObject"), "RedEye", item.visible) {
            dismiss()
            applyModel(model.toggle(item.label))
        }, InkChoice(str("modules.geometry.contextMenu.renameAction"), "Edit") {
            dismiss()
            rename(item)
        }, InkChoice(str("dialogs.common.delete"), "Delete", color = ui.danger) {
            dismiss()
            val after = model.without(item.label)
            sheet(str("dialogs.common.delete")) {
                text(model.nodes.filterNot { it.label in after.names }.joinToString(", ") { it.label })
                choices(InkChoice(str("dialogs.common.cancel"), "Cancel") { dismiss() },
                    InkChoice(str("dialogs.common.delete"), "Delete", color = ui.danger) { dismiss(); applyModel(after) })
            }
        })
    }
}

private fun GeometrySession.rename(item: GeoItem) = sheet(str("modules.geometry.contextMenu.renameTitle")) {
    val value = input(item.label, str("modules.geometry.contextMenu.newName"))
    val model = editor.history.value
    choices(InkChoice(str("controls.selectionToolbar.apply"), "CheckMark") {
        val next = value.text.toString().trim()
        if (next == item.label) dismiss()
        else if (next.isEmpty() || next.length > 128 || next.any(Char::isISOControl) || next in model.names ||
            ConstructionSolver.coordinate(next) != null || model.nodes.any { next in it.inputs }) {
            value.error = str("app.construction.invalid")
        } else {
            dismiss()
            applyModel(model.copy(nodes = model.nodes.map { node ->
                node.copy(label = if (node == item) next else node.label,
                    inputs = node.inputs.map { if (it == item.label) next else it })
            }))
        }
    }, columns = 1)
}
