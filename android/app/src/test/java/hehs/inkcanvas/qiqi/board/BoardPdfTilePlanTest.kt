package hehs.inkcanvas.qiqi.board

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test

class BoardPdfTilePlanTest {
    @Test fun largeZoomedWindowsCoverBothFarEdgesWithinBudget() {
        for ((windowWidth, windowHeight) in listOf(1440f to 1000f, 2880f to 1920f)) {
            val left = .91f - windowWidth / 24_000f
            val top = .94f - windowHeight / 18_000f
            val visible = Box(left, top, .91f, .94f)
            assertCoverage(24_000f, 18_000f, visible, 16)
            assertCoverage(24_000f, 18_000f, visible, 5)
        }
    }

    @Test fun panningAndNearbyZoomValuesReuseTheChosenResolution() {
        val width = 28_000f
        val height = 21_000f
        val visible = Box(.33f, .42f, .382f, .469f)
        val first = assertCoverage(width, height, visible, 16)
        for (shift in listOf(-.01f, -.001f, .001f, .01f)) {
            val moved = Box(visible.left + shift, visible.top + shift, visible.right + shift, visible.bottom + shift)
            val plan = assertCoverage(width + 80f, height + 60f, moved, 16)
            assertEquals(first.width, plan.width)
            assertEquals(first.height, plan.height)
        }
    }

    @Test fun smallPerAssetShareStillIncludesTheEntireVisiblePage() {
        val whole = Box(0f, 0f, 1f, 1f)
        val plan = assertCoverage(2880f, 1920f, whole, 1)
        assertEquals(0..0, plan.columns)
        assertEquals(0..0, plan.rows)
    }

    private fun assertCoverage(width: Float, height: Float, visible: Box, budget: Int): BoardPdfTilePlan {
        val calculated = planBoardPdfTiles(width, height, visible, budget)
        assertNotNull(calculated)
        val plan = checkNotNull(calculated)
        assertTrue(plan.columns.count() * plan.rows.count() <= budget)
        assertTrue(plan.columns.first * BOARD_PDF_TILE_EDGE <= visible.left * plan.width)
        assertTrue(plan.rows.first * BOARD_PDF_TILE_EDGE <= visible.top * plan.height)
        assertTrue((plan.columns.last + 1) * BOARD_PDF_TILE_EDGE >= visible.right * plan.width)
        assertTrue((plan.rows.last + 1) * BOARD_PDF_TILE_EDGE >= visible.bottom * plan.height)
        return plan
    }
}
