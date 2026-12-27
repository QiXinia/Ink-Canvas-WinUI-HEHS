package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.Canvas
import android.net.Uri
import android.os.Looper
import android.view.InputDevice
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.ImageView
import hehs.inkcanvas.qiqi.board.BoardObject
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.features.FeatureWindow
import hehs.inkcanvas.qiqi.features.OfficeReader
import hehs.inkcanvas.qiqi.features.PagePreview
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.annotation.LooperMode
import org.robolectric.shadows.ShadowDialog
import java.io.File
import java.util.concurrent.TimeUnit
import javax.crypto.KeyGenerator

/** Use Android views, the default OfficeReader connection and a synthetic document picker. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], shadows = [EdgeWebView::class])
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@LooperMode(LooperMode.Mode.PAUSED)
class OfficeEdgeReaderTest {
    private val root = File(checkNotNull(System.getProperty("ink.bridgeRoot")))
    private val suite = checkNotNull(System.getProperty("ink.bridgeSuite"))
    private val output = File(root, "artifacts/current-android-office-bridge/$suite")

    @Test @Config(qualifiers = "w390dp-h844dp-port-mdpi")
    fun phone() = exercise("phone", 390, 844, "doc", "pptx", "pps")

    @Test @Config(qualifiers = "w1280dp-h800dp-land-mdpi")
    fun tablet() = exercise("tablet", 1280, 800, "docx", "ppt", "ppsx")

    private fun exercise(profile: String, width: Int, height: Int, vararg formats: String) {
        check(suite in setOf("smoke", "full"))
        output.reviewedSamples().use { source ->
            val rows = JSONArray(source.getInputStream(source.getEntry("manifest.json")).bufferedReader().use { it.readText() })
            for (kind in formats) {
                if (suite == "smoke" && kind.startsWith("pps")) continue
                val name = (if (kind.startsWith("doc")) "word-breaks." else "slides-multipage.") + kind
                val row = (0 until rows.length()).map { rows.getJSONObject(it) }.single { it.getString("name") == name }
                val folder = File(output, "$profile/$name")
                check(folder.isDirectory || folder.mkdirs())
                val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
                try {
                    val owner = controller.get()
                    val evidence = checkNotNull(output.parentFile).canonicalFile.toPath()
                    check(owner.cacheDir.canonicalFile.toPath().startsWith(evidence))
                    owner.preferences.edit().putString("locale", "zh-Hans").commit()
                    owner.reloadAppearance()
                    val layout = BoardLayout.forSize(width, height)
                    val messages = mutableListOf<String>()
                    val input = Uri.parse("content://office.invalid/samples/$name")
                    val target = Uri.parse("content://office.invalid/exports/$name.pdf")
                    val resolver = shadowOf(owner.contentResolver)
                    resolver.registerInputStreamSupplier(input) { source.getInputStream(source.getEntry(name)) }
                    resolver.registerOutputStreamSupplier(target) { File(folder, "annotated.pdf").outputStream() }
                    val host = object : FeatureHost by owner {
                        override val layout = layout
                        override fun message(text: String) { messages.add(text) }
                        override fun saveAs(name: String, mime: String, result: (Uri?) -> Unit) {
                            check(mime == "application/pdf" && name.endsWith(".pdf"))
                            result(target)
                        }
                    }
                    // AndroidKeyStore is unavailable in desktop Robolectric. Keep draft keys per test.
                    val key = KeyGenerator.getInstance("AES").generateKey()
                    val store = PageInkStore({ File(owner.cacheDir, "test-draft") }, { key })
                    EdgeHost(root, folder).use { edge ->
                        EdgeWebView.host = edge
                        OfficeReader(host, store = store) {}.use { reader ->
                            reader.open(input)
                            val dialog = ShadowDialog.getLatestDialog() as FeatureWindow
                            val boardImages = checkReader(dialog, host, folder, row, messages)
                            edge.metadata.put("boardImages", boardImages)
                        }
                        check(edge.browser.parent == null && shadowOf(edge.browser).wasDestroyCalled())
                        File(folder, "host.json").writeText(edge.metadata.put("calls", JSONObject(edge.calls))
                            .put("width", width).put("height", height).put("name", name).toString(2))
                    }
                    println("OfficeReader $profile $name")
                } finally { controller.pause().stop().destroy() }
            }
        }
    }

    private fun checkReader(
        dialog: FeatureWindow, host: FeatureHost, folder: File, source: JSONObject, messages: MutableList<String>
    ): JSONArray {
        val panel = dialog.panel
        val size = checkNotNull(dialog.window).attributes
        val count = source.getJSONArray("pages").length()
        val token = source.getString("token")
        val pen = host.str("app.webAnnotation.annotate")
        val pageButton = host.str("app.courseware.page")
        fun sheet() = checkNotNull(ShadowDialog.getLatestDialog().window).decorView
        fun shown(index: Int) = panel.views().filterIsInstance<PagePreview>().singleOrNull()?.let {
            it.contentDescription == host.str("app.shell.coursewarePage", index) && it.isEnabled
        } == true
        fun until(stage: String, ready: () -> Boolean) {
            val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(60)
            do {
                shadowOf(Looper.getMainLooper()).idleFor(10, TimeUnit.MILLISECONDS)
                if (ready()) return
                check(messages.isEmpty()) { "Reader error during $stage $messages" }
                Thread.sleep(5)
            } while (System.nanoTime() < deadline)
            error("Timed out on ${source.getString("name")} during $stage")
        }
        until("open") { shown(1) && panel.button(pen)?.isEnabled == true }
        panel.capture(size.width, size.height, File(folder, "open.png"))
        panel.tap(pageButton)
        val picker = sheet()
        val title = host.str("modules.pdf.view.pageLabel", 2)
        until("thumbnails") { picker.button(title)?.views()?.filterIsInstance<ImageView>()?.any { it.drawable != null } == true }
        picker.tap(title)
        until("navigate") { shown(2) }
        val searchLabel = host.str("modules.pdf.contextMenu.searchDocument")
        if (panel.button(searchLabel) != null) panel.tap(searchLabel) else {
            panel.tap(host.str("board.more.title"))
            sheet().tap(searchLabel)
        }
        val search = sheet()
        search.views().filterIsInstance<EditText>().single().setText(token)
        search.tap(searchLabel)
        fun hit() = sheet().views().firstOrNull { it.isClickable && it.contentDescription?.contains(token) == true }
        until("search") { hit() != null }
        check(checkNotNull(hit()).performClick())
        until("search result") { shown(1) }
        panel.tap(pen)
        val preview = panel.views().filterIsInstance<PagePreview>().single()
        val ink = checkNotNull(preview.ink)
        until("annotate") { ink.active && preview.width > 0 }
        drawReaderInk(preview)
        check(ink.dirty && ink.snapshot().pages == setOf(0))
        panel.capture(size.width, size.height, File(folder, "ink.png"))
        panel.tap(host.str("app.menu.saveAnnotatedPdf"))
        until("export") { !ink.dirty && messages.singleOrNull() == host.str("modules.other.visualizer.export.pdfExported", count) }
        messages.clear()

        val id = ink.snapshot().strokes(0, 1000f).single().id
        // MainActivity can restore the previous test document. Preserve every existing nonblank page.
        val before = host.board.snapshot().document.deck
        panel.tap(host.str("modules.pdf.toolbar.importToBoard"))
        val selection = sheet()
        selection.tap(host.str("app.office.allPages"))
        selection.tap(host.str("modules.pdf.regionImport.insertToBoard"))
        until("board import") { !dialog.isShowing }
        val after = host.board.snapshot().document.deck
        val blank = before.pages[before.index].elements.isEmpty()
        check(after.index == if (blank) before.index else before.index + 1)
        check(after.pages.take(after.index) == before.pages.take(after.index))
        check(after.pages.drop(after.index + count) == before.pages.drop(before.index + 1))
        val imported = after.pages.subList(after.index, after.index + count)
        val images = JSONArray()
        for ((index, page) in imported.withIndex()) {
            val background = page.elements.filterIsInstance<BoardObject>().single()
            check(background.locked && background.contentType == "image/jpeg")
            val bytes = checkNotNull(background.data)
            images.put(bytes.sha256())
            val strokes = page.elements.filterIsInstance<Stroke>()
            check(if (index == 0) strokes.single().id == id else strokes.isEmpty())
        }
        host.board.undo()
        check(host.board.snapshot().document.deck == before)
        host.board.redo()
        check(host.board.snapshot().document.deck == after)
        return images
    }

}

internal fun View.views(): Sequence<View> = sequence {
    if (visibility != View.VISIBLE) return@sequence
    yield(this@views)
    if (this@views is ViewGroup) for (index in 0 until childCount) yieldAll(getChildAt(index).views())
}

internal fun View.button(label: String) = views().firstOrNull { it.isClickable && it.contentDescription == label }
internal fun View.tap(label: String) {
    val button = checkNotNull(button(label)) { "Missing $label" }
    check(button.isEnabled && button.performClick()) { "Inactive $label" }
}

internal fun View.capture(w: Int, h: Int, file: File) {
    check(w > 0 && h > 0)
    measure(View.MeasureSpec.makeMeasureSpec(w, View.MeasureSpec.EXACTLY),
        View.MeasureSpec.makeMeasureSpec(h, View.MeasureSpec.EXACTLY))
    layout(0, 0, w, h)
    views().filter { it.isClickable && !it.contentDescription.isNullOrEmpty() }.forEach {
        check(it.width > 0 && it.height > 0) { "Empty control ${it.contentDescription}" }
    }
    val image = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888)
    try {
        draw(Canvas(image))
        file.outputStream().use { check(image.compress(Bitmap.CompressFormat.PNG, 100, it)) }
    } finally { image.recycle() }
}

internal fun drawReaderInk(preview: PagePreview) {
    val stylus = MotionEvent.PointerProperties().apply { id = 1; toolType = MotionEvent.TOOL_TYPE_STYLUS }
    for ((i, action) in listOf(MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE, MotionEvent.ACTION_UP).withIndex()) {
        val sample = MotionEvent.PointerCoords().apply {
            x = preview.width * (.42f + .08f * i)
            y = preview.height * (if (i == 1) .52f else .5f)
            pressure = .6f
        }
        val event = MotionEvent.obtain(10L, 10L + i * 20, action, 1, arrayOf(stylus), arrayOf(sample),
            0, 0, 1f, 1f, 1, 0, InputDevice.SOURCE_STYLUS, 0)
        try { check(preview.dispatchTouchEvent(event)) } finally { event.recycle() }
    }
}
