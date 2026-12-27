package hehs.inkcanvas.qiqi.assistant

import java.io.IOException
import java.io.InterruptedIOException
import java.net.URL
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicReference
import javax.net.ssl.HttpsURLConnection

internal class AssistantHttpException(val status: Int) : IOException()

/** One explicit request, with no automatic retries or forwarding of credentials to redirects. */
internal class AssistantCall(
    private val connect: (URL) -> HttpsURLConnection = { it.openConnection() as HttpsURLConnection }
) {
    private val cancelled = AtomicBoolean(false)
    private val started = AtomicBoolean(false)
    private val current = AtomicReference<HttpsURLConnection?>()

    fun cancel() {
        cancelled.set(true)
        current.getAndSet(null)?.disconnect()
    }

    private fun checkActive() {
        if (cancelled.get() || Thread.currentThread().isInterrupted) throw InterruptedIOException()
    }

    fun execute(profile: ModelProfile, key: String, request: AssistantRequest, token: (String) -> Unit): List<IntRange> {
        check(started.compareAndSet(false, true))
        checkActive()
        val url = URL(profile.target())
        val headers = profile.headers(key)
        val payload = request.payload(profile).toString().toByteArray(Charsets.UTF_8)
        require(payload.size <= 12 * 1024 * 1024)
        checkActive()
        val connection = connect(url)
        current.set(connection)
        try {
            checkActive()
            connection.apply {
                instanceFollowRedirects = false
                useCaches = false
                allowUserInteraction = false
                connectTimeout = 15_000
                readTimeout = 60_000
                requestMethod = "POST"
                doOutput = true
                setFixedLengthStreamingMode(payload.size)
                headers.forEach { (name, value) -> setRequestProperty(name, value) }
                outputStream.use { it.write(payload) }
            }
            checkActive()
            val code = connection.responseCode
            if (code !in 200..299) throw AssistantHttpException(code)
            val decoder = AssistantStream(profile.protocol) { text ->
                checkActive()
                token(text)
            }
            connection.inputStream.reader(Charsets.UTF_8).use(decoder::read)
            checkActive()
            return decoder.formulas
        } finally {
            if (current.compareAndSet(connection, null)) connection.disconnect()
        }
    }
}
