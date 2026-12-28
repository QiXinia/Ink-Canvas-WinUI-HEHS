package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.net.Uri
import android.os.Looper
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.TextView
import hehs.inkcanvas.qiqi.assistant.*
import hehs.inkcanvas.qiqi.features.*
import org.json.JSONArray
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.shadows.ShadowDialog
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.InputStream
import java.util.Base64
import java.util.concurrent.TimeUnit

/** Native Android views and gestures. The transport replays responses because Robolectric has no JS engine. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w390dp-h840dp-port-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class FeatureUiTest {
    private class Host(val owner: MainActivity) : FeatureHost by owner {
        override var layout = BoardLayout.forSize(390, 840)
        val messages = mutableListOf<String>()
        var destination: Uri? = null
        override fun saveAs(name: String, mime: String, result: (Uri?) -> Unit) = result(destination)
        override fun message(text: String) { messages += text }
    }

    private fun <T> withHost(test: (Host) -> T): T {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        return try {
            val activity = controller.get()
            activity.preferences.edit().putString("locale", "zh-Hans").commit()
            activity.reloadAppearance()
            settle()
            test(Host(activity))
        } finally {
            controller.pause().stop().destroy()
        }
    }

    private fun settle() = shadowOf(Looper.getMainLooper()).idleFor(50, TimeUnit.MILLISECONDS)

    private fun await(predicate: () -> Boolean) {
        val until = System.nanoTime() + TimeUnit.SECONDS.toNanos(8)
        while (System.nanoTime() < until) {
            settle()
            if (predicate()) return
            Thread.sleep(10)
        }
        fail("Native view did not become ready")
    }

    private fun View.walk(): Sequence<View> = sequence {
        if (visibility != View.VISIBLE) return@sequence
        yield(this@walk)
        if (this@walk is ViewGroup) for (i in 0 until childCount) yieldAll(getChildAt(i).walk())
    }

    private fun View.find(label: String) = walk().firstOrNull { it.contentDescription == label && it.isClickable }
    private fun View.tap(label: String) {
        val button = requireNotNull(find(label)) { "Missing $label" }
        assertTrue("Disabled $label", button.isEnabled)
        assertTrue(button.performClick())
        settle()
    }

    private fun panel() = (ShadowDialog.getLatestDialog() as FeatureWindow).also { assertTrue(it.isShowing) }
    private fun sheet() = ShadowDialog.getLatestDialog().window!!.decorView

    private fun capture(panel: FeatureWindow, name: String) {
        val attrs = panel.window!!.attributes
        val view = panel.panel
        view.measure(View.MeasureSpec.makeMeasureSpec(attrs.width, View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(attrs.height, View.MeasureSpec.EXACTLY))
        view.layout(0, 0, attrs.width, attrs.height)
        assertTrue(view.walk().filterIsInstance<PagePreview>().all { it.height > 64 && it.width > 96 })
        val folder = System.getProperty("ink.evidence")?.let(::File) ?: return
        check(folder.isDirectory || folder.mkdirs())
        val bitmap = Bitmap.createBitmap(view.width, view.height, Bitmap.Config.ARGB_8888)
        try {
            view.draw(Canvas(bitmap))
            File(folder, "$name.png").outputStream().use { check(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)) }
        } finally { bitmap.recycle() }
    }

    private fun image(number: Int): String {
        val bitmap = Bitmap.createBitmap(600, 808, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(bitmap)
        canvas.drawColor(Color.WHITE)
        val paint = Paint(Paint.ANTI_ALIAS_FLAG)
        paint.color = Color.rgb(24, 71, 115)
        paint.textSize = 36f
        canvas.drawText("Field journal   $number", 48f, 94f, paint)
        paint.color = Color.rgb(50, 134, 148)
        canvas.drawRect(48f, 125f, 552f, 130f, paint)
        paint.textSize = 24f
        for (i in 1..6) {
            paint.color = Color.DKGRAY
            canvas.drawText("Station $i", 48f, 140f + i * 78f, paint)
            paint.color = Color.rgb(41, 114, 160)
            canvas.drawRect(195f, 122f + i * 78f, 230f + i * 38f, 146f + i * 78f, paint)
        }
        val data = ByteArrayOutputStream()
        check(bitmap.compress(Bitmap.CompressFormat.JPEG, 92, data))
        bitmap.recycle()
        return Base64.getEncoder().encodeToString(data.toByteArray())
    }

    private class Replay(val image: String) : RendererConnection {
        var closed = false
        var replaced = ""
        var inputSize = 0
        override fun transfer(stream: InputStream, length: Long) {
            inputSize = stream.readBytes().size
            check(length == inputSize.toLong())
        }
        override fun close() { closed = true }
        override fun call(method: String, vararg args: Any) = true
        override fun request(method: String, vararg args: Any, maxChars: Int): Any {
            fun slide() = JSONArray().put(image).put("Instructor note").put("").put("").put(0).put(0)
            return when (method) {
                "open" -> JSONArray().put(2).put(0).put(slide())
                "page" -> slide()
                "findText" -> JSONArray().put(JSONArray().put(1).put("Field journal 2"))
                "paragraphs" -> JSONArray().put(1).put(JSONArray(listOf("Lesson")))
                "replaceParagraph" -> {
                    replaced = args[1] as String
                    JSONArray().put(2).put(args.last()).put(slide())
                }
                "openScan", "renderScan", "scanImage" ->
                    JSONArray().put(image).put(600).put(808).put(JSONArray(fullSheet))
                else -> error(method)
            }
        }
    }

    private fun PagePreview.annotate(yFraction: Float) {
        val props = arrayOf(MotionEvent.PointerProperties().apply { id = 1; toolType = MotionEvent.TOOL_TYPE_STYLUS })
        for ((i, action) in listOf(MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE, MotionEvent.ACTION_UP).withIndex()) {
            val points = arrayOf(MotionEvent.PointerCoords().apply {
                x = width * (.35f + .15f * i)
                y = height * yFraction + i * 2f
                size = .2f
                pressure = .35f + .25f * i
            })
            val event = MotionEvent.obtain(100L, 100L + 20L * i, action, 1, props, points, 0, 0, 1f, 1f, 2, 0,
                android.view.InputDevice.SOURCE_STYLUS, 0)
            try { assertTrue(onTouchEvent(event)) } finally { event.recycle() }
        }
    }

    @Test fun readerPenPaletteEnablesSinglePageRefinementWithoutChangingPressureOrUndo() = withHost { host ->
        val fixture = ReaderInkFixture()
        val view = PagePreview(host.activity) {}
        val preferences = host.activity.getSharedPreferences("reader-ink-tools", 0)
        preferences.edit().remove("smart-script").apply()
        PageInkSession(host, view).use { ink ->
            fun begin() {
                ink.reset(mapOf(0 to listOf(fixture.existing)))
                ink.showPage(0)
                ink.toggle()
            }
            fun write(): hehs.inkcanvas.qiqi.board.Stroke {
                val samples = fixture.samples(fixture.cases.first())
                val properties = arrayOf(MotionEvent.PointerProperties().apply { id = 3; toolType = MotionEvent.TOOL_TYPE_STYLUS })
                for ((i, sample) in samples.withIndex()) {
                    val action = when (i) {
                        0 -> MotionEvent.ACTION_DOWN
                        samples.lastIndex -> MotionEvent.ACTION_UP
                        else -> MotionEvent.ACTION_MOVE
                    }
                    val coords = arrayOf(MotionEvent.PointerCoords().apply {
                        x = sample.pos.x
                        y = sample.pos.y
                        pressure = sample.pressure
                        setAxisValue(MotionEvent.AXIS_TILT, .35f)
                    })
                    val event = MotionEvent.obtain(500L, 500L + sample.time, action, 1, properties, coords, 0, 0, 1f, 1f, 2, 0,
                        android.view.InputDevice.SOURCE_STYLUS, 0)
                    try { assertTrue(ink.touch(event, 0f, 0f, fixture.width, fixture.height)) }
                    finally { event.recycle() }
                }
                val strokes = ink.snapshot().strokes(0, INK_PAGE_WIDTH)
                assertEquals(2, strokes.size)
                assertEquals(fixture.existing, strokes.first())
                return strokes.last()
            }
            begin()
            assertFalse(PageInkTools(host.activity).smartScript)
            val original = write()
            ink.undo()
            assertFalse(ink.dirty)
            ink.toolbar.tap(host.str("board.dock.pen"))
            val palette = ShadowDialog.getLatestDialog()
            val toggle = palette.window!!.decorView.walk().filterIsInstance<android.widget.Switch>().single {
                it.text == host.str("app.smartScript.readerTitle")
            }
            assertFalse(toggle.isChecked)
            assertTrue(toggle.performClick())
            assertTrue(PageInkTools(host.activity).smartScript)
            palette.dismiss()
            begin()
            val refined = write()
            assertNotEquals(original.samples, refined.samples)
            assertEquals(original.samples.first(), refined.samples.first())
            assertEquals(original.samples.last(), refined.samples.last())
            assertEquals(original.samples, refined.samples.mapIndexed { i, item -> item.copy(pos = original.samples[i].pos) })
            assertEquals(original.layer, refined.layer)
            assertEquals(original.order, refined.order)
            ink.undo()
            assertEquals(listOf(fixture.existing), ink.snapshot().strokes(0, INK_PAGE_WIDTH))
            assertFalse(ink.dirty)
            ink.redo()
            assertEquals(refined, ink.snapshot().strokes(0, INK_PAGE_WIDTH).last())
        }
    }

    @Test fun readerDropsUncommittedInkWhenThePageFrameOrWindowChanges() = withHost { host ->
        val fixture = ReaderInkFixture()
        val view = PagePreview(host.activity) {}
        PageInkSession(host, view).use { ink ->
            ink.reset(mapOf(0 to listOf(fixture.existing)))
            ink.showPage(0)
            ink.toggle()
            var time = 0L
            fun packet(action: Int, x: Float, width: Float = fixture.width, left: Float = 0f) {
                val event = MotionEvent.obtain(0L, time++ * 12L, action, x, 200f, 0)
                try { assertTrue(ink.touch(event, left, 0f, width, fixture.height)) }
                finally { event.recycle() }
            }
            fun noEdit() {
                assertEquals(listOf(fixture.existing), ink.snapshot().strokes(0, INK_PAGE_WIDTH))
                assertFalse(ink.dirty)
            }
            packet(MotionEvent.ACTION_DOWN, 180f)
            packet(MotionEvent.ACTION_MOVE, 195f)
            packet(MotionEvent.ACTION_MOVE, 215f, width = 1080f, left = 3f)
            packet(MotionEvent.ACTION_UP, 220f, width = 1080f, left = 3f)
            noEdit()
            packet(MotionEvent.ACTION_DOWN, 180f)
            packet(MotionEvent.ACTION_MOVE, 198f)
            host.layout = BoardLayout.forSize(840, 390)
            ink.layoutChanged()
            packet(MotionEvent.ACTION_UP, 220f)
            noEdit()
            packet(MotionEvent.ACTION_DOWN, 180f)
            packet(MotionEvent.ACTION_MOVE, 198f)
            packet(MotionEvent.ACTION_UP, 220f)
            assertTrue(ink.dirty)
            assertEquals(2, ink.snapshot().strokes(0, INK_PAGE_WIDTH).size)
            ink.undo()
            noEdit()
        }
    }

    @Test fun fitWidthStartsAtTopAndSurvivesChangingPageAndRotation() = withHost { host ->
        val view = PagePreview(host.activity) {}
        fun page() = Bitmap.createBitmap(240, 640, Bitmap.Config.ARGB_8888).apply {
            eraseColor(Color.BLUE)
            Canvas(this).drawRect(0f, 0f, 240f, 140f, Paint().apply { color = Color.RED })
        }
        fun topColor(): Int {
            val dest = Bitmap.createBitmap(view.width, view.height, Bitmap.Config.ARGB_8888)
            try {
                view.draw(Canvas(dest))
                return dest.getPixel(6, 10)
            } finally { dest.recycle() }
        }
        view.layout(0, 0, 440, 240)
        view.setPage(page())
        assertEquals(Color.TRANSPARENT, topColor())
        view.fitWidth()
        assertEquals(Color.RED, topColor())
        for (swipe in 0..1) {
            val start = 1000L + swipe * 300L
            listOf(MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE, MotionEvent.ACTION_UP).forEachIndexed { i, action ->
                val event = MotionEvent.obtain(start, start + i * 70L, action, 210f, if (i == 0) 216f else 14f, 0)
                try { view.onTouchEvent(event) } finally { event.recycle() }
            }
        }
        assertEquals(Color.BLUE, topColor())
        view.layout(0, 0, 440, 190)
        assertEquals(Color.BLUE, topColor())
        view.layout(0, 0, 300, 420)
        assertEquals(Color.BLUE, topColor())
        view.setPage(page())
        assertEquals(Color.RED, topColor())
        view.resetZoom()
        assertEquals(Color.TRANSPARENT, topColor())
        view.setPage(null)
    }

    @Test fun officePenProtectsUnselectedPagesAndImportsInSourceOrder() = withHost { host ->
        val replay = Replay(image(1))
        val source = File(host.activity.cacheDir, "deck.ppt").apply { writeBytes(byteArrayOf(1)) }
        val reader = OfficeReader(host, replay) {}
        val export = File(host.activity.cacheDir, "ink-export.pdf")
        try {
            reader.open(Uri.fromFile(source))
            val window = panel()
            val root = window.panel
            val draw = host.str("app.webAnnotation.annotate")
            val insert = host.str("modules.pdf.toolbar.importToBoard")
            val commit = host.str("modules.pdf.regionImport.insertToBoard")
            await { root.find(draw)?.isEnabled == true }
            root.tap(draw)
            capture(window, "reader-ink-empty")
            val view = root.walk().filterIsInstance<PagePreview>().single()
            val ink = checkNotNull(view.ink)
            view.annotate(.5f)
            settle()
            assertEquals(setOf(0), ink.snapshot().pages)
            root.tap(host.str("board.toolbar.undo"))
            assertTrue(ink.snapshot().pages.isEmpty())
            root.tap(host.str("board.toolbar.redo"))
            assertTrue(ink.dirty)
            capture(window, "reader-ink-phone")
            root.tap(host.str("app.courseware.nextPage"))
            await { root.find(host.str("app.courseware.previousPage"))?.isEnabled == true }
            root.tap(insert)
            sheet().tap(commit)
            assertTrue(sheet().walk().filterIsInstance<TextView>().any {
                it.text.toString() == host.str("app.office.omittedInk")
            })
            sheet().tap(host.str("dialogs.common.cancel"))
            window.cancel()
            settle()
            assertTrue(window.isShowing && !ink.active && ink.dirty)
            window.cancel()
            settle()
            sheet().tap(host.str("app.menu.saveAnnotatedPdf"))
            assertTrue(window.isShowing && ink.dirty) // picker cancellation
            host.destination = Uri.fromFile(source)
            root.tap(host.str("app.menu.saveAnnotatedPdf"))
            assertArrayEquals(byteArrayOf(1), source.readBytes())
            assertTrue(ink.dirty)
            assertEquals(listOf(host.str("app.office.chooseDifferentTarget")), host.messages)
            host.destination = Uri.fromFile(export)
            root.tap(host.str("app.menu.saveAnnotatedPdf"))
            await { root.find(insert)?.isEnabled == true }
            assertTrue(host.messages.toString(), export.isFile)
            val data = export.readBytes().toString(Charsets.ISO_8859_1)
            assertTrue(data.startsWith("%PDF-") && data.contains("/Count 2"))
            assertEquals(1, "/InkCanvasData".toRegex().findAll(data).count())
            assertFalse(ink.dirty)
            System.getProperty("ink.evidence")?.let { export.copyTo(File(it, "reader-editable.pdf"), true) }
            root.tap(insert)
            sheet().walk().filterIsInstance<EditText>().first().setText("2-1")
            sheet().tap(commit)
            await { replay.closed }
            val snapshot = host.board.snapshot()
            assertEquals(2, snapshot.pageCount)
            assertTrue(snapshot.transformedStrokes(0, 600f, 808f).isEmpty())
            assertEquals(1, snapshot.transformedStrokes(1, 600f, 808f).size)
            assertTrue(host.board.canUndo)
        } finally { reader.close(); source.delete(); export.delete() }
    }

    @Test fun readerUsesTheSavedMarkerAndThePhysicalEraserWithoutChangingTheChosenTool() = withHost { host ->
        val fixture = InkRecoveryFixture(File(host.activity.noBackupFilesDir, "eraser-fixture"))
        val pen = host.str("controls.boardPenPalette.highlighter")
        val shade = 0xff178259.toInt()
        host.board.inkColor = shade
        for (ext in listOf("docx", "pptx")) {
            val reader = OfficeReader(host, Replay(image(1)), store = fixture.store) {}
            val source = fixture.office(ext)
            val copy = File(host.activity.cacheDir, "reader-erase-$ext.pdf")
            try {
                reader.open(Uri.fromFile(source))
                val window = panel()
                val root = window.panel
                val draw = host.str("app.webAnnotation.annotate")
                await { root.find(draw)?.isEnabled == true }
                root.tap(draw)
                if (ext == "docx") {
                    val eraser = host.str("board.toolbar.eraser")
                    root.tap(eraser)
                    root.tap(eraser)
                    sheet().tap(host.str("controls.eraserPalette.area"))
                    root.tap(pen)
                    root.tap(pen)
                    fun adjust(label: String, value: Float) {
                        val seek = sheet().walk().filterIsInstance<android.widget.SeekBar>()
                            .single { it.contentDescription == host.str(label) }
                        val action = android.view.accessibility.AccessibilityNodeInfo.AccessibilityAction.ACTION_SET_PROGRESS
                        val args = android.os.Bundle().apply {
                            putFloat(android.view.accessibility.AccessibilityNodeInfo.ACTION_ARGUMENT_PROGRESS_VALUE, value)
                        }
                        assertTrue(seek.performAccessibilityAction(action.id, args))
                    }
                    adjust("controls.boardPenPalette.highlighterWidth", 34f)
                    adjust("controls.boardPenPalette.highlighterOpacity", 58f)
                    sheet().tap(hexColor(shade))
                } else root.tap(pen)
                val view = root.walk().filterIsInstance<PagePreview>().single()
                val ink = checkNotNull(view.ink)
                capture(window, "reader-marker-$ext")
                view.annotate(.5f)
                val initial = ink.snapshot()
                val marker = initial.strokes(0, INK_PAGE_WIDTH).single()
                assertEquals(shade, marker.style.color)
                assertEquals(35f, marker.style.width, .001f)
                assertEquals(150, marker.style.highlighterAlpha)
                val eraser = ReaderPointer(view.width * .5f, view.height * .5f + 2f,
                    type = if (ext == "pptx") MotionEvent.TOOL_TYPE_ERASER else MotionEvent.TOOL_TYPE_STYLUS)
                val button = if (ext == "docx") MotionEvent.BUTTON_STYLUS_PRIMARY else 0
                view.contact(MotionEvent.ACTION_DOWN, 210, eraser, buttons = button, down = 210)
                assertTrue(initial.sameAs(ink.snapshot()))
                capture(window, "reader-eraser-$ext")
                view.contact(MotionEvent.ACTION_UP, 240, eraser, down = 210)
                settle()
                val parts = ink.snapshot().strokes(0, INK_PAGE_WIDTH)
                assertEquals(2, parts.size)
                assertTrue(parts.all { it.style == marker.style && it.samples.all { p -> p.hasPressure } })
                assertTrue(checkNotNull(root.find(pen)).isSelected)
                root.tap(host.str("board.toolbar.undo"))
                assertTrue(initial.sameAs(ink.snapshot()))
                root.tap(host.str("board.toolbar.redo"))
                assertEquals(parts, ink.snapshot().strokes(0, INK_PAGE_WIDTH))
                host.destination = Uri.fromFile(copy)
                root.tap(host.str("app.menu.saveAnnotatedPdf"))
                await { copy.isFile && !ink.dirty && fixture.entries.isEmpty() }
                val file = copy.readBytes()
                val pdf = file.toString(Charsets.ISO_8859_1)
                val id = Regex("/InkCanvasData (\\d+) 0 R").findAll(pdf).single().groupValues[1]
                val stream = pdf.indexOf("stream\n", pdf.indexOf("\n$id 0 obj\n")) + 7
                val decoded = java.util.zip.InflaterInputStream(file.inputStream(stream, file.size - stream)).use { it.readBytes() }
                val reopened = PdfInkBinary.decode(PdfPayload(decoded))
                assertEquals(parts.map { it.id }, reopened.map { it.id })
                assertEquals(parts.map { it.samples.size }, reopened.map { it.samples.size })
                assertTrue(reopened.all { it.style.highlighterAlpha == 150 && it.style.color == shade })
                System.getProperty("ink.evidence")?.let { copy.copyTo(File(it, copy.name), true) }
            } finally { reader.close(); copy.delete() }
        }
    }

    @Test fun officeRecoveryVerifiesRenderedWordPagesAndDeletesOnlyAfterACompletePdfSave() = withHost { host ->
        val fixture = InkRecoveryFixture(File(host.activity.noBackupFilesDir, "office-fixture"))
        val draw = host.str("app.webAnnotation.annotate")
        val restore = host.str("app.office.restoreInk")
        val frame = image(1)
        val other = image(2)
        val save = host.str("app.menu.saveAnnotatedPdf")
        host.layout = BoardLayout.forSize(1024, 720)
        for (ext in listOf("docx", "pptx")) {
            val source = fixture.office(ext)
            val uri = Uri.fromFile(source)
            fun open(content: String, check: (OfficeReader, FeatureWindow, PagePreview) -> Unit) {
                val reader = OfficeReader(host, Replay(content), store = fixture.store) {}
                try {
                    reader.open(uri)
                    val window = panel()
                    await { window.panel.find(draw)?.isEnabled == true }
                    val view = window.panel.walk().filterIsInstance<PagePreview>().single()
                    check(reader, window, view)
                } finally { reader.close() }
            }
            var id = ""
            open(frame) { reader, window, preview ->
                window.panel.tap(host.str("app.courseware.nextPage"))
                await { window.panel.find(host.str("app.courseware.previousPage"))?.isEnabled == true }
                window.panel.tap(draw)
                preview.annotate(.5f)
                val ink = preview.ink!!.snapshot()
                id = ink.strokes(1, INK_PAGE_WIDTH).single().id
                reader.pause()
                await { fixture.entries.size == 1 }
            }
            if (ext == "docx") {
                open(other) { _, window, preview ->
                    assertSame(window, panel())
                    assertFalse(preview.ink!!.dirty)
                    assertTrue(host.str("app.office.inkRecoveryUnavailable") in host.messages)
                }
                assertEquals(1, fixture.entries.size)
            }
            open(frame) { _, window, preview ->
                val ink = preview.ink!!
                assertFalse(ink.dirty)
                sheet().tap(restore)
                await { preview.isEnabled && preview.contentDescription == host.str("app.shell.coursewarePage", 2) }
                assertEquals(id, ink.snapshot().strokes(1, INK_PAGE_WIDTH).single().id)
                assertTrue(ink.dirty)
                capture(window, "reader-recovery-$ext")
                host.destination = uri
                window.panel.tap(save)
                assertTrue(ink.dirty)
                assertEquals(1, fixture.entries.size)
                val copy = File(host.activity.cacheDir, "restored-$ext.pdf")
                host.destination = Uri.fromFile(copy)
                window.panel.tap(save)
                await { copy.isFile && !ink.dirty && fixture.entries.isEmpty() }
                assertTrue(copy.readBytes().toString(Charsets.ISO_8859_1).contains("/InkCanvasData"))
                assertFalse(host.owner.hasUnsavedBoard)
            }
        }
    }

    @Test fun recoveryRetriesAfterAKeyFailureAndDecliningNeverInstallsTheDraft() = withHost { host ->
        val fixture = InkRecoveryFixture(File(host.activity.noBackupFilesDir, "locked-fixture"))
        val source = fixture.office("pptx")
        val frame = image(1)
        val available = java.util.concurrent.atomic.AtomicBoolean()
        val store = PageInkStore({ fixture.dir }, {
            check(Looper.myLooper() != Looper.getMainLooper() && available.get())
            fixture.key
        })
        val draw = host.str("app.webAnnotation.annotate")
        val first = OfficeReader(host, Replay(frame), store = store) {}
        try {
            first.open(Uri.fromFile(source))
            val window = panel()
            await { window.panel.find(draw)?.isEnabled == true }
            window.panel.tap(draw)
            val view = window.panel.walk().filterIsInstance<PagePreview>().single()
            view.annotate(.45f)
            first.pause()
            await { host.str("app.office.inkRecoveryUnavailable") in host.messages }
            assertTrue(view.ink!!.dirty && fixture.entries.isEmpty())
            available.set(true)
            view.annotate(.55f)
            await { fixture.entries.size == 1 }
        } finally { first.close() }
        val second = OfficeReader(host, Replay(frame), store = store) {}
        try {
            second.open(Uri.fromFile(source))
            val window = panel()
            await { sheet().find(host.str("app.office.restoreInk")) != null }
            sheet().tap(host.str("dialogs.common.discardChanges"))
            await { fixture.entries.isEmpty() }
            assertTrue(window.isShowing)
            val ink = window.panel.walk().filterIsInstance<PagePreview>().single().ink!!
            assertFalse(ink.dirty)
            assertTrue(ink.snapshot().pages.isEmpty())
        } finally { second.close() }
    }

    @Test fun wordEditProtectsInkBeforeRepaginationAndRetainsTypedText() = withHost { host ->
        val replay = Replay(image(1))
        val fixture = InkRecoveryFixture(File(host.activity.noBackupFilesDir, "reflow-fixture"))
        val source = fixture.office("docx")
        val reader = OfficeReader(host, replay, store = fixture.store) {}
        try {
            host.layout = BoardLayout.forSize(1024, 720)
            reader.open(Uri.fromFile(source))
            val window = panel()
            val root = window.panel
            val draw = host.str("app.webAnnotation.annotate")
            await { root.find(draw)?.isEnabled == true }
            root.tap(draw)
            capture(window, "reader-ink-tablet")
            val preview = root.walk().filterIsInstance<PagePreview>().single()
            preview.annotate(.4f)
            reader.pause()
            await { fixture.entries.size == 1 }
            root.tap(host.str("app.courseware.editBody"))
            await { sheet().find("1   Lesson") != null }
            sheet().tap("1   Lesson")
            sheet().walk().filterIsInstance<EditText>().first().setText("A longer lesson")
            sheet().tap(host.str("app.office.applyChanges"))
            sheet().tap(host.str("dialogs.common.cancel"))
            assertEquals("A longer lesson", sheet().walk().filterIsInstance<EditText>().first().text.toString())
            assertEquals("", replay.replaced)
            assertTrue(preview.ink!!.dirty)
            sheet().tap(host.str("app.office.applyChanges"))
            sheet().tap(host.str("dialogs.common.discardChanges"))
            await { root.find(draw)?.isEnabled == true }
            assertEquals("A longer lesson", replay.replaced)
            assertTrue(preview.ink!!.snapshot().pages.isEmpty())
            await { fixture.entries.isEmpty() }
            root.tap(draw)
            preview.annotate(.5f)
            assertTrue(preview.ink!!.dirty)
            reader.pause()
            repeat(10) { settle() }
            assertTrue(fixture.entries.isEmpty())
            window.cancel()
            settle()
            assertTrue(window.isShowing && !preview.ink!!.active && preview.ink!!.dirty)
            window.cancel()
            settle()
            assertNotNull(sheet().find(host.str("app.courseware.saveAsDocx")))
        } finally { reader.close(); source.delete() }
    }

    @Test fun assistantRunsOfflineAcrossSizesAndCanInsertAndRestoreText() = withHost { host ->
        val archiveSettings = LocalAssistantSettings(host.activity, "test.threads")
        archiveSettings.save("")
        val profiles = AssistantProfiles(LocalAssistantSettings(host.activity, "test.profiles"), AndroidProfileSecrets())
        val draft = AssistantDraft()
        val tool = AssistantPanel(host, profiles, AssistantArchive(archiveSettings), draft, {},
            client = { throw AssertionError("Offline mode must not connect") })
        try {
            tool.show()
            settle()
            val panel = panel()
            val root = panel.panel
            assertTrue(root.walk().filterIsInstance<TextView>().any { it.text.toString() == host.str("controls.assistant.demo") })
            capture(panel, "assistant-phone")
            val field = root.walk().filterIsInstance<EditText>().single()
            field.requestFocus()
            field.setText("举一个分数的例子")
            field.setSelection(1, 4)
            host.layout = BoardLayout.forSize(390, 410)
            tool.layoutChanged()
            assertSame(field, root.walk().filterIsInstance<EditText>().single())
            assertEquals(1, field.selectionStart)
            assertEquals(4, field.selectionEnd)
            host.layout = BoardLayout.forSize(390, 840)
            tool.layoutChanged()
            root.tap(host.str("controls.assistant.send"))
            assertEquals(2, draft.messages.size)
            assertEquals(host.str("app.assistant.sample"), draft.messages.last().text)
            root.tap(host.str("controls.assistantLibrary.sessionArchive"))
            sheet().tap(host.str("dialogs.common.save"))
            assertEquals(1, AssistantArchive(archiveSettings).entries(null).size)
            sheet().tap(host.str("dialogs.common.close"))
            root.tap(host.str("modules.ai.agent.newConversation"))
            sheet().tap(host.str("board.common.confirm"))
            assertTrue(draft.messages.isEmpty())
            host.layout = BoardLayout.forSize(1120, 760)
            tool.layoutChanged()
            settle()
            root.tap("举一个分数的例子")
            assertEquals(2, draft.messages.size)
            capture(panel, "assistant-tablet")
            val revision = host.board.revision
            root.tap(host.str("controls.assistant.pasteBack"))
            assertTrue(host.board.revision > revision)
            assertFalse(panel.isShowing)
        } finally { tool.close() }
    }

    @Test fun assistantRejectsInsecureEndpointAndUsesExplicitAttachment() = withHost { host ->
        val settings = LocalAssistantSettings(host.activity, "test.config")
        settings.save("")
        val profiles = AssistantProfiles(settings, AndroidProfileSecrets())
        val draft = AssistantDraft()
        val tool = AssistantPanel(host, profiles,
            AssistantArchive(LocalAssistantSettings(host.activity, "test.threads")), draft, {})
        try {
            tool.show()
            settle()
            val current = panel()
            val view = current.panel
            view.tap(host.str("controls.assistantLibrary.attachments"))
            sheet().tap(host.str("app.menu.screenshot"))
            await { draft.files.isNotEmpty() }
            assertTrue(draft.files.single().image.startsWith("/9j/"))
            view.tap(host.str("modules.ai.composer.removeAttachment") + draft.files.single().name)
            assertTrue(draft.files.isEmpty())
            view.tap(host.str("modules.ai.module.connectionsTitle"))
            sheet().tap(host.str("modules.ai.connectionSettings.useCustomApi"))
            val inputs = sheet().walk().filterIsInstance<EditText>().toList()
            assertEquals(4, inputs.size)
            inputs[0].setText("课堂助手")
            inputs[1].setText("http://example.invalid/v1")
            inputs[2].setText("demo")
            assertFalse(inputs[3].isSaveEnabled)
            sheet().tap(host.str("modules.ai.connectionSettings.saveAndUse"))
            assertNull(profiles.active)
            assertTrue(sheet().walk().filterIsInstance<TextView>()
                .any { it.text.toString() == host.str("dialogs.toast.invalidModelConfig") })
            inputs[1].setText("https://example.invalid/v1")
            sheet().tap(host.str("modules.ai.connectionSettings.saveAndUse"))
            await { profiles.active != null && view.find(host.str("controls.assistant.send"))?.isEnabled == true }
            assertTrue(view.walk().filterIsInstance<TextView>().any { it.text.contains("example.invalid") })
            capture(current, "assistant-configured")
        } finally { tool.close() }
    }

    @Test fun officeOverviewAndFullDocumentSearchNavigateWithoutImporting() = withHost { host ->
        val replay = Replay(image(1))
        val file = File(host.activity.cacheDir, "pages.ppt").apply { writeBytes(byteArrayOf(1, 2, 3)) }
        val reader = OfficeReader(host, replay) {}
        try {
            reader.open(Uri.fromFile(file))
            val window = panel()
            val root = window.panel
            val importLabel = host.str("modules.pdf.toolbar.importToBoard")
            await { root.find(importLabel)?.isEnabled == true }
            root.tap(host.str("app.courseware.page"))
            await { sheet().walk().filterIsInstance<android.widget.ImageView>().count { it.drawable != null } == 2 }
            sheet().tap(host.str("modules.pdf.view.pageLabel", 2))
            await { root.find(host.str("app.courseware.previousPage"))?.isEnabled == true }
            root.tap(host.str("app.courseware.previousPage"))
            await { root.find(host.str("app.courseware.nextPage"))?.isEnabled == true }
            val revision = host.board.revision
            val search = host.str("modules.pdf.contextMenu.searchDocument")
            root.tap(host.str("board.more.title"))
            sheet().tap(search)
            sheet().walk().filterIsInstance<EditText>().first().setText("journal")
            sheet().tap(search)
            val label = host.str("modules.pdf.view.pageLabel", 2) + "  ·  Field journal 2"
            await { sheet().find(label) != null }
            sheet().tap(label)
            await { root.find(host.str("app.courseware.previousPage"))?.isEnabled == true }
            assertEquals(revision, host.board.revision)
        } finally { reader.close(); file.delete() }
    }

    @Test fun compactWordReaderCanSaveInkAfterResizingAndReturnFromCancelledExit() = withHost { host ->
        val replay = Replay(image(1))
        val file = File(host.activity.cacheDir, "small-window.docx").apply { writeBytes(byteArrayOf(1, 2, 3)) }
        val export = File(host.activity.cacheDir, "small-export.pdf")
        val scale = org.robolectric.RuntimeEnvironment.getFontScale()
        host.layout = BoardLayout.forSize(240, 520)
        org.robolectric.RuntimeEnvironment.setFontScale(1.6f)
        val reader = OfficeReader(host, replay) {}
        try {
            reader.open(Uri.fromFile(file))
            val window = panel()
            val root = window.panel
            val draw = host.str("app.webAnnotation.annotate")
            val insert = host.str("modules.pdf.toolbar.importToBoard")
            val save = host.str("app.menu.saveAnnotatedPdf")
            await { root.find(draw)?.isEnabled == true }
            root.tap(host.str("app.courseware.nextPage"))
            await { root.find(host.str("app.courseware.previousPage"))?.isEnabled == true }
            root.tap(draw)
            capture(window, "compact-word-phone")
            val preview = root.walk().filterIsInstance<PagePreview>().single()
            val ink = checkNotNull(preview.ink)
            preview.annotate(.5f)
            settle()
            assertTrue(ink.dirty)
            for ((width, height) in listOf(240 to 240, 320 to 240, 640 to 240, 700 to 360)) {
                host.layout = BoardLayout.forSize(width, height)
                reader.layoutChanged()
                capture(window, "compact-word-$width")
                for (key in listOf(host.ui.annotationLabel(true), insert, save, host.str("dialogs.common.back"),
                    host.str("app.courseware.previousPage"), host.str("board.more.title"))) {
                    val button = checkNotNull(root.find(key))
                    val bounds = android.graphics.Rect(0, 0, button.width, button.height)
                    root.offsetDescendantRectToMyCoords(button, bounds)
                    assertTrue("$key at $bounds on $width × $height",
                        bounds.width() >= host.activity.dp(48) && bounds.height() >= host.activity.dp(48) &&
                            android.graphics.Rect(0, 0, root.width, root.height).contains(bounds))
                }
            }
            root.tap(host.str("dialogs.common.back"))
            assertFalse(ink.active)
            root.tap(host.str("dialogs.common.back"))
            sheet().tap(save)
            assertTrue(window.isShowing && ink.dirty)
            host.destination = Uri.fromFile(export)
            root.tap(host.str("dialogs.common.back"))
            sheet().tap(save)
            await { replay.closed }
            assertTrue(export.readText(Charsets.ISO_8859_1).contains("/InkCanvasData"))
            assertArrayEquals(byteArrayOf(1, 2, 3), file.readBytes())
        } finally {
            reader.close()
            file.delete()
            export.delete()
            org.robolectric.RuntimeEnvironment.setFontScale(scale)
        }
    }

    @Test fun officeReaderRotatesThenProtectsEditsOnPredictiveBack() = withHost { host ->
        val replay = Replay(image(1))
        val file = File(host.activity.cacheDir, "week-one.docx").apply { writeBytes(byteArrayOf(1, 2, 3)) }
        var closed = false
        val reader = OfficeReader(host, replay) { closed = true }
        try {
            reader.open(Uri.fromFile(file))
            val window = panel()
            val root = window.panel
            val importLabel = host.str("modules.pdf.toolbar.importToBoard")
            await { root.find(importLabel)?.isEnabled == true }
            assertEquals(3, replay.inputSize)
            val active = root.find(importLabel)!!
            capture(window, "reader-phone")
            assertTrue(root.walk().filterIsInstance<TextView>().any { it.text.toString() == "week-one.docx" })
            assertNotNull(root.find(host.str("board.more.title")))
            assertNull(root.find(host.str("app.courseware.saveAsDocx")))
            assertTrue(active.width >= host.activity.dp(48))
            root.tap(host.str("app.courseware.nextPage"))
            await { root.find(host.str("app.courseware.previousPage"))?.isEnabled == true }
            host.layout = BoardLayout.forSize(740, 320)
            reader.layoutChanged()
            capture(window, "reader-landscape")
            host.layout = BoardLayout.forSize(1024, 720)
            reader.layoutChanged()
            capture(window, "reader-tablet")
            assertTrue(root.walk().filterIsInstance<TextView>().any { it.text.toString() == "2 / 2" })
            root.tap(host.str("app.courseware.editBody"))
            await { sheet().find("1   Lesson") != null }
            sheet().tap("1   Lesson")
            val paragraph = sheet().walk().filterIsInstance<EditText>().first()
            paragraph.setText("Revised lesson")
            paragraph.setSelection(2, 8)
            val editor = checkNotNull(ShadowDialog.getLatestDialog().window)
            for ((width, height) in listOf(280 to 620, 620 to 280, 1024 to 720)) {
                host.layout = BoardLayout.forSize(width, height)
                reader.layoutChanged()
                settle()
                assertTrue("Editor width ${editor.attributes.width} at $width", editor.attributes.width in
                    1..host.activity.dp(host.layout.panelWidth))
                assertTrue("Editor height ${editor.attributes.height} at $height", editor.attributes.height in
                    1..host.activity.dp(host.layout.panelHeight))
                assertSame(paragraph, sheet().walk().filterIsInstance<EditText>().single())
                assertEquals("Revised lesson", paragraph.text.toString())
                assertEquals(2, paragraph.selectionStart)
                assertEquals(8, paragraph.selectionEnd)
            }
            sheet().tap(host.str("app.office.applyChanges"))
            await { root.find(importLabel)?.isEnabled == true }
            assertEquals("Revised lesson", replay.replaced)
            window.cancel()
            settle()
            assertTrue(window.isShowing)
            assertFalse(closed)
            sheet().tap(host.str("dialogs.common.cancel"))
            assertTrue(window.isShowing)
            window.cancel()
            settle()
            sheet().tap(host.str("dialogs.common.discardChanges"))
            assertTrue(replay.closed && closed)
            assertTrue(host.messages.toString(), host.messages.isEmpty())
        } finally {
            reader.close()
            file.delete()
        }
    }

    @Test fun gallerySwitchesToTabletAndAddsAPhotoToTheActualBoard() = withHost { host ->
        val replay = Replay(image(1))
        val book = ScanBook()
        book.save(ScanPage(replay.image, 600, 808))
        book.save(ScanPage(image(2), 600, 808))
        val scanner = PaperScanner(host, book, replay) {}
        try {
            scanner.show()
            val window = panel()
            val root = window.panel
            val insert = host.str("modules.other.visualizer.toolbar.insertBoard")
            await { root.find(insert)?.isEnabled == true }
            capture(window, "scanner-phone")
            root.tap(host.str("modules.other.visualizer.toolbar.smartCorrection"))
            await { root.find(host.str("app.scan.correctPreview"))?.isEnabled == true }
            capture(window, "scanner-crop")
            root.tap(host.str("app.scan.correctPreview"))
            await { root.find(host.str("modules.other.visualizer.toolbar.applyCorrection"))?.isEnabled == true }
            root.tap(host.str("modules.other.visualizer.toolbar.applyCorrection"))
            await { root.find(insert)?.isEnabled == true }
            assertEquals(2, book.pages.size)
            host.layout = BoardLayout.forSize(1024, 720)
            scanner.layoutChanged()
            capture(window, "scanner-tablet")
            root.tap(host.str("modules.other.visualizer.toolbar.insertExport"))
            sheet().tap(host.str("modules.other.visualizer.toolbar.splitView", 2))
            await { root.find(host.str("modules.other.visualizer.toolbar.singleView"))?.isEnabled == true }
            capture(window, "scanner-compare")
            val prior = host.board.revision
            root.tap(insert)
            await { replay.closed }
            assertTrue(host.messages.toString(), host.messages.isEmpty())
            assertTrue(host.board.revision > prior)
            assertTrue(host.board.canUndo)
        } finally { scanner.close() }
    }

    @Test fun cropCoordinatesRespectLetterboxingUndoCancellationAndResize() = withHost { host ->
        val view = ScanSurface(host.ui)
        view.show(Bitmap.createBitmap(400, 400, Bitmap.Config.ARGB_8888), fullSheet)
        view.layout(0, 0, 440, 340)
        fun event(action: Int, x: Float, y: Float) {
            val input = MotionEvent.obtain(0L, 10L, action, x, y, 0)
            try { assertTrue(view.onTouchEvent(input)) } finally { input.recycle() }
        }
        event(MotionEvent.ACTION_DOWN, 67f, 17f)
        event(MotionEvent.ACTION_MOVE, 120f, 95f)
        assertTrue(validSheet(view.corners))
        assertTrue(view.corners[0] in 0.16..0.19)
        event(MotionEvent.ACTION_CANCEL, 120f, 95f)
        assertEquals(fullSheet, view.corners)
        event(MotionEvent.ACTION_DOWN, 67f, 17f)
        event(MotionEvent.ACTION_MOVE, 120f, 95f)
        event(MotionEvent.ACTION_UP, 120f, 95f)
        val points = view.corners
        view.layout(0, 0, 300, 540)
        assertEquals(points, view.corners)
        view.show(null, fullSheet)
    }

    @Test fun blockedCloseLeavesTheWindowOpenUntilExplicitlyDismissed() = withHost { host ->
        var count = 0
        val dialog = FeatureWindow(host, "Test") { count++ }
        dialog.show()
        dialog.fit()
        dialog.cancel()
        settle()
        assertTrue(dialog.isShowing)
        assertEquals(1, count)
        dialog.dismiss()
        assertFalse(dialog.isShowing)
    }
}
