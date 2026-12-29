package hehs.inkcanvas.qiqi.board

import android.graphics.Bitmap
import android.graphics.Color
import java.io.ByteArrayOutputStream
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class BoardSelectionImageTest {
    @Test fun exportKeepsSelectedLayerOrderAndLeavesUnselectedOverlapsAndPaperTransparent() {
        val paper = picture("page", Color.YELLOW, Box(0f, 0f, 200f, 200f), 0)
            .copy(isPageBackground = true, locked = true)
        val line = Stroke(listOf(Sample(Vec(32f, 50f), width = 10f), Sample(Vec(72f, 50f), width = 10f)),
            InkStyle(Color.RED, 10f, InkTaper.NONE), order = 1L, id = "line")
        val selected = picture("selected", Color.BLUE, Box(48f, 35f, 74f, 78f), 2)
            .copy(transform = Affine.translate(Vec(1f, 0f)))
        val unselected = picture("unselected", Color.GREEN, Box(0f, 30f, 200f, 59f), 3)
        val locked = picture("locked", Color.MAGENTA, Box(28f, 35f, 46f, 80f), 4).copy(locked = true)
        val hidden = line.copy(layer = 1, id = "hidden", style = line.style.copy(color = Color.CYAN))
        val page = BoardPage(listOf(unselected, paper, hidden, selected, locked, line), layers = 2,
            paper = BoardBackground.GRID, view = Affine.scale(3f).then(Affine.translate(Vec(60f, 30f))))
        val image = requireNotNull(BoardSelectionImage.capture(page, setOf("page", "hidden", "locked", "line", "selected")))
        val bitmap = image.render()
        try {
            assertEquals(60, bitmap.width)
            assertEquals(53, bitmap.height)
            assertEquals(Color.RED, bitmap.getPixel(10, 15))
            assertEquals(Color.BLUE, bitmap.getPixel(30, 15))
            assertEquals(Color.BLUE, bitmap.getPixel(30, 38))
            assertEquals(Color.TRANSPARENT, bitmap.getPixel(10, 39))
            assertEquals(Color.TRANSPARENT, bitmap.getPixel(59, 52))
        } finally { bitmap.recycle() }
        assertNull(BoardSelectionImage.capture(page, setOf("page", "locked", "hidden")))
        assertNull(BoardSelectionImage.capture(page, emptySet()))
    }

    @Test fun veryWideSelectionsScaleUniformlyAndStillIncludeTheirFarEdge() {
        val red = picture("far-left", Color.RED, Box(-40_000f, 0f, -39_600f, 350f), 1)
        val blue = picture("far-right", Color.BLUE, Box(39_600f, 0f, 40_000f, 350f), 2)
        val image = requireNotNull(BoardSelectionImage.capture(BoardPage(listOf(red, blue)), setOf(red.id, blue.id)))
        val bitmap = image.render()
        try {
            assertEquals(8192, bitmap.width)
            assertTrue(bitmap.height in 30..40)
            assertEquals(Color.RED, bitmap.getPixel(15, 15))
            assertEquals(Color.BLUE, bitmap.getPixel(8170, 15))
            assertEquals(Color.TRANSPARENT, bitmap.getPixel(4096, 15))
        } finally { bitmap.recycle() }
    }

    private fun picture(id: String, color: Int, box: Box, order: Long): BoardObject {
        val pixel = Bitmap.createBitmap(2, 2, Bitmap.Config.ARGB_8888)
        val data = try {
            pixel.eraseColor(color)
            ByteArrayOutputStream().also { output -> assertTrue(pixel.compress(Bitmap.CompressFormat.PNG, 100, output)) }.toByteArray()
        } finally { pixel.recycle() }
        return BoardObject(ObjectKind.IMAGE, box, data = data, id = id, order = order)
    }
}
