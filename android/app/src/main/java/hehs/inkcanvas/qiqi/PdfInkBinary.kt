package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.Affine
import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.InkTaper
import hehs.inkcanvas.qiqi.board.InkWash
import hehs.inkcanvas.qiqi.board.MAX_ELEMENTS
import hehs.inkcanvas.qiqi.board.MAX_LAYERS
import hehs.inkcanvas.qiqi.board.MAX_POINTS
import hehs.inkcanvas.qiqi.board.ObjectFrame
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.ShapeSource
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import java.io.ByteArrayOutputStream
import java.io.DataOutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.UUID
import kotlin.math.abs

internal data class PdfPayload(
    val data: ByteArray,
    val layers: ByteArray = byteArrayOf(),
    val contours: ByteArray = byteArrayOf()
)

/** Little-endian ICK1–ICK4 format shared with PdfInkCodec.cs and the HarmonyOS PDF editor. */
internal object PdfInkBinary {
    private const val ICK1 = 0x314b4349
    private const val ICK2 = 0x324b4349
    private const val ICK3 = 0x334b4349
    private const val ICK4 = 0x344b4349
    private const val MAX_SOURCE = 16 * 1024 * 1024

    private class Writer(private val buffer: ByteArrayOutputStream = ByteArrayOutputStream()) :
        DataOutputStream(buffer) {
        private var sourceBytes = 0

        fun bytes() = buffer.toByteArray()
        fun integer(value: Int) = writeInt(Integer.reverseBytes(value))
        fun scalar(value: Float) {
            require(value.isFinite())
            integer(value.toRawBits())
        }

        fun guid(value: String) {
            if (value.length == 33 && value.startsWith('g')) {
                for (i in 1..31 step 2) writeByte(value.substring(i, i + 2).toInt(16))
                return
            }
            val uuid = UUID.fromString(value)
            val high = uuid.mostSignificantBits
            integer((high ushr 32).toInt())
            writeShort(java.lang.Short.reverseBytes((high ushr 16).toShort()).toInt())
            writeShort(java.lang.Short.reverseBytes(high.toShort()).toInt())
            writeLong(uuid.leastSignificantBits)
        }

        fun text(value: String, max: Int) {
            val bytes = value.toByteArray(Charsets.UTF_8)
            sourceBytes += bytes.size
            require(bytes.size <= max && sourceBytes <= MAX_SOURCE)
            integer(bytes.size)
            write(bytes)
        }
    }

    fun encode(strokes: List<Stroke>): PdfPayload {
        require(strokes.size in 1..MAX_ELEMENTS && strokes.sumOf { it.samples.size.toLong() } <= MAX_POINTS)
        val data = Writer()
        val contours = Writer()
        val layers = ByteArray(strokes.size)
        data.integer(ICK4)
        data.integer(strokes.size)
        for ((index, stroke) in strokes.withIndex()) {
            require(stroke.layer in 0 until MAX_LAYERS && stroke.samples.isNotEmpty())
            layers[index] = stroke.layer.toByte()
            val style = stroke.style
            data.guid(stroke.id)
            data.writeBoolean(stroke.order != null)
            stroke.order?.let { data.writeLong(java.lang.Long.reverseBytes(it)) }
            data.writeBoolean(stroke.shape)
            data.integer(style.color)
            data.scalar(style.width)
            data.writeBoolean(style.highlighter)
            data.writeByte(style.highlighterAlpha)
            data.integer(style.taper.ordinal)
            data.integer(if (style.elliptical) 1 else 0)
            data.scalar(style.nibRotation)
            val wash = style.wash ?: InkWash()
            data.scalar(wash.dryness)
            data.scalar(wash.angle)
            data.scalar(wash.flatness)
            data.integer(style.seed)
            data.writeBoolean(stroke.frame != null)
            stroke.frame?.let { frame ->
                val m = frame.transform
                val b = frame.bounds
                for (v in floatArrayOf(b.left, b.top, b.right, b.bottom, m.a, m.b, m.c, m.d, m.x, m.y)) {
                    data.scalar(v)
                }
            }
            data.writeBoolean(stroke.source != null)
            stroke.source?.let { source ->
                data.guid(source.group)
                data.text(source.provider, 128)
                data.text(source.definition, 16_384)
                val lengths = source.contours
                if (lengths.isNotEmpty()) {
                    require(lengths.size <= 10_000 && lengths.all { it in 3..stroke.samples.size } &&
                        lengths.sumOf { it.toLong() } == stroke.samples.size.toLong())
                    contours.integer(index)
                    contours.integer(lengths.size)
                    lengths.forEach { contours.integer(it) }
                }
            }
            data.integer(stroke.samples.size)
            for (sample in stroke.samples) {
                data.scalar(sample.pos.x)
                data.scalar(sample.pos.y)
                data.scalar(sample.pressure)
                data.scalar(sample.width)
                data.scalar(sample.preciseTime.toFloat())
                data.writeBoolean(sample.hasPressure)
                data.scalar(sample.tiltX)
                data.scalar(sample.tiltY)
            }
        }
        if (contours.size() > 0) contours.integer(-1)
        return PdfPayload(data.bytes(), layers, contours.bytes())
    }

    private fun ByteBuffer.flag(): Boolean {
        val value = get().toInt()
        require(value == 0 || value == 1)
        return value == 1
    }

    private fun ByteBuffer.guid(): String {
        val high = (int.toLong() shl 32) or ((short.toLong() and 0xffff) shl 16) or (short.toLong() and 0xffff)
        return UUID(high, java.lang.Long.reverseBytes(long)).toString()
    }

    private fun ByteBuffer.scalar() = float.also { require(it.isFinite()) }

    fun decode(payload: PdfPayload): List<Stroke> {
        val reader = ByteBuffer.wrap(payload.data).order(ByteOrder.LITTLE_ENDIAN)
        val version = reader.int
        require(version in listOf(ICK1, ICK2, ICK3, ICK4))
        val count = reader.int
        require(count in 0..MAX_ELEMENTS)
        val result = ArrayList<Stroke>(count)
        var pointBudget = MAX_POINTS
        var textBudget = MAX_SOURCE
        fun text(max: Int): String {
            val size = reader.int
            require(size in 0..max && size <= textBudget && size <= reader.remaining())
            textBudget -= size
            val bytes = ByteArray(size)
            reader.get(bytes)
            return Charsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(bytes)).toString()
        }

        repeat(count) { index ->
            val id = reader.guid()
            val order = if (reader.flag()) reader.long else null
            val shape = reader.flag()
            val color = reader.int
            val width = reader.scalar()
            require(width > 0 && width <= 1_000_000f)
            val highlighter = reader.flag()
            val alpha = reader.get().toInt() and 255
            val taper = requireNotNull(InkTaper.entries.getOrNull(reader.int))
            val nib = reader.int
            require(nib in 0..1)
            val rotation = reader.scalar()
            val wash = if (version == ICK4) InkWash(reader.scalar().coerceIn(0f, 1f), reader.scalar(),
                reader.scalar().coerceIn(0f, .9f)) else null
            val seed = if (version == ICK4) reader.int else 0
            val style = InkStyle(color, width, taper, highlighter, alpha, nib == 1, rotation, wash, seed)
            val frame = if (reader.flag()) {
                val box = Box(reader.scalar(), reader.scalar(), reader.scalar(), reader.scalar())
                val transform = Affine(reader.scalar(), reader.scalar(), reader.scalar(), reader.scalar(),
                    reader.scalar(), reader.scalar())
                ObjectFrame(box, transform).takeIf { box.width > 0 && box.height > 0 && transform.valid() }
            } else null
            val source = if (version != ICK1 && reader.flag()) ShapeSource(reader.guid(), text(128), text(16_384))
                else null
            val points = reader.int
            require(points in 1..pointBudget && points <= reader.remaining() / (if (version >= ICK3) 29 else 20))
            pointBudget -= points
            val samples = List(points) {
                val pos = Vec(reader.scalar(), reader.scalar())
                val pressure = reader.scalar()
                val thickness = reader.scalar()
                val time = reader.scalar()
                require(pos.valid() && thickness in 0f..1_000_000f)
                val reported = version >= ICK3 && reader.flag()
                val x = if (version >= ICK3) reader.scalar() else 0f
                val y = if (version >= ICK3) reader.scalar() else 0f
                require(abs(x) <= 180 && abs(y) <= 180)
                Sample(pos, pressure.coerceIn(0f, 1f), thickness, tiltX = x, tiltY = y, hasPressure = reported)
                    .atTime(time.toDouble())
            }
            val layer = if (payload.layers.size == count)
                payload.layers[index].toInt().takeIf { it in 0 until MAX_LAYERS } ?: 0 else 0
            result += Stroke(samples, style, layer, shape, source, frame, order, id)
        }
        require(!reader.hasRemaining())
        if (payload.contours.isNotEmpty()) applyContours(payload.contours, result)
        return result
    }

    private fun applyContours(bytes: ByteArray, strokes: MutableList<Stroke>) {
        val reader = ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN)
        var prior = -1
        while (true) {
            val index = reader.int
            if (index == -1) break
            require(index > prior && index < strokes.size)
            prior = index
            val stroke = strokes[index]
            val source = requireNotNull(stroke.source)
            val count = reader.int
            require(count in 1..10_000 && count <= reader.remaining() / 4)
            val lengths = List(count) { reader.int.also { size -> require(size in 3..stroke.samples.size) } }
            require(lengths.sumOf { it.toLong() } == stroke.samples.size.toLong())
            strokes[index] = stroke.copy(source = source.copy(contours = lengths))
        }
        require(!reader.hasRemaining())
    }
}
