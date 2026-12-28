package hehs.inkcanvas.qiqi.features

import android.net.Uri
import hehs.inkcanvas.qiqi.FeatureAction
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.assistant.AssistantTools
import hehs.inkcanvas.qiqi.classroom.ClassroomTools
import hehs.inkcanvas.qiqi.cloud.CloudTools
import hehs.inkcanvas.qiqi.geometry.GeometryTools
import hehs.inkcanvas.qiqi.plugins.InkCastPlugin

internal class FeatureSet(private val host: FeatureHost) : AutoCloseable {
    private var reader: OfficeReader? = null
    private var pendingOffice: Pair<Uri, OfficeInput?>? = null
    private var paused = false
    private var scanner: PaperScanner? = null
    private val scans = ScanBook()
    private val assistant = AssistantTools(host)
    private val geometry = GeometryTools(host)
    private val classroom = ClassroomTools(host)
    private val cloud = CloudTools(host)
    private val plugins = InkCastPlugin(host)
    private val uink = UInkFiles(host)
    private var closed = false

    val actions: List<FeatureAction>
        get() = listOf(
            FeatureAction("courseware", "Word / PowerPoint", ::chooseOffice),
            FeatureAction("scanner", host.str("app.scan.title"), ::scan),
            FeatureAction("visualizer", host.str("app.module.visualizer"), ::showVisualizer),
            FeatureAction("assistant", host.str("controls.assistant.title"), assistant::open),
            FeatureAction("geometry", host.str("app.construction.title"), geometry::open),
            FeatureAction("classroom", host.str("settings.classroom.section.tools"), classroom::open),
            FeatureAction("uink", "UInk", uink::open),
            FeatureAction("cloud", host.str("app.module.cloudSync"), cloud::open),
            FeatureAction("plugins", host.str("app.inkCast.title"), plugins::open)
        )

    fun pause() {
        paused = true
        plugins.pause()
        reader?.pause()
    }

    fun resume() {
        paused = false
        offerOffice()
    }

    fun layoutChanged() {
        reader?.layoutChanged()
        scanner?.layoutChanged()
        assistant.layoutChanged()
        geometry.layoutChanged()
        classroom.layoutChanged()
        cloud.layoutChanged()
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

    fun showVisualizer() {
        if (!closed) host.openVisualizer(plugins::openVisualizerShare)
    }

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
        plugins.close()
        uink.close()
    }
}
