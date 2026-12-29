package hehs.inkcanvas.qiqi.livescan

import android.Manifest
import android.app.Activity
import android.content.ComponentName
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Color
import android.graphics.Insets
import android.graphics.Rect
import android.net.Uri
import android.os.Build
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.view.WindowInsets
import hehs.inkcanvas.qiqi.ExchangeProvider
import hehs.inkcanvas.qiqi.InkStrings
import hehs.inkcanvas.qiqi.plugins.NativePluginRuntime
import hehs.inkcanvas.qiqi.plugins.PackageSource
import hehs.inkcanvas.qiqi.plugins.VisualizerPackageRequest
import hehs.inkcanvas.qiqi.plugins.VisualizerPackages
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract as Contract
import java.io.ByteArrayOutputStream
import java.util.Locale
import java.util.concurrent.TimeUnit
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.shadows.ShadowDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [29, 35], qualifiers = "w390dp-h840dp-port-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class VisualizerFlowTest {
    private val context get() = RuntimeEnvironment.getApplication()
    private val strings by lazy { InkStrings(context.assets, "zh-Hans", Locale.CHINA) }
    private fun tr(key: String) = strings.text(key)
    private val output by lazy { ExchangeProvider.create(context, "jpg") }

    private fun setup(install: Boolean = true) = Robolectric.buildActivity(LiveScanActivity::class.java,
        Contract.requestVisualizer(output, ::tr)).apply {
        val host = get()
        shadowOf(host.application).denyPermissions(Manifest.permission.CAMERA)
        if (install) {
            VisualizerPackages.install(host, PackageSource.BUNDLED, VisualizerPackageRequest().read(host, PackageSource.BUNDLED))
        }
        shadowOf(host).setCallingActivity(ComponentName(Contract.HOST, "${Contract.HOST}.MainActivity"))
        create().start().resume().visible()
        settle()
    }

    private fun settle() = shadowOf(Looper.getMainLooper()).idleFor(50, TimeUnit.MILLISECONDS)

    private fun await(ready: () -> Boolean) {
        val end = System.nanoTime() + TimeUnit.SECONDS.toNanos(5)
        while (System.nanoTime() < end) {
            settle()
            if (ready()) return
            Thread.sleep(8)
        }
        fail("No expected activity result")
    }

    private fun View.button(key: String): View? {
        if (visibility != View.VISIBLE) return null
        if (contentDescription == tr(key) && isClickable) return this
        if (this is ViewGroup) for (i in 0 until childCount) getChildAt(i).button(key)?.let { return it }
        return null
    }

    private fun View.tap(key: String) {
        val item = requireNotNull(button(key)) { "Missing ${tr(key)}" }
        assertTrue(item.isEnabled)
        assertTrue(item.performClick())
        settle()
    }

    @Suppress("DEPRECATION")
    @Test fun chooserBackAndStartActionsStayInsideSystemBarsAndCutouts() {
        val owner = setup()
        val host = owner.get()
        try {
            val group = host.findViewById<ViewGroup>(android.R.id.content)
            val panel = group.getChildAt(0) as VisualizerView
            val edges = Insets.of(28, 52, 13, 20)
            val builder = WindowInsets.Builder()
            if (Build.VERSION.SDK_INT >= 30) {
                builder.setInsets(WindowInsets.Type.systemBars(), edges)
            } else {
                // The activity decor can consume the stable inset before dispatching the system insets.
                builder.setStableInsets(Insets.NONE).setSystemWindowInsets(edges)
                    .setMandatorySystemGestureInsets(Insets.of(0, 0, 0, 20))
            }
            panel.dispatchApplyWindowInsets(builder.build())
            panel.measure(View.MeasureSpec.makeMeasureSpec(390, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(840, View.MeasureSpec.EXACTLY))
            panel.layout(0, 0, 390, 840)
            val safe = Rect(28, 52, 377, 820)
            for (key in listOf(Contract.BACK, Contract.START, Contract.GALLERY)) {
                val target = requireNotNull(panel.button(key))
                val bounds = Rect(0, 0, target.width, target.height)
                panel.offsetDescendantRectToMyCoords(target, bounds)
                assertTrue("$key at $bounds", safe.contains(bounds))
                assertTrue(target.height >= 48 && target.width >= 48)
            }
            assertNull(shadowOf(host).lastRequestedPermission)
        } finally { owner.pause().stop().destroy() }
    }

    @Test fun missingOrDisabledReleaseIsRejectedBeforePrompting() {
        val absent = setup(install = false)
        try {
            assertTrue(absent.get().isFinishing)
            assertNull(shadowOf(absent.get()).lastRequestedPermission)
        } finally { absent.pause().stop().destroy() }
        val runtime = NativePluginRuntime(context.getSharedPreferences("native-plugins", 0), { false }, {})
        runtime.setEnabled(NativePluginRuntime.VISUALIZER, false)
        val disabled = setup()
        try {
            assertTrue(disabled.get().isFinishing)
            assertNull(shadowOf(disabled.get()).lastRequestedPermission)
        } finally { disabled.pause().stop().destroy() }
    }

    @Test fun onlyAnExplicitStartRequestsPermissionAndDenialKeepsGalleryAvailable() {
        val owner = setup()
        val activity = owner.get()
        val shadow = shadowOf(activity)
        try {
            val root = activity.window.decorView
            assertNull(shadow.lastRequestedPermission)
            root.tap(Contract.START)
            val request = requireNotNull(shadow.lastRequestedPermission)
            assertArrayEquals(arrayOf(Manifest.permission.CAMERA), request.requestedPermissions)
            activity.onRequestPermissionsResult(request.requestCode, request.requestedPermissions,
                intArrayOf(android.content.pm.PackageManager.PERMISSION_DENIED))
            settle()
            assertFalse(activity.isFinishing)
            assertNotNull(root.button(Contract.GALLERY))
            assertNotNull(root.button(Contract.RETRY))
            root.tap(Contract.BACK)
            assertTrue(activity.isFinishing)
        } finally { owner.pause().stop().destroy() }
    }

    @Suppress("DEPRECATION")
    @Test fun localImageCanBeEditedAndInsertedWithoutCameraOrSharing() {
        val runtime = NativePluginRuntime(context.getSharedPreferences("native-plugins", 0), { false }, {})
        runtime.setEnabled(NativePluginRuntime.INKCAST, false)
        val owner = setup()
        val activity = owner.get()
        val shadow = shadowOf(activity)
        try {
            val root = activity.window.decorView
            val source = Uri.parse("content://example.test/synthetic.png")
            val image = Bitmap.createBitmap(480, 260, Bitmap.Config.ARGB_8888).apply { eraseColor(Color.CYAN) }
            val png = ByteArrayOutputStream().apply { image.compress(Bitmap.CompressFormat.PNG, 100, this) }.toByteArray()
            image.recycle()
            shadowOf(activity.contentResolver).registerInputStreamSupplier(source) { png.inputStream() }
            root.tap(Contract.GALLERY)
            val picker = shadow.nextStartedActivityForResult.intent
            assertEquals(Intent.ACTION_OPEN_DOCUMENT, picker.action)
            assertEquals("image/*", picker.type)
            shadow.receiveResult(picker, Activity.RESULT_OK, Intent().setData(source))
            await { root.button(Contract.INSERT)?.isEnabled == true }
            assertNull(root.button(Contract.SHARE))
            root.tap(Contract.ROTATE)
            activity.onBackPressed()
            settle()
            val confirm = requireNotNull(ShadowDialog.getLatestDialog())
            assertTrue(confirm.isShowing)
            confirm.window!!.decorView.tap(Contract.CANCEL)
            assertFalse(activity.isFinishing)
            root.tap(Contract.GALLERY)
            requireNotNull(ShadowDialog.getLatestDialog()).window!!.decorView.tap(Contract.DISCARD)
            val replacement = shadow.nextStartedActivityForResult.intent
            shadow.receiveResult(replacement, Activity.RESULT_CANCELED, null)
            settle()
            assertNotNull(root.button(Contract.INSERT))
            val outputBytes = ByteArrayOutputStream()
            shadowOf(activity.contentResolver).registerOutputStream(output, outputBytes)
            root.tap(Contract.INSERT)
            await { activity.isFinishing }
            assertEquals(Activity.RESULT_OK, shadow.resultCode)
            assertNull(shadow.lastRequestedPermission)
            val data = outputBytes.toByteArray()
            val result = requireNotNull(BitmapFactory.decodeByteArray(data, 0, data.size))
            assertEquals(260, result.width)
            assertEquals(480, result.height)
            result.recycle()
        } finally { owner.pause().stop().destroy() }
    }
}
