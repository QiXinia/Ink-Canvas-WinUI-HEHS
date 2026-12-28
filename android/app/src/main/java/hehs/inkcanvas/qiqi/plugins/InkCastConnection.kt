package hehs.inkcanvas.qiqi.plugins

import hehs.inkcanvas.qiqi.board.Stroke
import java.io.ByteArrayOutputStream
import java.io.Closeable
import java.io.IOException
import java.io.InputStream
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.nio.ByteBuffer
import java.security.KeyStore
import java.security.cert.CertificateFactory
import java.security.cert.X509Certificate
import java.util.Base64
import java.util.Timer
import java.util.TimerTask
import java.util.concurrent.atomic.AtomicBoolean
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import javax.net.ssl.TrustManagerFactory
import hehs.inkcanvas.qiqi.lab.LabBridgeProtocol
import hehs.inkcanvas.qiqi.lab.LabSeries

internal enum class InkCastMode(val wire: String) {
    PUSH("push"), PULL("pull"), PAGES("pages"), MEDIA("media"), LIVE("live"), LAB("lab"),
    SCREEN("screen"), PROJECT("project");

    val streamsVideo get() = this == SCREEN || this == PROJECT
}

/** Kept only by the current pairing screen. Never put a ticket in logs, settings or intent extras. */
internal class InkCastInvitation private constructor(
    val address: InetAddress,
    val port: Int,
    val expires: Long,
    val mode: InkCastMode,
    val certificate: X509Certificate,
    private val token: String
) {
    fun greeting(): String {
        return "{\"Version\":2,\"Type\":\"pair\",\"Mode\":\"${mode.wire}\",\"Token\":\"$token\"}\n"
    }

    companion object {
        fun parse(value: String, now: Long = System.currentTimeMillis()): InkCastInvitation {
            require(value.length in 64..2048)
            val fields = value.trim().split('|', limit = 8)
            require(fields.size == 7 && fields[0] == "INKCAST2")
            val mode = requireNotNull(InkCastMode.entries.firstOrNull { it.wire == fields[1] })
            val octets = fields[2].split('.').map {
                val n = it.toInt()
                require(n in 0..255 && n.toString() == it)
                n
            }
            require(octets.size == 4 && (fields[2] == "127.0.0.1" || octets[0] == 10 ||
                (octets[0] == 172 && octets[1] in 16..31) || (octets[0] == 192 && octets[1] == 168)))
            val address = InetAddress.getByAddress(octets.map(Int::toByte).toByteArray())
            val port = fields[3].toInt()
            require(port in 1024..65535 && port.toString() == fields[3])
            val expires = fields[4].toLong()
            require(expires > now && expires <= now + 150000L && expires.toString() == fields[4])
            require(fields[5].matches(Regex("[A-Za-z0-9_-]{32}")))
            require(fields[6].matches(Regex("[A-Za-z0-9_-]{256,1536}")))
            val der = Base64.getUrlDecoder().decode(fields[6])
            val certificate = CertificateFactory.getInstance("X.509")
                .generateCertificate(der.inputStream()) as X509Certificate
            require(certificate.encoded.contentEquals(der))
            require(certificate.basicConstraints < 0 && certificate.subjectX500Principal.name == "CN=InkCast")
            certificate.checkValidity()
            return InkCastInvitation(address, port, expires, mode, certificate, fields[5])
        }
    }
}

/** Page frames use the fixed ASCII schema, in wire order. No optional fields or actions. */
internal data class InkCastPageState(val index: Int, val count: Int, val busy: Boolean) {
    init { require(index in 1..count) }

    fun permits(step: Int): Boolean = when (step) {
        -1 -> !busy && index > 1
        1 -> !busy && index < count
        else -> step == 0
    }

    companion object {
        const val MAX_SESSION_MS = 30 * 60 * 1000L
        const val MIN_STEP_MS = 250L
        private val status = Regex(
            """\{"Version":2,"Type":"pages","Index":([1-9][0-9]{0,9}),"Count":([1-9][0-9]{0,9}),"Busy":(true|false)\}"""
        )

        fun decode(line: String): InkCastPageState {
            val fields = requireNotNull(status.matchEntire(line)).groupValues
            return InkCastPageState(fields[1].toInt(), fields[2].toInt(), fields[3] == "true")
        }

        fun request(step: Int): ByteArray {
            require(step in -1..1)
            return "{\"Version\":2,\"Type\":\"page\",\"Step\":$step}\n".toByteArray(Charsets.US_ASCII)
        }
    }
}

internal interface InkCastLink : Closeable {
    fun exchange(peer: InkCastInvitation, outgoing: ByteArray?, onVerify: (String) -> Unit): List<Stroke>?
    fun openPages(peer: InkCastInvitation, onVerify: (String) -> Unit): InkCastPageState
    fun page(step: Int): InkCastPageState
    fun openPresentation(peer: InkCastInvitation, onVerify: (String) -> Unit): Unit =
        throw UnsupportedOperationException("Presentation transport unavailable")
    fun present(item: InkCastMedia, live: Boolean): Unit =
        throw UnsupportedOperationException("Presentation transport unavailable")
    fun presentLab(frame: LabSeries): Unit = throw UnsupportedOperationException("Laboratory transport unavailable")
    fun presentScreen(frame: ByteArray): Unit = throw UnsupportedOperationException("Screen transport unavailable")
    fun readProject(): ByteArray = throw UnsupportedOperationException("Projection transport unavailable")
    fun acknowledgeProject(): Unit = throw UnsupportedOperationException("Projection transport unavailable")
}

/** One TLS channel for one explicitly approved operation. No global trust/key store changes. */
internal class InkCastConnection(private val socket: Socket = Socket()) : InkCastLink {
    private class Channel(val tls: SSLSocket) {
        val input = tls.inputStream.buffered()
        val output = tls.outputStream
    }

    private val used = AtomicBoolean()
    private val inFlight = AtomicBoolean()
    private val timer = Timer("InkCast expiry", true)
    @Volatile private var pages: Channel? = null
    @Volatile private var presentation: Channel? = null
    private var presentationMode: InkCastMode? = null
    private var projectUnacknowledged = false

    override fun close() {
        timer.cancel()
        val link = pages
        pages = null
        presentation = null
        // Interrupt any blocked read first. Never wait for a TLS reply on the UI thread.
        try { socket.close() } catch (_: IOException) { /* already closing */ }
        try { link?.tls?.close() } catch (_: IOException) { /* transport closed */ }
    }

    override fun openPresentation(peer: InkCastInvitation, onVerify: (String) -> Unit): Unit {
        require(peer.mode == InkCastMode.MEDIA || peer.mode == InkCastMode.LIVE || peer.mode == InkCastMode.LAB ||
            peer.mode.streamsVideo)
        try {
            presentationMode = peer.mode
            presentation = authorize(peer, onVerify)
        } catch (error: Exception) {
            close()
            throw error
        }
    }

    override fun present(item: InkCastMedia, live: Boolean): Unit {
        require(presentationMode == if (live) InkCastMode.LIVE else InkCastMode.MEDIA)
        presentBytes(item.header(live), item.bytes, live)
    }

    override fun presentLab(frame: LabSeries) {
        require(presentationMode == InkCastMode.LAB)
        val bytes = frame.json.toString().toByteArray(Charsets.UTF_8)
        require(bytes.size in 1..LabBridgeProtocol.FRAME_BYTES)
        val header = ByteBuffer.allocate(7).put(6).putInt(bytes.size).putShort(0).array()
        presentBytes(header, bytes, streaming = true)
    }

    override fun presentScreen(frame: ByteArray) {
        require(presentationMode == InkCastMode.SCREEN)
        presentBytes(InkCastVideoFrame.header(frame), frame, streaming = true)
    }

    override fun readProject(): ByteArray {
        require(presentationMode == InkCastMode.PROJECT && !projectUnacknowledged)
        val link = checkNotNull(presentation)
        check(inFlight.compareAndSet(false, true))
        try {
            val frame = InkCastVideoFrame.read(link.input)
            projectUnacknowledged = true
            return frame
        } catch (error: Exception) {
            close()
            throw error
        } finally { inFlight.set(false) }
    }

    override fun acknowledgeProject() {
        require(presentationMode == InkCastMode.PROJECT && projectUnacknowledged)
        val link = checkNotNull(presentation)
        check(inFlight.compareAndSet(false, true))
        try {
            val deadline = expireAfter(8000)
            link.output.write("{\"Version\":2,\"Type\":\"received\"}\n".toByteArray(Charsets.US_ASCII))
            link.output.flush()
            check(deadline.cancel() && !socket.isClosed)
            projectUnacknowledged = false
        } catch (error: Exception) {
            close()
            throw error
        } finally { inFlight.set(false) }
    }

    private fun presentBytes(header: ByteArray, bytes: ByteArray, streaming: Boolean) {
        val link = checkNotNull(presentation)
        check(inFlight.compareAndSet(false, true))
        try {
            val deadline = expireAfter(if (streaming) 8000 else 65000)
            link.output.write(header)
            link.output.write(bytes)
            link.output.flush()
            require(readFrame(link.input, 128).toString(Charsets.US_ASCII) == "{\"Version\":2,\"Type\":\"received\"}")
            check(deadline.cancel() && !socket.isClosed)
        } catch (error: Exception) {
            close()
            throw error
        } finally {
            inFlight.set(false)
            if (!streaming) close()
        }
    }

    override fun exchange(
        peer: InkCastInvitation, outgoing: ByteArray?, onVerify: (String) -> Unit
    ): List<Stroke>? = use {
        require(peer.mode == if (outgoing != null) InkCastMode.PUSH else InkCastMode.PULL)
        val link = authorize(peer, onVerify)
        link.tls.use {
            val received = "{\"Version\":2,\"Type\":\"received\"}"
            if (outgoing != null) {
                require(outgoing.size in 1..InkCastAction.MAX_BYTES)
                link.output.write(outgoing)
                link.output.write(10)
                link.output.flush()
                require(readFrame(link.input, 128).toString(Charsets.US_ASCII) == received)
                null
            } else {
                val strokes = InkCastAction.decode(readFrame(link.input, InkCastAction.MAX_BYTES))
                link.output.write((received + "\n").toByteArray(Charsets.US_ASCII))
                link.output.flush()
                strokes
            }
        }
    }

    override fun openPages(peer: InkCastInvitation, onVerify: (String) -> Unit): InkCastPageState {
        require(peer.mode == InkCastMode.PAGES)
        return try {
            pages = authorize(peer, onVerify)
            page(0)
        } catch (error: Exception) {
            close()
            throw error
        }
    }

    override fun page(step: Int): InkCastPageState {
        val wire = InkCastPageState.request(step)
        val link = checkNotNull(pages)
        check(inFlight.compareAndSet(false, true))
        try {
            val deadline = expireAfter(8000)
            check(!socket.isClosed && link.input.available() == 0)
            link.output.write(wire)
            link.output.flush()
            val status = InkCastPageState.decode(readFrame(link.input, 128).toString(Charsets.US_ASCII))
            check(deadline.cancel() && !socket.isClosed)
            return status
        } catch (error: Exception) {
            // The host may have acted on a request even when its reply was lost. Never retry.
            close()
            throw error
        } finally {
            inFlight.set(false)
        }
    }

    private fun expireAfter(delay: Long): TimerTask = object : TimerTask() {
        override fun run() = close()
    }.also { timer.schedule(it, delay) }

    private fun authorize(peer: InkCastInvitation, onVerify: (String) -> Unit): Channel {
        require(used.compareAndSet(false, true) && !socket.isClosed)
        val timeout = peer.expires - System.currentTimeMillis()
        require(timeout in 1..150000L)
        val deadline = expireAfter(timeout)
        val store = KeyStore.getInstance(KeyStore.getDefaultType()).apply {
            load(null, null)
            setCertificateEntry("inkcast", peer.certificate)
        }
        val trust = TrustManagerFactory.getInstance(TrustManagerFactory.getDefaultAlgorithm()).apply {
            init(store)
        }
        val context = SSLContext.getInstance("TLS").apply { init(null, trust.trustManagers, null) }
        socket.connect(InetSocketAddress(peer.address, peer.port), 7000)
        socket.soTimeout = 8000
        val host = peer.address.hostAddress ?: error("Missing peer address")
        val secured = context.socketFactory.createSocket(socket, host, peer.port, true) as SSLSocket
        secured.sslParameters = secured.sslParameters.apply { endpointIdentificationAlgorithm = "HTTPS" }
        secured.enabledProtocols = secured.supportedProtocols.filter { it == "TLSv1.2" || it == "TLSv1.3" }.toTypedArray()
        secured.startHandshake()
        require(secured.session.peerCertificates.first().encoded.contentEquals(peer.certificate.encoded))
        val link = Channel(secured)
        link.output.write(peer.greeting().toByteArray(Charsets.US_ASCII))
        link.output.flush()
        val challenge = readFrame(link.input, 128).toString(Charsets.US_ASCII)
        val prefix = "{\"Version\":2,\"Type\":\"check\",\"Number\":\""
        require(challenge.startsWith(prefix) && challenge.endsWith("\"}"))
        val number = challenge.removePrefix(prefix).removeSuffix("\"}")
        require(number.matches(Regex("[0-9]{6}")))
        onVerify(number)
        secured.soTimeout = (peer.expires - System.currentTimeMillis()).coerceIn(1L, 150000L).toInt()
        require(readFrame(link.input, 128).toString(Charsets.US_ASCII) == "{\"Version\":2,\"Type\":\"ready\"}")
        val remaining = peer.expires - System.currentTimeMillis()
        require(remaining > 0 && !socket.isClosed)
        if (peer.mode == InkCastMode.PAGES || peer.mode == InkCastMode.LIVE || peer.mode == InkCastMode.MEDIA ||
            peer.mode == InkCastMode.LAB || peer.mode.streamsVideo) {
            // The ticket expires at approval. Its short timeout must not outlive the handshake.
            check(deadline.cancel())
            expireAfter(if (peer.mode == InkCastMode.MEDIA) 75000 else InkCastPageState.MAX_SESSION_MS)
            secured.soTimeout = when (peer.mode) {
                InkCastMode.MEDIA -> 65000
                InkCastMode.PROJECT -> InkCastVideoFrame.IDLE_MS
                else -> 8000
            }
        } else {
            secured.soTimeout = minOf(remaining, 20000L).toInt()
        }
        return link
    }

    private fun readFrame(input: InputStream, limit: Int): ByteArray {
        val frame = ByteArrayOutputStream()
        while (true) {
            val value = input.read()
            if (value == 10) return frame.toByteArray()
            require(value in 0..127 && frame.size() < limit)
            frame.write(value)
        }
    }
}
