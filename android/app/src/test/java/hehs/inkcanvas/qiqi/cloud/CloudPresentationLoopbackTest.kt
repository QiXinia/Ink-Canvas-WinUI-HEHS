package hehs.inkcanvas.qiqi.cloud

import hehs.inkcanvas.qiqi.LocalBoardStore
import hehs.inkcanvas.qiqi.lab.LabBridgeProtocol
import java.io.File
import java.net.Proxy
import java.security.KeyStore
import java.security.cert.CertificateFactory
import javax.net.ssl.HttpsURLConnection
import javax.net.ssl.SSLContext
import javax.net.ssl.TrustManagerFactory
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Assume.assumeNotNull
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

/** Run with the temporary connection file from tools/run-cloud-presentation-smoke.py --serve. */
class CloudPresentationLoopbackTest {
    @get:Rule val files = TemporaryFolder()

    @Test fun nativeAndroidHttpPublishesAndReceivesThroughTheProductionRelay() {
        val config = System.getenv("INKCANVAS_CLOUD_TEST_CONNECTION")?.let(::File)
        assumeNotNull(config)
        val fixture = JSONObject(requireNotNull(config).readText())
        val root = cloudUrl(fixture.getString("serviceUrl"), service = true)
        require(root.host == "127.0.0.1" && root.port > 0)
        val authority = File(fixture.getString("caFile"))
        require(authority.canonicalFile.parentFile == config.canonicalFile.parentFile)
        val certificate = authority.inputStream().use { CertificateFactory.getInstance("X.509").generateCertificate(it) }
        val store = KeyStore.getInstance(KeyStore.getDefaultType()).apply {
            load(null)
            setCertificateEntry("temporary-loopback", certificate)
        }
        val trust = TrustManagerFactory.getInstance(TrustManagerFactory.getDefaultAlgorithm()).apply { init(store) }
        val ssl = SSLContext.getInstance("TLS").apply { init(null, trust.trustManagers, null) }
        val session = {
            CloudSession(files.newFolder(), LocalBoardStore(files.newFolder()), CloudHttp { address ->
                require(address.protocol == "https" && address.host == root.host && address.port == root.port)
                (address.openConnection(Proxy.NO_PROXY) as HttpsURLConnection).apply { sslSocketFactory = ssl.socketFactory }
            })
        }
        val samplePath = "shared/presentation/v1.json"
        val example = JSONObject(listOf(File(samplePath), File("../../$samplePath")).first(File::isFile).readText())
            .getJSONObject("example")
        session().use { publishing -> session().use { receiving ->
            for (owner in listOf(publishing, receiving)) owner.login(root.toExternalForm(), fixture.getString("email"),
                fixture.getString("password"), realTime = true)
            val pub = publishing.presentations
            val sub = receiving.presentations
            val title = "Android synthetic chart"
            val created = pub.createLab(title)
            try {
                val selected = sub.listLab().single { it.id == created.id }
                assertEquals(title, selected.title)
                assertEquals(CloudLabRevision(0, null), sub.watchLab(selected, 0))
                for (seq in 1..3) {
                    val frame = JSONObject(example.toString()).put("title", title).put("seq", seq).put("running", seq != 2)
                    pub.publishLab(created, requireNotNull(LabBridgeProtocol.frame(frame)))
                    val latest = sub.watchLab(selected, seq - 1)
                    assertEquals(seq, latest.revision)
                    val received = latest.frame!!.json
                    assertEquals(frame.getBoolean("running"), received.getBoolean("running"))
                    assertSamples(frame.getJSONArray("x"), received.getJSONArray("x"))
                    val channels = frame.getJSONArray("channels")
                    val receivedChannels = received.getJSONArray("channels")
                    assertEquals(channels.length(), receivedChannels.length())
                    for (i in 0 until channels.length()) {
                        val expectedChannel = channels.getJSONObject(i)
                        val actualChannel = receivedChannels.getJSONObject(i)
                        assertEquals(expectedChannel.getString("name"), actualChannel.getString("name"))
                        assertEquals(expectedChannel.getString("unit"), actualChannel.getString("unit"))
                        assertSamples(expectedChannel.getJSONArray("values"), actualChannel.getJSONArray("values"))
                    }
                    assertEquals(CloudLabRevision(seq, null), sub.watchLab(selected, seq))
                }
            } finally { pub.stop(created) }
            assertEquals(404, assertThrows(CloudFailure::class.java) { sub.watchLab(created, 3) }.status)
            assertTrue(sub.listLab().none { it.id == created.id })
        } }
    }

    private fun assertSamples(expected: JSONArray, actual: JSONArray) {
        assertEquals(expected.length(), actual.length())
        for (i in 0 until expected.length()) assertEquals(expected.getDouble(i), actual.getDouble(i), 0.0)
    }
}
