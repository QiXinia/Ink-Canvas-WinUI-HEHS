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
    @Test fun protocolAcceptsExactlyTheHardwareBackedSensorNames() {
        assertEquals(labSensorTypes.keys, LabBridgeProtocol.sensorSources)
    }

    @Test fun perSensorRatesKeepSourceOrderAndRegisterSharedHardwareOnce() {
        val raw = """{"type":"start","run":1,"rate":200,"sources":["gyro","rotation","acceleration","orientation"],"sourceRates":[20,5,200,40]}"""
        val start = checkNotNull(LabBridgeProtocol.request(raw))
        val rates = mapOf("gyro" to 20, "rotation" to 5, "acceleration" to 200, "orientation" to 40)
        assertEquals(rates, start.sourceRates)
        val periods = labSensorPeriods(rates.keys.reversed().toSet(), 200, start.sourceRates)
        assertEquals(3, periods.size)
        assertEquals(50_000, periods.getValue(labSensorTypes.getValue("gyro")))
        assertEquals(5_000, periods.getValue(labSensorTypes.getValue("acceleration")))
        assertEquals(25_000, periods.getValue(labSensorTypes.getValue("rotation")))
        val legacy = checkNotNull(LabBridgeProtocol.request("""{"type":"start","run":2,"rate":20,"sources":["gyro","acceleration"]}"""))
        assertEquals(emptyMap<String, Int>(), legacy.sourceRates)
        assertEquals(listOf(50_000, 50_000), labSensorPeriods(setOf("gyro","acceleration"), 20, legacy.sourceRates).values.toList())
    }

    @Test fun rejectInvalidRateOverridesBeforeAnyCaptureOrConsent() {
        for (values in listOf("null","10","{}","[]","[10]","[10,20,30]","[null,20]","[true,20]","[0,20]",
            "[1.5,20]","[-1,20]","[1,19]","[1,21]","[1,201]","[\"10\",20]")) {
            assertNull(values, LabBridgeProtocol.request("""{"type":"start","run":1,"rate":20,"sources":["gyro","light"],"sourceRates":$values}"""))
        }
        for (name in listOf("audio","camera","depth","spectroscopy","location","bluetooth","unknown")) {
            assertNull(name, LabBridgeProtocol.request("""{"type":"start","run":1,"rate":1,"sources":["$name"],"sourceRates":[1]}"""))
        }
        assertNull(LabBridgeProtocol.request("""{"type":"start","run":1,"rate":201,"sources":["light"],"sourceRates":[201]}"""))
        assertNull(LabBridgeProtocol.request("""{"type":"stop","run":1,"sourceRates":[1]}"""))
    }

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
