package hehs.inkcanvas.qiqi

import android.net.Uri
import android.os.Looper
import android.webkit.ValueCallback
import android.webkit.WebResourceRequest
import android.webkit.WebSettings
import android.webkit.WebView
import hehs.inkcanvas.qiqi.features.OfficeContract
import org.json.JSONObject
import org.robolectric.annotation.Implementation
import org.robolectric.annotation.Implements
import org.robolectric.annotation.RealObject
import org.robolectric.shadows.ShadowWebView
import java.io.File
import java.util.Base64
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/** Only the browser engine changes. OfficeBridge still owns the view, URL handling and callbacks. */
@Implements(WebView::class)
class EdgeWebView : ShadowWebView() {
    @RealObject lateinit var browser: WebView

    companion object {
        internal lateinit var host: EdgeHost
    }

    @Implementation
    override fun loadUrl(url: String) {
        check(url == OfficeContract.OFFICE_RENDERER_URL && browser.isAttachedToWindow)
        check(browser.layoutParams.width == 1280 && browser.layoutParams.height == 1600)
        with(browser.settings) {
            check(javaScriptEnabled && blockNetworkLoads && !allowFileAccess && !allowContentAccess)
            check(!domStorageEnabled && cacheMode == WebSettings.LOAD_NO_CACHE)
        }
        host.start(browser)
        browser.webViewClient.onPageFinished(browser, url)
    }

    @Implementation
    override fun evaluateJavascript(script: String, callback: ValueCallback<String>?) {
        check(Looper.myLooper() === Looper.getMainLooper())
        val response = host.evaluate(script)
        browser.post { callback?.onReceiveValue(response) }
    }
}

private class AssetRequest(
    private val url: String, private val main: Boolean, private val verb: String = "GET"
) : WebResourceRequest {
    override fun getUrl(): Uri = Uri.parse(url)
    override fun getMethod() = verb
    override fun getRequestHeaders() = emptyMap<String, String>()
    override fun isForMainFrame() = main
    override fun isRedirect() = false
    override fun hasGesture() = false
}

/** One private stdio connection. The shared host checks every resource and parses a fixed method list. */
internal class EdgeHost(root: File, output: File) : AutoCloseable {
    private val child = ProcessBuilder(System.getProperty("ink.bridgeNode"), "tools/office-bridge/host.mjs")
        .directory(root).redirectError(File(output, "host.log")).start()
    private val input = child.inputStream.bufferedReader(Charsets.UTF_8)
    private val outputLines = child.outputStream.bufferedWriter(Charsets.UTF_8)
    private val io = Executors.newSingleThreadExecutor()
    lateinit var browser: WebView
        private set
    lateinit var metadata: JSONObject
        private set
    val calls = mutableMapOf<String, Int>()

    private fun send(line: String) {
        outputLines.write(line)
        outputLines.newLine()
    }

    private fun exchange(line: String): String {
        send(line)
        outputLines.flush()
        return checkNotNull(input.readLine()) { "Office host exited, inspect host.log" }
    }

    fun start(view: WebView) {
        check(!::browser.isInitialized)
        browser = view
        val client = view.webViewClient
        val origin = OfficeContract.RENDERER_ORIGIN
        metadata = io.submit<JSONObject> {
            // Exercise OfficeBridge.shouldInterceptRequest on a worker just like the Android WebView.
            for (request in listOf(
                AssetRequest("https://example.invalid/renderer.html", true),
                AssetRequest(origin + "renderer.html", true, "POST"),
                AssetRequest(origin + "unlisted.js", false),
                AssetRequest(origin + "renderer.js", true),
                AssetRequest("file:///renderer.html", true)
            )) {
                val rejected = checkNotNull(client.shouldInterceptRequest(view, request))
                check(rejected.statusCode == 404 && rejected.data.use { it.read() == -1 })
            }
            for ((name, mime) in OfficeContract.assets) {
                val request = AssetRequest(origin + name, name == "renderer.html")
                val response = checkNotNull(client.shouldInterceptRequest(view, request))
                check(response.statusCode == 200 && response.mimeType == mime) { "Invalid Android asset $name" }
                check(response.responseHeaders["Cache-Control"] == "no-store")
                check(response.responseHeaders["X-Content-Type-Options"] == "nosniff")
                val data = response.data.use { Base64.getEncoder().encodeToString(it.readBytes()) }
                send(JSONObject().put("name", name).put("mime", mime).put("data", data).toString())
            }
            JSONObject(exchange("""{"start":true}"""))
        }.get(90, TimeUnit.SECONDS)
        check(metadata.getBoolean("ready"))
        metadata.put("assets", OfficeContract.assets.size)
        metadata.put("adapter", checkNotNull(System.getProperty("ink.bridgeAdapter")))
    }

    fun evaluate(script: String): String {
        val method = if (script.startsWith("!!")) "ready"
            else script.substringBefore('(').substringAfterLast('.')
        calls[method] = (calls[method] ?: 0) + 1
        return io.submit<String> { exchange(JSONObject.quote(script)) }.get(90, TimeUnit.SECONDS)
    }

    override fun close() {
        try {
            // EOF asks the host to close its isolated browser and await its exit.
            outputLines.close()
            check(child.waitFor(30, TimeUnit.SECONDS)) { "Office host did not stop" }
            check(child.exitValue() == 0) { "Office host failed, inspect host.log" }
        } finally {
            if (child.isAlive) child.destroyForcibly()
            io.shutdownNow()
            input.close()
        }
    }
}
