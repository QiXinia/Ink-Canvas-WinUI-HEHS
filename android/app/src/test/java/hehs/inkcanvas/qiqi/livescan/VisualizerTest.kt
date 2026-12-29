package hehs.inkcanvas.qiqi.livescan

import android.app.Activity
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Rect
import android.graphics.RectF
import android.hardware.camera2.CaptureRequest
import android.net.Uri
import android.util.Range
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import hehs.inkcanvas.qiqi.plugins.PackageSource
import hehs.inkcanvas.qiqi.plugins.VisualizerPackageRequest
import hehs.inkcanvas.qiqi.plugins.VisualizerPackages
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract as Contract
import java.io.ByteArrayOutputStream
import java.io.File
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w390dp-h840dp-port-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class VisualizerTest {
    private val uri = Uri.parse("content://hehs.inkcanvas.qiqi.exchange/19d97cb1-f6b6-43ba-af93-941e1b141e66.jpg")
    private val names = mapOf(Contract.VISUALIZER to "Document Camera", Contract.BACK to "Back",
        Contract.START to "Start camera", Contract.COLOR to "Ink", Contract.WIDTH to "Line width", Contract.CAPTURE to "Capture",
        Contract.FREEZE to "Freeze", Contract.LIVE to "Live", Contract.RESUME to "Resume live", Contract.TORCH to "Fill light",
        Contract.ROTATE to "Rotate", Contract.MIRROR to "Mirror", Contract.INSERT to "Insert on board", Contract.SHARE to "Share to PC",
        Contract.GALLERY to "Open image", Contract.RETRY to "Retry camera", Contract.UNDO to "Undo", Contract.ANNOTATE to "Annotate",
        Contract.CAMERA_SWITCH to "Switch camera", Contract.ZOOM_IN to "Zoom in", Contract.ZOOM_OUT to "Zoom out")
    private fun name(key: String) = names[key] ?: key.substringAfterLast('.')
    private fun request() = Contract.requestVisualizer(uri, ::name)

    @Test fun visualizerAddsControlsToThePrivateScannerContract() {
        val original = requireNotNull(Contract.validate(Contract.request(uri, ::name)) { true })
        val extended = requireNotNull(Contract.validate(request()) { it == uri })
        assertFalse(original.visualizer)
        assertTrue(extended.visualizer)
        assertEquals(original.labels, extended.labels.filterKeys(original.labels::containsKey))
        assertEquals("Insert on board", extended.labels[Contract.INSERT])
        assertNull(Contract.validate(request()) { false })
        assertNull(Contract.validate(request().putStringArrayListExtra("${Contract.PLUGIN}.VISUALIZER_LABELS", arrayListOf("too short"))) { true })
    }

    @Test fun mirroredTapFocusAndMeteringStayWithinTheCropRegion() {
        val raw = CameraFormats.sensorPoint(CameraPoint(.2f, .3f), 90, mirrored = true)
        assertEquals(.3f, raw.x, 1e-6f)
        assertEquals(.2f, raw.y, 1e-6f)
        val crop = Rect(1000, 750, 3000, 2250)
        val nearEdge = LiveCamera.meteringRegion(crop, CameraPoint(.99f, 0f))
        assertTrue(crop.contains(nearEdge.rect))
        assertEquals(crop.top, nearEdge.y)
        assertEquals(crop.right, nearEdge.rect.right)
    }

    @Test fun annotationsRotateWithTheFullResolutionImageAndUndoRestoresItsPixels() {
        val source = Bitmap.createBitmap(800, 400, Bitmap.Config.ARGB_8888).apply { eraseColor(Color.WHITE) }
        val photo = VisualizerPhoto(source, initialRotation = 0, initialMirror = false)
        val canvas = RectF(0f, 0f, 400f, 800f)
        assertTrue(photo.start(CameraPoint(.25f, .25f)))
        photo.append(CameraPoint(.75f, .25f))
        photo.end()
        photo.rotate()
        photo.flip()
        assertEquals(CameraPoint(.5f, .25f), photo.point(canvas, 100f, 400f))
        fun export() = ByteArrayOutputStream().use { stream ->
            photo.write(stream, 4096, 99)
            val bytes = stream.toByteArray()
            requireNotNull(BitmapFactory.decodeByteArray(bytes, 0, bytes.size))
        }
        val image = export()
        assertEquals(400, image.width)
        assertEquals(800, image.height)
        val stroke = image.getPixel(100, 400)
        assertTrue(Color.red(stroke) > 140 && Color.green(stroke) < 120)
        assertEquals(Color.WHITE, image.getPixel(300, 400))
        photo.undo()
        assertFalse(photo.annotated)
        val clean = export()
        assertEquals(Color.WHITE, clean.getPixel(100, 400))
        source.recycle()
        image.recycle()
        clean.recycle()
    }

    @Test fun eachStrokeKeepsItsPackageColorAndWidthAfterTransformUndoAndSnapshot() {
        val context = org.robolectric.RuntimeEnvironment.getApplication()
        val pack = VisualizerPackages.verify(VisualizerPackageRequest().read(context, PackageSource.BUNDLED), PackageSource.BUNDLED)
        val source = Bitmap.createBitmap(800, 800, Bitmap.Config.ARGB_8888).apply { eraseColor(Color.WHITE) }
        val photo = VisualizerPhoto(source, 0, false)
        fun line(y: Float, color: Int, width: Int) {
            assertTrue(photo.start(CameraPoint(.25f, y), pack.palette[color], pack.strokeWidths[width]))
            photo.append(CameraPoint(.75f, y))
            assertTrue(photo.end())
        }
        line(.25f, 2, 2)
        line(.75f, 3, 0)
        photo.rotate()
        photo.flip()
        val snapshot = photo.copyForOutput()
        photo.undo()
        val result = Bitmap.createBitmap(800, 800, Bitmap.Config.ARGB_8888)
        val area = RectF(0f, 0f, 800f, 800f)
        snapshot.draw(Canvas(result), area)
        assertEquals(pack.palette[2], result.getPixel(202, 400))
        assertEquals(pack.palette[3], result.getPixel(600, 400))
        assertEquals(Color.WHITE, result.getPixel(602, 400))
        photo.draw(Canvas(result), area)
        assertEquals(Color.WHITE, result.getPixel(600, 400))
        assertTrue(photo.edited)
        photo.undo()
        assertTrue(photo.edited)
        photo.flip()
        repeat(3) { photo.rotate() }
        assertFalse(photo.edited)
        source.recycle()
        result.recycle()
    }

    @Test fun phoneAndTabletKeepLiveFrozenAndFallbackActionsWithinReach() {
        val controller = Robolectric.buildActivity(Activity::class.java).setup()
        val labels = requireNotNull(Contract.validate(request()) { true }).labels
        val actions = mutableListOf<VisualizerAction>()
        val data = VisualizerPackageRequest().read(controller.get(), PackageSource.BUNDLED)
        val pack = VisualizerPackages.verify(data, PackageSource.BUNDLED)
        val panel = VisualizerView(controller.get(), labels, false, { actions += it }, {}, {}, {}, pack)
        val size = FrameSize(1280, 960)
        val lens = Lens("0", CameraFormats(size, FrameSize(1600, 1200), null), false, 90,
            CaptureRequest.CONTROL_AF_MODE_AUTO, Range(-2, 2), 3f, Rect(0, 0, 4000, 3000), torch = true)
        val source = Bitmap.createBitmap(800, 600, Bitmap.Config.ARGB_8888)
        val document = Canvas(source)
        document.drawColor(0xfffffcf4.toInt())
        val ink = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xff193a50.toInt(); textSize = 34f; strokeWidth = 3f }
        document.drawText("Measuring water levels", 67f, 88f, ink)
        ink.textSize = 20f
        document.drawText("Evidence sample", 67f, 135f, ink)
        for (row in 0..4) document.drawLine(69f, 208f + row * 64, 715f, 208f + row * 64, ink)
        for (column in 0..3) document.drawLine(69f + column * 215, 208f, 69f + column * 215, 464f, ink)
        ink.textSize = 18f
        document.drawText("Time", 88f, 247f, ink)
        document.drawText("Depth (mm)", 302f, 247f, ink)
        document.drawText("Change", 518f, 247f, ink)
        document.drawText("09:15", 88f, 311f, ink)
        document.drawText("24.6", 302f, 311f, ink)
        document.drawText("+0.8", 518f, 311f, ink)
        val frozen = VisualizerPhoto(source, 0, false).apply {
            start(CameraPoint(.37f, .54f))
            for ((x, y) in listOf(.41f to .56f, .46f to .55f, .68f to .54f, .72f to .51f)) append(CameraPoint(x, y))
            end()
        }
        val dimensions = listOf(390 to 840, 1024 to 768, 325 to 370, 830 to 340, 360 to 240, 240 to 360, 414 to 896, 360 to 780)
        fun layout(w: Int, h: Int) {
            // Simulate asymmetric display cutout and gesture insets without changing the fixture DPI.
            when (w to h) {
                414 to 896 -> panel.setPadding(17, 33, 35, 46)
                360 to 780 -> panel.setPadding(6, 28, 6, 36)
                else -> panel.setPadding(0, 0, 0, 0)
            }
            panel.orient(size, if (w > h) 0 else 90, false, 0, false)
            panel.measure(View.MeasureSpec.makeMeasureSpec(w, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(h, View.MeasureSpec.EXACTLY))
            panel.layout(0, 0, w, h)
        }
        fun button(root: View, label: String): View? {
            if (root.contentDescription == label) return root
            if (root is ViewGroup) for (index in 0 until root.childCount) {
                button(root.getChildAt(index), label)?.let { return it }
            }
            return null
        }
        for ((w, h) in dimensions) {
            panel.state(lens, true, false, true, true, 1.5f, null, false, null)
            layout(w, h)
            assertTrue(panel.preview.height > 0 && panel.preview.width > 0)
            val freeze = requireNotNull(button(panel, name(Contract.FREEZE)))
            assertTrue(freeze.isEnabled && freeze.width >= 44 && freeze.height >= 44)
            assertTrue(requireNotNull(button(panel, name(Contract.TORCH))).isSelected)
            freeze.performClick()
            panel.state(lens, false, false, true, false, 1f, frozen, true, null)
            layout(w, h)
            val annotation = requireNotNull(button(panel, name(Contract.ANNOTATE))) as ViewGroup
            assertTrue(annotation.isSelected)
            val caption = annotation.getChildAt(1) as TextView
            val layout = requireNotNull(caption.layout)
            if (w >= 320) {
                assertTrue("annotation hit area at ${w}x$h", annotation.width >= 60)
                for (line in 0 until layout.lineCount) {
                    assertEquals("annotation label at ${w}x$h", 0, layout.getEllipsisCount(line))
                }
            }
            val stage = panel.preview.parent as View
            assertTrue("preview height at ${w}x$h", stage.height >= 96)
            fun viewport(root: View) = Rect(0, 0, root.width, root.height).apply {
                panel.offsetDescendantRectToMyCoords(root, this)
            }
            val safe = Rect(panel.paddingLeft, panel.paddingTop, w - panel.paddingRight, h - panel.paddingBottom)
            assertTrue(safe.contains(viewport(stage)))
            assertTrue(safe.contains(viewport(requireNotNull(button(panel, name(Contract.BACK))))))
            if (w >= 320 && h >= 325) {
                for (key in pack.frozen) {
                    val kind = VisualizerAction.fromControl(key)
                    val bounds = viewport(requireNotNull(button(panel, name(kind.label))))
                    assertTrue("$kind at ${w}x$h $bounds", safe.contains(bounds))
                    assertFalse(Rect.intersects(viewport(stage), bounds))
                }
            }
            requireNotNull(button(panel, name(Contract.INSERT))).performClick()
            System.getProperty("ink.evidence")?.let { root ->
                val screenshot = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888)
                panel.draw(Canvas(screenshot))
                File(root, "visualizer-frozen-${w}x$h.png").apply { parentFile?.mkdirs() }.outputStream().use {
                    screenshot.compress(Bitmap.CompressFormat.PNG, 100, it)
                }
                screenshot.recycle()
            }
            panel.state(null, false, false, false, false, 1f, null, false, "Camera unavailable")
            layout(w, h)
            assertNull(button(panel, name(Contract.FREEZE)))
            requireNotNull(button(panel, name(Contract.RETRY))).performClick()
            requireNotNull(button(panel, name(Contract.GALLERY))).performClick()
        }
        assertEquals(dimensions.flatMap { listOf(VisualizerAction.FREEZE, VisualizerAction.INSERT,
            VisualizerAction.RETRY, VisualizerAction.GALLERY) }, actions)
        source.recycle()
        controller.pause().stop().destroy()
    }
}
