package hehs.inkcanvas.qiqi

import android.app.Activity
import android.graphics.Bitmap
import android.net.Uri
import java.io.File
import hehs.inkcanvas.qiqi.board.InkBoard
import hehs.inkcanvas.qiqi.plugins.livescan.LabCameraContract

/** Host services run on the UI thread. A cancelled picker always delivers null. */
internal interface FeatureHost {
    val ui: InkUi
    val layout: BoardLayout
    val activity: Activity
    val board: InkBoard
    fun replaceDocument(action: () -> Unit)
    fun savedOrReplaced()
    fun message(text: String)
    fun str(key: String, vararg args: Any): String
    /** A successful consumer owns the temporary image and deletes it after use. */
    fun capturePhoto(result: (File?) -> Unit)
    /** Private in-app capture. Cancellation never starts a second camera. */
    fun hasLiveScan(): Boolean = false
    fun captureLiveScan(result: (File?) -> Unit) = result(null)
    fun openVisualizer(share: (File?) -> Unit, onCancel: (() -> Unit)? = null) {}
    fun offerVisualizerInstall(back: (() -> Unit)? = null) = message(str("app.extensions.mobilePackageHint"))
    fun hasLivePresentation(): Boolean = false
    fun startLivePresentation(frame: (ByteArray) -> Unit, finished: () -> Unit) = finished()
    fun stopLivePresentation() {}
    fun hasScreenCapture(): Boolean = false
    fun startScreenCapture(ready: () -> Unit, frame: (ByteArray) -> Unit, finished: (Boolean) -> Unit) = finished(false)
    fun pauseScreenCapture(paused: Boolean) {}
    fun stopScreenCapture() {}
    /** Pairing uses the in-memory thumbnail only. Recycle it when decoding completes. */
    fun scanPairingPhoto(result: (Bitmap?) -> Unit)
    fun pick(mimes: List<String>, result: (Uri?) -> Unit)
    fun saveAs(name: String, mime: String, result: (Uri?) -> Unit)
    fun requestLabPermissions(permissions: List<String>, result: () -> Unit) = result()
    fun hasLabCamera(): Boolean = false
    fun startLabCamera(request: LabCameraContract.Request, reading: (LabCameraContract.Reading) -> Unit,
                       stopped: () -> Unit): Boolean = false
    fun stopLabCamera() {}
}

data class FeatureAction(val id: String, val title: String, val run: () -> Unit)
