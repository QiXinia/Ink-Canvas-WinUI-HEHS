package hehs.inkcanvas.qiqi.board

import org.junit.Assert.*
import org.junit.Test

class SmartScriptBatchTest {
    @Test fun farApartSelectionsKeepNearStartAndDestinationWithoutSweepingIntermediateInk() {
        val first = stroke("left", 0f)
        val second = stroke("right", 72_000f)
        val nearLeft = stroke("near-left", 32f)
        val nearRight = stroke("near-right", 71_970f)
        val destination = stroke("destination", 38_008f)
        val otherLayer = stroke("other-layer", 18f, layer = 1)
        val middle = List(22_000) { i -> stroke("middle-$i", 500f + i * 3f) }
        val elements = listOf(first, second, nearLeft, nearRight, destination, otherLayer) + middle
        val proposed = second.transformed(Affine.translate(Vec(-34_000f, 0f)))
        val budget = SmartScriptBatch(listOf(first, second))
        val changes = mapOf(second.id to proposed)
        val actual = budget.nearby(elements, changes)
        assertTrue(actual.any { it === nearLeft } && actual.any { it === nearRight } && actual.any { it === destination })
        assertTrue(otherLayer !in actual)
        assertTrue(actual.none { it.bounds.left < 37_850f && it.bounds.left > 100f })
        assertTrue(actual.size < 60)
        assertTrue(SmartScriptTopology.preserve(actual, changes, spacingTargets = setOf(first.id, second.id), budget = budget).isEmpty())
    }

    @Test fun contactDensityIsBoundedWithoutPartiallyApplyingAnyChanges() {
        val originals = List(80) { i -> stroke("ink-$i", 0f, samples = 96) }
        val proposed = originals.associate { it.id to it.transformed(Affine.translate(Vec(.5f, 0f))) }
        assertThrows(SmartScriptWorkLimit::class.java) {
            SmartScriptTopology.preserve(originals, proposed, budget = SmartScriptBatch(originals))
        }
        assertTrue(originals.all { it.samples.first().pos.x == 0f })
    }

    private fun stroke(id: String, x: Float, layer: Int = 0, samples: Int = 4) = Stroke(
        List(samples) { i -> Sample(Vec(x + 20f * i / (samples - 1), 80f + i.toFloat() / (samples - 1)), width = 3f) },
        InkStyle(), layer = layer, id = id,
    )
}
