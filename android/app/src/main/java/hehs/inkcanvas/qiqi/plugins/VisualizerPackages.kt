package hehs.inkcanvas.qiqi.plugins

import android.content.Context
import android.graphics.Color
import android.net.Uri
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.io.InterruptedIOException
import java.net.URL
import java.nio.file.Files
import java.nio.file.StandardCopyOption.ATOMIC_MOVE
import java.nio.file.StandardCopyOption.REPLACE_EXISTING
import java.security.MessageDigest
import java.util.concurrent.atomic.AtomicBoolean
import javax.net.ssl.HttpsURLConnection

internal enum class PackageSource(val code: Int) { BUNDLED(1), LOCAL(2), REPOSITORY(3) }

internal data class VisualizerPackage(
    val source: PackageSource, val live: List<String>, val frozen: List<String>,
    val palette: List<Int>, val strokeWidths: List<Int>,
)

/** Small, version-pinned data. Only controls implemented in this APK can be requested. */
internal object VisualizerPackages {
    private const val MAX_BYTES = 32 * 1024
    private val live = setOf("switch", "torch", "zoomOut", "zoomIn", "freeze", "capture")
    private val frozen = setOf("resume", "rotate", "mirror", "annotate", "undo", "insert", "share")
    private val digest = VisualizerRelease.sha256.chunked(2).map { it.toInt(16).toByte() }.toByteArray()

    fun read(input: InputStream): ByteArray {
        val length = VisualizerRelease.size
        require(length in 1..MAX_BYTES)
        val data = ByteArray(length)
        var cursor = 0
        while (cursor < data.size) {
            if (Thread.currentThread().isInterrupted) throw InterruptedIOException()
            val count = input.read(data, cursor, data.size - cursor)
            if (count <= 0) throw IOException("Incomplete resource")
            cursor += count
        }
        require(input.read() == -1)
        return data
    }

    fun verify(bytes: ByteArray, source: PackageSource): VisualizerPackage {
        require(bytes.size == VisualizerRelease.size && bytes.size <= MAX_BYTES)
        require(MessageDigest.isEqual(MessageDigest.getInstance("SHA-256").digest(bytes), digest))
        val json = JSONObject(bytes.toString(Charsets.UTF_8))
        val plugin = requireNotNull(MobilePlugins.get(NativePluginRuntime.VISUALIZER))
        require(json.length() == 8 && json.getString("schema") == "inkcanvas.mobile.plugin.v1")
        require(json.getString("id") == plugin.id && json.getString("version") == plugin.version &&
            plugin.version == VisualizerRelease.version && json.getInt("apiVersion") == 1)
        require(json.getString("capability") == "visualizer.capture.v1" && "visualizer.capture.v1" in plugin.provides)
        val controls = json.getJSONObject("controls")
        require(controls.length() == 2)
        fun items(key: String, allowed: Set<String>): List<String> {
            val keys = controls.getJSONArray(key)
            require(keys.length() == allowed.size)
            return List(keys.length(), keys::getString).also { require(it.toSet() == allowed) }
        }
        val colors = json.getJSONArray("palette")
        val widths = json.getJSONArray("strokeWidths")
        require(colors.length() == 5 && widths.length() == 3)
        val palette = List(colors.length()) {
            val color = colors.getString(it)
            require(Regex("#[0-9A-F]{6}").matches(color))
            Color.parseColor(color)
        }
        val sizes = List(widths.length(), widths::getInt)
        require(palette.distinct().size == 5 && sizes.all { it in 1..20 } && sizes == sizes.distinct().sorted())
        return VisualizerPackage(source, items("live", live), items("frozen", frozen), palette, sizes)
    }

    private fun file(context: Context) = File(context.filesDir, "visualizer-package.bin")

    @Synchronized fun current(context: Context): VisualizerPackage? = try {
        file(context).inputStream().use { input ->
            val origin = input.read()
            val source = PackageSource.entries.firstOrNull { it.code == origin } ?: return null
            verify(read(input), source)
        }
    } catch (_: Exception) { null }

    @Synchronized fun install(context: Context, source: PackageSource, bytes: ByteArray): VisualizerPackage {
        val exact = bytes.copyOf()
        val verified = verify(exact, source)
        val dest = file(context)
        val temp = File.createTempFile("visualizer-", ".tmp", context.filesDir)
        try {
            temp.outputStream().use { output ->
                output.write(source.code)
                output.write(exact)
                output.fd.sync()
            }
            // Replace in the same private directory. Failure leaves the previous release intact.
            Files.move(temp.toPath(), dest.toPath(), ATOMIC_MOVE, REPLACE_EXISTING)
        } finally {
            temp.delete()
        }
        return verified
    }

    @Synchronized fun remove(context: Context) {
        val dest = file(context)
        Files.deleteIfExists(dest.toPath())
    }
}

/** Reads only the selected file, the bundled manifest or the two pinned project endpoints. */
internal class VisualizerPackageRequest {
    private val cancelled = AtomicBoolean()
    @Volatile private var active: HttpsURLConnection? = null

    fun cancel() {
        cancelled.set(true)
        active?.disconnect()
    }

    private fun checkActive() {
        if (cancelled.get() || Thread.currentThread().isInterrupted) throw InterruptedIOException()
    }

    fun read(context: Context, source: PackageSource, uri: Uri? = null): ByteArray {
        checkActive()
        val bytes = when (source) {
            PackageSource.BUNDLED -> context.assets.open(VisualizerRelease.path).use(VisualizerPackages::read)
            PackageSource.LOCAL -> {
                require(uri?.scheme == "content")
                requireNotNull(context.contentResolver.openInputStream(requireNotNull(uri))).use(VisualizerPackages::read)
            }
            PackageSource.REPOSITORY -> fromRepository(::download)
        }
        checkActive()
        VisualizerPackages.verify(bytes, source)
        return bytes
    }

    internal fun fromRepository(fetch: (String) -> ByteArray): ByteArray {
        for (address in listOf(VisualizerRelease.url, VisualizerRelease.mirrorUrl)) {
            checkActive()
            try {
                val bytes = fetch(address)
                checkActive()
                VisualizerPackages.verify(bytes, PackageSource.REPOSITORY)
                return bytes
            } catch (_: Exception) { checkActive() }
        }
        throw IOException("No verified package")
    }

    private fun download(address: String): ByteArray {
        val endpoint = URL(address)
        require(endpoint.protocol == "https")
        val connection = endpoint.openConnection() as HttpsURLConnection
        active = connection
        try {
            checkActive()
            connection.connectTimeout = 8000
            connection.readTimeout = 12000
            connection.useCaches = false
            connection.instanceFollowRedirects = false
            connection.setRequestProperty("Accept-Encoding", "identity")
            if (connection.responseCode != 200 || connection.contentLengthLong !in listOf(-1L, VisualizerRelease.size.toLong())) {
                throw IOException("Unexpected package response")
            }
            return connection.inputStream.use(VisualizerPackages::read)
        } finally {
            active = null
            connection.disconnect()
        }
    }
}
