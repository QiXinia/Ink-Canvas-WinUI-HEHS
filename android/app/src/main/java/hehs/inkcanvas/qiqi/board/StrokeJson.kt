package hehs.inkcanvas.qiqi.board

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

private val guidPattern = Regex("[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}")

internal fun JSONObject.guid() = optString("Id").takeIf(guidPattern::matches) ?: newId()
internal fun JSONObject.numeric(key: String, default: Float): Float =
    (opt(key) as? Number)?.toFloat()?.takeIf { it.isFinite() } ?: default
internal fun JSONObject.text(key: String, fallback: String = "") = opt(key) as? String ?: fallback
internal fun JSONObject.order(): Long? = (opt("LayerOrder") as? Number)?.toLong()
internal fun JSONArray.number(index: Int, fallback: Float = 0f): Float =
    (opt(index) as? Number)?.toFloat()?.takeIf { it.isFinite() } ?: fallback
internal fun JSONArray.affine(offset: Int = 0): Affine? {
    if (length() != 6 + offset) return null
    if ((offset until length()).any { !number(it, Float.NaN).isFinite() }) return null
    return Affine(number(offset), number(offset + 1), number(offset + 2), number(offset + 3),
        number(offset + 4), number(offset + 5)).takeIf(Affine::valid)
}
internal fun Affine.array(target: JSONArray = JSONArray()): JSONArray =
    target.put(a).put(b).put(c).put(d).put(x).put(y)

/** Windows geometry stores its controls in local coordinates and composes the world matrix. */
internal fun ShapeSource.transformed(by: Affine): ShapeSource {
    if (provider != "inkcanvas.shape" || by == Affine.IDENTITY || definition.length > 16_000) return this
    val geometry = try { JSONObject(definition) } catch (_: JSONException) { return this }
    val kind = geometry.opt("Kind") as? Number ?: return this
    if (kind.toInt() < 0 || kind.toDouble() != kind.toInt().toDouble()) return this
    val mode = (geometry.opt("Construction") as? Number)?.toDouble() ?: if (geometry.has("Construction")) return this else 0.0
    // Construction 4 stores final contours. Its coordinate data is already in the points.
    if (mode !in 0.0..3.0 || mode != mode.toInt().toDouble()) return this
    val controls = geometry.optJSONArray("Parameters") ?: return this
    val minimum = if (mode == 1.0 || mode == 2.0) 6 else 4
    if (controls.length() < minimum || (0 until controls.length()).any { !controls.number(it, Float.NaN).isFinite() }) return this
    val matrix = if (geometry.has("Transform")) geometry.optJSONArray("Transform")?.affine() ?: return this
        else Affine.IDENTITY
    val composed = matrix.then(by)
    if (!composed.valid()) return this
    val updated = geometry.put("Transform", composed.array()).toString()
    return if (updated.length <= 16_000 && updated.toByteArray(Charsets.UTF_8).size <= 16_384) copy(definition = updated) else this
}

/** Shared stroke wire format for .icink pages, standalone ink and portable plugin templates. */
internal object StrokeJson {
    fun read(obj: JSONObject): Stroke {
        val rows = obj.getJSONArray("Points")
        require(rows.length() in 1..250_000) { "Invalid stroke point count" }
        val points = ArrayList<Sample>(rows.length())
        for (i in 0 until rows.length()) {
            val row = rows.getJSONArray(i)
            val xy = Vec(row.number(0, Float.NaN), row.number(1, Float.NaN))
            require(row.length() >= 4 && xy.valid()) { "Invalid stroke point" }
            val time = row.optLong(4, 0L)
            val fraction = (row.optDouble(4, time.toDouble()) - time).takeIf { it > -1 && it < 1 }?.toFloat() ?: 0f
            points.add(Sample(
                xy, row.number(2, .5f).coerceIn(0f, 1f), row.number(3).coerceIn(0f, 10_000f),
                time, row.number(5).coerceIn(-90f, 90f),
                row.number(6).coerceIn(-90f, 90f), row.number(7) > 0f, fraction
            ))
        }
        val style = InkStyle(
            color = obj.optLong("Color", 0xff000000L).toInt(),
            width = obj.numeric("Width", 3f).coerceIn(.01f, 10_000f),
            taper = InkTaper.entries.getOrNull(obj.optInt("Taper")) ?: InkTaper.NONE,
            highlighter = obj.optBoolean("Highlighter"),
            highlighterAlpha = obj.optInt("HighlighterAlpha", 96).coerceIn(0, 255),
            elliptical = obj.optInt("Nib") == 1,
            nibRotation = obj.numeric("NibRotation", 0f),
            wash = obj.optJSONObject("InkWash")?.let {
                InkWash(it.numeric("Dryness", .42f).coerceIn(0f, 1f),
                    it.numeric("Angle", 44f).coerceIn(-180f, 180f),
                    it.numeric("Flatness", .44f).coerceIn(0f, .9f))
            }, seed = obj.optInt("InkWashSeed"),
            writing = InkWritingOptions(
                StrokePathMode.entries.getOrNull(obj.optInt("PathMode")) ?: StrokePathMode.SIMPLE,
                PressureCurve.entries.getOrNull(obj.optInt("PressureCurve")) ?: PressureCurve.LINEAR,
                obj.optJSONObject("PressureCalibration")?.let {
                    PressureCalibration(it.numeric("Min", 0f), it.numeric("Max", 1f), it.numeric("Sensitivity", 1f)).normalized()
                } ?: PressureCalibration.DEFAULT,
            ),
        )
        val frame = obj.optJSONArray("ObjectFrame")?.let { data ->
            val rect = Box(data.number(0), data.number(1), data.number(2), data.number(3))
            data.affine(4)?.takeIf { rect.width > 0 && rect.height > 0 }?.let { ObjectFrame(rect, it) }
        }
        val source = obj.optJSONObject("ShapeSource")?.let { data ->
            val group = data.text("GroupId")
            val provider = data.text("Provider")
            val definition = data.text("Definition")
            if (group.isBlank() || provider.isBlank() || definition.length > 16_000) return@let null
            val lengths = data.optJSONArray("FilledContourLengths")
            val contours = if (lengths != null && lengths.length() <= points.size / 3) {
                List(lengths.length()) { lengths.optInt(it) }.takeIf { list ->
                    list.all { it in 3..points.size } && list.sumOf { it.toLong() } == points.size.toLong()
                }.orEmpty()
            } else emptyList()
            ShapeSource(group, provider, definition, contours)
        }
        val restored = if (points.all { it.width == 0f && !it.hasPressure } && !obj.optBoolean("Shape")) {
            val legacyStyle = style.copy(writing = InkWritingOptions.DEFAULT)
            val widths = BrushDynamics(legacyStyle, filterPositions = false).also { points.forEach(it::add) }.restoreLegacyPressure()
            points.mapIndexed { index, point -> point.copy(width = widths[index].width) }
        } else points
        return Stroke(restored, style, obj.optInt("InkLayerIndex").coerceIn(0, MAX_LAYERS - 1),
            obj.optBoolean("Shape"), source, frame, obj.order(), obj.guid())
    }

    fun write(stroke: Stroke, portable: Boolean = false): JSONObject {
        val points = JSONArray()
        for (p in stroke.samples) {
            val row = JSONArray().put(p.pos.x).put(p.pos.y).put(p.pressure).put(p.width)
            if (p.subMillisecond == 0f) row.put(p.time) else row.put(p.preciseTime)
            if (p.hasPressure || p.tiltX != 0f || p.tiltY != 0f) {
                row.put(p.tiltX).put(p.tiltY).put(if (p.hasPressure) 1 else 0)
            }
            points.put(row)
        }
        val style = stroke.style
        val obj = JSONObject()
            .put("Color", style.color.toLong() and 0xffffffffL)
            .put("Width", style.width)
            .put("Highlighter", style.highlighter)
            .put("HighlighterAlpha", style.highlighterAlpha)
            .put("Taper", style.taper.ordinal)
            .put("Nib", if (style.elliptical) 1 else 0)
            .put("NibRotation", style.nibRotation)
            .put("Shape", stroke.shape)
            .put("Points", points)
        style.wash?.let {
            obj.put("InkWash", JSONObject().put("Dryness", it.dryness).put("Angle", it.angle)
                .put("Flatness", it.flatness))
        }
        if (style.seed != 0) obj.put("InkWashSeed", style.seed)
        val writing = style.writing
        if (writing.path != StrokePathMode.SIMPLE) obj.put("PathMode", writing.path.ordinal)
        if (writing.curve != PressureCurve.LINEAR) obj.put("PressureCurve", writing.curve.ordinal)
        val calibration = writing.calibration.normalized()
        if (!calibration.isDefault) obj.put("PressureCalibration", JSONObject().put("Min", calibration.min)
            .put("Max", calibration.max).put("Sensitivity", calibration.sensitivity))
        if (!portable) {
            obj.put("Id", stroke.id)
                .put("InkLayerIndex", stroke.layer)
                .put("LayerOrder", stroke.order ?: JSONObject.NULL)
                .put("ObjectFrame", stroke.frame?.let {
                    val b = it.bounds
                    it.transform.array(JSONArray().put(b.left).put(b.top).put(b.right).put(b.bottom))
                } ?: JSONObject.NULL)
                .put("ShapeSource", stroke.source?.let {
                    val metadata = JSONObject().put("GroupId", it.group).put("Provider", it.provider)
                        .put("Definition", it.definition)
                    if (it.contours.isNotEmpty()) metadata.put("FilledContourLengths", JSONArray(it.contours))
                    metadata
                } ?: JSONObject.NULL)
        }
        return obj
    }
}
