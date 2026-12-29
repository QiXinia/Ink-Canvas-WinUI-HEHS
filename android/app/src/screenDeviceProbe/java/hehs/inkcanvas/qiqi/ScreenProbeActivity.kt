package hehs.inkcanvas.qiqi

import android.content.res.Configuration
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.pdf.PdfDocument
import android.net.Uri
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import hehs.inkcanvas.qiqi.plugins.InkCastVideoFrame
import java.io.File
import org.json.JSONObject

/** Exercises the production pairing and transport with generated images in a separate package. */
internal class ScreenProbeActivity : MainActivity() {
    private val timer = Handler(Looper.getMainLooper())
    private var emit: ((ByteArray) -> Unit)? = null
    private var paused = false
    private var frameIndex = 0
    private val frame = Runnable { publish() }
    private var reader: PdfReader? = null
    private var morph: ScreenMorphProbe? = null
    private var enb: ScreenEnbProbe? = null
    private var shapeHold: ScreenShapeHoldProbe? = null

    override fun onCreate(state: Bundle?) {
        if (intent.getBooleanExtra("toolbar-labels-reset", false)) {
            getSharedPreferences("workspace", MODE_PRIVATE).edit().remove("toolLabels").apply()
        }
        super.onCreate(state)
        if (intent.getBooleanExtra("synthetic-reader", false)) window.decorView.post {
            if (!isFinishing && !isDestroyed) showSyntheticReader()
        } else if (intent.getBooleanExtra("synthetic-morph", false)) window.decorView.post {
            if (!isFinishing && !isDestroyed) morph = ScreenMorphProbe(this).also { it.show() }
        } else if (intent.getBooleanExtra("synthetic-enb", false)) window.decorView.post {
            if (!isFinishing && !isDestroyed) enb = ScreenEnbProbe(this).also { it.start() }
        } else if (intent.getBooleanExtra("slide-interop", false)) window.decorView.post {
            if (!isFinishing && !isDestroyed) proveSlideInterop()
        } else if (intent.getBooleanExtra("pdf-layer-probe", false)) window.decorView.post {
            if (!isFinishing && !isDestroyed) proveEditablePdfLayers()
        } else if (intent.getBooleanExtra("pdf-identity-probe", false)) window.decorView.post {
            if (!isFinishing && !isDestroyed) provePdfStrokeIdentities()
        } else if (intent.getBooleanExtra("selection-device-probe", false)) window.decorView.post {
            if (!isFinishing && !isDestroyed) proveBoardSelection(intent.getIntExtra("selection-phase", 0))
        } else if (intent.hasExtra("multi-select-probe")) window.decorView.post {
            if (!isFinishing && !isDestroyed) prepareMultiSelectProbe(intent.getStringExtra("multi-select-probe") == "lasso")
        } else if (intent.hasExtra("lasso-eraser-probe")) window.decorView.post {
            if (!isFinishing && !isDestroyed) proveLassoEraser(intent.getIntExtra("lasso-eraser-probe", 0))
        } else if (intent.hasExtra("shape-hold-probe")) window.decorView.post {
            if (!isFinishing && !isDestroyed) shapeHold = ScreenShapeHoldProbe(this).also {
                it.start(requireNotNull(intent.getStringExtra("shape-hold-probe")))
            }
        } else if (intent.getBooleanExtra("palm-input-probe", false)) window.decorView.post {
            if (!isFinishing && !isDestroyed) provePalmInput()
        } else if (intent.getBooleanExtra("palm-settings-probe", false)) window.decorView.post {
            if (!isFinishing && !isDestroyed) menus.settingsMenu(null, SettingsState().apply {
                page = SettingsPage.TOUCH
                target = "gesture.penPriority"
            })
        } else if (intent.getBooleanExtra("board-pdf-vector-probe", false)) window.decorView.post {
            if (!isFinishing && !isDestroyed) proveBoardPdfVector()
        } else if (intent.hasExtra("pdf-capacity-vector-probe")) window.decorView.post {
            if (!isFinishing && !isDestroyed) proveCapacityPdfVector(requireNotNull(intent.getStringExtra("pdf-capacity-vector-probe")))
        } else if (intent.getBooleanExtra("writing-tools-probe", false)) window.decorView.post {
            if (!isFinishing && !isDestroyed) menus.settingsMenu(null, SettingsState().apply { page = SettingsPage.WRITING })
        } else {
            intent.getStringExtra("smart-script-style-panel")?.let { panel -> window.decorView.post {
                if (!isFinishing && !isDestroyed) showSmartScriptStylePanel(panel)
            } }
        }
    }

    override fun pick(mimes: List<String>, result: (Uri?) -> Unit) {
        val probe = enb
        if (probe == null) super.pick(mimes, result) else result(probe.pick())
    }

    override fun saveAs(name: String, mime: String, result: (Uri?) -> Unit) {
        if (mime == "image/png" && intent.getBooleanExtra("selection-export-probe", false)) {
            result(ScreenEnbProbeProvider.uri(this, "qa-selection.png"))
            return
        }
        val probe = enb
        if (probe == null || mime != hehs.inkcanvas.qiqi.board.ENB_MIME) super.saveAs(name, mime, result)
        else result(probe.output())
    }

    override fun message(text: String) {
        super.message(text)
        if (intent.getBooleanExtra("synthetic-reader", false) && text == str("board.file.pdfImageFallback", 1)) {
            val paper = board.snapshot().document.page.pageBackground
            File(filesDir, "qa-pdf-image-fallback.json").writeText(JSONObject()
                .put("notice", text).put("readerClosed", reader == null)
                .put("lockedImageInserted", paper?.locked == true && paper.pdfSource == null).toString())
        }
    }

    private fun showSyntheticReader() {
        val file = File.createTempFile("inkcanvas-reader-", ".pdf", cacheDir)
        try {
            val document = PdfDocument()
            try {
                val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xff20314c.toInt() }
                for (index in 1..2) {
                    val page = document.startPage(PdfDocument.PageInfo.Builder(500, 700, index).create())
                    paint.textSize = 24f
                    page.canvas.drawText("Ink Canvas Reader QA", 48f, 72f, paint)
                    paint.textSize = 14f
                    page.canvas.drawText("Synthetic page $index", 48f, 104f, paint)
                    page.canvas.drawLine(48f, 128f, 452f, 128f, paint)
                    document.finishPage(page)
                }
                file.outputStream().use(document::writeTo)
            } finally {
                document.close()
            }
            val book = DevicePdfBook(this, PdfInput.inspect(file), Uri.EMPTY)
            val title = if (intent.getBooleanExtra("toolbar-second-doc", false)) "Second Ink Canvas Reader QA" else "Ink Canvas Reader QA"
            reader = PdfReader(this, title, book) { reader = null }.also { it.show() }
        } catch (failure: Exception) {
            file.delete()
            throw failure
        }
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        reader?.layoutChanged()
    }

    override fun onPause() {
        reader?.pause()
        morph?.pause()
        super.onPause()
    }

    @Deprecated("Android 10 system back for the isolated hold probe")
    @Suppress("DEPRECATION")
    override fun onBackPressed() {
        super.onBackPressed()
        shapeHold?.afterSystemBack()
    }

    override fun onDestroy() {
        reader?.close()
        morph?.close()
        enb?.close()
        super.onDestroy()
    }

    override fun hasScreenCapture() = true
    override fun scanPairingPhoto(result: (Bitmap?) -> Unit) = result(null)
    override fun capturePhoto(result: (File?) -> Unit) = result(null)
    override fun hasLiveScan() = false
    override fun hasLivePresentation() = false

    override fun startScreenCapture(ready: () -> Unit, frame: (ByteArray) -> Unit, finished: (Boolean) -> Unit) {
        if (emit != null) return finished(false)
        emit = frame
        frameIndex = 0
        paused = false
        ready()
        publish()
    }

    override fun pauseScreenCapture(paused: Boolean) { this.paused = paused }

    override fun stopScreenCapture() {
        emit = null
        timer.removeCallbacks(frame)
    }

    private fun publish() {
        val sink = emit ?: return
        if (!paused) {
            val figure = Bitmap.createBitmap(640, 360, Bitmap.Config.ARGB_8888)
            try {
                val canvas = Canvas(figure)
                canvas.drawColor(0xff142433.toInt())
                val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xff53dcb7.toInt() }
                canvas.drawRect(72f, 84f, 290f, 280f, paint)
                paint.color = 0xffefae5c.toInt()
                canvas.drawCircle(450f + frameIndex++ % 24 * 2, 185f, 63f, paint)
                checkNotNull(InkCastVideoFrame.encode(figure)).let(sink)
            } finally { figure.recycle() }
        }
        timer.postDelayed(frame, 350L)
    }
}
