package hehs.inkcanvas.qiqi.geometry

import android.net.Uri
import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.HorizontalScrollView
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.ScrollView
import android.widget.TextView
import hehs.inkcanvas.qiqi.*
import hehs.inkcanvas.qiqi.board.*
import hehs.inkcanvas.qiqi.features.*
import java.util.concurrent.Executors
import java.util.concurrent.Future

/** A modal workspace shares the board's selection and file picker. Each opening owns its workers. */
internal class GeometryTools(private val host: FeatureHost) : AutoCloseable {
    private var current: GeometrySession? = null

    fun open() {
        if (current != null || host.activity.isDestroyed || host.activity.isFinishing) return
        current = GeometrySession(host) { current = null }.also { it.show() }
    }

    fun layoutChanged() { current?.layoutChanged() }
    override fun close() { current?.close() }
}

internal class GeometrySession(val host: FeatureHost, private val onClose: () -> Unit) : AutoCloseable {
    val ui get() = host.ui
    val activity get() = host.activity
    private val worker = Executors.newSingleThreadExecutor()
    private val target = host.target()
    private val selection = host.board.editor.selection
    private var selected = runCatching { GeometryInk.editable(host.board.editor) }
        .onFailure { host.message(str("modules.geometry.plotWindow.shapeDataUnreadable")) }.getOrNull()
    val editor = ConstructionEditor(selected?.construction ?: Construction.triangle())
    val plot = GeometryHistory(selected?.plot ?: PlotDefinition())
    private var plotting = selected?.plot != null
    private var mesh: PlotMesh? = null
    private var plotted: PlotDefinition? = null
    private val window = FeatureWindow(host, str("app.construction.title"), ::requestClose)
    val surface = GeometrySurface(ui, editor, ::picked, ::editItem, ::changePlot, ::inspect)
    private var sheet: InkSheet? = null
    private lateinit var header: LinearLayout
    private lateinit var commands: LinearLayout
    private lateinit var tools: LinearLayout
    private lateinit var status: TextView
    private var inspector: LinearLayout? = null
    private var phoneInspector: LinearLayout? = null
    private var job: Future<*>? = null
    private var renderer: OfficeBridge? = null
    private var generation = 0
    private var closed = false
    private val valid get() = !closed && !activity.isFinishing && !activity.isDestroyed
    private val replacing get() = if (plotting) selected?.plot != null else selected?.construction != null
    private val short get() = host.layout.height < 390
    private var plotError: String? = null

    fun str(key: String, vararg args: Any) = host.str(key, *args)
    fun sheet(title: String, content: InkSheet.() -> Unit) {
        if (!valid) return
        sheet?.dismiss()
        sheet = InkSheet(ui, title, host.layout).apply(content).also { it.show() }
    }

    fun show() {
        window.show()
        layoutChanged()
        if (plotting) sample(plot.value)
    }

    private fun confirmDiscard(dirty: Boolean, then: () -> Unit) {
        if (!dirty) { then(); return }
        sheet(str("dialogs.common.discardChanges")) {
            choices(InkChoice(str("dialogs.common.cancel"), "Cancel") { dismiss() },
                InkChoice(str("dialogs.common.discardChanges"), "Delete", color = ui.danger) {
                    dismiss()
                    then()
                })
        }
    }

    private val pending get() = editor.history.dirty || editor.picked.isNotEmpty()
    private fun requestClose() = confirmDiscard(pending || plot.dirty) { close() }

    override fun close() {
        if (closed) return
        closed = true
        surface.end(false)
        cancel()
        worker.shutdown()
        sheet?.onClose = null
        sheet?.dismiss()
        sheet = null
        window.dismiss()
        onClose()
    }

    private fun cancel() {
        generation++
        job?.cancel(true)
        job = null
        renderer?.close()
        renderer = null
    }

    fun layoutChanged() {
        if (!valid) return
        surface.end(false)
        window.fit()
        val panel = window.panel
        panel.removeAllViews()
        header = ui.row()
        commands = ui.row()
        tools = ui.row()
        status = ui.label("", 13f, ui.secondary).apply {
            maxLines = if (short) 1 else 2
            ellipsize = TextUtils.TruncateAt.END
            setPaddingRelative(context.dp(8), 0, context.dp(8), 0)
            isFocusable = true
            background = ui.clickable(android.graphics.Color.TRANSPARENT)
            setOnClickListener {
                when {
                    plotting -> editFormula(plot.value)
                    editor.canFinish -> picked(editor.finish())
                    editor.picked.isNotEmpty() -> objectList()
                    else -> editor.model.names[editor.selected]?.let(::editItem) ?: objectList()
                }
            }
        }
        (surface.parent as? ViewGroup)?.removeView(surface)
        val center = ui.row()
        val stage = ui.row(true)
        stage.addView(surface, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        if (!short) stage.addView(status, MATCH_PARENT, activity.dp(48))
        // Keep the 4:3 plot proportional to the exported ink. On tall phones the remaining
        // vertical room is used for touch controls, leaving the drawing area free of overlays.
        val spare = host.layout.height - 214 - host.layout.width * 3 / 4
        phoneInspector = if (!host.layout.tablet && !short && spare >= 146) ui.row(true).also {
            stage.addView(it, MATCH_PARENT, activity.dp(spare.coerceAtMost(252)))
        } else null
        center.addView(stage, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f))
        inspector = if (host.layout.tablet) ui.row(true).also { column ->
            column.gravity = Gravity.TOP or Gravity.START
            column.setPaddingRelative(activity.dp(8), 0, activity.dp(2), 0)
            center.addView(ScrollView(activity).apply { addView(column, MATCH_PARENT, WRAP_CONTENT) },
                activity.dp(if (host.layout.wide) 272 else 212), MATCH_PARENT)
        } else null
        val top = ui.row()
        top.addView(header, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f))
        val singleBar = host.layout.width >= 720 || (short && host.layout.width >= 440)
        if (singleBar) top.addView(commands, WRAP_CONTENT, MATCH_PARENT)
        panel.addView(top, MATCH_PARENT, activity.dp(50))
        panel.addView(center, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        if (!singleBar) panel.addView(commands, MATCH_PARENT, activity.dp(48))
        val strip = HorizontalScrollView(activity).apply {
            isHorizontalScrollBarEnabled = true
            isFillViewport = true
            addView(tools, WRAP_CONTENT, MATCH_PARENT)
        }
        panel.addView(strip, MATCH_PARENT, activity.dp(if (short) 49 else 58))
        refresh()
    }

    private fun mode(isPlot: Boolean) {
        if (plotting == isPlot) return
        cancel()
        surface.end(false)
        plotting = isPlot
        if (plotting && plotted != plot.value) sample(plot.value) else refresh()
    }

    private fun LinearLayout.icon(title: String, glyph: String, enabled: Boolean = true,
                                  active: Boolean = false, click: () -> Unit) {
        addView(ui.action(title, glyph, caption = false, selected = active, enabled = enabled, action = click),
            activity.dp(48), MATCH_PARENT)
    }

    private fun LinearLayout.tab(label: String, glyph: String, active: Boolean, click: () -> Unit) {
        val text = !short || host.layout.width >= 640
        val icon = if (text && host.layout.width < 370) "" else glyph
        addView(ui.action(label, icon, caption = text, selected = active, action = click),
            LinearLayout.LayoutParams(0, MATCH_PARENT, 1f))
    }

    private fun tool(title: String, glyph: String, active: Boolean = false, click: () -> Unit) {
        val button = ui.action(title, glyph, stacked = !short, selected = active, action = click)
        button.minimumWidth = activity.dp(if (short) 54 else 68)
        tools.addView(button, WRAP_CONTENT, MATCH_PARENT)
    }

    fun refresh() {
        if (!valid) return
        val layer = if (plotting) plot else editor.history
        val pendingSteps = !plotting && editor.picked.isNotEmpty()
        val canInsert = if (plotting) job == null && mesh?.let { !it.empty && !it.limited } == true
            else !pendingSteps && editor.model.nodes.isNotEmpty()
        val title = if (replacing) str("modules.geometry.plotWindow.updateSelectedShape") else str("app.construction.insertBoard")
        header.apply {
            removeAllViews()
            icon(str("dialogs.common.close"), "Cancel", click = ::requestClose)
            tab(str("app.construction.title"), "ConstructionPolygon", !plotting) { mode(false) }
            tab(str("app.menu.formulaPlot"), "Calculator", plotting) { mode(true) }
            icon(title, "CheckMark", enabled = canInsert, active = true) { insert() }
        }
        commands.apply {
            removeAllViews()
            icon(str("board.toolbar.undo"), "Undo", layer.canUndo || pendingSteps) {
                if (plotting) { plot.undo(); sample(plot.value) }
                else { editor.undo(); refresh() }
            }
            icon(str("board.toolbar.redo"), "Redo", layer.canRedo && !pendingSteps) {
                if (plotting) { plot.redo(); sample(plot.value) }
                else { editor.redo(); refresh() }
            }
            icon(str("modules.geometry.contextMenu.standardView"), "FullScreen") {
                if (plotting) changePlot(plot.value.copy(xMin = -10.0, xMax = 10.0, yMin = -7.5, yMax = 7.5))
                else surface.fit()
            }
            if (!short || host.layout.width >= 556) {
                if (plotting) icon(str("modules.geometry.plotWindow.formula"), "Edit") { editFormula(plot.value) }
                else icon(str("app.construction.importGgb"), "OpenFile") { pickGgb() }
            }
            if (plotting) icon(str("modules.geometry.functionTable.valueTable"), "BulletedList") { valueTable() }
            else if (editor.canFinish) icon(str("controls.selectionToolbar.apply"), "CheckMark", active = true) { picked(editor.finish()) }
            else icon(str("modules.geometry.graphics.algebra"), "BulletedList") { objectList() }
            if (host.layout.width >= 300) icon(str("controls.selectionToolbar.properties"), "More") {
                if (plotting) plotOptions() else geometryOptions()
            }
        }
        tools.removeAllViews()
        inspector?.removeAllViews()
        phoneInspector?.removeAllViews()
        phoneInspector?.visibility = if (plotting) View.VISIBLE else View.GONE
        if (plotting) {
            val def = plot.value
            surface.setPlot(def, mesh)
            surface.contentDescription = str("app.menu.formulaPlot") + " · " + def.display()
            status.text = plotError ?: if (job != null) str("modules.geometry.plotWindow.calculating") else def.display()
            status.setTextColor(if (plotError != null) ui.danger else ui.text)
            tool(str("modules.geometry.plotWindow.formula"), "Edit") { editFormula(def) }
            tool(str("controls.formulaPlot." + def.kind.key), "ConstructionPolygon") { examples() }
            tool(str("modules.geometry.plotWindow.parametersABC"), "ParameterSliders") { editParameters() }
            tool(str("modules.geometry.plotWindow.coordinateRange"), "ZoomIn") { editRanges() }
            tool(str("modules.geometry.plotWindow.insertAxes"), "CoordinateAxes", def.axes) { changePlot(def.copy(axes = !def.axes)) }
            tool(str("modules.geometry.functionTable.valueTable"), "BulletedList") { valueTable() }
            inspector?.let { plotInspector(it, portrait = false) }
            phoneInspector?.let { plotInspector(it, portrait = true) }
        } else {
            surface.setPlot(null, null)
            surface.contentDescription = str("app.construction.title") + " · " + help(editor.tool)
            val item = editor.model.names[editor.selected]
            status.setTextColor(ui.secondary)
            status.text = if (pendingSteps) editor.picked.joinToString(", ") + "  ·  " + help(editor.tool)
                else if (item != null) summary(item) else help(editor.tool)
            tool(str("modules.geometry.graphics.geometry"), "ConstructionPolygon") { toolsSheet() }
            for (kind in GeoTool.entries) tool(name(kind), kind.icon, editor.tool == kind) { choose(kind) }
            inspector?.let { geometryInspector(it) }
        }
        surface.invalidate()
    }

    fun picked(result: PickResult) {
        if (result == PickResult.INVALID) host.message(str("app.construction.invalid"))
        refresh()
    }

    fun newConstruction(model: Construction) = confirmDiscard(pending) {
        if (selected?.construction != null) selected = null
        editor.reset(model)
        surface.fit()
        refresh()
    }

    fun pickGgb() = confirmDiscard(pending) {
        host.pick(listOf("*/*")) { uri -> if (uri != null && valid) readGgb(uri) }
    }

    private fun readGgb(uri: Uri) = renderGgb(str("app.construction.importGgb"),
        str("app.construction.importFailed"), { bridge ->
            require(host.fileName(uri).endsWith(".ggb", ignoreCase = true))
            val file = stageFile(activity, uri, OfficeContract.MAX_DOCUMENT)
            try {
                bridge.send(file)
                GgbFiles.read(bridge)
            } finally { file.delete() }
        }) { model ->
        if (selected?.construction != null) selected = null
        editor.reset(model)
        surface.fit()
        val skipped = model.skipped + model.scene.unresolved
        if (skipped > 0) host.message(str("app.construction.skipped", skipped))
        refresh()
    }

    fun saveGgb() {
        val model = editor.history.value
        val failed = str("app.construction.invalid")
        if (editor.picked.isNotEmpty() || model.nodes.isEmpty() || model.scene.unresolved != 0) {
            host.message(failed)
            return
        }
        renderGgb(str("dialogs.common.export") + " GGB", failed, { GgbFiles.write(it, model) }) { bytes ->
            host.saveAs("InkCanvas.ggb", "application/octet-stream") { uri ->
                if (uri == null || !valid) return@saveAs
                // The archive was fully generated and validated before offering a destination.
                // A started write is allowed to finish when the workspace closes.
                worker.execute {
                    val result = runCatching {
                        require(host.fileName(uri).endsWith(".ggb", ignoreCase = true))
                        host.writeCopy(uri, bytes)
                    }
                    activity.runOnUiThread {
                        if (!valid) return@runOnUiThread
                        if (result.isSuccess) {
                            editor.history.markSaved(model)
                            host.message(str("modules.geometry.files.geogebraSaved"))
                        } else host.message(str("app.board.saveNameExists"))
                    }
                }
            }
        }
    }

    private fun <T : Any> renderGgb(title: String, failure: String, work: (OfficeBridge) -> T, done: (T) -> Unit) {
        cancel()
        val ticket = generation
        val bridge = runCatching { OfficeBridge(activity) }.getOrNull()
        if (bridge == null) { host.message(failure); return }
        renderer = bridge
        sheet(title) {
            add(ProgressBar(activity))
            choices(InkChoice(str("dialogs.common.cancel"), "Cancel") { dismiss() }, columns = 1)
            onClose = { if (valid && generation == ticket && renderer === bridge) cancel() }
        }
        job = worker.submit {
            val result = runCatching { work(bridge) }
            activity.runOnUiThread {
                if (!valid || generation != ticket) return@runOnUiThread
                sheet?.onClose = null
                sheet?.dismiss()
                sheet = null
                bridge.close()
                renderer = null
                job = null
                result.fold(done) { host.message(failure) }
            }
        }
    }

    fun changePlot(next: PlotDefinition) {
        if (!valid) return
        if (runCatching { next.compile() }.isFailure) {
            host.message(str("modules.geometry.plotDefinition.invalidFormula"))
            surface.setPlot(plot.value, mesh)
            return
        }
        plot.commit(next)
        sample(next)
    }

    private fun sample(next: PlotDefinition) {
        cancel()
        mesh = null
        plotted = null
        plotError = null
        val ticket = generation
        job = worker.submit {
            val data = runCatching { PlotSampler(next).compute() }.getOrNull()
            activity.runOnUiThread {
                if (!valid || ticket != generation || !plotting) return@runOnUiThread
                job = null
                mesh = data
                plotted = next
                plotError = when {
                    data == null -> str("modules.geometry.plotDefinition.invalidFormula")
                    data.limited -> str("modules.geometry.plotWindow.samplingLimit")
                    data.empty -> str("modules.geometry.plotWindow.noDrawableCurve")
                    else -> null
                }
                refresh()
                if (short) plotError?.let(host::message)
            }
        }
        refresh()
    }

    private fun inspect(point: Point) {
        val value = runCatching { PlotValues(plot.value).probe(point) }.getOrNull() ?: return
        status.text = value
        if (short) host.message(value)
    }

    private fun insert() {
        confirmDiscard(if (plotting) pending else plot.dirty) {
            val board = host.board
            if (host.target() != target || (replacing && board.editor.selection != selection)) {
                host.message(str("modules.geometry.plotWindow.targetChanged"))
                return@confirmDiscard
            }
            val saved = if (replacing) selected else null
            val success = runCatching {
                val area = Box(0f, 0f, board.width.toFloat(), board.height.toFloat())
                    .transformed(board.worldToScreen.inverse())
                val group = saved?.group ?: newId()
                val style = saved?.style ?: InkStyle(board.inkColor, board.penWidth, InkTaper.NONE)
                val strokes = if (plotting) {
                    require(plotted == plot.value)
                    GeometryInk.plot(plot.value, checkNotNull(mesh), area, style, group, saved?.plotPlacement)
                } else GeometryInk.geometry(editor.history.value, area, style, group)
                board.editor.putShapeGroup(strokes, saved != null)
            }.getOrDefault(false)
            if (success) {
                board.tool = InkTool.SELECT
                close()
                host.message(str("modules.geometry.plotWindow.insertedEditableShape"))
            } else host.message(str("app.construction.nothingToInsert"))
        }
    }
}
