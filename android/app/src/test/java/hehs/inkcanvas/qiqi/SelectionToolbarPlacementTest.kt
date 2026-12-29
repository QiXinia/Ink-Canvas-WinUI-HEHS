package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.Vec
import org.junit.Assert.*
import org.junit.Test

class SelectionToolbarPlacementTest {
    private val safe = Box(9f, 12f, 351f, 604f)
    private val size = Vec(250f, 58f)
    private val topBar = Box(12f, 12f, 315f, 66f)
    private val bottomBar = Box(14f, 546f, 347f, 601f)

    @Test fun toolbarFollowsTheSelectionAndMakesRoomForEveryHandle() {
        val original = Box(105f, 142f, 241f, 234f)
        val later = Box(105f, 310f, 241f, 402f)
        fun place(selection: Box): Box {
            val handles = selection.corners() + Vec(selection.center.x, selection.top - 27f)
            return checkNotNull(placeSelectionToolbar(safe, selection, handles, listOf(topBar, bottomBar), size, 10f, 15f))
                .also { toolbar ->
                    assertEquals(size.x, toolbar.width, .01f)
                    assertEquals(size.y, toolbar.height, .01f)
                    assertTrue(toolbar.corners().all { it in safe })
                    assertFalse(toolbar.intersects(selection))
                    assertFalse(toolbar.intersects(topBar))
                    assertFalse(toolbar.intersects(bottomBar))
                    assertTrue(handles.none { toolbar.intersects(Box.at(it).inflated(14f)) })
                }
        }
        assertTrue(place(original).top > original.bottom)
        assertTrue(place(later).top > place(original).top)
    }

    @Test fun toolbarSitsAboveABottomSelectionWithoutMaskingRotation() {
        val selection = Box(86f, 441f, 292f, 523f)
        val rotation = Vec(189f, 413f)
        val toolbar = checkNotNull(placeSelectionToolbar(safe, selection, selection.corners() + rotation,
            listOf(topBar, bottomBar), size, 10f, 15f))
        assertTrue(toolbar.bottom < rotation.y - 15f)
        assertFalse(toolbar.intersects(bottomBar))
    }

    @Test fun toolbarWithNoRoomLeavesTheCanvasControlsAccessible() {
        val selection = Box(30f, 131f, 250f, 260f)
        assertNull(placeSelectionToolbar(safe, selection, emptyList(), listOf(safe), size, 10f, 15f))
        val split = Box(30f, 42f, 245f, 130f)
        assertNull(placeSelectionToolbar(split, selection, emptyList(), emptyList(), size, 10f, 15f))
    }
}
