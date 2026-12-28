package hehs.inkcanvas.qiqi.cloud

import java.io.ByteArrayOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.InterruptedIOException
import java.io.OutputStream
import java.net.URI
import java.net.URL
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicReference
import javax.net.ssl.HttpsURLConnection
import org.json.JSONObject
import org.json.JSONTokener

internal const val CLOUD = "modules.other.cloudSync."
internal class CloudFailure(val key: String, val status: Int? = null) : IOException()
internal fun failed(reason: String): Nothing = throw CloudFailure(CLOUD + "service." + reason)

internal fun cloudUrl(address: String, service: Boolean = false): URL {
    val invalid = if (service) "urlInvalid" else "unsafeUrl"
    if (address.length !in 1..8192 || address.any { it.isISOControl() || it.isWhitespace() || it == '\\' }) {
        failed(invalid)
    }
    val uri = try { URI(address) } catch (_: Exception) { failed(invalid) }
    if (!uri.scheme.equals("https", ignoreCase = true) || uri.host.isNullOrBlank() ||
        uri.rawUserInfo != null || uri.rawFragment != null || uri.rawAuthority.endsWith(':') ||
        uri.port != -1 && uri.port !in 1..65535 || service && uri.rawQuery != null) failed(invalid)
    val url = try { uri.toURL() } catch (_: Exception) { failed(invalid) }
    if (!url.host.equals(uri.host, ignoreCase = true) || url.port != uri.port || url.userInfo != null) failed(invalid)
    return url
}

/** One request at a time. Never attach the session token to an object storage URL. */
internal class CloudHttp(
    private val connect: (URL) -> HttpsURLConnection = { it.openConnection() as HttpsURLConnection }
) : AutoCloseable {
    private val stopped = AtomicBoolean()
    private val current = AtomicReference<HttpsURLConnection?>()

    override fun close() {
        stopped.set(true)
        current.getAndSet(null)?.disconnect()
    }

    fun active() {
        if (stopped.get() || Thread.currentThread().isInterrupted) throw InterruptedIOException()
    }

    fun api(url: URL, post: Boolean, token: String?, body: JSONObject?, realTime: Boolean = false): JSONObject {
        val headers = mutableMapOf("Content-Type" to "application/json")
        if (token != null) headers["Authorization"] = "Bearer $token"
        val bytes = body?.toString()?.toByteArray()
        try {
            return request(url, if (post) "POST" else "GET", headers, if (post) bytes?.size ?: 0 else null,
                { out -> if (bytes != null) out.write(bytes) }, realTime) { connection ->
                if (connection.contentLengthLong > MAX_JSON) failed("incomplete")
                val received = ByteArrayOutputStream()
                connection.inputStream.use { stream ->
                    transfer(stream, received, MAX_JSON)
                }
                val raw = received.toByteArray().decodeToString(throwOnInvalidSequence = true)
                if (raw.isBlank()) failed("emptyResponse")
                // Android's JSONTokener descends recursively. Reject pathological depth before decoding.
                var depth = 0
                var quoted = false
                var escaped = false
                for (c in raw) {
                    if (escaped) escaped = false
                    else if (quoted && c == '\\') escaped = true
                    else if (c == '"') quoted = !quoted
                    else if (!quoted) when (c) {
                        '{', '[' -> if (++depth > 20) failed("incomplete")
                        '}', ']' -> if (--depth < 0) failed("incomplete")
                        '/', '#', '\'' -> failed("incomplete")
                    }
                }
                if (depth != 0 || quoted) failed("incomplete")
                val reader = JSONTokener(raw)
                val value = reader.nextValue()
                if (value !is JSONObject || reader.nextClean() != '\u0000') failed("incomplete")
                value
            }
        } finally {
            bytes?.fill(0)
        }
    }

    fun put(url: URL, ticket: JSONObject?, size: Int, input: InputStream) {
        val headers = mutableMapOf("Content-Type" to "application/octet-stream")
        // Only the two OSS headers in server/cloud-sync/app/storage.py are needed for a signed PUT.
        // Content-Length is derived by fixed-length streaming. For local storage headers is empty.
        ticket?.keys()?.forEach { name ->
            val value = ticket.opt(name) as? String ?: failed("incomplete")
            when (name.lowercase()) {
                "content-type" -> if (value != "application/octet-stream") failed("incomplete")
                "content-length" -> if (value != size.toString()) failed("sizeMismatch")
                "x-oss-server-side-encryption" -> {
                    if (value != "AES256") failed("incomplete")
                    headers["x-oss-server-side-encryption"] = value
                }
                "x-oss-forbid-overwrite" -> {
                    if (value != "true") failed("incomplete")
                    headers["x-oss-forbid-overwrite"] = value
                }
                else -> failed("incomplete")
            }
        }
        request(url, "PUT", headers, size, { output ->
            if (transfer(input, output, size) != size) failed("sizeMismatch")
        }) { Unit }
    }

    fun get(url: URL, size: Int, output: OutputStream) {
        request(url, "GET", emptyMap(), null, {}) { response ->
            val length = response.contentLengthLong
            if (length >= 0 && length != size.toLong()) failed("sizeMismatch")
            response.inputStream.use { if (transfer(it, output, size) != size) failed("sizeMismatch") }
        }
    }

    private fun transfer(input: InputStream, output: OutputStream, limit: Int): Int {
        var total = 0
        val buffer = ByteArray(32 * 1024)
        while (true) {
            active()
            val read = input.read(buffer, 0, minOf(buffer.size, limit - total + 1))
            if (read < 0) return total
            if (read == 0 || read > limit - total) failed("sizeMismatch")
            output.write(buffer, 0, read)
            total += read
        }
    }

    private fun <T> request(
        address: URL, method: String, headers: Map<String, String>, size: Int?,
        write: (OutputStream) -> Unit, realTime: Boolean = false, read: (HttpsURLConnection) -> T
    ): T {
        active()
        require(address.protocol == "https")
        val connection = connect(address)
        if (!current.compareAndSet(null, connection)) {
            connection.disconnect()
            failed("notReady")
        }
        try {
            active()
            connection.apply {
                instanceFollowRedirects = false
                useCaches = false
                allowUserInteraction = false
                connectTimeout = if (realTime) 5_000 else 10_000
                readTimeout = if (realTime) 5_000 else 60_000
                requestMethod = method
                setRequestProperty("Accept-Encoding", "identity")
                headers.forEach { (key, value) -> setRequestProperty(key, value) }
                if (size != null) {
                    doOutput = true
                    setFixedLengthStreamingMode(size)
                    outputStream.use(write)
                }
            }
            active()
            val code = connection.responseCode
            if (code == 401 && (headers.containsKey("Authorization") || method == "POST")) failed("unauthorized")
            if (code !in 200..299) throw CloudFailure(CLOUD + "service.requestFailed", code)
            return read(connection).also { active() }
        } finally {
            if (current.compareAndSet(connection, null)) connection.disconnect()
        }
    }

    companion object {
        private const val MAX_JSON = 1024 * 1024
    }
}
