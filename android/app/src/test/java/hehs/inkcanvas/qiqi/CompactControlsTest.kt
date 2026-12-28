package hehs.inkcanvas.qiqi

import org.junit.Assert.*
import org.junit.Test

class CompactControlsTest {
    @Test fun everySmallViewportLeavesRoomForExitInkAndNavigation() {
        for (width in 240..680) for (height in listOf(240, 256, 290, 320, 360, 479, 480, 620)) {
            val layout = BoardLayout.forSize(width, height)
            if (!layout.tablet) {
                val slots = layout.phoneHeaderSlots()
                assertTrue("$width × $height", slots.required <= layout.phoneHeaderWidth)
                assertTrue(slots.undo)
                assertTrue(slots.pageWidth == 0 || slots.pageWidth >= 62)
                val pages = layout.phoneHeaderSlots(multiplePages = true)
                assertTrue("$width × $height", pages.required <= layout.phoneHeaderWidth)
                assertTrue(pages.undo)
                if (pages.pageTurns) assertTrue(pages.pageWidth >= MobileSizing.TOOL)
                if (layout.phoneHeaderWidth - 2 * MobileSizing.RAIL_PADDING >= 7 * MobileSizing.TOOL)
                    assertTrue(pages.pageTurns)
                assertTrue(layout.barCapacity >= 4)
            }
            val fixed = if (layout.inlinePdfPen) 4 else 3
            assertTrue(layout.readerWidth >= (fixed + 1) * MobileSizing.TOOL)
            assertTrue(layout.readerCapacity >= (if (layout.inlinePdfPen) 3 else 4))
        }
    }
}
