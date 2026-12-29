package hehs.inkcanvas.qiqi.features

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.net.Uri
import android.os.Looper
import android.view.InputDevice
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.SurfaceHolder
import android.view.SurfaceView
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.SeekBar
import android.widget.TextView
import hehs.inkcanvas.qiqi.BoardLayout
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.MainActivity
import hehs.inkcanvas.qiqi.toolbarLabelsEnabled
import org.json.JSONArray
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
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.InputStream
import java.util.Base64
import java.util.concurrent.TimeUnit

/** Native views with deterministic slide frames and an isolated playback adapter. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w390dp-h840dp-port-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class PresentationUiTest {
    private class Host(owner: MainActivity) : FeatureHost by owner {
        override var layout = BoardLayout.forSize(390, 840)
        val messages = mutableListOf<String>()
        val saves = mutableListOf<String>()
        var destination: Uri? = null
        override fun saveAs(name: String, mime: String, result: (Uri?) -> Unit) {
            saves.add(mime)
            result(destination)
        }
        override fun message(text: String) { messages.add(text) }
    }

    private class Replay : RendererConnection {
        var closed = false
        var frame = SlideTarget(0, 0)
        @Volatile var choice = -1
        @Volatile var loading = false
        @Volatile var dropped = false
        @Volatile var edited = ""
        private val payloads = listOf("RIFF0000WAVE", "0000ftypisom").map {
            "\"" + Base64.getEncoder().encodeToString(it.toByteArray()) + "\""
        }
        override fun transfer(stream: InputStream, length: Long) { stream.readBytes() }
        override fun close() { closed = true }
        override fun call(method: String, vararg args: Any): Any = when (method) {
            "media" -> { choice = args[1] as Int; 1 }
            "status" -> if (loading) "" else "ok"
            "take" -> payloads[choice].drop(args[1] as Int).take(args[2] as Int)
            "discard" -> { dropped = true; true }
            else -> true
        }
        override fun request(method: String, vararg args: Any, maxChars: Int): Any {
            if (method == "paragraphs") {
                val start = args[0] as Int
                val rows = JSONArray()
                for (i in start until minOf(start + 24, 25)) rows.put("第${i + 1}段教学说明")
                return JSONArray().put(25).put(rows)
            }
            val slide = when (method) {
                "open" -> SlideTarget(0, 0)
                "replaceParagraph" -> { edited = args[1] as String; SlideTarget(args[2] as Int, 0) }
                else -> SlideTarget(args[0] as Int, args[1] as Int)
            }
            frame = slide
            val image = Bitmap.createBitmap(800, 450, Bitmap.Config.ARGB_8888)
            val canvas = Canvas(image)
            canvas.drawColor(Color.rgb(240, 246, 252))
            val brush = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.rgb(19, 58, 101); textSize = 42f }
            canvas.drawText("Forces in balance", 72f, 92f, brush)
            brush.color = Color.rgb(5, 115, 134)
            for (i in 0..slide.step.coerceAtMost(2)) canvas.drawRect(100f + 180 * i, 160f + i * 44,
                224f + 180 * i, 353f, brush)
            val data = ByteArrayOutputStream()
            check(image.compress(Bitmap.CompressFormat.JPEG, 92, data))
            image.recycle()
            val audio = JSONArray().put("lesson.wav").put("wav").put(true)
            val video = JSONArray().put("demo.mp4").put("mp4").put(false)
            val result = JSONArray().put(Base64.getEncoder().encodeToString(data.toByteArray())).put("Teacher")
                .put("push").put("l").put(190).put(2).put(JSONArray().put(audio).put(video))
            return if (method == "page") result else JSONArray().put(2).put(slide.page).put(result)
        }
    }

    private class Player : PresentationPlayer {
        lateinit var events: PresentationPlayer.Events
        var closed = false
        var playing = false
        val ready get() = ::events.isInitialized
        override var position = 0
        override fun prepare(data: SlideMediaData, events: PresentationPlayer.Events) {
            this.events = events
            val input = PresentationSource(data)
            assertEquals(12L, input.size)
            val tag = ByteArray(4)
            assertEquals(4, input.readAt(8, tag, 0, 4))
            val video = tag.contentEquals("isom".toByteArray())
            if (!video) assertArrayEquals("WAVE".toByteArray(), tag)
            input.close()
            assertEquals(-1, input.readAt(8, tag, 0, 4))
            if (video) events.ready(24000, 1920, 1080) else events.ready(24000, 0, 0)
        }
        override fun start(): Boolean { playing = true; return true }
        override fun pause() { playing = false }
        override fun display(holder: SurfaceHolder?) = Unit
        override fun seek(ms: Int) { position = ms }
        override fun close() { closed = true; playing = false }
    }

    private fun settle() = shadowOf(Looper.getMainLooper()).idleFor(50, TimeUnit.MILLISECONDS)
    private fun until(predicate: () -> Boolean) {
        val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(10)
        do {
            settle()
            if (predicate()) return
            Thread.sleep(10)
        } while (System.nanoTime() < deadline)
        fail("Presentation never became ready")
    }

    private fun View.walk(): Sequence<View> = sequence {
        if (visibility != View.VISIBLE) return@sequence
        yield(this@walk)
        if (this@walk is ViewGroup) for (i in 0 until childCount) yieldAll(getChildAt(i).walk())
    }
    private fun View.action(name: String) = walk().firstOrNull { it.isClickable && it.contentDescription == name }
    private fun View.tap(name: String) {
        val item = checkNotNull(action(name)) { "Missing $name" }
        assertTrue(name, item.isEnabled && item.performClick())
        settle()
    }
    private fun dialog() = ShadowDialog.getLatestDialog() as FeatureWindow
    private fun FeatureWindow.press(key: Int, meta: Int = 0) {
        dispatchKeyEvent(KeyEvent(0L, 10L, KeyEvent.ACTION_DOWN, key, 0, meta))
        dispatchKeyEvent(KeyEvent(0L, 30L, KeyEvent.ACTION_UP, key, 0, meta))
        settle()
    }
    private fun capture(root: View, width: Int, height: Int, name: String) {
        root.measure(View.MeasureSpec.makeMeasureSpec(width, View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(height, View.MeasureSpec.EXACTLY))
        root.layout(0, 0, width, height)
        root.walk().filter { it.isClickable && !it.contentDescription.isNullOrBlank() }.forEach {
            assertTrue(it.contentDescription.toString(), it.width > 0 && it.height > 0)
        }
        val folder = System.getProperty("ink.evidence")?.let(::File) ?: return
        check(folder.isDirectory || folder.mkdirs())
        val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
        try {
            root.draw(Canvas(bitmap))
            File(folder, "$name.png").outputStream().use { check(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)) }
        } finally { bitmap.recycle() }
    }

    private fun runDeck(extension: String = "ppsx", test: (Host, OfficeReader, Replay, Player) -> Unit) {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val owner = controller.get()
        owner.preferences.edit().putString("locale", "zh-Hans").commit()
        owner.reloadAppearance()
        settle()
        val host = Host(owner)
        val replay = Replay()
        val player = Player()
        val reader = OfficeReader(host, replay, { player }) {}
        val source = File(owner.cacheDir, "classroom.$extension").apply { writeBytes(byteArrayOf(1, 2)) }
        try {
            reader.open(Uri.fromFile(source))
            val root = dialog().panel
            until { root.action(host.str("app.webAnnotation.annotate"))?.isEnabled == true }
            test(host, reader, replay, player)
        } finally {
            reader.close()
            source.delete()
            controller.pause().stop().destroy()
        }
    }

    private fun draw(page: PagePreview) {
        val property = MotionEvent.PointerProperties().apply { id = 1; toolType = MotionEvent.TOOL_TYPE_STYLUS }
        for ((i, kind) in listOf(MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE, MotionEvent.ACTION_UP).withIndex()) {
            val point = MotionEvent.PointerCoords().apply {
                x = page.width * (.25f + .1f * i)
                y = page.height * .5f
                pressure = .6f
            }
            val input = MotionEvent.obtain(10L, 10L + i * 20, kind, 1, arrayOf(property), arrayOf(point),
                0, 0, 1f, 1f, 1, 0, InputDevice.SOURCE_STYLUS, 0)
            try { assertTrue(page.onTouchEvent(input)) } finally { input.recycle() }
        }
    }

    @Test fun tabletWordReaderKeepsSizingCommandsBesideAnnotationWhileResizing() = runDeck("doc") { host, reader, _, _ ->
        val root = dialog().panel
        host.layout = BoardLayout.forSize(960, 643)
        reader.layoutChanged()
        root.tap(host.str("modules.pdf.toolbar.fitWidth"))
        root.tap(host.str("app.webAnnotation.annotate"))
        root.tap(host.str("modules.pdf.toolbar.fitPage"))
        capture(root, 960, 643, "word-tablet-fit")
        host.layout = BoardLayout.forSize(390, 840)
        reader.layoutChanged()
        assertNull(root.action(host.str("modules.pdf.toolbar.fitPage")))
        root.tap(host.str("board.more.title"))
        val options = ShadowDialog.getLatestDialog().window!!.decorView
        assertNotNull(options.action(host.str("modules.pdf.toolbar.fitWidth")))
        ShadowDialog.getLatestDialog().dismiss()
    }

    @Test fun wordKeyboardSaveTracksInkAndTextIndependently() = runDeck("doc") { host, _, _, _ ->
        val shell = dialog()
        val root = shell.panel
        val ctrl = KeyEvent.META_CTRL_ON
        val docx = OfficeContract.types.getValue("docx")
        shell.press(KeyEvent.KEYCODE_F5)
        assertNull(root.action(host.str("app.courseware.exitPresentation")))
        shell.press(KeyEvent.KEYCODE_S, ctrl)
        assertEquals(listOf(docx), host.saves)
        root.tap(host.str("app.webAnnotation.annotate"))
        capture(root, 390, 840, "slides-word")
        val page = root.walk().filterIsInstance<PagePreview>().single()
        draw(page)
        shell.press(KeyEvent.KEYCODE_S, ctrl)
        shell.press(KeyEvent.KEYCODE_S, ctrl or KeyEvent.META_SHIFT_ON)
        page.ink!!.markSaved()
        shell.press(KeyEvent.KEYCODE_S, ctrl)
        page.ink!!.undo()
        assertTrue(page.ink!!.dirty && page.ink!!.snapshot().pages.isEmpty())
        shell.press(KeyEvent.KEYCODE_S, ctrl)
        assertEquals(listOf(docx, "application/pdf", docx, "application/pdf", "application/pdf"), host.saves)
    }

    @Test @Config(qualifiers = "w320dp-h620dp-port-mdpi")
    fun narrowWordReaderSupportsPagingAndEditingAtLargeFontScale() {
        val initial = RuntimeEnvironment.getFontScale()
        try {
            RuntimeEnvironment.setFontScale(1.3f)
            runDeck("docx") { host, reader, replay, _ ->
                val root = dialog().panel
                host.layout = BoardLayout.forSize(320, 620)
                reader.layoutChanged()
                val next = host.str("app.courseware.nextPage")
                val previous = host.str("app.courseware.previousPage")
                root.tap(next)
                until { root.action(previous)?.isEnabled == true }
                capture(root, 320, 620, "reader-word-320-130")
                assertFalse(root.action(next)!!.isEnabled)
                assertTrue(root.action(previous)!!.width >= 48)
                root.tap(host.str("board.more.title"))
                fun sheet() = ShadowDialog.getLatestDialog().window!!.decorView
                assertNull(sheet().action(host.str("app.courseware.notesShort")))
                assertNull(sheet().action(host.str("app.courseware.embeddedMedia")))
                sheet().tap(host.str("app.courseware.editBody"))
                val group = host.str("app.office.nextGroup")
                until { sheet().action(group)?.isEnabled == true }
                fun captureSheet(name: String) {
                    val window = ShadowDialog.getLatestDialog().window!!
                    capture(window.decorView, window.attributes.width, window.attributes.height, name)
                }
                captureSheet("reader-word-groups-320-130")
                sheet().tap(group)
                val paragraph = "25   第25段教学说明"
                until { sheet().action(paragraph) != null }
                sheet().tap(paragraph)
                val updated = "将测量结果填入下表，比较合力与加速度的变化。"
                sheet().walk().filterIsInstance<EditText>().single().setText(updated)
                captureSheet("reader-word-edit-320-130")
                sheet().tap(host.str("app.office.applyChanges"))
                until { replay.edited == updated && root.action(previous)?.isEnabled == true }
                assertEquals(SlideTarget(1, 0), replay.frame)
                assertTrue(host.messages.toString(), host.messages.isEmpty())
            }
        } finally {
            RuntimeEnvironment.setFontScale(initial)
        }
    }

    @Test fun saveAsCannotWriteAWordOrAnnotatedCopyOverItsSource() = runDeck("docx") { host, _, _, _ ->
        val source = File(host.activity.cacheDir, "classroom.docx")
        host.destination = Uri.fromFile(source)
        val shell = dialog()
        shell.press(KeyEvent.KEYCODE_S, KeyEvent.META_CTRL_ON or KeyEvent.META_SHIFT_ON)
        val root = shell.panel
        root.tap(host.str("app.webAnnotation.annotate"))
        capture(root, 390, 840, "slides-word")
        draw(root.walk().filterIsInstance<PagePreview>().single())
        shell.press(KeyEvent.KEYCODE_S, KeyEvent.META_CTRL_ON)
        assertEquals(listOf(OfficeContract.types.getValue("docx"), "application/pdf"), host.saves)
        assertEquals(List(2) { host.str("app.office.chooseDifferentTarget") }, host.messages)
        assertArrayEquals(byteArrayOf(1, 2), source.readBytes())
    }

    @Test fun presentationStepsDoNotSkipLastSlideAndBackPreservesInk() = runDeck { host, reader, replay, _ ->
        val shell = dialog()
        val root = shell.panel
        val pen = host.str("app.webAnnotation.annotate")
        val slide = host.str("app.courseware.nextPage")
        val end = host.str("app.courseware.exitPresentation")
        val animation = host.str("app.courseware.nextAnimation")
        root.tap(host.str("app.courseware.present"))
        capture(root, 390, 840, "slides-phone")
        assertTrue(shell.immersive)
        shell.onWindowFocusChanged(false)
        shell.onWindowFocusChanged(true)
        assertTrue(shell.immersive)
        root.tap(pen)
        val page = root.walk().filterIsInstance<PagePreview>().single()
        draw(page)
        capture(root, 390, 840, "slides-phone-ink")
        shell.press(KeyEvent.KEYCODE_SPACE)
        until { replay.frame == SlideTarget(0, 1) && root.action(animation)?.isEnabled == true }
        assertEquals(setOf(0), page.ink!!.snapshot().pages)
        host.layout = BoardLayout.forSize(960, 600)
        reader.layoutChanged()
        capture(root, 960, 600, "slides-tablet-ink")
        fun showsExitCaption() = root.action(end)!!.walk().filterIsInstance<TextView>().any { it.text == end }
        assertFalse(showsExitCaption())
        host.activity.toolbarLabelsEnabled = true
        try {
            reader.layoutChanged()
            capture(root, 960, 600, "slides-tablet-ink-labels")
            assertTrue(showsExitCaption())
        } finally {
            host.activity.getSharedPreferences("workspace", 0).edit().remove("toolLabels").apply()
            reader.layoutChanged()
            capture(root, 960, 600, "slides-tablet-ink")
        }
        val advanceX = root.action(animation)!!.left
        assertTrue(advanceX > 480)
        shell.press(KeyEvent.KEYCODE_DPAD_RIGHT)
        until { replay.frame == SlideTarget(0, 2) && root.action(slide)?.isEnabled == true }
        capture(root, 960, 600, "slides-tablet-last-step")
        assertEquals(advanceX, root.action(slide)!!.left)
        root.tap(slide)
        until { replay.frame == SlideTarget(1, 0) && root.action(animation)?.isEnabled == true }
        assertTrue(root.walk().filterIsInstance<TextView>().any { it.text.contains("2 / 2") })
        host.layout = BoardLayout.forSize(660, 300)
        reader.layoutChanged()
        capture(root, 660, 300, "slides-landscape")
        assertEquals(1f, page.alpha, 0f)
        assertEquals(0f, page.translationX, 0f)
        root.tap(animation)
        until { replay.frame == SlideTarget(1, 1) && root.action(animation)?.isEnabled == true }
        shell.press(KeyEvent.KEYCODE_PAGE_DOWN)
        until { replay.frame == SlideTarget(1, 2) && root.action(slide)?.isEnabled == false && page.isEnabled }
        shell.cancel()
        settle()
        assertTrue(shell.isShowing && !replay.closed && page.ink!!.dirty)
        assertFalse(shell.immersive)
        assertNull(root.action(end))
        shell.press(KeyEvent.KEYCODE_F5)
        until { replay.frame == SlideTarget(0, 0) && root.action(animation)?.isEnabled == true }
        assertNotNull(root.action(end))
        shell.press(KeyEvent.KEYCODE_ESCAPE)
        assertNull(root.action(end))
        assertTrue(host.messages.toString(), host.messages.isEmpty())
    }

    @Test fun backgroundingCancelsPendingMediaAndPreservesTheSlide() = runDeck { host, reader, replay, player ->
        val root = dialog().panel
        replay.loading = true
        root.tap(host.str("board.more.title"))
        ShadowDialog.getLatestDialog().window!!.decorView.tap(host.str("app.courseware.embeddedMedia"))
        ShadowDialog.getLatestDialog().window!!.decorView.tap(host.str("app.courseware.audioMedia", "lesson.wav"))
        until { replay.choice == 0 }
        reader.pause()
        until { replay.dropped && root.action(host.str("app.courseware.present"))?.isEnabled == true }
        assertFalse(player.playing || replay.closed)
        assertTrue(host.messages.isEmpty())
    }

    @Test fun videoRetainsItsAspectRatioAndFailureReturnsToTheOpenSlide() = runDeck { host, reader, replay, player ->
        val shell = dialog()
        shell.panel.tap(host.str("board.more.title"))
        ShadowDialog.getLatestDialog().window!!.decorView.tap(host.str("app.courseware.embeddedMedia"))
        ShadowDialog.getLatestDialog().window!!.decorView.tap(host.str("app.courseware.videoMedia", "demo.mp4"))
        until { player.ready }
        assertEquals(1, replay.choice)
        val media = dialog()
        val panel = media.panel
        val surface = panel.walk().filterIsInstance<SurfaceView>().single()
        for ((width, height) in listOf(390 to 840, 660 to 300)) {
            host.layout = BoardLayout.forSize(width, height)
            reader.layoutChanged()
            panel.measure(View.MeasureSpec.makeMeasureSpec(width, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(height, View.MeasureSpec.EXACTLY))
            panel.layout(0, 0, width, height)
            val size = surface.layoutParams
            assertEquals(16f / 9f, size.width.toFloat() / size.height, .02f)
        }
        player.events.failed()
        assertTrue(player.closed && !media.isShowing && shell.isShowing && !replay.closed)
        assertEquals(listOf(host.str("dialogs.toast.embeddedMediaUnplayable")), host.messages)
        assertEquals(SlideTarget(0, 0), replay.frame)
    }

    @Test fun mediaIsOptInAndHandlesPauseSeekReplayAndDisposal() = runDeck { host, reader, replay, player ->
        val root = dialog().panel
        root.tap(host.str("app.courseware.present"))
        root.tap(host.str("board.more.title"))
        ShadowDialog.getLatestDialog().window!!.decorView.tap(host.str("app.courseware.embeddedMedia"))
        val list = ShadowDialog.getLatestDialog().window!!.decorView
        assertNotNull(list.action(host.str("app.courseware.videoMedia", "demo.mp4")))
        assertEquals(-1, replay.choice)
        list.tap(host.str("app.courseware.audioMedia", "lesson.wav"))
        until { player.playing }
        assertEquals(0, replay.choice)
        val media = dialog()
        val panel = media.panel
        capture(panel, 390, 290, "slides-audio")
        reader.pause()
        assertFalse(player.playing)
        panel.tap(host.str("dialogs.common.play"))
        assertTrue(player.playing)
        player.position = 5200
        shadowOf(Looper.getMainLooper()).idleFor(400, TimeUnit.MILLISECONDS)
        val bar = panel.walk().filterIsInstance<SeekBar>().single()
        assertEquals(5200, bar.progress)
        panel.tap(host.str("dialogs.common.pause"))
        assertFalse(player.playing)
        player.events.completed()
        assertEquals(24000, bar.progress)
        panel.tap(host.str("dialogs.common.play"))
        assertEquals(0, player.position)
        assertTrue(player.playing)
        media.press(KeyEvent.KEYCODE_ESCAPE)
        assertTrue(player.closed && !replay.closed)
        assertEquals(SlideTarget(0, 0), replay.frame)
        assertTrue(host.messages.toString(), host.messages.isEmpty())
    }
}
