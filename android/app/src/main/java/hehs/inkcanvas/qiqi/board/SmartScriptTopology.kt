package hehs.inkcanvas.qiqi.board

/** Protect the ink connections the user drew, including CJK glyphs built one stroke at a time. */
internal object SmartScriptTopology {
    const val MAX_REACH = 12f

    fun preserve(strokes: List<Stroke>, refined: Map<String, Stroke>, anchor: String? = null,
                 limitShift: Boolean = false, spacingTargets: Set<String>? = null,
                 glyphOwners: Map<String, String> = emptyMap()): Map<String, Stroke> {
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
        val owners = HashMap<Triple<String, Int, Int>, Int>()
        if (glyphOwners.isNotEmpty()) {
            for (index in ordered.indices) {
                val stroke = ordered[index]
                val owner = glyphOwners[stroke.id] ?: continue
                val first = owners.putIfAbsent(Triple(owner, stroke.layer, stroke.style.displayColor), index) ?: continue
                groups[index] = first
                unsafe[first] = unsafe[first] || unsafe[index]
            }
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
                val combinedWidth = a.style.width + b.style.width
                val ownerA = glyphOwners[a.id]
                val ownerB = glyphOwners[b.id]
                // Keep the near joins of long structural strokes, where a small gap can be intentional.
                val longJoin = shorter * .10f >= combinedWidth
                val separateGlyphs = !longJoin && ownerA != null && ownerB != null && ownerA != ownerB
                val distance = (if (separateGlyphs) combinedWidth * .5f else
                    maxOf(5.5f, combinedWidth * .58f, shorter * .10f)).coerceAtMost(MAX_REACH)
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
                    val directContact = minOf(distance, maxOf(1.2f, combinedWidth * .34f))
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
        val components = if (spacingTargets != null || limitShift || owners.isNotEmpty())
            ordered.indices.groupBy(::root) { ordered[it] } else emptyMap()
        if (spacingTargets != null) return moveGroups(components.values, refined, spacingTargets)
        val protected = HashSet<String>()
        for (i in ordered.indices) if (unsafe[root(i)]) protected += ordered[i].id
        val accepted = refined.filterKeys { it !in protected }.toMutableMap()
        for ((group, members) in components) {
            if (!unsafe[group] || members.size < 2 || members.any { it.id == anchor }) continue
            val owner = glyphOwners[members.first().id] ?: continue
            if (members.any { glyphOwners[it.id] != owner }) continue
            val offsets = members.mapNotNull { member -> refined[member.id]?.bounds?.center?.minus(member.bounds.center) }
            val offset = Vec(offsets.map(Vec::x).smartMedian(0f), offsets.map(Vec::y).smartMedian(0f))
            // When a local correction would split a glyph, preserve its samples and retain its common placement.
            if (offset.lengthSquared() <= 1e-4f || members.any { member -> member.samples.any { !(it.pos + offset).valid() } }) continue
            for (member in members) accepted[member.id] = translated(member, offset)
        }
        return if (limitShift) limitPlacement(components.values, accepted) else accepted
    }

    private class Placement(val members: List<Stroke>) {
        val bounds = members.map(Stroke::bounds).reduce(Box::union)
        var minimum = Vec(Float.NEGATIVE_INFINITY, Float.NEGATIVE_INFINITY)
        var maximum = Vec(Float.POSITIVE_INFINITY, Float.POSITIVE_INFINITY)
    }

    private fun limitPlacement(groups: Collection<List<Stroke>>, changes: MutableMap<String, Stroke>): Map<String, Stroke> {
        val ordered = groups.map(::Placement).sortedBy { it.bounds.left }
        var comparisons = 200_000
        comparisons@ for ((i, a) in ordered.withIndex()) for (j in i + 1 until ordered.size) {
            val b = ordered[j]
            val gapX = b.bounds.left - a.bounds.right
            if (gapX > 36f) break
            if (--comparisons < 0) break@comparisons
            if (a.members.first().layer != b.members.first().layer) continue
            val gapY = maxOf(b.bounds.top - a.bounds.bottom, a.bounds.top - b.bounds.bottom)
            if (gapX <= 0f && gapY <= 0f) {
                a.minimum = Vec(0f, 0f)
                a.maximum = a.minimum
                b.minimum = a.minimum
                b.maximum = a.minimum
            } else if (gapX >= gapY) {
                a.maximum = a.maximum.copy(x = minOf(a.maximum.x, .35f * gapX))
                b.minimum = b.minimum.copy(x = maxOf(b.minimum.x, -.35f * gapX))
            } else {
                val (above, below) = if (a.bounds.bottom < b.bounds.top) a to b else b to a
                above.maximum = above.maximum.copy(y = minOf(above.maximum.y, .35f * gapY))
                below.minimum = below.minimum.copy(y = maxOf(below.minimum.y, -.35f * gapY))
            }
        }
        for (group in ordered) {
            if (group.members.none { it.id in changes }) continue
            val refined = group.members.map { changes[it.id] ?: it }
            val delta = refined.map(Stroke::bounds).reduce(Box::union).center - group.bounds.center
            var safe = if (comparisons < 0) Vec(0f, 0f) else
                Vec(delta.x.coerceIn(group.minimum.x, group.maximum.x), delta.y.coerceIn(group.minimum.y, group.maximum.y))
            val limit = (.10f * maxOf(group.bounds.width, group.bounds.height)).coerceIn(2f, 12f)
            val length = safe.length()
            if (length > limit) safe *= limit / length
            val correction = safe - delta
            if (correction.lengthSquared() <= 1e-4f) continue
            if (refined.any { member -> member.samples.any { !(it.pos + correction).valid() } }) {
                group.members.forEach { changes.remove(it.id) }
            } else for (member in refined) changes[member.id] = translated(member, correction)
        }
        return changes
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
                if (move.offset.lengthSquared() <= 1e-8f) continue
                if (move.members.any { member -> member.samples.any { !(it.pos + move.offset).valid() } }) continue
                for (stroke in move.members) put(stroke.id, translated(stroke, move.offset))
            }
        }
    }

    private fun translated(stroke: Stroke, offset: Vec): Stroke {
        val samples = stroke.samples.map { it.copy(pos = it.pos + offset) }
        val frame = stroke.frame?.let { it.copy(transform = it.transform.then(Affine.translate(offset))) }
        return stroke.copy(samples = samples, frame = frame)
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
