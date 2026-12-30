package hehs.inkcanvas.qiqi.features

import android.net.Uri
import hehs.inkcanvas.qiqi.FeatureAction
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.MainActivity
import hehs.inkcanvas.qiqi.assistant.AssistantTools
import hehs.inkcanvas.qiqi.board.BoardObject
import hehs.inkcanvas.qiqi.classroom.ClassroomTools
import hehs.inkcanvas.qiqi.cloud.CloudTools
import hehs.inkcanvas.qiqi.cloud.CloudLabTools
import hehs.inkcanvas.qiqi.geometry.GeometryTools
import hehs.inkcanvas.qiqi.lab.LabWorkspace
import hehs.inkcanvas.qiqi.lab.LabSeries
import hehs.inkcanvas.qiqi.lab.LabSharing
import hehs.inkcanvas.qiqi.plugins.EasyTierRoutes
import hehs.inkcanvas.qiqi.plugins.InkCastPlugin
import hehs.inkcanvas.qiqi.plugins.NativePluginRuntime
import hehs.inkcanvas.qiqi.plugins.VisualizerPackages
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract
import hehs.inkcanvas.qiqi.pluginDirectory

internal class FeatureSet(private val host: FeatureHost) : AutoCloseable {
    private var reader: OfficeReader? = null
    private var pendingOffice: Pair<Uri, OfficeInput?>? = null
    private var paused = false
    private var scanner: PaperScanner? = null
    private val scans = ScanBook()
    private val assistant = AssistantTools(host)
    private val geometry = GeometryTools(host)
    private val classroom = ClassroomTools(host)
    val lottery get() = classroom.lottery
    private val cloud = CloudTools(host)
    private val cloudLab = CloudLabTools(host)
    private val easyTier = EasyTierRoutes(host.activity)
    private val plugins = InkCastPlugin(host, easyTier, allowEasyTier = { nativePlugins.ready(NativePluginRuntime.EASYTIER) },
        allowCloud = ::canWatchCloudPresentation, watchCloud = ::watchCloudPresentation)
    private var lab: LabWorkspace? = null
    val nativePlugins = NativePluginRuntime(host.activity.getSharedPreferences("native-plugins", 0), ::unavailable, ::stopPlugins)
    private val labSharing = object : LabSharing {
        override fun available() = nativePlugins.canUse(NativePluginRuntime.PHYSICS, NativePluginRuntime.INKCAST, "inkcast.transport.v1")
        override fun start(frame: LabSeries, state: (Boolean) -> Unit) = plugins.openLab(frame, state)
        override fun frame(frame: LabSeries) { if (available()) plugins.offerLab(frame) else stop() }
        override fun stop() = plugins.stopLab()
    }
    private val cloudLabSharing = object : LabSharing {
        override fun available() = nativePlugins.canUse(NativePluginRuntime.PHYSICS, NativePluginRuntime.CLOUD, "presentation.cloud.v1")
        override fun start(frame: LabSeries, state: (Boolean) -> Unit) = cloudLab.share(frame, state)
        override fun frame(frame: LabSeries) { if (available()) cloudLab.offer(frame) else stop() }
        override fun stop() = cloudLab.stopPublishing()
    }
    private val uink = UInkFiles(host)
    private var closed = false
    private val labPackaged = runCatching { host.activity.assets.open("physics/index.html").use { it.read() >= 0 } }.getOrDefault(false)

    init { host.board.onEditLabChart = ::openLab }

    val actions: List<FeatureAction>
        get() = listOf(
            FeatureAction("courseware", "Word / PowerPoint", ::chooseOffice),
            FeatureAction("scanner", host.str("app.scan.title"), ::scan),
            FeatureAction("visualizer", host.str("app.module.visualizer")) { showVisualizer() },
            FeatureAction("assistant", host.str("controls.assistant.title"), assistant::open),
            FeatureAction("geometry", host.str("app.construction.title")) {
                if (nativePlugins.ready(NativePluginRuntime.GEOMETRY)) geometry.open() else disabled()
            },
            FeatureAction("classroom", host.str("settings.classroom.section.tools"), classroom::open),
            FeatureAction("uink", "UInk", uink::open),
            FeatureAction("cloud", host.str("app.module.cloudSync")) {
                if (nativePlugins.ready(NativePluginRuntime.CLOUD)) cloud.open() else disabled()
            },
            FeatureAction("cloud-presentation", host.str("app.presentation.cloud"), ::watchCloudPresentation),
            FeatureAction("inkcast", host.str("app.inkCast.title")) {
                if (nativePlugins.ready(NativePluginRuntime.INKCAST)) plugins.open() else disabled()
            },
            FeatureAction("lab", host.str("app.presentation.labTitle")) { openLab() },
            FeatureAction("plugins", host.str("settings.nav.modules")) {
                (host as? MainActivity)?.menus?.pluginDirectory()
            }
        )

    fun pause() {
        paused = true
        host.board.setHandwritingPreviewForeground(false)
        plugins.pause()
        reader?.pause()
        lab?.pause()
        cloudLab.stop()
    }

    fun resume() {
        paused = false
        host.board.setHandwritingPreviewForeground(true)
        offerOffice()
        lab?.resume()
    }

    fun layoutChanged() {
        reader?.layoutChanged()
        scanner?.layoutChanged()
        assistant.layoutChanged()
        geometry.layoutChanged()
        classroom.layoutChanged()
        cloud.layoutChanged()
        cloudLab.layoutChanged()
        plugins.layoutChanged()
    }

    private fun scan() {
        if (closed || scanner != null) return
        try {
            scanner = PaperScanner(host, scans) { scanner = null }
            scanner?.show()
        } catch (_: Exception) {
            scanner?.close()
            host.message(host.str("app.office.rendererNotReady"))
        }
    }

    fun showVisualizer(back: (() -> Unit)? = null) {
        if (closed) return
        if (!nativePlugins.ready(NativePluginRuntime.VISUALIZER)) { host.offerVisualizerInstall(back); return }
        host.openVisualizer({ file ->
            if (nativePlugins.ready(NativePluginRuntime.INKCAST)) plugins.openVisualizerShare(file)
            else { file?.delete(); disabled() }
        }, back)
    }

    fun openLab(editing: BoardObject? = null) {
        if (closed || paused || lab != null) return
        if (!nativePlugins.ready(NativePluginRuntime.PHYSICS)) { disabled(); return }
        try {
            lab = LabWorkspace(host, editing, labSharing, cloudLabSharing) { lab = null }
            lab?.open()
        } catch (_: Exception) {
            lab?.close()
            host.message(host.str("app.presentation.labOpenFailed"))
        }
    }

    private fun canWatchCloudPresentation() = nativePlugins.canUse(NativePluginRuntime.INKCAST, NativePluginRuntime.CLOUD, "presentation.cloud.v1")

    private fun watchCloudPresentation() {
        if (canWatchCloudPresentation() && !paused) cloudLab.open() else disabled()
    }

    private fun unavailable(id: String): Boolean = when (id) {
        NativePluginRuntime.EASYTIER -> easyTier.candidates().isEmpty()
        NativePluginRuntime.VISUALIZER ->
            !LiveScanContract.installed(host.activity) || VisualizerPackages.current(host.activity) == null
        NativePluginRuntime.PHYSICS -> !labPackaged
        else -> false
    }

    private fun stopPlugins(ids: Set<String>) {
        if (NativePluginRuntime.INKCAST in ids) {
            plugins.stop()
            cloudLab.stopWatching()
        }
        if (NativePluginRuntime.EASYTIER in ids) plugins.stopEasyTier()
        if (NativePluginRuntime.VISUALIZER in ids) host.stopLivePresentation()
        if (NativePluginRuntime.PHYSICS in ids) lab?.close()
        if (NativePluginRuntime.GEOMETRY in ids) geometry.close()
        if (NativePluginRuntime.SHAPE_EXPANSION in ids) host.board.cancelAdvancedSelection()
        if (NativePluginRuntime.CLOUD in ids) {
            cloud.stop()
            cloudLab.stop()
        }
    }

    private fun disabled() = host.message(host.str("settings.extensions.state.blocked"))

    private fun chooseOffice() {
        if (closed || reader != null) return
        host.pick(OfficeRoute.mimeTypes) { uri ->
            if (uri != null) openDocument(uri)
        }
    }

    fun openUInk(uri: android.net.Uri) = uink.openDocument(uri)

    fun openDocument(uri: Uri, input: OfficeInput? = null) {
        if (closed) return
        pendingOffice = uri to input
        offerOffice()
    }

    private fun offerOffice() {
        val (uri, input) = pendingOffice ?: return
        if (closed || paused || host.activity.isFinishing || host.activity.isDestroyed) return
        val current = reader
        if (current != null && !current.readyForDocument) return
        pendingOffice = null
        try {
            if (current != null) {
                current.offerDocument(uri, input)
                return
            }
            val next = OfficeReader(host) {
                reader = null
                offerOffice()
            }
            reader = next
            next.onAvailable = ::offerOffice
            next.open(uri, input)
        } catch (_: Exception) {
            if (current == null) reader?.close()
            host.message(host.str("app.office.rendererNotReady"))
        }
    }

    override fun close() {
        closed = true
        pendingOffice = null
        reader?.close()
        scanner?.close()
        scans.clear()
        assistant.close()
        geometry.close()
        classroom.close()
        cloud.close()
        cloudLab.close()
        plugins.close()
        lab?.close()
        host.board.onEditLabChart = null
        uink.close()
    }
}
