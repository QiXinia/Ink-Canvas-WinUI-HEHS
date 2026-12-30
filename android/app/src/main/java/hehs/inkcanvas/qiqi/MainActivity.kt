package hehs.inkcanvas.qiqi

import android.Manifest
import android.app.Activity
import android.content.ClipData
import android.content.Intent
import android.content.pm.ActivityInfo
import android.content.pm.PackageManager
import android.content.res.Configuration
import android.graphics.Bitmap
import android.graphics.Color
import android.graphics.Rect
import android.media.projection.MediaProjectionManager
import android.net.Uri
import android.os.Build
import android.os.Binder
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.ResultReceiver
import android.provider.MediaStore
import android.view.Gravity
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import android.widget.FrameLayout
import android.widget.ProgressBar
import android.widget.Toast
import android.window.OnBackInvokedDispatcher
import hehs.inkcanvas.qiqi.board.InkBoard
import hehs.inkcanvas.qiqi.features.FeatureSet
import hehs.inkcanvas.qiqi.features.target
import hehs.inkcanvas.qiqi.plugins.InkCastScreenCapture
import hehs.inkcanvas.qiqi.plugins.NativePluginRuntime
import hehs.inkcanvas.qiqi.plugins.livescan.LabCameraContract
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract
import java.io.File
import java.util.concurrent.Executors

internal open class MainActivity : Activity(), FeatureHost {
    override val activity: Activity get() = this
    final override lateinit var board: InkBoard
        private set
    final override lateinit var ui: InkUi
        private set
    final override var layout = BoardLayout.forSize(360, 720)
        private set
    internal val preferences by lazy { getSharedPreferences("workspace", MODE_PRIVATE) }
    internal lateinit var features: FeatureSet
        private set
    internal lateinit var files: DocumentActions
        private set
    internal lateinit var menus: BoardMenus
        private set
    internal lateinit var navigator: BoardNavigator
        private set
    internal lateinit var chrome: CanvasChrome
        private set

    private lateinit var viewport: FrameLayout
    private lateinit var busy: FrameLayout
    private var pickerResult: ((Uri?) -> Unit)? = null
    private var cameraPermissionResult: ((Boolean) -> Unit)? = null
    private var labPermissionResult: (() -> Unit)? = null
    private var labCamera: LabCameraSession? = null
    private var pairingResult: ((Bitmap?) -> Unit)? = null
    private var galleryOpen = false
    private var pendingPhotos: List<Uri>? = null
    private var pendingDocument: IncomingDocument? = null
    private var foreground = false
    private var shortcutsLanguage: String? = null
    private val capturing get() = pickerResult != null || pairingResult != null || galleryOpen || cameraPermissionResult != null
    private var captureUri: Uri? = null
    private var captureForBoard = false
    private var visualizerCommand: ((Int, File?) -> Unit)? = null
    private var activeSheet: InkSheet? = null
    private lateinit var workspaceInsets: WorkspaceInsetsController
    private val lastConfiguration = Configuration()
    private val worker = Executors.newSingleThreadExecutor()
    private var working = false
    private var closed = false
    private var systemReady = false
    private val draft = DraftStore(this)
    internal val boardArchive by lazy {
        BoardAutoArchive(this) { systemReady && !closed && !working && !capturing && hasWindowFocus() }
    }
    private val screenCapture = InkCastScreenCapture(this, ::askScreenConsent, { str(it) })
    internal val hasUnsavedBoard get() = board.dirty || draft.recovered

    private class LabCameraSession(val stopped: () -> Unit) {
        val lifetime = Binder()
        var lastReading = -1.0
    }

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        lastConfiguration.setTo(resources.configuration)
        rebuildTheme()
        val container = FrameLayout(this).apply { setBackgroundColor(ui.surface) }
        viewport = FrameLayout(this)
        container.addView(viewport, match())
        board = InkBoard(this)
        viewport.addView(board, match())
        files = DocumentActions(this)
        menus = BoardMenus(this)
        menus.restorePreferences()
        features = FeatureSet(this)
        chrome = CanvasChrome(this)
        navigator = BoardNavigator(this)
        viewport.addView(navigator, FrameLayout.LayoutParams(dp(130), dp(86)))
        viewport.addView(chrome, match())
        busy = FrameLayout(this).apply {
            elevation = dp(8).toFloat()
            visibility = View.GONE
            isClickable = true
            isFocusable = true
            setBackgroundColor(0x22000000)
            val panel = ui.bar()
            panel.addView(ProgressBar(context), dp(32), dp(32))
            panel.addView(ui.label(str("mobile.loading")).apply {
                setPaddingRelative(dp(10), 0, dp(8), 0)
            })
            addView(panel, FrameLayout.LayoutParams(-2, -2, Gravity.CENTER))
        }
        viewport.addView(busy, match())
        workspaceInsets = WorkspaceInsetsController(this, container)
        viewport.addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ ->
            updateLayout()
            if (pendingDocument != null) viewport.post { drainDocument() }
        }
        setContentView(container)
        updateSystemBars()
        board.onDrawingStarted = {
            chrome.dismissStart()
            activeSheet?.takeUnless { it.staysOpenWhileDrawing }?.dismiss()
        }
        board.onLimitReached = { message(str("mobile.tooLarge")) }
        board.onVideoRequested = files.video::show
        board.onChanged = {
            menus.paperChanged()
            chrome.refresh()
            navigator.refresh()
            if (systemReady) draft.schedule()
            boardArchive.boardChanged()
        }
        if (Build.VERSION.SDK_INT >= 33) {
            onBackInvokedDispatcher.registerOnBackInvokedCallback(
                OnBackInvokedDispatcher.PRIORITY_DEFAULT, ::back
            )
        }
        state?.getString("capture")?.let {
            captureUri = Uri.parse(it)
            captureForBoard = state.getBoolean("captureForBoard")
            pickerResult = if (captureForBoard) files::acceptCamera else { uri ->
                uri?.let { source -> ExchangeProvider.file(this, source).delete() }
            }
        }
        galleryOpen = state?.getBoolean("galleryOpen") == true
        draft.restore {
            systemReady = true
            if (state == null && !hasUnsavedBoard && pendingPhotos == null && pendingDocument == null &&
                intent?.action == Intent.ACTION_MAIN && LaunchAction.from(intent) == null) chrome.offerStart()
            chrome.refresh(force = true)
            val photos = pendingPhotos
            pendingPhotos = null
            if (photos != null) files.openPhotos(photos)
            else if (state == null && pendingDocument == null) openRequestedDocument(intent)
            drainDocument()
        }
        refreshShortcuts()
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        openRequestedDocument(intent)
    }

    private fun refreshShortcuts() {
        val theme = ui
        if (closed || shortcutsLanguage == theme.strings.tag) return
        shortcutsLanguage = theme.strings.tag
        val app = applicationContext
        worker.execute { LaunchAction.publish(app, theme) }
    }

    private fun openRequestedDocument(source: Intent?) {
        if (source == null || closed) return
        if (source.action == Intent.ACTION_VIEW ||
            (source.action == Intent.ACTION_SEND && source.type != "text/plain")) {
            val request = incomingDocument(source) ?: return
            // The newest explicit file choice supersedes an earlier choice still waiting for startup.
            pendingDocument = request
            drainDocument()
            return
        }
        if (!systemReady || working || capturing) return
        LaunchAction.from(source)?.let { it.open(this); return }
        if (source.action == Intent.ACTION_SEND && source.type == "text/plain") {
            val note = runCatching { source.getCharSequenceExtra(Intent.EXTRA_TEXT)?.toString() }.getOrNull()
            if (!note.isNullOrBlank()) {
                if (note.length > 20_000) message(str("mobile.tooLarge"))
                else menus.textEditor(shared = note)
            }
            return
        }
        if (source.flags and Intent.FLAG_GRANT_READ_URI_PERMISSION == 0) return
        if (source.action == Intent.ACTION_SEND_MULTIPLE) {
            if (source.type?.startsWith("image/") == true) receiveGallery(source)
        }
    }

    private fun drainDocument() {
        val request = pendingDocument ?: return
        if (!foreground || !systemReady || working || capturing || activeSheet != null || closed || isFinishing) return
        // onResume can precede attachment. The renderer and its dialog require a laid-out activity window.
        if (!viewport.isAttachedToWindow || viewport.width <= 0 || viewport.height <= 0) return
        pendingDocument = null
        files.open(request.uri, request.officeHint)
    }

    private fun receiveGallery(source: Intent) {
        val photos = try { photoUris(source) }
        catch (_: PageLimitException) { message(str("modules.pdf.pageRange.exceedsCapacity")); return }
        catch (_: RuntimeException) { message(str("mobile.unavailable")); return }
        if (systemReady) files.openPhotos(photos) else pendingPhotos = photos
    }

    @Suppress("DEPRECATION")
    internal fun gallery() {
        if (closed || capturing || working) return
        val intent = Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
            .setType("image/*").putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true)
        galleryOpen = true
        try { startActivityForResult(intent, GALLERY_REQUEST) }
        catch (_: RuntimeException) {
            galleryOpen = false
            message(str("mobile.unavailable"))
        }
    }

    private fun match() = FrameLayout.LayoutParams(-1, -1)

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        val changes = lastConfiguration.updateFrom(newConfig)
        if (!::viewport.isInitialized) return
        val appearance = ActivityInfo.CONFIG_UI_MODE or ActivityInfo.CONFIG_LOCALE or ActivityInfo.CONFIG_LAYOUT_DIRECTION or
            ActivityInfo.CONFIG_FONT_SCALE or ActivityInfo.CONFIG_DENSITY
        workspaceInsets.fit()
        if (changes and appearance != 0) reloadAppearance() else updateLayout(force = true)
    }

    private fun updateLayout(force: Boolean = false) {
        if (viewport.width == 0 || viewport.height == 0) return
        val density = resources.displayMetrics.density
        val next = BoardLayout.forSize((viewport.width / density).toInt(), (viewport.height / density).toInt())
        val origin = IntArray(2)
        viewport.getLocationOnScreen(origin)
        val area = Rect(origin[0], origin[1], origin[0] + viewport.width, origin[1] + viewport.height)
        if (!force && next == layout && area == ui.workspaceFrame && chrome.childCount > 0) return
        ui.workspaceFrame = area
        layout = next
        activeSheet?.fit(next)
        navigator.arrange()
        chrome.refresh(force = true)
        if (::features.isInitialized) features.layoutChanged()
        if (::files.isInitialized) files.layoutChanged()
    }

    private fun rebuildTheme() {
        val strings = InkStrings(assets, preferences.getString("locale", null), resources.configuration.locales[0])
        ui = InkUi(this, strings, preferences.getBoolean("filled", false))
    }

    private fun updateSystemBars() = ui.styleSystemBars(window)

    internal fun reloadAppearance() {
        activeSheet?.dismiss()
        rebuildTheme()
        updateSystemBars()
        (viewport.parent as? View)?.setBackgroundColor(ui.surface)
        updateLayout(force = true)
        refreshShortcuts()
    }

    override fun str(key: String, vararg args: Any): String = ui.tr(key, *args)

    override fun message(text: String) {
        if (!closed) Toast.makeText(this, text, Toast.LENGTH_SHORT).show()
    }

    internal fun sheet(title: String, content: InkSheet.() -> Unit): InkSheet {
        activeSheet?.dismiss()
        val sheet = InkSheet(ui, title, layout, viewport)
        activeSheet = sheet
        sheet.content()
        val cleanUp = sheet.onClose
        sheet.onClose = {
            if (activeSheet === sheet) activeSheet = null
            cleanUp?.invoke()
            if (pendingDocument != null) viewport.post { drainDocument() }
        }
        sheet.show()
        return sheet
    }

    internal fun confirm(title: String, label: String, onConfirm: () -> Unit) {
        sheet(title) {
            choices(
                InkChoice(str("board.common.cancel")) { dismiss() },
                InkChoice(label, color = ui.danger) { dismiss(); onConfirm() }
            )
        }
    }

    override fun replaceDocument(action: () -> Unit) {
        if (!hasUnsavedBoard) return action()
        sheet(str("modules.infinite.window.unsavedMessage")) {
            choices(
                InkChoice(str("board.common.save"), "Save", color = ui.accent) {
                    dismiss()
                    files.export(OutputKind.BOARD, afterSave = action)
                },
                InkChoice(str("dialogs.common.discardChanges"), color = ui.danger) {
                    dismiss()
                    action()
                },
                InkChoice(str("board.common.cancel")) { dismiss() },
                columns = 1
            )
        }
    }

    override fun savedOrReplaced() {
        chrome.dismissStart()
        draft.reset()
        chrome.refresh(force = true)
    }

    internal fun <T> task(
        errorKey: String,
        background: () -> T,
        dispose: ((T) -> Unit)? = null,
        complete: (T) -> Unit
    ) {
        if (closed || working) return
        working = true
        busy.visibility = View.VISIBLE
        worker.execute {
            val result = runCatching(background)
            runOnUiThread {
                if (closed) {
                    result.getOrNull()?.let { dispose?.invoke(it) }
                    return@runOnUiThread
                }
                working = false
                busy.visibility = View.GONE
                result.mapCatching(complete).exceptionOrNull()?.let { error ->
                    val key = when (error) {
                        is MediaLimitException, is OutOfMemoryError -> "mobile.tooLarge"
                        is PageLimitException -> "modules.pdf.pageRange.exceedsCapacity"
                        else -> errorKey
                    }
                    message(str(key, error.localizedMessage.orEmpty().take(120)))
                }
                drainDocument()
            }
        }
    }

    override fun pick(mimes: List<String>, result: (Uri?) -> Unit) {
        val intent = Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
        intent.type = mimes.singleOrNull() ?: "*/*"
        if (mimes.size > 1) intent.putExtra(Intent.EXTRA_MIME_TYPES, mimes.toTypedArray())
        launchPicker(intent, null, result)
    }

    override fun saveAs(name: String, mime: String, result: (Uri?) -> Unit) {
        val intent = Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
            .setType(mime).putExtra(Intent.EXTRA_TITLE, name)
        launchPicker(intent, null, result)
    }

    internal fun capture() = launchCamera(true, files::acceptCamera)

    override fun capturePhoto(result: (File?) -> Unit) {
        launchCamera(false) { source -> acceptPhoto(source, result) }
    }

    override fun hasLiveScan() = LiveScanContract.installed(this)

    override fun captureLiveScan(result: (File?) -> Unit) {
        if (closed || working || capturing) return result(null)
        if (!hasLiveScan()) {
            message(str("mobile.unavailable"))
            return result(null)
        }
        val uri = runCatching { ExchangeProvider.create(this, "jpg") }.getOrElse {
            message(str("mobile.unavailable"))
            return result(null)
        }
        captureForBoard = false
        launchPicker(LiveScanContract.request(uri) { str(it) }, uri) { source -> acceptPhoto(source, result) }
    }

    private var livePresentationOpen = false

    override fun hasLivePresentation() = features.nativePlugins.ready(NativePluginRuntime.VISUALIZER)

    override fun offerVisualizerInstall(back: (() -> Unit)?) {
        if (!closed && !isFinishing) visualizerPanel(back)
    }

    override fun openVisualizer(share: (File?) -> Unit, onCancel: (() -> Unit)?) {
        if (closed || working || capturing) return
        if (!hasLivePresentation()) return offerVisualizerInstall(onCancel)
        val target = target()
        val uri = runCatching { ExchangeProvider.create(this, "jpg") }.getOrElse {
            message(str("mobile.unavailable"))
            return
        }
        captureForBoard = false
        visualizerCommand = { result, still ->
            when (result) {
                LiveScanContract.REQUEST_SHARE, LiveScanContract.REQUEST_SHARE_STILL -> share(still)
            }
        }
        launchPicker(LiveScanContract.requestVisualizer(uri, ::str), uri) { source ->
            visualizerCommand = null
            if (source != null) files.acceptVisualizer(source, target)
            else if (!closed && !isFinishing && !isDestroyed && pendingDocument == null && pendingPhotos == null &&
                activeSheet?.showing != true && this.target() == target) onCancel?.invoke()
        }
    }

    override fun startLivePresentation(frame: (ByteArray) -> Unit, finished: () -> Unit) {
        if (closed || working || capturing || livePresentationOpen || !hasLivePresentation()) return finished()
        val uri = runCatching { ExchangeProvider.create(this, "jpg") }.getOrElse { return finished() }
        captureForBoard = false
        val receiver = object : android.os.ResultReceiver(android.os.Handler(android.os.Looper.getMainLooper())) {
            override fun onReceiveResult(resultCode: Int, resultData: android.os.Bundle?) {
                if (!livePresentationOpen || resultCode != LiveScanContract.PREVIEW_FRAME) return
                val jpeg = resultData?.getByteArray(LiveScanContract.FRAME_BYTES) ?: return
                if (jpeg.size in 1..512 * 1024) frame(jpeg)
            }
        }
        val target = target()
        val request = LiveScanContract.requestVisualizer(uri, ::str, receiver)
        livePresentationOpen = true
        launchPicker(request, uri) { result ->
            livePresentationOpen = false
            finished()
            files.acceptVisualizer(result, target)
        }
    }

    override fun stopLivePresentation() {
        if (!livePresentationOpen) return
        livePresentationOpen = false
        finishActivity(PICK_REQUEST)
    }

    override fun requestLabPermissions(permissions: List<String>, result: () -> Unit) {
        val allowed = setOf(Manifest.permission.RECORD_AUDIO, Manifest.permission.ACCESS_FINE_LOCATION,
            Manifest.permission.ACCESS_COARSE_LOCATION, Manifest.permission.ACTIVITY_RECOGNITION,
            Manifest.permission.BLUETOOTH_CONNECT)
        if (closed || !foreground || labPermissionResult != null || permissions.isEmpty() || permissions.any { it !in allowed }) {
            result()
            return
        }
        labPermissionResult = result
        try { requestPermissions(permissions.distinct().toTypedArray(), LAB_PERMISSION_REQUEST) }
        catch (_: Exception) { labPermissionResult = null; result() }
    }

    override fun hasLabCamera() = LabCameraContract.available(this)

    @Suppress("DEPRECATION")
    override fun startLabCamera(request: LabCameraContract.Request, reading: (LabCameraContract.Reading) -> Unit,
                                stopped: () -> Unit): Boolean {
        if (closed || !foreground || working || capturing || labCamera != null || !hasLabCamera()) return false
        val session = LabCameraSession(stopped)
        labCamera = session
        val callback = object : ResultReceiver(Handler(Looper.getMainLooper())) {
            override fun onReceiveResult(code: Int, data: Bundle?) {
                if (code != LabCameraContract.READING || labCamera !== session || closed) return
                val value = LabCameraContract.reading(request, data) ?: return
                if (value.time <= session.lastReading) return
                session.lastReading = value.time
                reading(value)
            }
        }
        val labels = LabCameraContract.Labels(str(request.source.title), str(request.source.hint),
            str("app.presentation.labCameraStart"), str("app.presentation.labCameraStop"))
        val launch = LabCameraContract.intent(request, labels, callback, session.lifetime)
        return runCatching { startActivityForResult(launch, LAB_CAMERA_REQUEST) }
            .onFailure { labCamera = null }.isSuccess
    }

    override fun stopLabCamera() {
        if (labCamera == null) return
        labCamera = null
        finishActivity(LAB_CAMERA_REQUEST)
    }

    override fun hasScreenCapture() = getSystemService(MediaProjectionManager::class.java) != null

    override fun startScreenCapture(ready: () -> Unit, frame: (ByteArray) -> Unit, finished: (Boolean) -> Unit) {
        if (closed || working || capturing) return finished(false)
        screenCapture.request(ready, frame, finished)
    }

    override fun pauseScreenCapture(paused: Boolean) = screenCapture.setPaused(paused)

    override fun stopScreenCapture() = screenCapture.stop()

    @Suppress("DEPRECATION")
    private fun askScreenConsent(request: Intent) { startActivityForResult(request, SCREEN_CAPTURE_REQUEST) }

    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode == CAMERA_PERMISSION_REQUEST) {
            val result = cameraPermissionResult
            cameraPermissionResult = null
            val granted = permissions.singleOrNull() == Manifest.permission.CAMERA &&
                grantResults.singleOrNull() == PackageManager.PERMISSION_GRANTED && cameraGranted()
            if (!closed) result?.invoke(granted)
            drainDocument()
        } else if (requestCode == LAB_PERMISSION_REQUEST) {
            val result = labPermissionResult
            labPermissionResult = null
            result?.invoke()
        }
    }

    private fun acceptPhoto(source: Uri?, result: (File?) -> Unit) {
        val file = source?.let { ExchangeProvider.file(this, it) }
        if (file == null || file.length() !in 1..64L * 1024 * 1024) {
            file?.delete()
            result(null)
        } else result(file)
    }

    private fun cameraGranted() = checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED

    private fun afterCameraGrant(callback: (Boolean) -> Unit) {
        if (closed || working || capturing || labPermissionResult != null) return callback(false)
        if (cameraGranted()) return callback(true)
        cameraPermissionResult = callback
        try { requestPermissions(arrayOf(Manifest.permission.CAMERA), CAMERA_PERMISSION_REQUEST) }
        catch (_: RuntimeException) {
            cameraPermissionResult = null
            callback(false)
        }
    }

    @Suppress("DEPRECATION")
    override fun scanPairingPhoto(result: (Bitmap?) -> Unit) = afterCameraGrant { granted ->
        if (!granted) return@afterCameraGrant result(null)
        pairingResult = result
        // Deliberately omit EXTRA_OUTPUT, ClipData and URI grants. The pairing code never
        // enters a board document, the capture exchange directory or saved instance state.
        try { startActivityForResult(Intent(MediaStore.ACTION_IMAGE_CAPTURE), PAIRING_REQUEST) }
        catch (_: RuntimeException) {
            pairingResult = null
            message(str("mobile.unavailable"))
            result(null)
        }
    }

    private fun launchCamera(forBoard: Boolean, callback: (Uri?) -> Unit) = afterCameraGrant { granted ->
        if (!granted) return@afterCameraGrant callback(null)
        val uri = runCatching { ExchangeProvider.create(this, "jpg") }.getOrElse {
            message(str("mobile.unavailable"))
            return@afterCameraGrant callback(null)
        }
        val intent = Intent(MediaStore.ACTION_IMAGE_CAPTURE)
            .putExtra(MediaStore.EXTRA_OUTPUT, uri)
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION)
        intent.clipData = ClipData.newRawUri("Ink Canvas", uri)
        captureForBoard = forBoard
        launchPicker(intent, uri, callback)
    }

    @Suppress("DEPRECATION")
    private fun launchPicker(intent: Intent, capture: Uri?, callback: (Uri?) -> Unit) {
        if (closed || capturing || working) {
            capture?.let { ExchangeProvider.file(this, it).delete() }
            callback(null)
            return
        }
        pickerResult = callback
        captureUri = capture
        try { startActivityForResult(intent, PICK_REQUEST) }
        catch (_: RuntimeException) {
            message(str("mobile.unavailable"))
            deliverResult(null)
        }
    }

    @Suppress("DEPRECATION")
    @Deprecated("Delegates to the framework picker without an ActivityResultRegistry")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        try {
            handleActivityResult(requestCode, resultCode, data)
        } finally {
            drainDocument()
        }
    }

    @Suppress("DEPRECATION")
    private fun handleActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        if (requestCode == SCREEN_INK_PERMISSION) {
            if (android.provider.Settings.canDrawOverlays(this)) screenInk()
            else message(str("app.screenInk.failed"))
        } else if (requestCode == LAB_CAMERA_REQUEST) {
            val session = labCamera
            labCamera = null
            session?.stopped?.invoke()
            return
        }
        if (requestCode == SCREEN_CAPTURE_REQUEST) {
            screenCapture.result(resultCode, data)
            return
        }
        if (requestCode == GALLERY_REQUEST) {
            if (galleryOpen) {
                galleryOpen = false
                if (!closed && resultCode == RESULT_OK && data != null) receiveGallery(data)
            }
            return
        }
        if (requestCode == PAIRING_REQUEST) {
            val callback = pairingResult ?: return
            pairingResult = null
            val bitmap = if (resultCode != RESULT_OK) null else runCatching {
                if (Build.VERSION.SDK_INT >= 33) data?.getParcelableExtra("data", Bitmap::class.java)
                else data?.getParcelableExtra<Bitmap>("data")
            }.getOrNull()
            callback(bitmap)
            return
        }
        if (requestCode == PICK_REQUEST) {
            val command = visualizerCommand
            if (command != null && (resultCode == LiveScanContract.REQUEST_SHARE_STILL ||
                    resultCode == LiveScanContract.REQUEST_SHARE)) {
                val still = captureUri.takeIf { resultCode == LiveScanContract.REQUEST_SHARE_STILL }
                visualizerCommand = null
                // Sharing hands control to the pairing flow. It must not also reopen the launch menu.
                pickerResult = null
                deliverResult(still)
                if (resultCode == LiveScanContract.REQUEST_SHARE) command(resultCode, null)
                else if (still != null) acceptPhoto(still) { file -> if (file != null) command(resultCode, file) }
                return
            }
            val source = if (resultCode != RESULT_OK) null else captureUri ?: data?.data?.takeIf {
                acceptsDocument(it)
            }
            deliverResult(source)
        } else super.onActivityResult(requestCode, resultCode, data)
    }

    private fun deliverResult(uri: Uri?) {
        captureUri?.let {
            revokeUriPermission(it, Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION)
            if (uri == null) ExchangeProvider.file(this, it).delete()
        }
        captureUri = null
        val result = pickerResult
        pickerResult = null
        result?.invoke(uri)
    }

    internal fun exitWorkspace() {
        val exit = { savedOrReplaced(); finish() }
        if (systemReady && boardArchive.requestExit(exit)) return
        if (!hasUnsavedBoard && preferences.getBoolean("confirmExit", false)) {
            confirm(str("app.shell.exitConfirm"), str("board.more.exit"), exit)
        } else replaceDocument(exit)
    }

    internal fun back() {
        when {
            working -> Unit
            activeSheet != null -> activeSheet?.dismiss()
            board.cancelGestureForBack() -> Unit
            board.cancelAdvancedSelection() -> Unit
            board.exitMultiSelect() -> Unit
            chrome.dismissStart() -> Unit
            chrome.collapsed -> chrome.toggleChrome()
            board.hasSelection -> board.deselect()
            navigator.isShown -> navigator.toggle()
            menus.drawingShape -> menus.cancelShape()
            board.isSideBoard -> board.toggleSideBoard()
            chrome.leaveFocus() -> Unit
            else -> exitWorkspace()
        }
    }

    @Deprecated("Pre-Android 13 keyboard and system back handling")
    override fun onBackPressed() = back()

    override fun dispatchTouchEvent(event: MotionEvent): Boolean {
        boardArchive.touch(event)
        return super.dispatchTouchEvent(event)
    }

    override fun onKeyDown(keyCode: Int, event: KeyEvent): Boolean {
        if (working) return true
        val handled = when {
            event.isCtrlPressed -> when (keyCode) {
                KeyEvent.KEYCODE_Z -> { if (event.isShiftPressed) board.redo() else board.undo(); true }
                KeyEvent.KEYCODE_Y -> { board.redo(); true }
                KeyEvent.KEYCODE_A -> { board.selectAll(); true }
                KeyEvent.KEYCODE_N -> { files.newBoard(); true }
                KeyEvent.KEYCODE_S -> { files.export(OutputKind.BOARD); true }
                KeyEvent.KEYCODE_O -> { files.openBoard(); true }
                KeyEvent.KEYCODE_L -> { files.library.open(); true }
                KeyEvent.KEYCODE_0 -> { board.resetView(); true }
                else -> false
            }
            keyCode == KeyEvent.KEYCODE_ESCAPE -> { back(); true }
            keyCode == KeyEvent.KEYCODE_FORWARD_DEL && board.hasSelection -> { board.deleteSelection(); true }
            keyCode == KeyEvent.KEYCODE_PAGE_UP -> { board.goToPage((board.pageIndex - 1).coerceAtLeast(0)); true }
            keyCode == KeyEvent.KEYCODE_PAGE_DOWN -> {
                board.goToPage((board.pageIndex + 1).coerceAtMost(board.pageCount - 1)); true
            }
            else -> false
        }
        return handled || super.onKeyDown(keyCode, event)
    }

    override fun onSaveInstanceState(outState: Bundle) {
        if (galleryOpen) outState.putBoolean("galleryOpen", true)
        captureUri?.let {
            outState.putString("capture", it.toString())
            outState.putBoolean("captureForBoard", captureForBoard)
        }
        super.onSaveInstanceState(outState)
    }

    override fun onStart() {
        super.onStart()
        workspaceInsets.start()
    }

    override fun onResume() {
        super.onResume()
        foreground = true
        boardArchive.resume()
        screenCapture.resume()
        viewport.post {
            if (foreground && !closed) {
                features.resume()
                drainDocument()
            }
        }
    }

    override fun onPause() {
        foreground = false
        boardArchive.pause()
        screenCapture.pause()
        board.cancelGestureForBack()
        if (systemReady && !isFinishing) draft.flush()
        files.pause()
        if (::features.isInitialized) features.pause()
        menus.savePreferences()
        super.onPause()
    }

    override fun onStop() {
        workspaceInsets.stop()
        super.onStop()
    }

    override fun onDestroy() {
        closed = true
        boardArchive.pause()
        pendingDocument = null
        activeSheet?.dismiss()
        board.onChanged = null
        board.onDrawingStarted = null
        board.onLimitReached = null
        board.onVideoRequested = null
        navigator.close()
        files.close()
        draft.close()
        features.close()
        stopLabCamera()
        screenCapture.stop()
        pairingResult = null
        cameraPermissionResult = null
        labPermissionResult = null
        worker.shutdownNow()
        super.onDestroy()
    }

    companion object {
        private const val PICK_REQUEST = 1175
        private const val PAIRING_REQUEST = 1176
        private const val GALLERY_REQUEST = 1177
        private const val LAB_PERMISSION_REQUEST = 1178
        private const val SCREEN_CAPTURE_REQUEST = 1179
        private const val LAB_CAMERA_REQUEST = 1180
        private const val CAMERA_PERMISSION_REQUEST = 1182
    }
}
