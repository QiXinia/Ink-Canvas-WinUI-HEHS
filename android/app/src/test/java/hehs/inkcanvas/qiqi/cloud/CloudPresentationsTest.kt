package hehs.inkcanvas.qiqi.cloud

import hehs.inkcanvas.qiqi.LocalBoardStore
import hehs.inkcanvas.qiqi.lab.LabBridgeProtocol
import java.io.File
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class CloudPresentationsTest {
    @get:Rule val files = TemporaryFolder()
    private val id = "0123456789abcdef".repeat(2)
    private val shared by lazy {
        val name = "shared/presentation/v1.json"
        JSONObject(listOf(File(name), File("../../$name")).first(File::isFile).readText()).getJSONObject("example")
    }

    private fun entry(kind: String = "lab", id: String = this.id) = JSONObject().put("id", id)
        .put("kind", kind).put("title", shared.getString("title")).put("revision", 0)

    @Test fun sameAccountRequestsTransferOnlyTheBoundedLabFrameAndCanStopIt() {
        val events = mutableListOf<CloudReplay>()
        val store = LocalBoardStore(files.newFolder("boards"))
        var current: JSONObject? = null
        var stopped = false
        CloudSession(files.newFolder("cache"), store, CloudHttp { url ->
            CloudReplay(url) { request ->
                val route = url.path.removePrefix("/sync/v1/")
                val result = when (route) {
                    "auth/login" -> JSONObject().put("access_token", "fixture-bearer")
                    "presentations" -> if (request.requestMethod == "GET")
                        JSONObject().put("items", JSONArray().put(entry()).put(entry("screen", "ab".repeat(16))))
                    else {
                        assertEquals("lab", request.sentJson.getString("kind"))
                        entry()
                    }
                    "presentations/$id/frame" -> {
                        val revision = current?.getInt("seq") ?: 0
                        if (request.requestMethod == "POST") {
                            assertTrue(request.sentJson.getInt("seq") > revision)
                            current = request.sentJson.getJSONObject("data")
                            assertEquals(request.sentJson.getInt("seq"), current?.getInt("seq"))
                            JSONObject().put("revision", current?.getInt("seq"))
                        } else {
                            if (stopped) request.status = 404
                            val after = url.query.removePrefix("after=").toInt()
                            JSONObject().put("revision", revision).put("data", current?.takeIf { revision > after } ?: JSONObject.NULL)
                        }
                    }
                    "presentations/$id/stop" -> {
                        if (stopped) request.status = 404
                        assertEquals("{}", request.sentJson.toString())
                        stopped = true
                        JSONObject().put("stopped", true)
                    }
                    else -> error("Unexpected fixture request")
                }
                result.toString().toByteArray()
            }.also(events::add)
        }).use { session ->
            session.login("https://school.example.invalid/sync", "teacher@example.invalid", "fixture-password")
            val api = session.presentations
            val live = api.createLab(shared.getString("title"))
            assertEquals(listOf(live), api.listLab())
            assertEquals(CloudLabRevision(0, null), api.watchLab(live, 0))
            for (seq in 1..3) {
                val chart = JSONObject(shared.toString()).put("seq", seq).put("running", seq != 2)
                api.publishLab(live, requireNotNull(LabBridgeProtocol.frame(chart)))
                val latest = api.watchLab(live, seq - 1)
                assertEquals(seq, latest.revision)
                assertEquals(chart.toString(), latest.frame!!.json.toString())
                assertEquals(CloudLabRevision(seq, null), api.watchLab(live, seq))
            }
            api.stop(live)
            api.stop(live)
            assertEquals(404, assertThrows(CloudFailure::class.java) { api.watchLab(live, 3) }.status)
        }
        assertTrue(events.all { it.closed && it.url.protocol == "https" && !it.instanceFollowRedirects })
        assertTrue(events.drop(1).all { it.getRequestProperty("Authorization") == "Bearer fixture-bearer" && it.readTimeout == 5000 })
        assertTrue(store.list(false).isEmpty())
    }

    @Test fun malformedIdsPendingRepliesAndRevisionsNeverBecomeLabFrames() {
        val selected = CloudPresentation(id, "lab", shared.getString("title"), 0)
        val malformed = listOf(
            JSONObject().put("revision", "1").put("data", shared),
            JSONObject().put("revision", 2).put("data", shared),
            JSONObject().put("revision", 2).put("data", JSONObject.NULL),
            JSONObject().put("revision", 1).put("data", shared),
            JSONObject().put("revision", 0),
        )
        for (reply in malformed) {
            val api = CloudPresentations { _, _ -> reply }
            assertThrows(CloudFailure::class.java) { api.watchLab(selected, 1) }
        }
        val ids = CloudPresentations { _, _ -> JSONObject().put("items", JSONArray().put(entry(id = "../../token"))) }
        assertThrows(CloudFailure::class.java) { ids.listLab() }
        val invalid = CloudPresentations { _, _ -> error("Invalid IDs must never produce a request") }
        assertThrows(CloudFailure::class.java) { invalid.stop(selected.copy(id = "../../token")) }
    }
}
