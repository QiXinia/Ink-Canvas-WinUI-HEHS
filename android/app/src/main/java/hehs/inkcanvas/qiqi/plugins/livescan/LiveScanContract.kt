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

/** Both APKs compile this class. The only file crossing the boundary is an empty,
 * one-shot host URI. The camera process has no network or storage permission. */
internal object LiveScanContract {
    const val HOST = "hehs.inkcanvas.qiqi"
    const val PLUGIN = "$HOST.livescan"
    private const val ACTION = "$PLUGIN.CAPTURE_V1"
    private const val LABELS = "$PLUGIN.LABELS"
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
    private val keys = listOf(LIVE, CAPTURE, SWITCH, CLOSE, FOCUS, EV, ZOOM_IN, ZOOM_OUT, DENIED, UNAVAILABLE, FAILED, NO_FRAME)

    @Suppress("DEPRECATION")
    fun installed(context: Context): Boolean = runCatching {
        val pm = context.packageManager
        if (context.packageName != HOST || pm.checkSignatures(HOST, PLUGIN) != PackageManager.SIGNATURE_MATCH) return false
        val info = pm.getActivityInfo(camera, 0)
        info.enabled && info.applicationInfo.enabled && info.exported
    }.getOrDefault(false)

    fun request(uri: Uri, label: (String) -> String): Intent {
        require(jpeg.matches(uri.toString()))
        return Intent(ACTION).setComponent(camera).apply {
            clipData = ClipData(ClipDescription("LiveScan", arrayOf("image/jpeg")), ClipData.Item(uri))
            addFlags(Intent.FLAG_GRANT_WRITE_URI_PERMISSION)
            putStringArrayListExtra(LABELS, keys.mapTo(ArrayList()) { label(it).take(200) })
        }
    }

    data class Pending(val output: Uri, val labels: Map<String, String>)

    fun receive(activity: Activity): Pending? {
        if (activity.packageName != PLUGIN || activity.callingActivity != host ||
            activity.packageManager.checkSignatures(HOST, PLUGIN) != PackageManager.SIGNATURE_MATCH) return null
        return validate(activity.intent) { uri ->
            activity.checkUriPermission(uri, Process.myPid(), Process.myUid(),
                Intent.FLAG_GRANT_WRITE_URI_PERMISSION) == PackageManager.PERMISSION_GRANTED
        }
    }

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
        return Pending(uri, keys.zip(entries).toMap())
    }
}
