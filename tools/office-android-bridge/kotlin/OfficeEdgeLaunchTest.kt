package hehs.inkcanvas.qiqi

import android.app.Activity
import android.content.ClipData
import android.content.Intent
import android.net.Uri
import android.os.Looper
import android.view.View
import hehs.inkcanvas.qiqi.features.FeatureWindow
import hehs.inkcanvas.qiqi.features.OfficeContract
import hehs.inkcanvas.qiqi.features.PagePreview
import org.json.JSONObject
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.annotation.LooperMode
import org.robolectric.shadows.ShadowDialog
import org.robolectric.shadows.ShadowToast
import java.io.File
import java.util.concurrent.TimeUnit

/** Enter through the exported Activity and the real Android picker callbacks. Only the providers and JS engine are simulated. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], shadows = [EdgeWebView::class])
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@LooperMode(LooperMode.Mode.PAUSED)
class OfficeEdgeLaunchTest {
    private val root = File(checkNotNull(System.getProperty("ink.bridgeRoot")))
    private val suite = checkNotNull(System.getProperty("ink.bridgeSuite"))
    private val output = File(root, "artifacts/current-android-office-bridge/$suite")
    private val main = shadowOf(Looper.getMainLooper())
    private val first = Uri.parse("content://classroom.invalid/document/431")
    private val next = Uri.parse("content://classroom.invalid/document/682")
    private val bad = Uri.parse("content://classroom.invalid/document/923")
    private val copy = Uri.parse("content://classroom.invalid/document/875")

    @Test @Config(qualifiers = "w280dp-h620dp-port-mdpi")
    fun narrowPhone() = exercise("phone", 280, 620, "slides-multipage.ppt", "word-breaks.docx")

    @Test @Config(qualifiers = "w840dp-h1280dp-port-mdpi")
    fun tablet() = exercise("tablet", 840, 1280, "word-breaks.doc", "slides-multipage.pptx")

    private fun launch(uri: Uri, name: String, share: Boolean): Intent {
        val kind = name.substringAfterLast('.')
        val mime = if (kind == "ppt") "application/mspowerpoint" else OfficeContract.types.getValue(kind)
        val intent = if (share) Intent(Intent.ACTION_SEND).setType(mime).apply {
            clipData = ClipData.newRawUri("Office", uri)
        } else Intent(Intent.ACTION_VIEW).setDataAndType(uri, mime)
        return intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
    }

    private fun await(stage: String, condition: () -> Boolean) {
        val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(45)
        do {
            main.idleFor(10, TimeUnit.MILLISECONDS)
            if (condition()) return
            Thread.sleep(5)
        } while (System.nanoTime() < deadline)
        val latest = ShadowDialog.getLatestDialog()
        error("MainActivity timed out at $stage, dialog ${latest?.javaClass?.simpleName} " +
            "visible ${latest?.isShowing}, message ${ShadowToast.getTextOfLatestToast()}")
    }

    private fun exercise(profile: String, width: Int, height: Int, initial: String, replacement: String) {
        check(suite == "full" || suite == "smoke")
        val folder = File(output, "launch/$profile")
        check(folder.isDirectory || folder.mkdirs())
        val tablet = profile == "tablet"
        val cold = launch(first, initial, tablet)
        val hot = launch(next, replacement, !tablet)
        val controller = Robolectric.buildActivity(MainActivity::class.java, cold)
        val owner = controller.get()
        val activity = shadowOf(owner)
        val resolver = shadowOf(owner.contentResolver)
        fun label(key: String) = owner.str(key)
        fun sheet() = checkNotNull(ShadowDialog.getLatestDialog().window).decorView
        fun acceptSwitch(request: Intent) {
            controller.newIntent(request)
            val open = label("board.more.openTooltip")
            await("switch confirmation") { sheet().button(open) != null }
            sheet().tap(open)
            main.idle()
        }
        fun saveResult(uri: Uri) {
            val picker = checkNotNull(activity.nextStartedActivityForResult).intent
            check(picker.action == Intent.ACTION_CREATE_DOCUMENT && picker.type == "application/pdf")
            check(picker.getStringExtra(Intent.EXTRA_TITLE)?.endsWith(".pdf") == true)
            controller.pause()
            activity.receiveResult(picker, Activity.RESULT_OK, Intent().setData(uri))
            controller.resume()
            main.idle()
        }
        output.reviewedSamples().use { archive ->
            resolver.registerInputStreamSupplier(first) { archive.getInputStream(archive.getEntry(initial)) }
            resolver.registerInputStreamSupplier(next) { archive.getInputStream(archive.getEntry(replacement)) }
            resolver.registerInputStreamSupplier(bad) {
                archive.getInputStream(archive.getEntry(replacement)).use { it.readNBytes(16).inputStream() }
            }
            resolver.registerOutputStreamSupplier(copy) { File(folder, "annotated.pdf").outputStream() }
            resolver.registerOutputStreamSupplier(first) { error("Attempted to overwrite the original") }
            EdgeHost(root, folder).use { host ->
                EdgeWebView.host = host
                owner.preferences.edit().putString("locale", "zh-Hans").commit()
                controller.setup()
                try {
                    check(owner.incomingDocument(owner.intent)?.uri == first) {
                        "Missing cold attachment ${owner.intent.action} ${owner.intent.type} " +
                            "flags ${owner.intent.flags} clips ${owner.intent.clipData?.itemCount}"
                    }
                    await("cold entry") {
                        check(ShadowToast.getTextOfLatestToast() != label("app.office.rendererNotReady")) {
                            "Reader failed to initialize at ${owner.layout}; attached ${owner.chrome.isAttachedToWindow}"
                        }
                        ShadowDialog.getLatestDialog() is FeatureWindow
                    }
                    val dialog = ShadowDialog.getLatestDialog() as FeatureWindow
                    val panel = dialog.panel
                    val preview = panel.views().filterIsInstance<PagePreview>().single()
                    val ink = checkNotNull(preview.ink)
                    fun onPage(number: Int) = preview.isEnabled &&
                        preview.contentDescription == owner.str("app.shell.coursewarePage", number)
                    fun resize(w: Int, h: Int) {
                        val orientation = if (w < h) "port" else "land"
                        RuntimeEnvironment.setQualifiers("w${w}dp-h${h}dp-$orientation-mdpi")
                        owner.onConfigurationChanged(owner.resources.configuration)
                        val viewport = owner.chrome.parent as View
                        viewport.layoutParams = viewport.layoutParams.apply { this.width = w; this.height = h }
                        repeat(2) {
                            viewport.measure(View.MeasureSpec.makeMeasureSpec(w, View.MeasureSpec.EXACTLY),
                                View.MeasureSpec.makeMeasureSpec(h, View.MeasureSpec.EXACTLY))
                            viewport.layout(0, 0, w, h)
                            main.idle()
                        }
                        check(owner.layout.width == w && owner.layout.height == h)
                    }
                    fun capture(mode: String) {
                        val bounds = checkNotNull(dialog.window).attributes
                        panel.capture(bounds.width, bounds.height, File(folder, "$mode.png"))
                        check(preview.width >= 160 && preview.height >= 90) { "Reading area ${preview.width}×${preview.height}" }
                        panel.views().filter { it.isClickable && !it.contentDescription.isNullOrEmpty() }.forEach {
                            check(it.width >= 44 && it.height >= 44) { "Small target ${it.contentDescription} ${it.width}×${it.height}" }
                        }
                    }
                    await("first page") { onPage(1) }
                    owner.board.insertText("Classroom")
                    val before = owner.board.snapshot().document
                    resize(width, height)
                    capture("portrait")
                    panel.tap(label("app.courseware.nextPage"))
                    await("second page") { onPage(2) }
                    panel.tap(label("app.webAnnotation.annotate"))
                    main.idle()
                    drawReaderInk(preview)
                    val marked = ink.snapshot()
                    check(ink.dirty && marked.pages == setOf(1))
                    resize(height, width)
                    capture("landscape")
                    controller.pause().stop().restart().start().resume()
                    main.idle()
                    check(onPage(2) && ink.snapshot().sameAs(marked))
                    // A broken replacement must leave both the renderer and editable ink on the old document.
                    acceptSwitch(launch(bad, replacement, !tablet))
                    sheet().tap(label("dialogs.common.discardChanges"))
                    await("bad document rollback") { host.calls["discard"] == 1 && onPage(2) }
                    check(ink.dirty && ink.snapshot().sameAs(marked))
                    panel.tap(label("app.courseware.previousPage"))
                    await("rollback navigation") { onPage(1) }
                    panel.tap(label("app.courseware.nextPage"))
                    await("back to ink") { onPage(2) }
                    resize(width, height)
                    capture("restored")
                    acceptSwitch(hot)
                    sheet().tap(label("dialogs.common.cancel"))
                    main.idle()
                    check(onPage(2) && ink.snapshot().sameAs(marked))
                    val save = label("app.menu.saveAnnotatedPdf")
                    panel.tap(save)
                    saveResult(first)
                    check(ink.dirty && ink.snapshot().sameAs(marked))
                    acceptSwitch(hot)
                    sheet().tap(save)
                    saveResult(copy)
                    await("save and replace") { host.calls["commit"] == 2 && onPage(1) }
                    check(!ink.dirty && !ink.active && ink.snapshot().pages.isEmpty())
                    check(owner.board.snapshot().document == before && owner.hasUnsavedBoard)
                    capture("replacement")
                    dialog.cancel()
                    main.idle()
                    check(!dialog.isShowing && host.browser.parent == null && shadowOf(host.browser).wasDestroyCalled())
                    File(folder, "host.json").writeText(host.metadata.put("calls", JSONObject(host.calls))
                        .put("initial", initial).put("replacement", replacement)
                        .put("cold", cold.action).put("hot", hot.action).put("inkPage", 2).toString(2))
                    println("MainActivity $profile $initial -> $replacement")
                } finally { controller.pause().stop().destroy() }
            }
        }
    }
}
