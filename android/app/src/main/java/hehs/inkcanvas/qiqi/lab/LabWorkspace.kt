package hehs.inkcanvas.qiqi.lab

import android.Manifest
import android.app.Dialog
import android.net.Uri
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.provider.OpenableColumns
import android.util.Base64
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.Window
import android.view.WindowInsets
import android.view.WindowManager
import android.widget.FrameLayout
import android.window.OnBackInvokedCallback
import android.window.OnBackInvokedDispatcher
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkChoice
import hehs.inkcanvas.qiqi.InkSheet
import hehs.inkcanvas.qiqi.SafeEdges
import hehs.inkcanvas.qiqi.board.BoardCodec
import hehs.inkcanvas.qiqi.board.BoardImages
import hehs.inkcanvas.qiqi.board.BoardObject
import hehs.inkcanvas.qiqi.drawBehindSystemBars
import hehs.inkcanvas.qiqi.plugins.livescan.LabCameraContract as Camera
import hehs.inkcanvas.qiqi.workspaceEdges
import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.util.concurrent.Executors
import org.json.JSONArray
import org.json.JSONObject

internal fun WindowInsets.labContentEdges(): SafeEdges {
    val edges = workspaceEdges()
    val keyboard = if (Build.VERSION.SDK_INT >= 30) getInsets(WindowInsets.Type.ime()).bottom else 0
    return edges.copy(bottom = maxOf(edges.bottom, keyboard))
}

@Suppress("DEPRECATION")
private fun WindowInsets.consumedByLab(): WindowInsets {
    if (Build.VERSION.SDK_INT >= 30) return WindowInsets.CONSUMED
    val bars = consumeSystemWindowInsets().consumeStableInsets()
    return if (Build.VERSION.SDK_INT >= 28) bars.consumeDisplayCutout() else bars
}

internal interface LabSharing {
    fun available(): Boolean
    fun start(frame: LabSeries, state: (Boolean) -> Unit)
    fun frame(frame: LabSeries)
    fun stop()
}

/** Native owner of one offline lab workbench, including capture, export and board edits. */
internal class LabWorkspace(
    private val host: FeatureHost,
    private val editing: BoardObject?,
    private val sharing: LabSharing? = null,
    private val cloudSharing: LabSharing? = null,
    private val bluetoothEnvironment: LabBluetoothAccess = LabBluetoothEnvironment(host.activity),
    private val onClose: () -> Unit,
) : AutoCloseable {
    private val main = Handler(Looper.getMainLooper())
    private val work = Executors.newSingleThreadExecutor()
    private var closed = false
    private var foreground = true
    private var loaded = false
    private var ready = false
    private var busy = false
    private var permissionsInFlight = false
    private var pendingStart: LabRequest? = null
    private var cameraRun: Camera.Request? = null
    private var bluetoothConsent: LabBluetoothRequest? = null
    private var bluetoothSheet: InkSheet? = null
    private val bluetoothConsentTimeout = Runnable { bluetoothConsent?.let(::cancelBluetoothConsent) }
    private var shared = false
    private var activeSharing: LabSharing? = null
    private var chart: LabChart? = null
    private val web = LabWebView(host.activity, ::request, ::failed)
    private val appearance = host.ui
    private val content = FrameLayout(host.activity).apply {
        // Continue the lab page's background under the transparent system bars.
        setBackgroundColor(if (appearance.dark) 0xff16191e.toInt() else 0xfff4f6fa.toInt())
        addView(web.view, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
        setOnApplyWindowInsetsListener { view, insets ->
            val safe = insets.labContentEdges()
            view.setPadding(safe.left, safe.top, safe.right, safe.bottom)
            insets.consumedByLab()
        }
    }
    private val capture = LabCapture(host.activity, web::send) { error("app.presentation.labSourceUnavailable", it) }
    private val bluetooth = LabBluetoothCapture(
        { foreground && !closed && bluetoothEnvironment.permissionGranted }, web::send, ::bluetoothFinished,
    )
    private val dialog = object : Dialog(host.activity, if (appearance.dark) android.R.style.Theme_Material_NoActionBar
        else android.R.style.Theme_Material_Light_NoActionBar) {
        private var unregister: (() -> Unit)? = null
        override fun onStart() {
            super.onStart()
            window?.let(appearance::styleSystemBars)
            content.requestApplyInsets()
            if (Build.VERSION.SDK_INT >= 33) {
                val dispatcher = onBackInvokedDispatcher
                val callback = OnBackInvokedCallback { web.back(::close) }
                dispatcher.registerOnBackInvokedCallback(OnBackInvokedDispatcher.PRIORITY_DEFAULT, callback)
                unregister = { dispatcher.unregisterOnBackInvokedCallback(callback) }
            }
        }
        override fun onStop() {
            unregister?.invoke()
            unregister = null
            super.onStop()
        }
        override fun onWindowFocusChanged(hasFocus: Boolean) {
            super.onWindowFocusChanged(hasFocus)
            if (hasFocus) window?.let(appearance::styleSystemBars)
        }
        @Suppress("DEPRECATION", "OVERRIDE_DEPRECATION")
        override fun onBackPressed() = web.back(::close)
    }.apply {
        requestWindowFeature(Window.FEATURE_NO_TITLE)
        setCanceledOnTouchOutside(false)
        setOnDismissListener { close() }
        @Suppress("DEPRECATION")
        window?.apply {
            drawBehindSystemBars()
            setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        }
        setContentView(content)
    }

    fun open() {
        dialog.show()
        dialog.window?.setLayout(MATCH_PARENT, MATCH_PARENT)
        web.open()
        if (editing == null) loaded = true else work.execute {
            val decoded = editing.metadata?.let(LabBridgeProtocol::decodeMetadata)
            main.post {
                if (closed) return@post
                if (decoded == null) { failed(); return@post }
                chart = decoded
                loaded = true
                configure()
            }
        }
    }

    private fun configure() {
        if (!ready || !loaded || closed) return
        val features = mutableListOf("insert", "export", "import", "tone")
        if (sharing?.available() == true) features += "lab"
        if (cloudSharing?.available() == true) features += "cloud"
        val sources = capture.sources().toMutableList()
        if (host.hasLabCamera()) {
            sources += Camera.Source.entries.map { it.key }
            features += "nativeOpticalActivity"
        }
        if (bluetoothEnvironment.supported) sources += LAB_BLUETOOTH_SOURCE
        val settings = JSONObject().put("type", "configure").put("locale", host.ui.strings.tag)
            .put("dark", appearance.dark).put("sources", JSONArray(sources))
            .put("features", JSONArray(features))
            .put("frame", chart?.frame?.json ?: JSONObject.NULL)
        chart?.dataset?.let { settings.put("dataset", it.json) }
        web.send(settings)
    }

    private fun request(request: LabRequest) {
        if (closed) return
        when (request.type) {
            "ready" -> { ready = true; configure() }
            "close" -> close()
            "start" -> if (foreground) start(request)
            "stop" -> {
                if (pendingStart?.run == request.run) pendingStart = null
                cameraRun?.takeIf { it.run == request.run }?.let { stopCamera(it, stopWindow = true) }
                bluetoothConsent?.takeIf { it.run == request.run }?.let(::cancelBluetoothConsent)
                bluetooth.stop(request.run)
                capture.stop(request.run)
            }
            "tone" -> if (foreground && !capture.tone(request)) error("app.presentation.labSourceUnavailable", request.run)
            "insert" -> if (foreground && loaded) insert(request)
            "import" -> if (foreground) importFile()
            "export" -> if (foreground) exportFile(request.json)
            "share" -> share(request)
            "frame" -> if (foreground && shared) request.chart?.frame?.let { activeSharing?.frame(it) }
        }
    }

    private fun share(request: LabRequest) {
        val frame = request.chart?.frame
        val sender = when (request.json.opt("target")) {
            "lab" -> sharing
            "cloud" -> cloudSharing
            else -> null
        }
        if (!request.json.getBoolean("enabled")) {
            stopSharing()
        } else if (activeSharing == null) {
            if (foreground && frame != null && sender?.available() == true) {
                activeSharing = sender
                sender.start(frame) { enabled ->
                    if (activeSharing !== sender) return@start
                    if (!enabled) activeSharing = null
                    shareState(enabled)
                }
            } else shareState(false)
        }
    }

    private fun stopSharing() {
        val sender = activeSharing
        activeSharing = null
        sender?.stop()
        shareState(false)
    }

    private fun shareState(enabled: Boolean) {
        if (closed) return
        shared = enabled
        web.send(JSONObject().put("type", "sharing").put("enabled", enabled))
    }

    private fun start(request: LabRequest) {
        if (permissionsInFlight) {
            request.bluetooth?.let { bluetoothFinished(it, true) }
            return
        }
        cameraRun?.let { stopCamera(it, stopWindow = true) }
        bluetoothConsent?.let(::cancelBluetoothConsent)
        bluetooth.stop()
        request.bluetooth?.let { startBluetooth(it); return }
        val sources = sources(request)
        Camera.Source.fromKey(sources.singleOrNull())?.let { source ->
            startCamera(Camera.Request(checkNotNull(request.run), source, request.json.getInt("rate").coerceIn(1, source.maxRate)))
            return
        }
        if (!capture.sources().containsAll(sources)) {
            error("app.presentation.labSourceUnavailable", request.run)
            return
        }
        capture.stop()
        pendingStart = request
        val missing = capture.missingPermissions(sources)
        if (missing.isEmpty()) {
            finishStart()
        } else {
            permissionsInFlight = true
            host.requestLabPermissions(missing) {
                permissionsInFlight = false
                if (foreground) finishStart()
            }
        }
    }

    private fun finishStart() {
        val request = pendingStart ?: return
        if (closed || !foreground || permissionsInFlight) return
        pendingStart = null
        val sources = sources(request)
        if (capture.missingPermissions(sources).isNotEmpty()) error("app.presentation.labPermissionDenied", request.run)
        else if (!capture.start(checkNotNull(request.run), sources, request.json.getInt("rate"), request.sourceRates))
            error("app.presentation.labSourceUnavailable", request.run)
    }

    private fun sources(request: LabRequest): Set<String> {
        val array = request.json.getJSONArray("sources")
        return (0 until array.length()).mapTo(LinkedHashSet(), array::getString)
    }

    private fun startBluetooth(request: LabBluetoothRequest) {
        pendingStart = null
        capture.stop()
        if (activeSharing != null) stopSharing()
        if (!bluetoothEnvironment.supported) {
            bluetoothFinished(request, true)
            return
        }
        bluetoothConsent = request
        main.postDelayed(bluetoothConsentTimeout, 45_000L)
        if (bluetoothEnvironment.permissionGranted) {
            chooseBluetoothDevice(request)
        } else if (Build.VERSION.SDK_INT >= 31) {
            showBluetoothSheet(request) {
                primary(InkChoice(host.str("app.presentation.labBluetoothChoose")) {
                    dismissBluetoothSheet()
                    permissionsInFlight = true
                    host.requestLabPermissions(listOf(Manifest.permission.BLUETOOTH_CONNECT)) {
                        permissionsInFlight = false
                        if (foreground && bluetoothConsent === request) chooseBluetoothDevice(request)
                    }
                })
            }
        } else cancelBluetoothConsent(request, "app.presentation.labPermissionDenied")
    }

    private fun chooseBluetoothDevice(request: LabBluetoothRequest) {
        if (closed || !foreground || bluetoothConsent !== request || bluetoothSheet != null) return
        if (!bluetoothEnvironment.permissionGranted) {
            cancelBluetoothConsent(request, "app.presentation.labPermissionDenied")
            return
        }
        val devices = bluetoothEnvironment.pairedDevices()
        if (devices.isEmpty()) {
            cancelBluetoothConsent(request, "app.presentation.labBluetoothNoDevices")
            return
        }
        showBluetoothSheet(request) {
            for ((index, device) in devices.withIndex()) {
                val name = device.label ?: host.str("app.presentation.labBluetoothDevice", index + 1)
                command(InkChoice(name) {
                    if (closed || !foreground || bluetoothConsent !== request) return@InkChoice
                    bluetoothConsent = null
                    main.removeCallbacks(bluetoothConsentTimeout)
                    dismissBluetoothSheet()
                    bluetooth.start(request, device)
                })
            }
        }
    }

    private fun showBluetoothSheet(request: LabBluetoothRequest, content: InkSheet.() -> Unit) {
        val sheet = InkSheet(host.ui, host.str("app.presentation.labBluetoothTitle"), host.layout)
        bluetoothSheet = sheet
        sheet.apply {
            text(host.str("app.presentation.labBluetoothHint", host.str(request.metric.label)))
            content()
            onClose = { cancelBluetoothConsent(request) }
            show()
        }
    }

    private fun dismissBluetoothSheet() {
        val sheet = bluetoothSheet
        bluetoothSheet = null
        sheet?.onClose = null
        sheet?.dismiss()
    }

    private fun cancelBluetoothConsent(request: LabBluetoothRequest, message: String? = null) {
        if (bluetoothConsent !== request) return
        bluetoothConsent = null
        main.removeCallbacks(bluetoothConsentTimeout)
        dismissBluetoothSheet()
        if (!closed) message?.let { error(it, request.run) }
        bluetoothFinished(request, false)
    }

    private fun bluetoothFinished(request: LabBluetoothRequest, failed: Boolean) {
        if (closed) return
        if (failed) error("app.presentation.labSourceUnavailable", request.run)
        web.send(request.stopped())
    }

    private fun startCamera(request: Camera.Request) {
        pendingStart = null
        capture.stop()
        if (activeSharing != null) stopSharing()
        cameraRun = request
        val launched = host.startLabCamera(request, { reading ->
            if (!closed && cameraRun === request) web.send(LabCameraEvents.reading(request, reading))
        }, { stopCamera(request, stopWindow = false) })
        if (!launched) {
            stopCamera(request, stopWindow = false)
            error("app.presentation.labSourceUnavailable")
        }
    }

    private fun stopCamera(request: Camera.Request, stopWindow: Boolean) {
        if (cameraRun !== request) return
        cameraRun = null
        if (stopWindow) host.stopLabCamera()
        if (!closed) {
            web.send(LabCameraEvents.stopped(request))
            if (!foreground) web.view.onPause()
        }
    }

    fun pause() {
        foreground = false
        bluetooth.stop()
        if (!permissionsInFlight) bluetoothConsent?.let(::cancelBluetoothConsent)
        capture.stop()
        if (activeSharing != null) stopSharing()
        // Only the trusted LiveScan activity can continue until it loses its own foreground window.
        if (cameraRun != null) return
        if (!permissionsInFlight) {
            pendingStart = null
            web.send(JSONObject().put("type", "pause"))
        }
        web.view.onPause()
    }

    fun resume() {
        if (closed) return
        foreground = true
        web.view.onResume()
        finishStart()
        if (!permissionsInFlight) bluetoothConsent?.let(::chooseBluetoothDevice)
    }

    private fun insert(request: LabRequest) {
        if (busy) return
        val chart = request.chart ?: return
        busy = true
        work.execute {
            val image = runCatching {
                val bytes = Base64.decode(request.json.getString("png"), Base64.NO_WRAP)
                require(bytes.size in 1..LabBridgeProtocol.PNG_BYTES)
                val picture = BoardImages.inspect(bytes)
                require(picture.mime == "image/png")
                bytes to picture.size
            }.getOrNull()
            main.post {
                if (closed) return@post
                val edit = image?.let { (bytes, size) ->
                    host.board.planLabChart(bytes, size, chart.frame.json.getString("title"), chart.metadata(), editing)
                }
                if (edit == null) { busy = false; error("app.presentation.labOpenFailed"); return@post }
                work.execute {
                    val fits = BoardCodec.fitsManifest(edit.after)
                    main.post {
                        if (closed) return@post
                        busy = false
                        if (!fits) error("mobile.tooLarge")
                        else if (host.board.applyLabChart(edit)) close()
                        else error("app.presentation.labOpenFailed")
                    }
                }
            }
        }
    }

    private fun importFile() {
        if (busy) return
        busy = true
        host.pick(listOf("text/*", "application/json", "application/xml", "application/octet-stream")) { uri ->
            if (closed) return@pick
            if (uri == null) { busy = false; return@pick }
            work.execute {
                val result = runCatching {
                    val name = displayName(uri)
                    require(name.substringAfterLast('.').lowercase() in setOf("phyphox", "xml", "csv", "json"))
                    val bytes = host.activity.contentResolver.openInputStream(uri)?.use { it.readBounded(LabBridgeProtocol.DATASET_BYTES) }
                    checkNotNull(bytes)
                    JSONObject().put("type", "file").put("name", name).put("content", bytes.decodeToString(throwOnInvalidSequence = true))
                }.getOrNull()
                main.post {
                    if (closed) return@post
                    busy = false
                    if (result != null) web.send(result) else error("app.presentation.labOpenFailed")
                }
            }
        }
    }

    private fun exportFile(json: JSONObject) {
        if (busy) return
        val name = safeName(json.opt("name") as? String ?: return)
        val extension = name.substringAfterLast('.').lowercase()
        val mime = when (extension) {
            "csv" -> "text/csv"
            "json" -> "application/json"
            "phyphox" -> "application/xml"
            "xlsx" -> "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
            "zip" -> "application/zip"
            else -> return error("app.presentation.labOpenFailed")
        }
        busy = true
        work.execute {
            val limit = LabBridgeProtocol.EXPORT_BYTES
            val bytes = if (extension == "xlsx" || extension == "zip") {
                (json.opt("base64") as? String)?.takeIf { LabBridgeProtocol.base64Bytes(it, limit) >= 4 }
                    ?.let { runCatching { Base64.decode(it, Base64.NO_WRAP) }.getOrNull() }
                    ?.takeIf { it[0] == 0x50.toByte() && it[1] == 0x4b.toByte() && it[2] == 0x03.toByte() && it[3] == 0x04.toByte() }
            } else (json.opt("content") as? String)?.takeIf { LabBridgeProtocol.fits(it, limit) }?.toByteArray()
            main.post {
                if (closed) return@post
                if (bytes == null) { busy = false; error("mobile.tooLarge"); return@post }
                host.saveAs(name, mime) { uri ->
                    if (closed) return@saveAs
                    if (uri == null) { busy = false; return@saveAs }
                    work.execute {
                        val saved = runCatching {
                            host.activity.contentResolver.openOutputStream(uri)?.use { it.write(bytes) } != null
                        }.getOrDefault(false)
                        main.post {
                            if (closed) return@post
                            busy = false
                            if (!saved) error("dialogs.toast.saveFailed")
                        }
                    }
                }
            }
        }
    }

    private fun displayName(uri: Uri): String {
        val name = host.activity.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)
            ?.use { if (it.moveToFirst()) it.getString(0) else null }
        return safeName(name ?: "experiment.phyphox")
    }

    private fun safeName(raw: String) = raw.substringAfterLast('/').substringAfterLast('\\').take(100)
        .filter { it.isLetterOrDigit() || it in " -_." }.trim().trimStart('.')

    private fun InputStream.readBounded(limit: Int): ByteArray {
        val bytes = ByteArrayOutputStream()
        val block = ByteArray(8192)
        while (true) {
            val count = read(block)
            if (count < 0) return bytes.toByteArray()
            require(bytes.size() + count <= limit)
            bytes.write(block, 0, count)
        }
    }

    private fun error(key: String, run: Int? = null) {
        val event = JSONObject().put("type", "error").put("message", host.str(key))
        run?.let { event.put("run", it) }
        web.send(event)
    }

    private fun failed() {
        close()
        host.message(host.str("app.presentation.labOpenFailed"))
    }

    override fun close() {
        if (closed) return
        closed = true
        pendingStart = null
        bluetoothConsent?.let(::cancelBluetoothConsent)
        bluetooth.close()
        cameraRun?.let { stopCamera(it, stopWindow = true) }
        stopSharing()
        capture.close()
        main.removeCallbacksAndMessages(null)
        work.shutdownNow()
        dialog.setOnDismissListener(null)
        dialog.dismiss()
        web.close()
        onClose()
    }
}
