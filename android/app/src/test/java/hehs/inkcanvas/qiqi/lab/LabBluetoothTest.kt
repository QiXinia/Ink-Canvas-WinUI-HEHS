package hehs.inkcanvas.qiqi.lab

import android.os.Looper
import java.io.File
import java.time.Duration
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class LabBluetoothTest {
    @Test fun standardEnvironmentMetricsMatchSharedVectors() {
        val file = generateSequence(File(".").absoluteFile) { it.parentFile }
            .map { File(it, "shared/physics/ble-environment.json") }.first(File::isFile)
        val fixture = JSONObject(file.readText())
        assertEquals("0000${fixture.getString("service")}-0000-1000-8000-00805f9b34fb", LAB_ENVIRONMENT_SERVICE.toString())
        assertEquals(1, fixture.getInt("rate"))
        val metrics = fixture.getJSONArray("metrics")
        for (i in 0 until metrics.length()) {
            val entry = metrics.getJSONObject(i)
            val metric = checkNotNull(LabBluetoothMetric.fromKey(entry.getString("id")))
            assertEquals("0000${entry.getString("characteristic")}-0000-1000-8000-00805f9b34fb", metric.characteristic.toString())
            val samples = entry.getJSONArray("samples")
            for (index in 0 until samples.length()) {
                val sample = samples.getJSONObject(index)
                val hex = sample.getString("hex")
                val bytes = hex.chunked(2).map { it.toInt(16).toByte() }.toByteArray()
                val actual = metric.read(bytes)
                if (sample.isNull("value")) assertNull("${metric.key}:$hex", actual)
                else assertEquals("${metric.key}:$hex", sample.getDouble("value"), checkNotNull(actual), 1e-10)
            }
        }
    }

    @Test fun onlyOneKnownMetricCanStartWithoutAnAddressOrCustomUuid() {
        val legal = """{"type":"start","run":7,"sources":["bluetooth"],"rate":1,"bleMetric":"humidity"}"""
        assertEquals(LabBluetoothRequest(7, LabBluetoothMetric.HUMIDITY), LabBridgeProtocol.request(legal)?.bluetooth)
        for (invalid in listOf(
            legal.replace("humidity", "random"),
            legal.replace("\"rate\":1", "\"rate\":2"),
            legal.replace("\"run\":7", "\"run\":0"),
            legal.replace("\"rate\":1", "\"rate\":\"1\""),
            legal.replace("\"bluetooth\"", "\"bluetooth\",\"temperature\""),
            legal.replace("\"bluetooth\"", "\"temperature\""),
            legal.replace("start", "stop"),
            legal.replace(",\"bleMetric\":\"humidity\"", ""),
            legal.replace("}", ",\"address\":\"00:01:02:03:04:05\"}"),
            legal.replace("}", ",\"uuid\":\"0000180f-0000-1000-8000-00805f9b34fb\"}"),
        )) assertNull(invalid, LabBridgeProtocol.request(invalid))
        val normal = """{"type":"start","run":2,"sources":["temperature"],"rate":10}"""
        assertNotNull(LabBridgeProtocol.request(normal))
    }

    @Test fun readsOneOutstandingSamplePerSecondAndSerializesOnlyPhysicalValues() {
        val fixture = Fixture()
        val device = FakeDevice()
        fixture.capture.start(fixture.request, device)
        val link = device.links.single()
        link.events.connected()
        assertEquals(1, link.discoveries)
        link.events.discovered()
        assertEquals(LabBluetoothMetric.TEMPERATURE, link.metric)
        assertEquals(1, link.reads)
        assertTrue(fixture.capture.running)
        link.events.value(byteArrayOf(0xCA.toByte(), 0x08))
        link.events.value(byteArrayOf(0xCA.toByte(), 0x08))
        assertEquals(1, fixture.samples.size)
        val event = fixture.samples.single()
        assertEquals(setOf("type", "source", "run", "bleMetric", "rows"), event.keys().asSequence().toSet())
        assertEquals("bluetooth", event.getString("source"))
        assertEquals("temperature", event.getString("bleMetric"))
        assertEquals(9, event.getInt("run"))
        assertEquals(22.5, event.getJSONArray("rows").getJSONArray(0).getDouble(1), 0.0)
        advance(999)
        assertEquals(1, link.reads)
        advance(1)
        assertEquals(2, link.reads)
        fixture.capture.stop(8)
        assertTrue(fixture.capture.running)
        fixture.capture.stop(9)
        assertEquals(1, link.closes)
        assertEquals(listOf(fixture.request to false), fixture.finished)
        assertEquals("""{"type":"stopped","run":9,"source":"bluetooth"}""", fixture.request.stopped().toString())
        advance(20_000)
        assertEquals(2, link.reads)
    }

    @Test fun cancellationAndRevocationRejectLateCallbacksFromOldSessions() {
        val fixture = Fixture()
        val device = FakeDevice()
        fixture.permitted = false
        fixture.capture.start(fixture.request, device)
        assertTrue(device.links.isEmpty())
        assertEquals(listOf(fixture.request to true), fixture.finished)
        fixture.permitted = true
        fixture.capture.start(fixture.request, device)
        val pending = device.links.single()
        fixture.capture.stop()
        pending.events.connected()
        pending.events.discovered()
        pending.events.value(byteArrayOf(0, 0))
        assertEquals(1, pending.closes)
        assertEquals(0, pending.discoveries)
        assertTrue(fixture.samples.isEmpty())

        val replacement = LabBluetoothRequest(10, LabBluetoothMetric.PRESSURE)
        fixture.capture.start(replacement, device)
        val active = device.links.last()
        pending.events.disconnected()
        assertTrue(fixture.capture.running)
        active.events.connected()
        active.events.discovered()
        fixture.permitted = false
        active.events.value(byteArrayOf(2, 0x76, 0x0F, 0))
        assertFalse(fixture.capture.running)
        assertEquals(1, active.closes)
        assertTrue(fixture.samples.isEmpty())
        assertEquals(replacement to true, fixture.finished.last())
        fixture.capture.close()
        active.events.disconnected()
        assertEquals(3, fixture.finished.size)
    }

    @Test fun connectionDiscoveryReadAndInvalidPacketsAllFinishWithoutAnotherOperation() {
        val fixture = Fixture()
        val device = FakeDevice()
        fixture.capture.start(fixture.request, device)
        val timedOut = device.links.single()
        advance(12_000)
        assertEquals(1, timedOut.closes)
        assertFalse(fixture.capture.running)

        fixture.capture.start(fixture.request, device)
        val discovering = device.links.last()
        discovering.events.connected()
        advance(8_000)
        assertEquals(1, discovering.closes)
        assertEquals(0, discovering.reads)

        fixture.capture.start(fixture.request, device)
        val unavailable = device.links.last().apply { supported = false }
        unavailable.events.connected()
        unavailable.events.discovered()
        assertEquals(1, unavailable.closes)
        assertEquals(0, unavailable.reads)

        fixture.capture.start(fixture.request, device)
        val noReading = device.links.last()
        noReading.events.connected()
        noReading.events.discovered()
        advance(4_000)
        assertEquals(1, noReading.closes)
        assertEquals(1, noReading.reads)

        fixture.capture.start(fixture.request, device)
        val invalid = device.links.last()
        invalid.events.connected()
        invalid.events.discovered()
        repeat(4) { index ->
            invalid.events.value(byteArrayOf(0, 0x80.toByte()))
            if (index < 3) advance(1_000)
        }
        assertEquals(1, invalid.closes)
        assertEquals(4, invalid.reads)
        assertFalse(fixture.capture.running)
        assertTrue(fixture.samples.isEmpty())
        assertEquals(5, fixture.finished.count { it.second })
    }

    private fun advance(ms: Long) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(ms))

    private class Fixture {
        var permitted = true
        val samples = ArrayList<JSONObject>()
        val finished = ArrayList<Pair<LabBluetoothRequest, Boolean>>()
        val request = LabBluetoothRequest(9, LabBluetoothMetric.TEMPERATURE)
        val capture = LabBluetoothCapture({ permitted }, { samples += it }, { run, failed -> finished += run to failed })
    }

    private class FakeDevice : LabBluetoothDevice {
        override val label = null
        val links = ArrayList<FakeLink>()
        override fun connect(events: LabBluetoothLink.Events): LabBluetoothLink = FakeLink(events).also(links::add)
    }

    private class FakeLink(val events: LabBluetoothLink.Events) : LabBluetoothLink {
        var supported = true
        var discoveries = 0
        var reads = 0
        var closes = 0
        var metric: LabBluetoothMetric? = null
        override fun discover(): Boolean { discoveries++; return true }
        override fun select(metric: LabBluetoothMetric): Boolean { this.metric = metric; return supported }
        override fun read(): Boolean { reads++; return true }
        override fun close() { closes++ }
    }
}
