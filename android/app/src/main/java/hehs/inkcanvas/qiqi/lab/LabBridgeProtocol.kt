package hehs.inkcanvas.qiqi.lab

import kotlin.math.abs
import org.json.JSONArray
import org.json.JSONObject
import org.json.JSONTokener

internal data class LabSeries(val json: JSONObject, val sampleCount: Int)

internal data class LabChart(val frame: LabSeries, val dataset: LabSeries? = null) {
    fun metadata(): String = if (dataset == null) LabBridgeProtocol.FRAME_PREFIX + frame.json.toString()
    else LabBridgeProtocol.DATASET_PREFIX + JSONObject().put("frame", frame.json).put("dataset", dataset.json).toString()
}

internal data class LabRequest(
    val type: String, val json: JSONObject, val run: Int? = null, val chart: LabChart? = null,
    val bluetooth: LabBluetoothRequest? = null,
    val sourceRates: Map<String, Int> = emptyMap(),
)

/** The local document metadata and WebView bridge use the same bounded chart schema. */
internal object LabBridgeProtocol {
    const val FRAME_PREFIX = "inkcanvas.physics.v1:"
    const val DATASET_PREFIX = "inkcanvas.physics.v2:"
    const val FRAME_BYTES = 64 * 1024
    const val DATASET_BYTES = 4 * 1024 * 1024
    const val PNG_BYTES = 2 * 1024 * 1024
    const val EXPORT_BYTES = 8 * 1024 * 1024
    private const val MESSAGE_BYTES = 12 * 1024 * 1024
    private val frameFields = setOf("v", "seq", "title", "running", "xName", "xUnit", "x", "channels")
    private val channelFields = setOf("name", "unit", "values")
    private val requests = setOf("ready", "start", "stop", "tone", "insert", "export", "import", "share", "frame", "close", "external")
    private val sourceName = Regex("[a-z]{1,32}")
    // The document interoperability probe runs this decoder on a plain JVM without Android hardware classes.
    val sensorSources = setOf(
        "acceleration", "linear", "gravity", "gyro", "magnetic", "rotation", "orientation",
        "light", "proximity", "pressure", "temperature", "humidity", "steps",
    )
    private val chartId = Regex("lab-[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}")

    fun looksLikeChart(metadata: String?) = metadata != null &&
        (metadata.startsWith(FRAME_PREFIX) || metadata.startsWith(DATASET_PREFIX))

    fun importedId(id: String, metadata: String?): String? = id.takeIf {
        metadata != null && chartId.matches(id) && decodeMetadata(metadata) != null
    }

    fun decodeMetadata(metadata: String): LabChart? {
        return when {
            metadata.startsWith(FRAME_PREFIX) -> {
                val raw = metadata.removePrefix(FRAME_PREFIX)
                if (!fits(raw, FRAME_BYTES)) return null
                frame(parse(raw))?.let(::LabChart)
            }
            metadata.startsWith(DATASET_PREFIX) -> {
                val raw = metadata.removePrefix(DATASET_PREFIX)
                if (!fits(raw, DATASET_BYTES + FRAME_BYTES + 24)) return null
                val pair = parse(raw)?.takeIf { it.fields() == setOf("frame", "dataset") } ?: return null
                chart(pair, true)
            }
            else -> null
        }
    }

    fun request(raw: String): LabRequest? {
        if (!fits(raw, MESSAGE_BYTES)) return null
        val json = parse(raw) ?: return null
        val type = json.opt("type") as? String ?: return null
        if (type !in requests || json.has("dataset") && type != "insert") return null
        if (type != "start" && (json.has("bleMetric") || json.has("sourceRates"))) return null
        val run = if (type in setOf("start", "stop", "tone")) json.positiveInt("run") ?: return null else null
        val chart = when (type) {
            "insert", "frame" -> chart(json, json.has("dataset")) ?: return null
            "share" -> {
                val enabled = json.opt("enabled") as? Boolean ?: return null
                if (enabled) {
                    if (json.opt("target") !in setOf("lab", "cloud")) return null
                    chart(json, false) ?: return null
                } else null
            }
            else -> null
        }
        var bluetooth: LabBluetoothRequest? = null
        var sourceRates = emptyMap<String, Int>()
        when (type) {
            "start" -> {
                val sources = json.optJSONArray("sources") ?: return null
                val rate = json.positiveInt("rate") ?: return null
                if (rate > 48_000 || sources.length() !in 1..6) return null
                val names = (0 until sources.length()).map { sources.opt(it) as? String ?: return null }
                if (names.toSet().size != names.size || names.any { !sourceName.matches(it) }) return null
                if (json.has("sourceRates")) {
                    val values = json.optJSONArray("sourceRates") ?: return null
                    if (names.size != values.length() || names.any { it !in sensorSources }) return null
                    val rates = names.indices.map { index ->
                        val hz = (values.opt(index) as? Number)?.toDouble() ?: return null
                        if (hz !in 1.0..200.0 || hz != hz.toInt().toDouble()) return null
                        hz.toInt()
                    }
                    if (rates.maxOrNull() != rate) return null
                    sourceRates = names.zip(rates).toMap()
                }
                if (LAB_BLUETOOTH_SOURCE in names) {
                    if (names.size != 1 || rate != 1 ||
                        json.fields() != setOf("type", "run", "sources", "rate", "bleMetric")) return null
                    val metric = LabBluetoothMetric.fromKey(json.opt("bleMetric")) ?: return null
                    bluetooth = LabBluetoothRequest(checkNotNull(run), metric)
                } else if (json.has("bleMetric")) return null
            }
            "insert" -> {
                val png = json.opt("png") as? String ?: return null
                if (!png.startsWith("iVBORw0KGgo") || base64Bytes(png, PNG_BYTES) < 1) return null
            }
            "external" -> if (json.opt("action") != "connect") return null
        }
        return LabRequest(type, json, run, chart, bluetooth, sourceRates)
    }

    fun frame(json: JSONObject?): LabSeries? = series(json, 256, FRAME_BYTES)

    private fun chart(json: JSONObject, withDataset: Boolean): LabChart? {
        val frame = frame(json.optJSONObject("frame")) ?: return null
        val dataset = if (withDataset) series(json.optJSONObject("dataset"), 65_536, DATASET_BYTES) ?: return null else null
        return LabChart(frame, dataset)
    }

    private fun series(json: JSONObject?, pointLimit: Int, byteLimit: Int): LabSeries? {
        if (json == null || json.fields() != frameFields || json.positiveInt("v") != 1 || json.positiveInt("seq") == null ||
            json.opt("running") !is Boolean || !label(json.opt("title"), 1, 80) || !label(json.opt("xName"), 1, 32) ||
            !label(json.opt("xUnit"), 0, 16)) return null
        val x = json.optJSONArray("x") ?: return null
        val size = x.length()
        if (size !in 1..pointLimit || !numericSeries(x, size)) return null
        val channels = json.optJSONArray("channels") ?: return null
        if (channels.length() !in 1..6) return null
        for (i in 0 until channels.length()) {
            val channel = channels.optJSONObject(i) ?: return null
            if (channel.fields() != channelFields || !label(channel.opt("name"), 1, 32) ||
                !label(channel.opt("unit"), 0, 16) || !numericSeries(channel.optJSONArray("values"), size)) return null
        }
        return LabSeries(json, size).takeIf { fits(json.toString(), byteLimit) }
    }

    private fun numericSeries(values: JSONArray?, count: Int): Boolean {
        if (values == null || values.length() != count) return false
        return (0 until count).all { index ->
            val value = (values.opt(index) as? Number)?.toDouble() ?: return@all false
            value.isFinite() && abs(value) <= 1e12
        }
    }

    private fun label(value: Any?, min: Int, max: Int): Boolean {
        if (value !is String || value.length > max * 2 || min > 0 && value.isBlank()) return false
        val n = value.codePointCount(0, value.length)
        return n in min..max && value.none { it in '\u0000'..'\u001f' || it in '\u007f'..'\u009f' ||
            it in '\u202a'..'\u202e' || it in '\u2066'..'\u2069' }
    }

    fun base64Bytes(raw: String, limit: Int): Int {
        if (raw.isEmpty() || raw.length % 4 != 0 || raw.length.toLong() > ((limit.toLong() + 2) / 3) * 4) return -1
        val firstPad = raw.indexOf('=')
        val end = if (firstPad < 0) raw.length else firstPad
        val padding = raw.length - end
        if (padding > 2 || (end until raw.length).any { raw[it] != '=' } || (0 until end).any { i ->
                val c = raw[i]
                c !in 'a'..'z' && c !in 'A'..'Z' && c !in '0'..'9' && c != '+' && c != '/'
            }) return -1
        return (raw.length / 4 * 3 - padding).takeIf { it <= limit } ?: -1
    }

    fun fits(raw: String, limit: Int) = raw.length <= limit && raw.toByteArray(Charsets.UTF_8).size <= limit

    private fun parse(raw: String): JSONObject? = runCatching {
        var nesting = 0
        var quoted = false
        var escaped = false
        for (c in raw) {
            if (escaped) escaped = false
            else if (quoted && c == '\\') escaped = true
            else if (c == '"') quoted = !quoted
            else if (!quoted) when (c) {
                '{', '[' -> if (++nesting > 16) return null
                '}', ']' -> if (--nesting < 0) return null
                '/', '\'', '#', '\u0000' -> return null
            }
        }
        if (quoted || nesting != 0) return null
        val parser = JSONTokener(raw)
        (parser.nextValue() as? JSONObject)?.takeIf { parser.nextClean() == '\u0000' }
    }.getOrNull()

    private fun JSONObject.fields() = keys().asSequence().toSet()

    private fun JSONObject.positiveInt(key: String): Int? {
        val n = (opt(key) as? Number)?.toDouble() ?: return null
        return n.toInt().takeIf { it.toDouble() == n && it > 0 }
    }
}
