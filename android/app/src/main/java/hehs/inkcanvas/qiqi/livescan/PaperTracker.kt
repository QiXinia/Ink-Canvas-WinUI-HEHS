package hehs.inkcanvas.qiqi.livescan

import java.nio.ByteBuffer
import kotlin.math.abs
import kotlin.math.roundToInt

// Mirrors Harmony PaperTracker.ts. Scratch space is reused on the camera worker.
internal class PaperTracker {
    private val light = IntArray(192 * 192)
    private val queue = IntArray(light.size)
    private val histogram = IntArray(256)

    fun track(data: ByteBuffer, width: Int, height: Int, stride: Int, step: Int): DoubleArray {
        if (width !in 32..32768 || height !in 32..32768 || step < 1) return NONE
        val last = (width - 1L) * step
        if (stride <= last || (height - 1L) * stride + last >= data.remaining()) return NONE
        val scale = minOf(1.0, 192.0 / maxOf(width, height))
        val w = maxOf(2, (width * scale).roundToInt())
        val h = maxOf(2, (height * scale).roundToInt())
        val size = w * h
        histogram.fill(0)
        var sum = 0
        for (y in 0 until h) {
            val row = data.position() + (y * (height - 1.0) / (h - 1)).roundToInt() * stride
            for (x in 0 until w) {
                val value = data.get(row + (x * (width - 1.0) / (w - 1)).roundToInt() * step).toInt() and 255
                light[y * w + x] = value
                histogram[value]++
                sum += value
            }
        }
        var count = 0
        var partial = 0
        var threshold = 0.0
        var maxVariance = 0.0
        var contrast = 0.0
        for (i in 0 until 255) {
            count += histogram[i]
            partial += i * histogram[i]
            val rest = size - count
            if (count == 0 || rest == 0) continue
            val dark = partial.toDouble() / count
            val bright = (sum - partial).toDouble() / rest
            val variance = count * rest * (bright - dark) * (bright - dark)
            if (variance > maxVariance) {
                maxVariance = variance
                threshold = maxOf(60.0, (bright + dark) / 2)
                contrast = bright - dark
            }
        }
        if (contrast < 28) {
            light.fill(0, 0, size)
            return NONE
        }
        var largest = 0
        var best = NONE
        val scores = IntArray(4)
        val corners = DoubleArray(8)
        for (start in 0 until size) {
            if (light[start] < threshold) continue
            var tail = 0
            fun add(index: Int) {
                if (light[index] >= threshold) {
                    queue[tail++] = index
                    light[index] = 0
                }
            }
            scores.fill(Int.MIN_VALUE)
            add(start)
            var head = 0
            while (head < tail) {
                val i = queue[head++]
                val x = i % w
                val y = i / w
                if (x > 0) add(i - 1)
                if (x + 1 < w) add(i + 1)
                if (y > 0) add(i - w)
                if (y + 1 < h) add(i + w)
                for (c in 0..3) {
                    val score = (if (c == 1 || c == 2) x else -x) + (if (c >= 2) y else -y)
                    if (score <= scores[c]) continue
                    scores[c] = score
                    corners[c * 2] = x.toDouble() / (w - 1)
                    corners[c * 2 + 1] = y.toDouble() / (h - 1)
                }
            }
            if (tail <= largest || tail < size * 0.12 || tail > size * 0.96 || !valid(corners)) continue
            largest = tail
            best = corners.copyOf()
        }
        light.fill(0, 0, size)
        return best
    }

    companion object {
        private val NONE = DoubleArray(0)

        private fun valid(points: DoubleArray): Boolean {
            if (points.size != 8 || points.any { it !in 0.0..1.0 }) return false
            for (a in 0..6 step 2) {
                val b = (a + 2) % 8
                val c = (a + 4) % 8
                if ((points[b] - points[a]) * (points[c + 1] - points[b + 1]) -
                    (points[b + 1] - points[a + 1]) * (points[c] - points[b]) < 0.002) return false
            }
            return true
        }

        fun preview(input: DoubleArray, previous: DoubleArray, rotation: Int, mirrored: Boolean): DoubleArray {
            if (!valid(input) || rotation !in 0..270 || rotation % 90 != 0) return NONE
            val next = DoubleArray(8)
            for (i in 0..3) {
                var x = input[2 * i]
                var y = input[2 * i + 1]
                var index = i
                repeat(rotation / 90) {
                    val tmp = x
                    x = 1 - y
                    y = tmp
                    index = (index + 1) % 4
                }
                if (mirrored) {
                    index = (5 - index) % 4
                    x = 1 - x
                }
                next[2 * index] = x
                next[2 * index + 1] = y
            }
            if (!valid(previous) || next.indices.any { abs(next[it] - previous[it]) > 0.06 }) return next
            val filtered = DoubleArray(8) { next[it] * 0.45 + previous[it] * 0.55 }
            return if (valid(filtered)) filtered else next
        }
    }
}
