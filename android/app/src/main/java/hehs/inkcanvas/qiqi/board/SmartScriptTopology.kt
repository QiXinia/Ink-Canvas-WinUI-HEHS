package hehs.inkcanvas.qiqi.board

/** Protect the ink connections the user drew, including CJK glyphs built one stroke at a time. */
internal object SmartScriptTopology {
    private const val MAX_REACH = 12f

    fun preserve(strokes: List<Stroke>, refined: Map<String, Stroke>, anchor: String? = null,
                 limitShift: Boolean = false, spacingTargets: Set<String>? = null): Map<String, Stroke> {
        if (refined.isEmpty()) return refined
        val ordered = strokes.filter { !it.shape && it.source == null && !it.style.highlighter && it.samples.isNotEmpty() }
            .sortedBy { it.bounds.left }
        val groups = IntArray(ordered.size) { it }
        val unsafe = BooleanArray(ordered.size) { ordered[it].id == anchor }
        fun root(index: Int): Int {
            var leading = index
            while (groups[leading] != leading) leading = groups[leading]
            var part = index
            while (groups[part] != part) {
                val next = groups[part]
                groups[part] = leading
                part = next
            }
            return leading
        }
        val paths = HashMap<String, List<Vec>>()
        val replacements = HashMap<String, List<Vec>>()
        val editedStroke = refined.keys.singleOrNull().takeIf { anchor == null && spacingTargets == null }
        fun points(stroke: Stroke, target: Boolean) = (if (target) replacements else paths).getOrPut(stroke.id) {
            val samples = stroke.samples
            if (samples.size <= 96) samples.map(Sample::pos)
            else List(96) { i -> samples[(samples.lastIndex * i.toLong() / 95).toInt()].pos }
        }
        for (i in ordered.indices) {
            val a = ordered[i]
            for (j in i + 1 until ordered.size) {
                val b = ordered[j]
                if (b.bounds.left > a.bounds.right + MAX_REACH) break
                if (a.layer != b.layer) continue
                if (editedStroke != null && a.id != editedStroke && b.id != editedStroke) continue
                val shorter = minOf(maxOf(a.bounds.width, a.bounds.height), maxOf(b.bounds.width, b.bounds.height))
                val distance = maxOf(5.5f, (a.style.width + b.style.width) * .58f, shorter * .10f).coerceAtMost(MAX_REACH)
                if (!a.bounds.inflated(distance).intersects(b.bounds)) continue
                val ra = root(i)
                val rb = root(j)
                if (ra == rb && unsafe[ra]) continue
                val originalA = points(a, false)
                val originalB = points(b, false)
                if (!near(originalA, originalB, distance)) continue
                groups[rb] = ra
                if (spacingTargets != null) continue
                val nextA = refined[a.id]
                val nextB = refined[b.id]
                val joined = unsafe[ra] || unsafe[rb]
                unsafe[ra] = joined || if (nextA == null && nextB == null) false else {
                    val directContact = minOf(distance, maxOf(1.2f, (a.style.width + b.style.width) * .34f))
                    val tighter = maxOf(directContact, distance * .55f)
                    val tolerance = when {
                        near(originalA, originalB, directContact) -> directContact + .65f
                        near(originalA, originalB, tighter) -> tighter + .65f
                        else -> distance + .65f
                    }
                    !near(nextA?.let { points(it, true) } ?: originalA, nextB?.let { points(it, true) } ?: originalB, tolerance)
                }
            }
        }
        if (spacingTargets != null || limitShift) {
            val components = ordered.indices.groupBy(::root) { ordered[it] }
            if (spacingTargets != null) return moveGroups(components.values, refined, spacingTargets)
            for ((group, members) in components) {
                if (members.size < 2 || unsafe[group] || members.none { it.id in refined }) continue
                val before = members.map(Stroke::bounds).reduce(Box::union)
                val after = members.map { refined[it.id]?.bounds ?: it.bounds }.reduce(Box::union)
                val limit = (maxOf(before.width, before.height) * .08f).coerceIn(2f, 6f)
                if (before.center.distance(after.center) > limit) unsafe[group] = true
            }
        }
        val protected = HashSet<String>()
        for (i in ordered.indices) if (unsafe[root(i)]) protected += ordered[i].id
        return refined.filterKeys { it !in protected }
    }

    private data class GroupMove(val members: List<Stroke>, val bounds: Box, val after: Box, val offset: Vec)

    private fun moveGroups(groups: Collection<List<Stroke>>, refined: Map<String, Stroke>, targets: Set<String>): Map<String, Stroke> {
        val movements = groups.map { members ->
            val before = members.map(Stroke::bounds).reduce(Box::union)
            val requested = if (members.all { it.id in targets }) members.mapNotNull { stroke ->
                refined[stroke.id]?.let { it.bounds.center - stroke.bounds.center }
            } else emptyList()
            val offset = Vec(requested.map(Vec::x).smartMedian(0f), requested.map(Vec::y).smartMedian(0f))
            val after = Box(before.left + offset.x, before.top + offset.y, before.right + offset.x, before.bottom + offset.y)
            GroupMove(members, before, after, offset)
        }.sortedBy { it.after.left }
        for ((i, first) in movements.withIndex()) {
            for (j in i + 1 until movements.size) {
                val second = movements[j]
                if (second.after.left > first.after.right) break
                if (first.members.first().layer == second.members.first().layer && first.after.intersects(second.after) &&
                    !first.bounds.intersects(second.bounds)) return emptyMap()
            }
        }
        return buildMap {
            for (move in movements) {
                if (move.offset.lengthSquared() <= 1e-4f) continue
                if (move.members.any { member -> member.samples.any { !(it.pos + move.offset).valid() } }) continue
                for (stroke in move.members) {
                    val samples = stroke.samples.map { it.copy(pos = it.pos + move.offset) }
                    val frame = stroke.frame?.let { it.copy(transform = it.transform.then(Affine.translate(move.offset))) }
                    put(stroke.id, stroke.copy(samples = samples, frame = frame))
                }
            }
        }
    }

    internal fun near(a: List<Vec>, b: List<Vec>, distance: Float): Boolean {
        if (a.isEmpty() || b.isEmpty()) return false
        val aSegments = maxOf(1, a.lastIndex)
        val bSegments = maxOf(1, b.lastIndex)
        for (i in 0 until aSegments) {
            val from = a[i]
            val to = a.getOrElse(i + 1) { from }
            val bounds = Box.between(from, to).inflated(distance)
            for (j in 0 until bSegments) {
                val start = b[j]
                val end = b.getOrElse(j + 1) { start }
                if (!bounds.intersects(Box.between(start, end))) continue
                if (segmentsCross(from, to, start, end) || segmentDistance(from, start, end) <= distance ||
                    segmentDistance(to, start, end) <= distance || segmentDistance(start, from, to) <= distance ||
                    segmentDistance(end, from, to) <= distance) return true
            }
        }
        return false
    }
}
