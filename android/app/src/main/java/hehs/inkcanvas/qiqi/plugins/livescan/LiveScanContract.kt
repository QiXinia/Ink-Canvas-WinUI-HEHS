package hehs.inkcanvas.qiqi.plugins.livescan

import android.app.Activity
import android.content.ClipData
import android.content.ClipDescription
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Process
import android.os.ResultReceiver

/** Both APKs compile this class. The only file crossing the boundary is an empty,
 * one-shot host URI. The camera process has no network or storage permission. */
internal object LiveScanContract {
    const val HOST = "hehs.inkcanvas.qiqi"
    const val PLUGIN = "$HOST.livescan"
    private const val ACTION = "$PLUGIN.CAPTURE_V1"
    private const val LABELS = "$PLUGIN.LABELS"
    private const val PREVIEW = "$PLUGIN.PREVIEW"
    private const val PRESENTATION_VERSION = "$PLUGIN.presentationV1"
    private const val VISUALIZER_VERSION = "$PLUGIN.visualizerV2"
    private const val VISUALIZER_LABELS = "$PLUGIN.VISUALIZER_LABELS"
    const val PREVIEW_FRAME = 1
    const val FRAME_BYTES = "$PLUGIN.FRAME_BYTES"
    const val REQUEST_SHARE = Activity.RESULT_FIRST_USER + 1
    const val REQUEST_GALLERY = Activity.RESULT_FIRST_USER + 2
    const val REQUEST_SHARE_STILL = Activity.RESULT_FIRST_USER + 3
    private val camera = ComponentName(PLUGIN, "$PLUGIN.LiveScanActivity")
    private val host = ComponentName(HOST, "$HOST.MainActivity")
    private val jpeg = Regex("content://hehs[.]inkcanvas[.]qiqi[.]exchange/[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}[.]jpg")
    private const val GRANTS = Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION or
        Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION or Intent.FLAG_GRANT_PREFIX_URI_PERMISSION

    const val LIVE = "modules.other.visualizer.window.live"
    const val CAPTURE = "modules.other.visualizer.toolbar.capture"
    const val SWITCH = "modules.other.visualizer.toolbar.camera"
    const val CLOSE = "modules.other.visualizer.camera.stopPreview"
    const val FOCUS = "modules.other.visualizer.camera.autofocus"
    const val EV = "modules.other.visualizer.camera.exposure"
    const val ZOOM_IN = "modules.other.visualizer.toolbar.zoomIn"
    const val ZOOM_OUT = "modules.other.visualizer.toolbar.zoomOut"
    const val DENIED = "app.scan.cameraDenied"
    const val UNAVAILABLE = "modules.other.visualizer.camera.notDetected"
    const val FAILED = "modules.other.visualizer.camera.captureFailed"
    const val NO_FRAME = "modules.other.visualizer.camera.noFrame"
    const val VISUALIZER = "app.module.visualizer"
    const val CAMERA_SWITCH = "app.scan.switchCamera"
    const val TORCH = "app.scan.torch"
    const val RETRY = "app.scan.cameraRetry"
    const val TAP_FOCUS = "app.scan.tapFocus"
    const val FREEZE = "modules.other.visualizer.toolbar.freeze"
    const val RESUME = "modules.other.visualizer.toolbar.resumeLive"
    const val ROTATE = "modules.other.visualizer.toolbar.rotate"
    const val MIRROR = "modules.other.visualizer.toolbar.mirror"
    const val INSERT = "modules.other.visualizer.toolbar.insertBoard"
    const val ANNOTATE = "app.webAnnotation.annotate"
    const val UNDO = "board.toolbar.undo"
    const val SHARE = "app.inkCast.sendMedia"
    const val GALLERY = "modules.other.visualizer.layout.openLocalImage"
    private val keys = listOf(LIVE, CAPTURE, SWITCH, CLOSE, FOCUS, EV, ZOOM_IN, ZOOM_OUT, DENIED, UNAVAILABLE, FAILED, NO_FRAME)
    private val visualizerKeys = listOf(VISUALIZER, CAMERA_SWITCH, TORCH, RETRY, TAP_FOCUS, FREEZE, RESUME,
        ROTATE, MIRROR, INSERT, ANNOTATE, UNDO, SHARE, GALLERY)

    @Suppress("DEPRECATION")
    fun installed(context: Context, presentation: Boolean = false, visualizer: Boolean = false): Boolean = runCatching {
        val pm = context.packageManager
        if (context.packageName != HOST || pm.checkSignatures(HOST, PLUGIN) != PackageManager.SIGNATURE_MATCH) return false
        val info = pm.getActivityInfo(camera, if (presentation || visualizer) PackageManager.GET_META_DATA else 0)
        info.enabled && info.applicationInfo.enabled && info.exported &&
            (!presentation || info.metaData?.getBoolean(PRESENTATION_VERSION) == true) &&
            (!visualizer || info.metaData?.getBoolean(VISUALIZER_VERSION) == true)
    }.getOrDefault(false)

    fun request(uri: Uri, label: (String) -> String): Intent = request(uri, label, null)

    fun request(uri: Uri, label: (String) -> String, preview: ResultReceiver?): Intent {
        require(jpeg.matches(uri.toString()))
        return Intent(ACTION).setComponent(camera).apply {
            clipData = ClipData(ClipDescription("LiveScan", arrayOf("image/jpeg")), ClipData.Item(uri))
            addFlags(Intent.FLAG_GRANT_WRITE_URI_PERMISSION)
            putStringArrayListExtra(LABELS, keys.mapTo(ArrayList()) { label(it).take(200) })
            if (preview != null) putExtra(PREVIEW, preview.forRemoteProcess())
        }
    }

    fun requestVisualizer(uri: Uri, label: (String) -> String, preview: ResultReceiver? = null): Intent =
        request(uri, label, preview).putStringArrayListExtra(VISUALIZER_LABELS,
            visualizerKeys.mapTo(ArrayList()) { label(it).take(200) })

    data class Pending(val output: Uri, val labels: Map<String, String>, val preview: ResultReceiver? = null,
                       val visualizer: Boolean = false)

    fun receive(activity: Activity): Pending? {
        if (activity.packageName != PLUGIN || activity.callingActivity != host ||
            activity.packageManager.checkSignatures(HOST, PLUGIN) != PackageManager.SIGNATURE_MATCH) return null
        return validate(activity.intent) { uri ->
            activity.checkUriPermission(uri, Process.myPid(), Process.myUid(),
                Intent.FLAG_GRANT_WRITE_URI_PERMISSION) == PackageManager.PERMISSION_GRANTED
        }
    }

    @Suppress("DEPRECATION")
    internal fun validate(intent: Intent, writable: (Uri) -> Boolean): Pending? {
        if (intent.action != ACTION || intent.component != camera || intent.data != null ||
            intent.flags and GRANTS != Intent.FLAG_GRANT_WRITE_URI_PERMISSION) return null
        val clip = intent.clipData ?: return null
        if (clip.itemCount != 1 || !clip.description.hasMimeType("image/jpeg")) return null
        val item = clip.getItemAt(0)
        val uri = item.uri ?: return null
        if (item.intent != null || item.text != null || !jpeg.matches(uri.toString()) || !writable(uri)) return null
        val entries = intent.getStringArrayListExtra(LABELS) ?: return null
        if (entries.size != keys.size || entries.any { it.isBlank() || it.length > 200 }) return null
        val visualizer = intent.getStringArrayListExtra(VISUALIZER_LABELS)
        if (intent.hasExtra(VISUALIZER_LABELS) && (visualizer == null ||
                visualizer.size != visualizerKeys.size || visualizer.any { it.isBlank() || it.length > 200 })) return null
        val labels = keys.zip(entries).toMap() + visualizerKeys.zip(visualizer.orEmpty())
        return Pending(uri, labels, intent.getParcelableExtra<ResultReceiver>(PREVIEW), visualizer != null)
    }
}
