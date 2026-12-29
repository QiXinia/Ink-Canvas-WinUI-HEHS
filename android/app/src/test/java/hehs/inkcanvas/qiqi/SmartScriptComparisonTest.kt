package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.HANDWRITING_PREVIEW_HEIGHT
import hehs.inkcanvas.qiqi.board.HANDWRITING_PREVIEW_WIDTH
import hehs.inkcanvas.qiqi.board.SmartScriptMode
import hehs.inkcanvas.qiqi.board.SmartScriptSettings
import hehs.inkcanvas.qiqi.board.SmartScriptStyle
import hehs.inkcanvas.qiqi.board.Stroke
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test

class SmartScriptComparisonTest {
    @Test fun sharedPreviewUsesRealSettingsAndNeverChangesTheOriginalSamples() {
        val sample = SmartScriptSample(-1)
        val original = sample.original.map { it.copy(samples = it.samples.toList()) }
        assertEquals(14, original.size)
        assertSame(sample.original, sample.refine(SmartScriptSettings()))
        val settings = SmartScriptSettings(SmartScriptMode.STRONG)
        val refined = sample.refine(settings)
        assertEquals(original.map(Stroke::id), refined.map(Stroke::id))
        assertNotEquals(original, refined)
        assertNotEquals(refined, sample.refine(settings.copy(mode = SmartScriptMode.SUBTLE)))
        assertNotEquals(refined, sample.refine(settings.copy(straighten = false)))
        assertNotEquals(refined, sample.refine(settings.copy(optimizeCjk = false)))
        assertNotEquals(refined, sample.refine(settings.copy(characterSpacing = 1.8f)))
        assertNotEquals(refined, sample.refine(settings.copy(lineSpacing = 1.6f)))
        val styled = SmartScriptStyle.entries.map { sample.refine(settings.copy(style = it)) }
        assertEquals(SmartScriptStyle.entries.size, styled.toSet().size)
        for (style in SmartScriptStyle.entries) assertSame(sample.original, sample.refine(SmartScriptSettings(style = style)))
        assertEquals(original, sample.original)
    }

    @Test fun previewBoundsIncludeBothSamplesAtSpacingExtremes() {
        val sample = SmartScriptSample(-1)
        val settings = SmartScriptMode.entries.flatMap { mode ->
            listOf(.6f, 1f, 1.8f).flatMap { characters ->
                listOf(.8f, 1f, 2f).flatMap { lines ->
                    SmartScriptStyle.entries.map { SmartScriptSettings(mode, characters, lines, style = it) }
                }
            }
        }
        for (profile in settings) {
            val variants = listOf(profile, profile.copy(optimizeCjk = false), profile.copy(straighten = false),
                profile.copy(alignLines = false))
            for (variant in variants) {
                val bounds = sample.refine(variant).map(Stroke::bounds).reduce(Box::union)
                assertTrue("$variant: $bounds", bounds.width < HANDWRITING_PREVIEW_WIDTH &&
                    bounds.height < HANDWRITING_PREVIEW_HEIGHT)
            }
        }
    }
}
