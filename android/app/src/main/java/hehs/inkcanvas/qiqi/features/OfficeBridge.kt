package hehs.inkcanvas.qiqi.features

import android.annotation.SuppressLint
import android.app.Activity
import android.os.Looper
import android.os.SystemClock
import android.util.Base64
import android.view.View
import android.view.ViewGroup
import android.webkit.RenderProcessGoneDetail
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import org.json.JSONObject
import org.json.JSONTokener
import java.io.ByteArrayInputStream
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.util.concurrent.CompletableFuture
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException
import java.util.concurrent.atomic.AtomicBoolean

/** The platform bridge owns a viewport. The transport can be replayed by headless view tests. */
internal interface RendererConnection : OfficeTransport, AutoCloseable {
    fun transfer(stream: InputStream, length: Long)
    fun send(file: File) = file.inputStream().use { transfer(it, file.length()) }
    fun send(bytes: ByteArray) = bytes.inputStream().use { transfer(it, bytes.size.toLong()) }
}

/** One local renderer per operation. Create/close on the UI thread, use from one serial worker.
 * No JS-to-Java object is exposed. Only named, packaged resources are accessible to documents.
 */
internal data class LocalRendererAsset(val name: String, val type: String)

internal class LocalDocumentWebView(
    private val activity: Activity, private val entry: String, private val readyCheck: String,
    private val dynamicResource: ((String, String, Boolean) -> WebResourceResponse?)? = null,
    private val route: (String, String, Boolean) -> LocalRendererAsset?
) : AutoCloseable {
    private val ready = CompletableFuture<Unit>()
    private val closed = AtomicBoolean(false)
    private val browser = WebView(activity)
    @Volatile private var pending: CompletableFuture<String>? = null

    @SuppressLint("SetJavaScriptEnabled")
    private fun initialize() {
        val assets = activity.assets
        browser.apply {
            settings.apply {
                javaScriptEnabled = true
                blockNetworkLoads = true
                allowFileAccess = false
                allowContentAccess = false
                domStorageEnabled = false
                setSupportMultipleWindows(false)
                javaScriptCanOpenWindowsAutomatically = false
                mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
                cacheMode = WebSettings.LOAD_NO_CACHE
            }
            alpha = 0f
            translationX = -10000f
            importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS
            importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS
            isFocusable = false
            isFocusableInTouchMode = false
            isClickable = false
            webViewClient = object : WebViewClient() {
                override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean = true

                override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest): WebResourceResponse {
                    val target = request.url.toString()
                    val asset = route(target, request.method, request.isForMainFrame)
                    if (asset != null) {
                        val mime = asset.type
                        try {
                            return WebResourceResponse(mime, if (mime.startsWith("text/")) "utf-8" else null,
                                200, "OK", mapOf("Cache-Control" to "no-store", "X-Content-Type-Options" to "nosniff"),
                                assets.open(asset.name))
                        } catch (_: IOException) {
                            // Missing packaged resources must never fall through to the network.
                        }
                    }
                    dynamicResource?.invoke(target, request.method, request.isForMainFrame)?.let { return it }
                    return WebResourceResponse("text/plain", "utf-8", 404, "Not Found", emptyMap(),
                        ByteArrayInputStream(byteArrayOf()))
                }

                override fun onPageFinished(view: WebView, url: String) {
                    if (url == entry && !closed.get()) {
                        view.evaluateJavascript(readyCheck) {
                            if (it == "true") ready.complete(Unit)
                            else ready.completeExceptionally(IOException("Office renderer unavailable"))
                        }
                    }
                }

                override fun onReceivedError(view: WebView, request: WebResourceRequest, error: WebResourceError) {
                    if (request.isForMainFrame) ready.completeExceptionally(IOException("Cannot load local renderer"))
                }

                override fun onRenderProcessGone(view: WebView, detail: RenderProcessGoneDetail): Boolean {
                    close()
                    return true
                }
            }
        }
        // An attached viewport is needed for Word pagination, font measurements and animation frames.
        val content = activity.findViewById<ViewGroup>(android.R.id.content)
        content.addView(browser, 0, ViewGroup.LayoutParams(1280, 1600))
        browser.loadUrl(entry)
    }

    init {
        check(Looper.myLooper() === Looper.getMainLooper())
        try {
            initialize()
        } catch (error: Exception) {
            close()
            throw error
        }
    }

    fun isClosed(): Boolean = closed.get()

    fun evaluate(expression: String): Any {
        check(Looper.myLooper() !== Looper.getMainLooper())
        check(!closed.get())
        ready.get(30, TimeUnit.SECONDS)
        val future = CompletableFuture<String>()
        pending = future
        try {
            activity.runOnUiThread {
                if (closed.get() || future.isDone) {
                    future.cancel(false)
                } else {
                    try {
                        browser.evaluateJavascript(expression) { value -> future.complete(value ?: "null") }
                    } catch (error: Exception) {
                        future.completeExceptionally(error)
                    }
                }
            }
            return JSONTokener(future.get(90, TimeUnit.SECONDS)).nextValue() ?: JSONObject.NULL
        } finally {
            pending = null
        }
    }

    override fun close() {
        if (!closed.compareAndSet(false, true)) return
        ready.cancel(false)
        pending?.cancel(false)
        activity.runOnUiThread {
            (browser.parent as? ViewGroup)?.removeView(browser)
            browser.destroy()
        }
    }
}

internal class OfficeBridge(activity: Activity) : RendererConnection {
    private val renderer = LocalDocumentWebView(
        activity, OfficeContract.OFFICE_RENDERER_URL,
        "!!window.courseware && typeof window.courseware.open === 'function'"
    ) { url, method, main ->
        OfficeRoute.asset(url, method, main)?.let {
            LocalRendererAsset(OfficeRoute.packagedName(it), OfficeContract.assets.getValue(it))
        }
    }

    override fun call(method: String, vararg args: Any): Any {
        require(method in OfficeContract.methods)
        val literals = args.joinToString(",") { value ->
            when (value) {
                is String -> JSONObject.quote(value).replace("\u2028", "\\u2028").replace("\u2029", "\\u2029")
                is Int, is Long, is Boolean -> value.toString()
                is IntArray -> value.joinToString(",", "[", "]")
                is DoubleArray -> {
                    require(value.size == 8 && value.all { it.isFinite() && it in 0.0..1.0 })
                    value.joinToString(",", "[", "]")
                }
                else -> throw IllegalArgumentException("Invalid renderer argument")
            }
        }
        return renderer.evaluate("window.courseware.$method($literals)")
    }

    override fun transfer(stream: InputStream, length: Long) {
        require(length in 1..OfficeContract.MAX_DOCUMENT.toLong())
        check(call("begin", length) == true)
        val bytes = ByteArray(minOf(length.toInt(), OfficeContract.CHUNK))
        var remaining = length.toInt()
        while (remaining > 0) {
            val size = stream.read(bytes, 0, minOf(remaining, bytes.size))
            if (size <= 0) throw IOException("Incomplete Office file")
            check(call("append", Base64.encodeToString(bytes, 0, size, Base64.NO_WRAP)) == true)
            remaining -= size
        }
        if (stream.read() >= 0) throw IOException("Office file changed during import")
    }

    override fun request(method: String, vararg args: Any, maxChars: Int): Any {
        require(maxChars in 1..(132 * 1024 * 1024))
        val id = (call(method, *args) as? Number)?.toLong() ?: throw IOException("No render request")
        val deadline = SystemClock.elapsedRealtime() + 90_000L
        while (SystemClock.elapsedRealtime() < deadline) {
            when (val status = call("status", id)) {
                "ok" -> {
                    val result = StringBuilder()
                    try {
                        while (true) {
                            val chunk = call("take", id, result.length, OfficeContract.CHUNK) as? String
                                ?: throw IOException("Incomplete render response")
                            if (result.length + chunk.length > maxChars) throw IOException("Render size exceeded")
                            result.append(chunk)
                            if (chunk.length < OfficeContract.CHUNK) break
                        }
                    } finally {
                        if (!renderer.isClosed()) call("clearResult")
                    }
                    return JSONTokener(result.toString()).nextValue() ?: JSONObject.NULL
                }
                "" -> Thread.sleep(35)
                else -> if (OfficeRoute.requiresUInkImages(status)) throw UInkResourceRequired()
                    else throw IOException("Office rendering failed")
            }
        }
        throw TimeoutException("Office renderer timed out")
    }

    override fun close() = renderer.close()
}
