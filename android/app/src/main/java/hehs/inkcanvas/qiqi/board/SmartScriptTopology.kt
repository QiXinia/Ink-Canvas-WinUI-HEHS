package hehs.inkcanvas.qiqi.board

/** Protect the ink connections the user drew, including CJK glyphs built one stroke at a time. */
internal object SmartScriptTopology {
    const val MAX_REACH = 12f

    fun preserve(strokes: List<Stroke>, refined: Map<String, Stroke>, anchor: String? = null,
                 limitShift: Boolean = false, spacingTargets: Set<String>? = null,
                 glyphOwners: Map<String, String> = emptyMap(), movableIds: Set<String>? = null,
                 joinDetached: Boolean = false, budget: SmartScriptBatch? = null): Map<String, Stroke> {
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
        val editable = if (budget == null) null else spacingTargets ?: movableIds
        val editableIndices = editable?.let { ids -> ordered.indices.filter { ordered[it].id in ids } }.orEmpty()
        var nextEditable = 0
        for (i in ordered.indices) {
            val a = ordered[i]
            while (nextEditable < editableIndices.size && editableIndices[nextEditable] <= i) nextEditable++
            val later: Iterable<Int> = if (editable != null && a.id !in editable)
                editableIndices.subList(nextEditable, editableIndices.size) else i + 1 until ordered.size
            for (j in later) {
                val b = ordered[j]
                if (b.bounds.left > a.bounds.right + MAX_REACH) break
                if (a.layer != b.layer || b.bounds.top > a.bounds.bottom + MAX_REACH ||
                    a.bounds.top > b.bounds.bottom + MAX_REACH) continue
                budget?.compare()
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
                if (!near(originalA, originalB, distance, budget)) continue
                groups[rb] = ra
                if (spacingTargets != null) continue
                val nextA = refined[a.id]
                val nextB = refined[b.id]
                val joined = unsafe[ra] || unsafe[rb]
                unsafe[ra] = joined || if (nextA == null && nextB == null) false else {
                    val directContact = minOf(distance, maxOf(1.2f, combinedWidth * .34f))
                    val tighter = maxOf(directContact, distance * .55f)
                    val tolerance = when {
                        near(originalA, originalB, directContact, budget) -> directContact + .65f
                        near(originalA, originalB, tighter, budget) -> tighter + .65f
                        else -> distance + .65f
                    }
                    !near(nextA?.let { points(it, true) } ?: originalA,
                        nextB?.let { points(it, true) } ?: originalB, tolerance, budget)
                }
            }
        }
        val components = if (spacingTargets != null || limitShift || owners.isNotEmpty())
            ordered.indices.groupBy(::root) { ordered[it] } else emptyMap()
        if (spacingTargets != null) return moveGroups(components.values, refined, spacingTargets, budget)
        val protected = HashSet<String>()
        for (i in ordered.indices) if (unsafe[root(i)]) protected += ordered[i].id
        val accepted = refined.filterKeys { it !in protected }.toMutableMap()
        for ((group, members) in components) {
            if (!unsafe[group] || members.size < 2 || members.any { it.id == anchor || movableIds != null && it.id !in movableIds }) continue
            val owner = glyphOwners[members.first().id] ?: continue
            if (members.any { glyphOwners[it.id] != owner }) continue
            val offsets = members.mapNotNull { member -> refined[member.id]?.bounds?.center?.minus(member.bounds.center) }
            val offset = Vec(offsets.map(Vec::x).smartMedian(0f), offsets.map(Vec::y).smartMedian(0f))
            // When a local correction would split a glyph, preserve its samples and retain its common placement.
            if (offset.lengthSquared() <= 1e-4f || members.any { member -> member.samples.any { !(it.pos + offset).valid() } }) continue
            for (member in members) accepted[member.id] = translated(member, offset)
        }
        return if (limitShift) limitPlacement(components.values, accepted, movableIds, joinDetached, budget) else accepted
    }

    private class Placement(val members: List<Stroke>, val includesDetached: Boolean = false) {
        val bounds = members.map(Stroke::bounds).reduce(Box::union)
        val layer = members.first().layer
        var minimum = Vec(Float.NEGATIVE_INFINITY, Float.NEGATIVE_INFINITY)
        var maximum = Vec(Float.POSITIVE_INFINITY, Float.POSITIVE_INFINITY)
    }

    private data class Neighbor(val body: Placement?, val distance: Float)

    /** Resolve isolated hooks before changing any placement. A tie never depends on input order. */
    private fun attachDetached(ordered: List<Placement>, changes: Map<String, Stroke>,
                               movableIds: Set<String>?, budget: SmartScriptBatch?): List<Placement> {
        val nearest = HashMap<Placement, Neighbor>()
        fun consider(side: Placement, body: Placement) {
            val stroke = side.members.singleOrNull() ?: return
            if (body.members.size < 2 || body.members.none { it.id in changes } ||
                body.members.any { it.style.displayColor != stroke.style.displayColor } ||
                movableIds != null && (stroke.id !in movableIds || body.members.any { it.id !in movableIds })) return
            val a = side.bounds
            val b = body.bounds
            val height = b.height
            val width = a.union(b).width
            val gap = maxOf(a.left - b.right, b.left - a.right)
            if (stroke.samples.size < 3 || height <= 0f || height > 240f || gap > .08f * height ||
                width !in .66f * height..1.24f * height || b.width > .88f * height ||
                a.width !in .22f * height.. .60f * height || a.height !in .32f * height.. .77f * height ||
                a.top < b.top - .04f * height || a.bottom > b.bottom + .04f * height) return
            val first = stroke.samples.first().pos
            val last = stroke.samples.last().pos
            val turn = maxOf(minOf(first.x, last.x) - a.left, a.right - maxOf(first.x, last.x))
            if (turn <= a.width * .58f || kotlin.math.abs(first.y - last.y) <= .58f * a.height) return
            val distance = (a.center - b.center).lengthSquared()
            val previous = nearest[side]
            val tolerance = 1e-6f * maxOf(1f, distance)
            if (previous == null || distance < previous.distance - tolerance) nearest[side] = Neighbor(body, distance)
            else if (kotlin.math.abs(distance - previous.distance) <= tolerance) nearest[side] = Neighbor(null, distance)
        }
        var comparisons = 200_000
        for ((index, left) in ordered.withIndex()) for (i in index + 1 until ordered.size) {
            val right = ordered[i]
            if (right.bounds.left - left.bounds.right > 20f) break
            if (budget != null && maxOf(right.bounds.top - left.bounds.bottom, left.bounds.top - right.bounds.bottom) > 20f) continue
            budget?.compare()
            if (--comparisons < 0) {
                if (budget != null) throw SmartScriptWorkLimit()
                return ordered
            }
            if (left.layer != right.layer) continue
            consider(left, right)
            consider(right, left)
        }
        val matches = nearest.entries.filter { it.value.body != null }
        if (matches.isEmpty()) return ordered
        val consumed = matches.mapTo(HashSet()) { it.key }
        val attached = matches.groupBy({ requireNotNull(it.value.body) }, { it.key.members.single() })
        return ordered.filterNot { it in consumed }.map { body ->
            attached[body]?.let { Placement(body.members + it, includesDetached = true) } ?: body
        }.sortedBy { it.bounds.left }
    }

    private fun limitPlacement(groups: Collection<List<Stroke>>, changes: MutableMap<String, Stroke>,
                               movableIds: Set<String>?, joinDetached: Boolean,
                               budget: SmartScriptBatch?): Map<String, Stroke> {
        val sorted = groups.map { Placement(it) }.sortedBy { it.bounds.left }
        val ordered = if (joinDetached) attachDetached(sorted, changes, movableIds, budget) else sorted
        var comparisons = 200_000
        comparisons@ for ((i, a) in ordered.withIndex()) for (j in i + 1 until ordered.size) {
            val b = ordered[j]
            val gapX = b.bounds.left - a.bounds.right
            if (gapX > 36f) break
            val gapY = maxOf(b.bounds.top - a.bounds.bottom, a.bounds.top - b.bounds.bottom)
            if (budget != null && gapY > 36f) continue
            budget?.compare()
            if (--comparisons < 0) {
                if (budget != null) throw SmartScriptWorkLimit()
                break@comparisons
            }
            if (a.layer != b.layer) continue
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
            val individual = if (group.includesDetached) refined.zip(group.members) { next, before ->
                next.bounds.center - before.bounds.center
            } else null
            val delta = if (individual != null) Vec(individual.map(Vec::x).smartMedian(0f), individual.map(Vec::y).smartMedian(0f))
                else refined.map(Stroke::bounds).reduce(Box::union).center - group.bounds.center
            var safe = if (comparisons < 0) Vec(0f, 0f) else
                Vec(delta.x.coerceIn(group.minimum.x, group.maximum.x), delta.y.coerceIn(group.minimum.y, group.maximum.y))
            val limit = (.10f * maxOf(group.bounds.width, group.bounds.height)).coerceIn(2f, 12f)
            val length = safe.length()
            if (length > limit) safe *= limit / length
            val corrections = refined.indices.map { safe - (individual?.get(it) ?: delta) }
            if (corrections.none { it.lengthSquared() > 1e-4f }) continue
            if (movableIds != null && refined.any { it.id !in movableIds } || refined.indices.any { i ->
                    refined[i].samples.any { !(it.pos + corrections[i]).valid() }
                }) {
                group.members.forEach { changes.remove(it.id) }
            } else for ((i, member) in refined.withIndex()) {
                if (corrections[i].lengthSquared() > 1e-4f) changes[member.id] = translated(member, corrections[i])
            }
        }
        return changes
    }

    private data class GroupMove(val members: List<Stroke>, val bounds: Box, val after: Box, val offset: Vec)

    private fun moveGroups(groups: Collection<List<Stroke>>, refined: Map<String, Stroke>, targets: Set<String>,
                           budget: SmartScriptBatch?): Map<String, Stroke> {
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
                if (!first.after.intersects(second.after)) continue
                budget?.compare()
                if (first.members.first().layer == second.members.first().layer &&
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

    internal fun near(a: List<Vec>, b: List<Vec>, distance: Float, budget: SmartScriptBatch? = null): Boolean {
        if (a.isEmpty() || b.isEmpty()) return false
        val aSegments = maxOf(1, a.lastIndex)
        val bSegments = maxOf(1, b.lastIndex)
        budget?.checkSegments(aSegments, bSegments)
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
