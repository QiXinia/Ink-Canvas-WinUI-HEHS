package hehs.inkcanvas.qiqi.plugins

import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.StrokeJson
import org.json.JSONArray
import org.json.JSONObject
import java.io.InputStream
import kotlin.math.floor

/** The only portable action is adding a bounded set of .icink rendering fields. */
internal object InkCastAction {
    const val MAX_BYTES = 1024 * 1024
    private const val ACTION = "ink.insert"
    private val rootFields = setOf("Version", "Action", "Strokes")
    private val strokeFields = setOf("Color", "Width", "Highlighter", "HighlighterAlpha", "Taper", "Nib",
        "NibRotation", "Shape", "InkWash", "InkWashSeed", "Points")
    private val brushFields = setOf("Dryness", "Angle", "Flatness")
    private val numeral = Regex("-?(?:0|[1-9][0-9]*)(?:\\.[0-9]+)?(?:[eE][+-]?[0-9]+)?")

    fun read(input: InputStream): List<Stroke> {
        val bytes = java.io.ByteArrayOutputStream()
        val buffer = ByteArray(8192)
        while (true) {
            val n = input.read(buffer)
            if (n < 0) break
            require(n > 0 && bytes.size() + n <= MAX_BYTES)
            bytes.write(buffer, 0, n)
        }
        return decode(bytes.toByteArray())
    }

    fun decode(bytes: ByteArray): List<Stroke> {
        require(bytes.size in 1..MAX_BYTES)
        val text = bytes.toString(Charsets.UTF_8).trim(' ', '\n', '\t', '\r')
        checkTokens(text)
        val obj = JSONObject(text)
        validate(obj)
        val array = obj.getJSONArray("Strokes")
        return List(array.length()) { index -> StrokeJson.read(array.getJSONObject(index)) }
    }

    fun encode(strokes: List<Stroke>): ByteArray {
        require(strokes.size in 1..256)
        val array = JSONArray()
        var count = 0
        for (stroke in strokes) {
            count += stroke.samples.size
            require(stroke.samples.size in 1..4096 && count <= 16384)
            array.put(StrokeJson.write(stroke, portable = true))
        }
        val obj = JSONObject().put("Version", 1).put("Action", ACTION).put("Strokes", array)
        validate(obj)
        return obj.toString().toByteArray(Charsets.UTF_8).also { require(it.size <= MAX_BYTES) }
    }

    // Android's JSONTokener accepts comments, bare keys, duplicate fields and trailing data.
    // Restrict strings to literal field names and the single action name before decoding.
    private fun checkTokens(text: String) {
        require(text.startsWith('{') && text.endsWith('}'))
        val keys = mutableListOf<MutableSet<String>>()
        var depth = 0
        var i = 0
        while (i < text.length) {
            when (val c = text[i]) {
                '{', '[' -> {
                    require(++depth <= 6)
                    if (c == '{') keys.add(mutableSetOf())
                }
                '}', ']' -> {
                    require(--depth >= 0 && (depth != 0 || i == text.lastIndex))
                    if (c == '}') {
                        require(keys.isNotEmpty())
                        keys.removeAt(keys.lastIndex)
                    }
                }
                '"' -> {
                    val end = text.indexOf('"', i + 1)
                    require(end > i && keys.isNotEmpty())
                    val key = text.substring(i + 1, end)
                    require(key.all { it in 'a'..'z' || it in 'A'..'Z' || it == '.' } && keys.last().add(key))
                    i = end
                }
                't', 'f' -> {
                    val word = if (c == 't') "true" else "false"
                    require(text.startsWith(word, i))
                    i += word.length - 1
                }
                in '0'..'9', '-' -> {
                    val number = numeral.matchAt(text, i) ?: throw IllegalArgumentException()
                    i = number.range.last
                }
                ' ', '\r', '\t', '\n', ',', ':' -> Unit
                else -> throw IllegalArgumentException()
            }
            i++
        }
        require(depth == 0 && keys.isEmpty())
    }

    private fun JSONObject.only(allowed: Set<String>) = require(keys().asSequence().all(allowed::contains))

    private fun number(value: Any?, lo: Double, hi: Double, integer: Boolean = false) {
        require(value is Number)
        val n = value.toDouble()
        require(n in lo..hi && (!integer || floor(n) == n))
    }

    private fun JSONObject.intIfPresent(key: String, lo: Int, hi: Int) {
        if (has(key)) number(get(key), lo.toDouble(), hi.toDouble(), true)
    }

    private fun validate(root: JSONObject) {
        root.only(rootFields)
        number(root.get("Version"), 1.0, 1.0, true)
        require(root.get("Action") == ACTION)
        val strokes = root.getJSONArray("Strokes")
        require(strokes.length() in 1..256)
        var count = 0
        for (i in 0 until strokes.length()) {
            val s = strokes.getJSONObject(i)
            s.only(strokeFields)
            number(s.get("Color"), 0.0, 4294967295.0, true)
            number(s.get("Width"), .5, 120.0)
            s.intIfPresent("HighlighterAlpha", 0, 255)
            s.intIfPresent("Taper", 0, 7)
            s.intIfPresent("Nib", 0, 1)
            s.intIfPresent("InkWashSeed", Int.MIN_VALUE, Int.MAX_VALUE)
            if (s.has("NibRotation")) number(s.get("NibRotation"), -10000.0, 10000.0)
            if (s.has("Highlighter")) require(s.get("Highlighter") is Boolean)
            if (s.has("Shape")) require(s.get("Shape") is Boolean)
            if (s.has("InkWash")) {
                val wash = s.getJSONObject("InkWash")
                wash.only(brushFields)
                number(wash.get("Dryness"), 0.0, 1.0)
                number(wash.get("Angle"), -180.0, 180.0)
                number(wash.get("Flatness"), 0.0, .9)
            }
            val rows = s.getJSONArray("Points")
            count += rows.length()
            require(rows.length() in 1..4096 && count <= 16384)
            for (j in 0 until rows.length()) {
                val p = rows.getJSONArray(j)
                require(p.length() == 5 || p.length() == 8)
                number(p.get(0), -100000.0, 100000.0)
                number(p.get(1), -100000.0, 100000.0)
                number(p.get(2), 0.0, 1.0)
                number(p.get(3), 0.0, 512.0)
                number(p.get(4), 0.0, 86400000.0)
                if (p.length() == 8) {
                    number(p.get(5), -90.0, 90.0)
                    number(p.get(6), -90.0, 90.0)
                    number(p.get(7), 0.0, 1.0, true)
                }
            }
        }
    }
}
