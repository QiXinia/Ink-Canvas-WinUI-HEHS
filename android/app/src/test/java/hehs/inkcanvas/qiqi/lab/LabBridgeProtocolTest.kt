package hehs.inkcanvas.qiqi.lab

import hehs.inkcanvas.qiqi.board.BoardCodec
import hehs.inkcanvas.qiqi.board.BoardFile
import hehs.inkcanvas.qiqi.board.BoardObject
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.Deck
import hehs.inkcanvas.qiqi.board.ObjectKind
import hehs.inkcanvas.qiqi.board.projectRoot
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.File
import java.util.Base64
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test

class LabBridgeProtocolTest {
    private val cases = JSONObject(File(projectRoot(), "shared/physics/chart-fixtures.json").readText()).getJSONArray("cases")

    @Test fun sharedHarmonyChartFixturesValidateWithoutRoundingOrTruncation() {
        for (i in 0 until cases.length()) {
            val fixture = cases.getJSONObject(i)
            val chart = LabBridgeProtocol.decodeMetadata(fixture.getString("metadata"))
            assertEquals(fixture.getString("id"), fixture.getInt("samples"), chart?.let { it.dataset?.sampleCount ?: it.frame.sampleCount } ?: 0)
            if (chart != null) {
                val reopened = checkNotNull(LabBridgeProtocol.decodeMetadata(chart.metadata()))
                assertEquals(chart.frame.json.toString(), reopened.frame.json.toString())
                assertEquals(chart.dataset?.json?.toString(), reopened.dataset?.json?.toString())
            }
        }
    }

    @Test fun exportedBoardRetainsLabIdentityAndTheEntireLocalDataset() {
        val frame = checkNotNull(LabBridgeProtocol.decodeMetadata(cases.getJSONObject(0).getString("metadata"))).frame
        val full = JSONObject(frame.json.toString())
        val times = JSONArray()
        val values = JSONArray()
        repeat(801) { index -> times.put(index * .025); values.put(index * .1234567890123) }
        full.put("x", times)
        full.getJSONArray("channels").getJSONObject(0).put("values", values)
        val encoded = LabBridgeProtocol.DATASET_PREFIX + JSONObject().put("frame", frame.json).put("dataset", full).toString()
        val chart = checkNotNull(LabBridgeProtocol.decodeMetadata(encoded))
        val png = Base64.getDecoder().decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+XFTkAAAAASUVORK5CYII=")
        val objectId = "lab-3d14426c-d656-4edd-9c66-64257938634d"
        val asset = BoardObject(ObjectKind.IMAGE, Box(0f, 0f, 200f, 90f), data = png,
            metadata = chart.metadata(), id = objectId, contentType = "image/png")
        val archive = ByteArrayOutputStream()
        BoardCodec.write(BoardFile(Deck(listOf(BoardPage(elements = listOf(asset))))), archive)
        val restored = BoardCodec.read(ByteArrayInputStream(archive.toByteArray())).page.elements.single() as BoardObject
        assertEquals(objectId, restored.id)
        assertEquals(encoded, restored.metadata)
        assertArrayEquals(png, restored.data)
        assertEquals(801, LabBridgeProtocol.decodeMetadata(checkNotNull(restored.metadata))?.dataset?.sampleCount)
    }

    @Test fun presentationCannotCarryLocalDatasetAndLocalResourcesAreExact() {
        val chart = checkNotNull(LabBridgeProtocol.decodeMetadata(cases.getJSONObject(1).getString("metadata")))
        val share = JSONObject().put("type", "share").put("target", "lab").put("enabled", true).put("frame", chart.frame.json)
        assertNotNull(LabBridgeProtocol.request(share.toString()))
        assertNull(LabBridgeProtocol.request(share.put("dataset", chart.dataset?.json).toString()))
        assertNull(LabBridgeProtocol.request("{\"type\":\"ready\",\"extra\":" + "[".repeat(64) + "]".repeat(64) + "}"))
        assertNotNull(LabAssetPolicy.resource(LabAssetPolicy.ENTRY, "GET", true))
        assertNull(LabAssetPolicy.resource(LabAssetPolicy.ENTRY, "GET", false))
        val origin = LabAssetPolicy.ENTRY.substringBeforeLast('/')
        for (name in listOf("analysis.js", "format.js", "lab.css")) {
            assertNotNull(LabAssetPolicy.resource("$origin/$name", "GET", false))
            assertNull(LabAssetPolicy.resource("$origin/$name", "GET", true))
        }
        for (url in listOf("$origin/lab.js?x=1", "$origin/../index.html", "file:///android_asset/physics/lab.js",
            "https://example.test/lab.js", "$origin/%6cab.js")) assertNull(LabAssetPolicy.resource(url, "GET", false))
    }
}
