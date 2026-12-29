package hehs.inkcanvas.qiqi.livescan

import android.Manifest
import android.app.Activity
import android.content.ClipData
import android.content.ComponentName
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Rect
import android.hardware.camera2.CaptureRequest
import android.net.Uri
import android.util.Range
import android.view.View
import android.view.ViewGroup
import hehs.inkcanvas.qiqi.ExchangeProvider
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract as Contract
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w390dp-h840dp-port-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class LiveScanTest {
    private val output = Uri.parse("content://hehs.inkcanvas.qiqi.exchange/19d97cb1-f6b6-43ba-af93-941e1b141e66.jpg")
    private fun request() = Contract.request(output) { if (it == Contract.LIVE) "实时" else it.substringAfterLast('.') }

    @Test fun refusesUntrustedLaunchBeforePermissionPrompt() {
        val activity = Robolectric.buildActivity(LiveScanActivity::class.java, request()).create()
        try {
            assertTrue(activity.get().isFinishing)
            assertNull(shadowOf(activity.get()).lastRequestedPermission)
            assertEquals(Activity.RESULT_CANCELED, shadowOf(activity.get()).resultCode)
        } finally { activity.destroy() }
    }

    @Suppress("DEPRECATION")
    @Test fun privateHostCanAskOnceAndRefusalReturnsWithoutStartingAnotherCamera() {
        val owner = Robolectric.buildActivity(LiveScanActivity::class.java, request())
        val activity = owner.get()
        val shadow = shadowOf(activity)
        val target = ExchangeProvider.file(activity, output)
        target.parentFile!!.mkdirs()
        assertTrue(target.createNewFile())
        shadow.setCallingActivity(ComponentName(Contract.HOST, "${Contract.HOST}.MainActivity"))
        shadowOf(activity.application).denyPermissions(Manifest.permission.CAMERA)
        owner.create()
        try {
            assertFalse(activity.isFinishing)
            val prompt = requireNotNull(shadow.lastRequestedPermission)
            assertArrayEquals(arrayOf(Manifest.permission.CAMERA), prompt.requestedPermissions)
            // The system permission dialog is itself an activity-for-result. Consume that one request.
            val permissionActivity = requireNotNull(shadow.nextStartedActivityForResult)
            assertEquals("android.content.pm.action.REQUEST_PERMISSIONS", permissionActivity.intent.action)
            assertEquals(prompt.requestCode, permissionActivity.requestCode)
            assertNull(shadow.nextStartedActivityForResult)
            activity.onRequestPermissionsResult(prompt.requestCode, prompt.requestedPermissions,
                intArrayOf(PackageManager.PERMISSION_DENIED))
            assertTrue(activity.isFinishing)
            assertEquals(Activity.RESULT_CANCELED, shadow.resultCode)
            assertNull(shadow.nextStartedActivityForResult)
        } finally { owner.destroy() }
    }

    @Test fun unexpectedHostActivityDoesNotReachTheCamera() {
        val owner = Robolectric.buildActivity(LiveScanActivity::class.java, request())
        val activity = owner.get()
        val target = ExchangeProvider.file(activity, output)
        target.parentFile!!.mkdirs()
        assertTrue(target.createNewFile())
        shadowOf(activity).setCallingActivity(ComponentName(Contract.HOST, "${Contract.HOST}.OtherActivity"))
        owner.create()
        try {
            assertTrue(activity.isFinishing)
            assertNull(shadowOf(activity).lastRequestedPermission)
        } finally { owner.destroy() }
    }

    @Test fun rejectsMissingAndNonemptyOutputBeforeAskingForPermission() {
        for (exists in listOf(false, true)) {
            val owner = Robolectric.buildActivity(LiveScanActivity::class.java, request())
            val activity = owner.get()
            val target = ExchangeProvider.file(activity, output)
            if (exists) {
                target.parentFile!!.mkdirs()
                target.writeText("keep")
            }
            shadowOf(activity).setCallingActivity(ComponentName(Contract.HOST, "${Contract.HOST}.MainActivity"))
            owner.create()
            try {
                assertTrue(activity.isFinishing)
                assertNull(shadowOf(activity).lastRequestedPermission)
                if (exists) assertEquals("keep", target.readText())
            } finally { owner.destroy() }
        }
    }

    @Test fun acceptsOnlyAPrivateRequestWithoutGrantsForOneHostJpeg() {
        val intent = request()
        assertEquals(0, intent.flags)
        assertEquals(Contract.HOST, intent.component?.packageName)
        assertEquals(output, Contract.validate(intent) { it == output }?.output)
        assertNull(Contract.validate(request()) { false })
        fun rejected(change: Intent.() -> Unit) = assertNull(Contract.validate(request().apply(change)) { true })
        rejected { addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION) }
        rejected { addFlags(Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION) }
        rejected { addFlags(Intent.FLAG_GRANT_PREFIX_URI_PERMISSION) }
        rejected { addFlags(Intent.FLAG_GRANT_WRITE_URI_PERMISSION) }
        rejected { action = Intent.ACTION_VIEW }
        rejected { component = ComponentName(Contract.PLUGIN, "untrusted") }
        rejected { clipData!!.addItem(ClipData.Item(output)) }
        rejected { data = output }
        rejected { replaceExtras(null as android.os.Bundle?) }
        for (raw in listOf("file:///cache/photo.jpg", "$output?debug=true", "$output#one",
                output.toString().replace(".jpg", ".png"), output.toString().replace(".exchange", ".other"),
                output.toString().replace(".exchange/", ".exchange/../"))) {
            val uri = Uri.parse(raw)
            assertThrows(IllegalArgumentException::class.java) { Contract.request(uri) { it } }
            rejected { clipData = ClipData("Photo", arrayOf("image/jpeg"), ClipData.Item(uri)) }
        }
    }

    @Test fun previewControlsRotateAndLockUntilTheFirstFrame() {
        val owner = Robolectric.buildActivity(Activity::class.java).setup()
        try {
            val pressed = mutableListOf<Action>()
            val labels = requireNotNull(Contract.validate(request()) { true }).labels
            val panel = LiveView(owner.get(), labels) { pressed.add(it) }
            val size = FrameSize(1280, 960)
            val lens = Lens("0", CameraFormats(size, FrameSize(4000, 3000), null), false, 90,
                CaptureRequest.CONTROL_AF_MODE_AUTO, Range(-2, 2), 3f, Rect(0, 0, 4000, 3000), 1f / 3)
            fun layout(w: Int, h: Int) {
                panel.orient(size, if (h > w) 90 else 0, false)
                panel.measure(View.MeasureSpec.makeMeasureSpec(w, View.MeasureSpec.EXACTLY),
                    View.MeasureSpec.makeMeasureSpec(h, View.MeasureSpec.EXACTLY))
                panel.layout(0, 0, w, h)
                assertTrue(panel.preview.height > 0 && panel.preview.width > 0)
                val ratio = panel.preview.width.toDouble() / panel.preview.height
                assertEquals(if (h > w) 0.75 else 4.0 / 3, ratio, 0.015)
            }
            fun buttons(v: View): List<View> = if (v is ViewGroup) (0 until v.childCount).flatMap { buttons(v.getChildAt(it)) }
                else listOf(v).filter { it.isClickable }
            layout(390, 840)
            assertEquals(1, buttons(panel).count { it.isEnabled })
            panel.state(lens, true, true, 1, 1.5f)
            for ((w,h) in listOf(390 to 840, 840 to 390, 240 to 360, 360 to 240, 1024 to 768)) {
                layout(w, h)
                assertEquals(8, buttons(panel).size)
                assertTrue(buttons(panel).all { it.isEnabled && it.width >= 48 && it.height >= 48 && !it.contentDescription.isNullOrEmpty() })
                panel.outline(doubleArrayOf(.08, .11, .91, .1, .94, .86, .09, .91))
                System.getProperty("ink.evidence")?.let { root ->
                    val image = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888)
                    panel.draw(Canvas(image))
                    File(root, "live-preview-${w}x$h.png").apply { parentFile?.mkdirs() }.outputStream().use {
                        image.compress(Bitmap.CompressFormat.PNG, 100, it)
                    }
                    image.recycle()
                }
            }
            buttons(panel).first { it.contentDescription == labels[Contract.CAPTURE] }.performClick()
            assertEquals(listOf(Action.SHUTTER), pressed)
            panel.state(lens, false, true, 0, 1f)
            assertEquals(1, buttons(panel).count { it.isEnabled })
        } finally { owner.pause().stop().destroy() }
    }
}
