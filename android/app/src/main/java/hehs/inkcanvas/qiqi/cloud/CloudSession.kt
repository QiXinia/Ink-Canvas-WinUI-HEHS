package hehs.inkcanvas.qiqi.cloud

import hehs.inkcanvas.qiqi.LocalBoard
import hehs.inkcanvas.qiqi.LocalBoardStore
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import java.io.File
import java.io.OutputStream
import java.nio.file.FileAlreadyExistsException
import java.security.DigestOutputStream
import java.security.MessageDigest
import java.time.Instant
import java.util.concurrent.atomic.AtomicReference
import org.json.JSONObject

internal const val CLOUD_LIMIT_MIB = 64
private const val MAX_BYTES = CLOUD_LIMIT_MIB * 1024 * 1024
private val idPattern = Regex("[a-fA-F0-9]{32}")
private val shaPattern = Regex("[a-fA-F0-9]{64}")
private val accessPattern = Regex("[a-zA-Z0-9._~-]{1,8192}")

private fun JSONObject.field(key: String): String = opt(key) as? String ?: failed("incomplete")
private fun JSONObject.fileId() = field("id").takeIf(idPattern::matches) ?: failed("incomplete")
private fun MessageDigest.hex() = digest().joinToString("") {
    (it.toInt() and 255).toString(16).padStart(2, '0')
}

internal data class CloudBoard(
    val id: String, val title: String, val size: Long, val sha256: String, val created: Instant?
) {
    val available get() = size in 1..MAX_BYTES.toLong()

    companion object {
        fun parse(data: JSONObject): CloudBoard {
            val name = data.field("name")
            if (name.length > 200 || !name.endsWith(".icink", true)) failed("invalidFileName")
            val title = LocalBoardStore.safeTitle(name) ?: failed("invalidFileName")
            val rawSize = data.opt("size")
            if (rawSize !is Int && rawSize !is Long) failed("sizeMismatch")
            val size = (rawSize as Number).toLong()
            if (size <= 0) failed("sizeMismatch")
            val hash = data.field("sha256").lowercase()
            if (!shaPattern.matches(hash)) failed("integrityFailed")
            val created = (data.opt("created_at") as? String)?.let {
                runCatching { Instant.parse(it).also { time -> time.toEpochMilli() } }.getOrNull()
            }
            return CloudBoard(data.fileId(), title, size, hash, created)
        }
    }
}

internal data class CloudCopy(val local: LocalBoard, val snapshot: BoardSnapshot)

/** One panel owns a single temporary access token. No password, refresh token or endpoint is persisted. */
internal class CloudSession(
    private val cache: File,
    private val library: LocalBoardStore,
    private val http: CloudHttp = CloudHttp()
) : AutoCloseable {
    private class Credentials(val endpoint: String, val access: String)
    private val credentials = AtomicReference<Credentials?>()
    val signedIn get() = credentials.get() != null
    val presentations = CloudPresentations { path, body -> api(path, body, realTime = true) }

    fun login(address: String, email: String, password: String, realTime: Boolean = false) {
        if (signedIn) failed("notReady")
        val base = cloudUrl(address.trim(), service = true).toExternalForm().trimEnd('/') + "/"
        val account = email.trim()
        if (account.length !in 3..254 || '@' !in account || account.any { it.isWhitespace() || it.isISOControl() }) {
            failed("unauthorized")
        }
        if (password.codePointCount(0, password.length) !in 12..256) {
            throw CloudFailure(CLOUD + "view.passwordLength")
        }
        val body = JSONObject().put("email", account).put("password", password)
        val response = http.api(cloudUrl(base + "v1/auth/login"), true, null, body, realTime)
        val token = response.field("access_token")
        if (!accessPattern.matches(token)) failed("incomplete")
        credentials.set(Credentials(base, token))
        try {
            http.active()
        } catch (e: Exception) {
            credentials.set(null)
            throw e
        }
    }

    private fun api(path: String, body: JSONObject? = null, post: Boolean = body != null,
                    realTime: Boolean = false): JSONObject {
        val auth = credentials.get() ?: failed("loginRequired")
        try {
            return http.api(cloudUrl(auth.endpoint + "v1/" + path), post, auth.access, body, realTime)
        } catch (e: CloudFailure) {
            if (e.key == CLOUD + "service.unauthorized") credentials.compareAndSet(auth, null)
            throw e
        }
    }

    fun list(): List<CloudBoard> {
        val files = api("files?limit=100").optJSONArray("files") ?: failed("incomplete")
        if (files.length() > 100) failed("incomplete")
        return buildList {
            for (i in 0 until files.length()) {
                val raw = files.optJSONObject(i) ?: continue
                val item = try { CloudBoard.parse(raw) } catch (_: CloudFailure) { continue }
                if (none { it.id == item.id }) add(item)
            }
        }
    }

    /** Spool once in private cache. A ZIP writer may emit a different timestamp on a second pass. */
    private fun <T> temporary(action: (File) -> T): T {
        http.active()
        if (!signedIn) failed("loginRequired")
        val file = File.createTempFile("cloud-", ".tmp", cache)
        try {
            return action(file)
        } finally {
            file.delete()
        }
    }

    fun upload(name: String, snapshot: BoardSnapshot): CloudBoard {
        val title = LocalBoardStore.safeTitle(name) ?: failed("invalidFileName")
        if (title.length > 194) failed("invalidFileName")
        return temporary { file ->
            val hash = MessageDigest.getInstance("SHA-256")
            file.outputStream().buffered().use { out ->
                val bounded = object : OutputStream() {
                    private var bytes = 0
                    override fun write(value: Int) = write(byteArrayOf(value.toByte()), 0, 1)
                    override fun write(data: ByteArray, offset: Int, length: Int) {
                        http.active()
                        if (length > MAX_BYTES - bytes) throw CloudFailure("controls.boardCloud.transferLimit")
                        out.write(data, offset, length)
                        bytes += length
                    }
                }
                DigestOutputStream(bounded, hash).use { snapshot.save(it) }
            }
            val size = file.length().toInt()
            if (size !in 1..MAX_BYTES) failed("sizeMismatch")
            val sha256 = hash.hex()
            val ticket = api("files/uploads", JSONObject().put("name", "$title.icink")
                .put("size", size).put("sha256", sha256))
            val completed = when (ticket.opt("complete")) {
                true -> ticket.optJSONObject("file") ?: failed("incomplete")
                false -> {
                    val id = ticket.fileId()
                    val url = cloudUrl(ticket.field("upload_url"))
                    val headers = ticket.optJSONObject("headers") ?: failed("incomplete")
                    file.inputStream().use { http.put(url, headers, size, it) }
                    api("files/$id/commit", post = true).also {
                        if (it.fileId() != id) failed("integrityFailed")
                    }
                }
                else -> failed("incomplete")
            }
            CloudBoard.parse(completed).also {
                if (it.size != size.toLong() || it.sha256 != sha256) failed("integrityFailed")
            }
        }
    }

    fun restore(file: CloudBoard): CloudCopy {
        if (!file.available) throw CloudFailure("controls.boardCloud.transferLimit")
        if (!idPattern.matches(file.id) || !shaPattern.matches(file.sha256)) failed("incomplete")
        if (LocalBoardStore.safeTitle(file.title) != file.title) failed("invalidFileName")
        return temporary { temp ->
            val ticket = api("files/" + file.id + "/download")
            val actual = CloudBoard.parse(ticket.optJSONObject("file") ?: failed("incomplete"))
            if (actual.id != file.id || actual.sha256 != file.sha256 || file.size != actual.size ||
                actual.title != file.title) failed("integrityFailed")
            val hash = MessageDigest.getInstance("SHA-256")
            DigestOutputStream(temp.outputStream().buffered(), hash).use {
                http.get(cloudUrl(ticket.field("download_url")), file.size.toInt(), it)
            }
            if (hash.hex() != file.sha256) failed("integrityFailed")
            http.active()
            val snapshot = temp.inputStream().buffered().use { BoardSnapshot.load(it) }
            // The library rejects collisions (including case-only differences). Never overwrite a local board.
            for (index in 1..1000) {
                http.active()
                val name = if (index == 1) file.title else duplicateName(file.title, index)
                try {
                    return@temporary CloudCopy(library.saveCopy(name, snapshot), snapshot)
                } catch (_: FileAlreadyExistsException) {
                    continue
                }
            }
            throw CloudFailure("modules.library.window.nameExists")
        }
    }

    private fun duplicateName(title: String, number: Int): String {
        val suffix = " ($number)"
        var end = title.length
        while (end > 0 && title.substring(0, end).toByteArray().size + suffix.length > 200) {
            end = title.offsetByCodePoints(end, -1)
        }
        return title.substring(0, end).trimEnd() + suffix
    }

    fun logout() {
        try {
            if (api("auth/logout", post = true).opt("ok") != true) failed("incomplete")
        } finally {
            credentials.set(null)
        }
    }

    override fun close() {
        credentials.set(null)
        http.close()
    }
}
