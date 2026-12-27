package hehs.inkcanvas.qiqi.cloud

import hehs.inkcanvas.qiqi.LocalBoardStore
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.InterruptedIOException
import java.net.URL
import java.security.MessageDigest
import java.security.cert.Certificate
import javax.net.ssl.HttpsURLConnection
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

internal class CloudReplay(address: URL, private val reply: (CloudReplay) -> ByteArray) :
    HttpsURLConnection(address) {
    val sent = ByteArrayOutputStream()
    var status = 200
    var declared = -1L
    var closed = false
    private val bytes by lazy { reply(this) }
    val sentJson get() = JSONObject(sent.toString("UTF-8"))
    override fun getOutputStream() = sent
    override fun getInputStream() = bytes.inputStream()
    override fun getContentLengthLong() = declared
    override fun getResponseCode(): Int {
        bytes
        return status
    }
    override fun connect() = Unit
    override fun disconnect() { closed = true }
    override fun usingProxy() = false
    override fun getCipherSuite() = ""
    override fun getLocalCertificates(): Array<Certificate>? = null
    override fun getServerCertificates(): Array<Certificate> = emptyArray()
}

internal class FakeCloud {
    val endpoint = "https://school.example.invalid/sync"
    val id = "2233445566778899".repeat(2)
    val events = mutableListOf<CloudReplay>()
    var download = "https://objects.example.invalid/file?sig=read"
    var upload = "https://objects.example.invalid/file?sig=write"
    var headers = JSONObject()
    var duplicate = false
    var failPath = ""
    var failCode = 503
    var declared = -1L
    var token = "test-access"
    var before: ((CloudReplay) -> Unit)? = null
    var file = """{"Format":"inkcanvas-board","Version":1,"Pages":[{},{}]}""".toByteArray()
    var data = metadata(file)
    var listing: JSONArray? = null
    var ticketData: JSONObject? = null

    fun metadata(bytes: ByteArray) = JSONObject().put("name", "笔记.icink").put("id", id)
        .put("sha256", MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") {
            (it.toInt() and 255).toString(16).padStart(2, '0')
        }).put("size", bytes.size).put("created_at", "2026-12-27T04:10:12.123+00:00")

    fun http() = CloudHttp { address ->
        CloudReplay(address) { conn ->
            val path = address.path.removePrefix("/sync/v1/")
            before?.invoke(conn)
            if (path == failPath) {
                conn.status = failCode
                return@CloudReplay "private server failure".toByteArray()
            }
            when (path) {
                "auth/login" -> JSONObject().put("access_token", token).put("refresh_token", "not-used")
                "files" -> JSONObject().put("files", listing ?: JSONArray().put(data))
                "files/uploads" -> {
                    data = conn.sentJson.put("id", id)
                    if (duplicate) JSONObject().put("complete", true).put("file", ticketData ?: data)
                    else JSONObject().put("id", id).put("complete", false).put("headers", headers)
                        .put("upload_url", upload)
                }
                "/file" -> {
                    if (conn.requestMethod == "PUT") {
                        file = conn.sent.toByteArray()
                        conn.status = 204
                        return@CloudReplay byteArrayOf()
                    }
                    conn.declared = declared
                    return@CloudReplay file
                }
                "files/$id/commit" -> ticketData ?: data
                "files/$id/download" -> JSONObject().put("file", ticketData ?: data)
                    .put("download_url", download)
                "auth/logout" -> JSONObject().put("ok", true)
                else -> error("Unexpected path")
            }.toString().toByteArray()
        }.also { events += it }
    }

    fun session(cache: File, store: LocalBoardStore) = CloudSession(cache, store, http())
}

class CloudSessionTest {
    @get:Rule val root = TemporaryFolder()
    private val cloud = FakeCloud()
    private val cache by lazy { root.newFolder("cache") }
    private val store by lazy { LocalBoardStore(root.newFolder("files")) }
    private val session by lazy { cloud.session(cache, store) }
    private fun login() = session.login(cloud.endpoint, " teacher@example.invalid ", "test-login-password")
    private fun snapshot() = BoardSnapshot.load(cloud.file.inputStream())
    private fun assertClean() {
        assertTrue(cache.listFiles()!!.isEmpty())
        assertTrue(cloud.events.all { it.closed })
    }
    private fun fails(reason: String, body: () -> Unit) {
        val e = assertThrows(CloudFailure::class.java) { body() }
        assertEquals(CLOUD + "service." + reason, e.key)
    }

    @Test fun uploadUsesSignedPutAndVerifiesCommittedBoardBeforeRestoringAnEditableCopy() {
        login()
        assertEquals("teacher@example.invalid", cloud.events.single().sentJson.getString("email"))
        assertNull(cloud.events.single().getRequestProperty("Authorization"))
        assertTrue(session.signedIn)
        cloud.headers.put("x-oss-forbid-overwrite", "true")
            .put("x-oss-server-side-encryption", "AES256").put("Content-Type", "application/octet-stream")
        val item = session.upload("化学.icink", snapshot())
        assertEquals("化学", item.title)
        assertEquals(cloud.metadata(cloud.file).getString("sha256"), item.sha256)
        assertEquals(cloud.file.size.toLong(), item.size)
        assertEquals(item, session.list().single())
        val copy = session.restore(item)
        assertEquals("化学", copy.local.name)
        assertEquals(2, store.read(copy.local).pageCount)
        assertEquals("化学 (2)", session.restore(item).local.name)
        assertEquals(2, store.list(false).size)
        session.logout()
        assertFalse(session.signedIn)
        for ((index, request) in cloud.events.withIndex()) {
            assertFalse(request.instanceFollowRedirects)
            assertFalse(request.useCaches)
            assertEquals("identity", request.getRequestProperty("Accept-Encoding"))
            if (request.url.host == "objects.example.invalid") {
                assertNull(request.getRequestProperty("Authorization"))
                if (request.requestMethod == "PUT") {
                    assertEquals("true", request.getRequestProperty("x-oss-forbid-overwrite"))
                    assertEquals("AES256", request.getRequestProperty("x-oss-server-side-encryption"))
                }
            } else if (index > 0) {
                assertEquals("Bearer test-access", request.getRequestProperty("Authorization"))
            }
        }
        fails("loginRequired") { session.list() }
        assertClean()
    }

    @Test fun addressesMustBeHttpsWithNoUserInfoOrFragmentsAndLoginNeverFollowsRedirects() {
        for (address in listOf("http://school.invalid", "https://member:pass@service.invalid",
            "https://example.invalid?q=1", "https://example.invalid/#x", "https:///missing-host",
            "https://example.invalid:0", "https://example.invalid:99999", "https://a.invalid\\@x.invalid",
            "https://example.invalid\nx", "https://example.invalid:")) {
            fails("urlInvalid") { session.login(address, "a@b", "teacher-password") }
        }
        assertTrue(cloud.events.isEmpty())
        cloud.failPath = "auth/login"
        cloud.failCode = 307
        fails("requestFailed") { login() }
        assertFalse(session.signedIn)
        assertFalse(cloud.events.single().instanceFollowRedirects)
        assertClean()
    }

    @Test fun loginRejectsHeaderInjectionAndExpiresOnUnauthorizedWithoutEchoingRemoteErrors() {
        cloud.token = "bad\r\nsecret"
        fails("incomplete") { login() }
        assertFalse(session.signedIn)
        cloud.token = "good"
        login()
        cloud.failPath = "files"
        cloud.failCode = 401
        fails("unauthorized") { session.list() }
        assertFalse(session.signedIn)
        assertClean()
    }

    @Test fun deduplicationSkipsPutAndCommitButRejectsWrongRemoteHash() {
        login()
        cloud.duplicate = true
        assertEquals("示例", session.upload("示例", snapshot()).title)
        assertEquals(2, cloud.events.size)
        cloud.ticketData = cloud.metadata("different".toByteArray())
        fails("integrityFailed") { session.upload("示例", snapshot()) }
        assertClean()
    }

    @Test fun unsafeUploadHeadersAndMissingCommitIntegrityNeverYieldSuccess() {
        login()
        cloud.headers.put("Authorization", "Bearer from-ticket")
        fails("incomplete") { session.upload("board", snapshot()) }
        cloud.headers = JSONObject().put("Content-Length", "1")
        fails("sizeMismatch") { session.upload("board", snapshot()) }
        assertTrue(cloud.events.none { it.requestMethod == "PUT" })
        cloud.headers = JSONObject()
        cloud.ticketData = cloud.metadata("unexpected".toByteArray())
        fails("integrityFailed") { session.upload("board", snapshot()) }
        assertClean()
    }

    @Test fun invalidMetadataIsSkippedAndOversizedObjectsNeverReachStorage() {
        login()
        fun changed(key: String, value: Any) = cloud.metadata(cloud.file).put(key, value)
        cloud.listing = JSONArray().put(changed("id", "../other")).put(changed("name", "../file.icink"))
            .put(changed("name", "fake.icink.exe")).put(changed("size", -1)).put(changed("size", 9.1))
            .put(changed("sha256", "not-a-hash")).put(changed("size", 70_000_000L))
        val file = session.list().single()
        assertFalse(file.available)
        val e = assertThrows(CloudFailure::class.java) { session.restore(file) }
        assertEquals("controls.boardCloud.transferLimit", e.key)
        assertEquals(2, cloud.events.size)
        assertClean()
    }

    @Test fun tokenStaysAtSchoolAndSwappedTicketsOrRedirectsCannotWriteLibraryFiles() {
        login()
        val item = session.list().single()
        cloud.ticketData = cloud.metadata(cloud.file).put("name", "swapped.icink")
        fails("integrityFailed") { session.restore(item) }
        cloud.ticketData = null
        cloud.download = "http://objects.example.invalid/file"
        fails("unsafeUrl") { session.restore(item) }
        cloud.download = "https://objects.example.invalid/file"
        cloud.failPath = "/file"
        cloud.failCode = 302
        fails("requestFailed") { session.restore(item) }
        assertTrue(store.list(false).isEmpty())
        assertClean()
    }

    @Test fun declaredLengthActualLengthDigestAndBoardModelAreAllRequiredBeforeWritingACopy() {
        login()
        val item = session.list().single()
        val original = cloud.file
        cloud.declared = 999
        fails("sizeMismatch") { session.restore(item) }
        cloud.declared = -1
        cloud.file = original + 0.toByte()
        fails("sizeMismatch") { session.restore(item) }
        cloud.file = original.copyOf(original.size - 1)
        fails("sizeMismatch") { session.restore(item) }
        cloud.file = ByteArray(original.size)
        fails("integrityFailed") { session.restore(item) }
        cloud.file = """{"Format":"inkcanvas-board","Version":999,"Pages":[{}]}""".toByteArray()
        cloud.data = cloud.metadata(cloud.file)
        assertThrows(IllegalArgumentException::class.java) { session.restore(session.list().single()) }
        assertTrue(store.list(false).isEmpty())
        assertClean()
    }

    @Test fun cancellingDuringPutPreventsCommitAndClearsPrivateTemporaryFile() {
        login()
        cloud.before = { if (it.requestMethod == "PUT") session.close() }
        assertThrows(InterruptedIOException::class.java) { session.upload("board", snapshot()) }
        assertFalse(session.signedIn)
        assertTrue(cloud.events.none { it.url.path.endsWith("/commit") })
        assertClean()
    }

    @Test fun oversizedAndDeeplyNestedResponsesDoNotReachTheBoardParser() {
        for (input in listOf(" ".repeat(1024 * 1024 + 1), "[".repeat(2000) + "]".repeat(2000))) {
            val http = CloudHttp { url -> CloudReplay(url) { input.toByteArray() } }
            assertThrows(CloudFailure::class.java) {
                http.api(cloudUrl(cloud.endpoint), false, null, null)
            }
        }
    }
}
