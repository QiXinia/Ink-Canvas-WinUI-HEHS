package hehs.inkcanvas.qiqi.lab

import android.annotation.SuppressLint
import android.app.Activity
import android.os.Handler
import android.os.Looper
import android.view.ViewGroup
import android.webkit.JavascriptInterface
import android.webkit.PermissionRequest
import android.webkit.RenderProcessGoneDetail
import android.webkit.WebChromeClient
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import java.io.ByteArrayInputStream
import java.io.IOException
import org.json.JSONObject

internal data class LabAsset(val path: String, val mime: String)

internal object LabAssetPolicy {
    private const val ORIGIN = "https://inkcanvas-lab.local/"
    const val ENTRY = ORIGIN + "index.html"
    private val subresources = setOf("lab.css", "lab.js", "signals.js", "experiment.js", "analysis.js", "format.js", "plots.js")

    fun resource(url: String, method: String, mainFrame: Boolean): LabAsset? {
        if (method != "GET") return null
        if (mainFrame) return LabAsset("physics/index.html", "text/html").takeIf { url == ENTRY }
        if (!url.startsWith(ORIGIN)) return null
        val name = url.removePrefix(ORIGIN).takeIf { it in subresources } ?: return null
        return LabAsset("physics/$name", if (name.endsWith(".css")) "text/css" else "application/javascript")
    }
}

/** Runs only the packaged experiment UI. All permission and collection decisions stay in the host. */
@SuppressLint("SetJavaScriptEnabled", "AddJavascriptInterface")
internal class LabWebView(
    activity: Activity,
    private val onRequest: (LabRequest) -> Unit,
    private val onFailure: () -> Unit,
) : AutoCloseable {
    private val main = Handler(Looper.getMainLooper())
    val view = WebView(activity)
    @Volatile private var closed = false

    private class Bridge(private val receive: (String) -> Unit) {
        @JavascriptInterface fun postMessage(raw: String) = receive(raw)
    }

    init {
        view.settings.apply {
            javaScriptEnabled = true
            blockNetworkLoads = true
            allowContentAccess = false
            allowFileAccess = false
            domStorageEnabled = false
            cacheMode = WebSettings.LOAD_NO_CACHE
            mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
            setSupportMultipleWindows(false)
            javaScriptCanOpenWindowsAutomatically = false
        }
        view.webChromeClient = object : WebChromeClient() {
            override fun onPermissionRequest(request: PermissionRequest) = request.deny()
        }
        view.webViewClient = object : WebViewClient() {
            override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest) = true

            override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest): WebResourceResponse {
                val asset = LabAssetPolicy.resource(request.url.toString(), request.method, request.isForMainFrame)
                    ?: return forbidden()
                val headers = mapOf("X-Content-Type-Options" to "nosniff", "Cache-Control" to "no-store",
                    "Content-Security-Policy" to "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
                        "img-src 'self' data: blob:; connect-src 'none'; object-src 'none'; frame-src 'none'; " +
                        "base-uri 'none'; form-action 'none'; frame-ancestors 'none'")
                return try {
                    WebResourceResponse(asset.mime, "utf-8", 200, "OK", headers, activity.assets.open(asset.path))
                } catch (_: IOException) {
                    forbidden()
                }
            }

            override fun onReceivedError(view: WebView, request: WebResourceRequest, error: WebResourceError) {
                if (request.isForMainFrame && !closed) onFailure()
            }

            override fun onReceivedHttpError(view: WebView, request: WebResourceRequest, response: WebResourceResponse) {
                if (request.isForMainFrame && !closed) onFailure()
            }

            override fun onRenderProcessGone(view: WebView, detail: RenderProcessGoneDetail): Boolean {
                if (!closed) onFailure()
                return true
            }
        }
        view.addJavascriptInterface(Bridge { raw ->
            if (closed) return@Bridge
            val request = LabBridgeProtocol.request(raw) ?: return@Bridge
            main.post { if (!closed && view.url == LabAssetPolicy.ENTRY) onRequest(request) }
        }, "InkLabHost")
    }

    fun open() = view.loadUrl(LabAssetPolicy.ENTRY)

    fun send(event: JSONObject) {
        if (closed || view.url != LabAssetPolicy.ENTRY) return
        val argument = JSONObject.quote(event.toString()).replace("\u2028", "\\u2028").replace("\u2029", "\\u2029")
        view.evaluateJavascript("window.InkLab && window.InkLab.receive(JSON.parse($argument))", null)
    }

    fun back(fallback: () -> Unit) {
        if (closed || view.url != LabAssetPolicy.ENTRY) { fallback(); return }
        view.evaluateJavascript("Boolean(window.InkLab && window.InkLab.back && (window.InkLab.back(), true))") {
            if (!closed && it != "true") fallback()
        }
    }

    override fun close() {
        if (closed) return
        closed = true
        main.removeCallbacksAndMessages(null)
        view.removeJavascriptInterface("InkLabHost")
        view.stopLoading()
        (view.parent as? ViewGroup)?.removeView(view)
        view.destroy()
    }

    private fun forbidden() = WebResourceResponse("text/plain", "utf-8", 403, "Forbidden", emptyMap(),
        ByteArrayInputStream(byteArrayOf()))
}
