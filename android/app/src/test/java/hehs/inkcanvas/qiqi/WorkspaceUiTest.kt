package hehs.inkcanvas.qiqi

import android.app.Activity
import android.app.Dialog
import android.content.ClipData
import android.content.Intent
import android.content.pm.ShortcutManager
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Rect
import android.graphics.RectF
import android.net.Uri
import android.os.Looper
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.ImageView
import hehs.inkcanvas.qiqi.board.BackgroundPages
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.features.FeatureWindow
import hehs.inkcanvas.qiqi.features.PagePreview
import java.io.ByteArrayOutputStream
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
import java.io.File
import java.io.FileNotFoundException
import java.util.Locale
import java.util.concurrent.TimeUnit

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class WorkspaceUiTest {
    @get:org.junit.Rule val recoveryFiles = org.junit.rules.TemporaryFolder()
    private val recovery by lazy { InkRecoveryFixture(recoveryFiles.newFolder()) }
    private fun settle() = shadowOf(Looper.getMainLooper()).idleFor(100, TimeUnit.MILLISECONDS)

    private fun View.walk(): Sequence<View> = sequence {
        yield(this@walk)
        if (this@walk is ViewGroup) {
            for (i in 0 until childCount) yieldAll(getChildAt(i).walk())
        }
    }

    private fun View.tap(label: String) {
        val action = walk().firstOrNull { it.contentDescription?.toString() == label && it.isClickable }
        assertNotNull("Missing action $label", action)
        assertTrue("Disabled action $label", action!!.isEnabled)
        assertTrue(action.performClick())
        settle()
    }

    private fun layout(activity: MainActivity, width: Int, height: Int) {
        val orientation = if (width > height) "land" else "port"
        RuntimeEnvironment.setQualifiers("w${width}dp-h${height}dp-$orientation-mdpi")
        val root = activity.chrome.parent as View
        // Resize the content viewport in-place, as an embedded split-screen host does.
        val pxWidth = activity.dp(width)
        val pxHeight = activity.dp(height)
        root.layoutParams = root.layoutParams.apply {
            this.width = pxWidth
            this.height = pxHeight
        }
        root.requestLayout()
        repeat(2) {
            root.measure(View.MeasureSpec.makeMeasureSpec(activity.dp(width), View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(activity.dp(height), View.MeasureSpec.EXACTLY))
            root.layout(0, 0, activity.dp(width), activity.dp(height))
            settle()
        }
    }

    private fun screenshot(view: View, name: String) {
        val folder = System.getProperty("ink.evidence")?.let(::File) ?: return
        check(folder.isDirectory || folder.mkdirs())
        val bitmap = Bitmap.createBitmap(view.width, view.height, Bitmap.Config.ARGB_8888)
        try {
            view.draw(Canvas(bitmap))
            File(folder, "$name.png").outputStream().use { check(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)) }
        } finally { bitmap.recycle() }
    }

    private fun dialog(): Dialog = checkNotNull(ShadowDialog.getLatestDialog()).also { assertTrue(it.isShowing) }

    private fun ViewGroup.assertTarget(label: String, host: MainActivity) {
        val view = walk().firstOrNull { it.isShown && it.isClickable && it.contentDescription == label }
        assertNotNull("Missing visible action $label", view)
        val rect = Rect(0, 0, view!!.width, view.height)
        offsetDescendantRectToMyCoords(view, rect)
        assertTrue("$label outside ${width}x${height} at $rect", Rect(0, 0, width, height).contains(rect))
        assertTrue("Undersized target $label at $rect", rect.width() >= host.dp(48) && rect.height() >= host.dp(48))
    }

    @Test fun narrowBoardKeepsFileSharingSelectionAndConfirmationUsableWithLargeText() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        val scale = RuntimeEnvironment.getFontScale()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            repeat(11) { host.board.addPage() }
            host.board.insertText("12")
            host.board.deselect()
            val chrome = host.chrome
            for ((width, height) in listOf(240 to 530, 241 to 240, 320 to 240, 360 to 320, 600 to 240, 700 to 360)) {
                layout(host, width, height)
                RuntimeEnvironment.setFontScale(1.6f)
                chrome.refresh(true)
                settle()
                for (id in listOf("board.more.file", "mobile.share", "board.dock.pen", "board.toolbar.undo", "board.toolbar.more"))
                    chrome.assertTarget(host.str(id), host)
                host.board.selectAll()
                settle()
                chrome.assertTarget(host.str("board.toolbar.selectionOptions"), host)
                chrome.assertTarget(host.str("controls.selectionToolbar.deselect"), host)
                val bars = List(chrome.childCount) { chrome.getChildAt(it) }
                for ((index, bar) in bars.withIndex()) {
                    val rect = Rect(bar.left, bar.top, bar.right, bar.bottom)
                    for (other in bars.drop(index + 1))
                        assertFalse("Bars overlap on $width x $height", Rect.intersects(rect,
                            Rect(other.left, other.top, other.right, other.bottom)))
                }
                if (width == 240 || width == 320) screenshot(chrome.parent as View, "compact-selection-$width")
                chrome.tap(host.str("controls.selectionToolbar.deselect"))
                assertFalse(host.board.hasSelection)
            }
            layout(host, 240, 320)
            RuntimeEnvironment.setFontScale(1.6f)
            host.board.selectAll()
            settle()
            chrome.tap(host.str("board.toolbar.selectionOptions"))
            val selected = dialog().window!!.decorView
            screenshot(selected, "compact-selection-menu")
            selected.tap(host.str("controls.selectionToolbar.deselect"))
            assertFalse(host.board.hasSelection)
            chrome.tap(host.str("board.more.file"))
            val file = dialog().window!!.decorView
            screenshot(file, "compact-file-menu")
            assertTrue(file.walk().any { it.contentDescription == host.str("board.common.save") })
            file.tap(host.str("mobile.quickNote"))
            val confirm = dialog().window!!.decorView as ViewGroup
            val heading = confirm.walk().filterIsInstance<android.widget.TextView>()
                .single { it.text.toString() == host.str("modules.infinite.window.unsavedMessage") }
            assertTrue("Unsaved changes warning truncated", (0 until heading.lineCount).all {
                heading.layout.getEllipsisCount(it) == 0
            })
            confirm.assertTarget(host.str("board.common.save"), host)
            confirm.assertTarget(host.str("board.common.cancel"), host)
            screenshot(confirm, "compact-exit")
            confirm.tap(host.str("board.common.save"))
            val activity = shadowOf(host)
            await { activity.peekNextStartedActivityForResult() != null }
            val intent = activity.nextStartedActivityForResult.intent
            assertEquals(Intent.ACTION_CREATE_DOCUMENT, intent.action)
            activity.receiveResult(intent, Activity.RESULT_CANCELED, Intent())
            settle()
            assertTrue(host.hasUnsavedBoard)
            assertEquals(12, host.board.pageCount)
            chrome.tap(host.str("board.toolbar.more"))
            dialog().window!!.decorView.tap(host.str("controls.boardPenPalette.highlighter"))
            assertEquals(InkTool.HIGHLIGHTER, host.board.tool)
        } finally {
            RuntimeEnvironment.setFontScale(scale)
            controller.pause().stop().destroy()
        }
    }

    @Test fun phoneTabletAndLandscapeKeepToolsVisibleWithoutCollisions() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            val sizes = listOf(320 to 620, 390 to 840, 740 to 320, 700 to 540, 1024 to 720, 1366 to 860)
            for ((w, h) in sizes) {
                layout(host, w, h)
                val chrome = host.chrome
                assertEquals("Phone/split-screen width did not change", host.dp(w), chrome.width)
                val bounds = mutableListOf<Rect>()
                assertTrue("Toolbar missing at $w x $h", chrome.childCount >= 2)
                for (i in 0 until chrome.childCount) {
                    val child = chrome.getChildAt(i)
                    val area = Rect(child.left, child.top, child.right, child.bottom)
                    assertTrue("Bar $area off-screen at $w x $h",
                        Rect(0, 0, chrome.width, chrome.height).contains(area))
                    assertFalse("Bar collision at $w x $h in $bounds", bounds.any { Rect.intersects(area, it) })
                    bounds += area
                }
                assertTrue(chrome.walk().any { it.contentDescription == host.str("board.dock.pen") })
                screenshot(chrome.parent as View, "shell-${w}x$h")
            }
            assertEquals(CanvasLayout.WIDE, host.layout.mode)
            host.chrome.tap(host.str("board.toolbar.eraser"))
            assertEquals(InkTool.ERASER, host.board.tool)
            host.chrome.tap(host.str("board.dock.pen"))
            assertEquals(InkTool.PEN, host.board.tool)
            host.chrome.tap(host.str("board.dock.pen"))
            dialog().window!!.decorView.tap(host.str("settings.writing.section.inkWash"))
            assertEquals(InkTool.INK_WASH, host.board.tool)
            dialog().dismiss()
            settle()
            host.chrome.tap(host.str("board.toolbar.addPage"))
            assertEquals(2, host.board.pageCount)
            host.chrome.tap(host.str("board.toolbar.undo"))
            assertEquals(1, host.board.pageCount)
            host.chrome.tap(host.str("board.toolbar.redo"))
            assertEquals(2, host.board.pageCount)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun tabletLessonAndLargeTextPhoneRemainActionable() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        val initialScale = RuntimeEnvironment.getFontScale()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 1024, 720)
            host.board.load(lessonBoard())
            settle()
            screenshot(host.chrome.parent as View, "tablet-lesson")
            host.chrome.tap(host.str("board.toolbar.nextPage"))
            assertEquals(1, host.board.pageIndex)
            host.chrome.tap(host.str("board.toolbar.previousPage"))
            assertEquals(0, host.board.pageIndex)
            host.chrome.tap(host.str("board.dock.pen"))
            screenshot(dialog().window!!.decorView, "tablet-palette")
            dialog().dismiss()
            settle()
            layout(host, 320, 648)
            host.preferences.edit().putString("locale", "ar").commit()
            RuntimeEnvironment.setQualifiers("+night")
            RuntimeEnvironment.setFontScale(1.3f)
            host.reloadAppearance()
            settle()
            assertTrue(host.ui.dark)
            assertEquals(View.LAYOUT_DIRECTION_RTL, host.ui.strings.direction)
            assertEquals("١", host.ui.strings.number(1))
            screenshot(host.chrome.parent as View, "phone-ar-dark-130")
            host.chrome.tap(host.str("mobile.share"))
            screenshot(dialog().window!!.decorView, "phone-ar-share-130")
            dialog().dismiss()
            settle()
            host.chrome.tap(host.str("board.toolbar.eraser"))
            assertEquals(InkTool.ERASER, host.board.tool)
        } finally {
            RuntimeEnvironment.setFontScale(initialScale)
            controller.pause().stop().destroy()
        }
    }

    @Test fun paletteValidatesPersistsAndReusesCustomInkOnWideScreens() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 1366, 860)
            host.chrome.tap(host.str("board.dock.pen"))
            val palette = dialog().window!!.decorView
            assertTrue(palette.walk().filterIsInstance<InkSamplePreview>().single().width > 0)
            palette.tap(host.str("controls.colorPalette.addCustom"))
            val editor = dialog().window!!.decorView
            val code = editor.walk().filterIsInstance<EditText>().single()
            code.setText("#12GG33")
            editor.tap(host.str("board.common.confirm"))
            assertNotNull(code.error)
            code.setText("#126A85")
            settle()
            assertNull(code.error)
            screenshot(editor, "tablet-color")
            editor.tap(host.str("board.common.confirm"))
            assertEquals(0xff126a85.toInt(), host.board.inkColor)
            assertEquals(listOf(host.board.inkColor), host.menus.customColors())
            host.chrome.tap("#D13438")
            assertEquals(0xffd13438.toInt(), host.board.inkColor)
            host.chrome.tap(host.str("board.dock.pen"))
            dialog().window!!.decorView.tap("#126A85")
            assertEquals(0xff126a85.toInt(), host.board.inkColor)
            host.menus.savePreferences()
            host.menus.restorePreferences()
            assertEquals(0xff126a85.toInt(), host.board.inkColor)
            host.chrome.tap("#172235")
            host.board.backgroundStyle = hehs.inkcanvas.qiqi.board.BoardBackground.BLACK
            assertEquals(android.graphics.Color.WHITE, host.board.inkColor)
            host.board.undo()
            assertEquals(0xff172235.toInt(), host.board.inkColor)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun pairingCameraReceivesOnlyATemporaryInMemoryThumbnail() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            val shadow = shadowOf(host)
            val results = mutableListOf<Bitmap?>()
            host.scanPairingPhoto { results += it }
            val first = shadow.nextStartedActivityForResult.intent
            assertEquals(android.provider.MediaStore.ACTION_IMAGE_CAPTURE, first.action)
            assertFalse(first.hasExtra(android.provider.MediaStore.EXTRA_OUTPUT))
            assertNull(first.clipData)
            assertNull(first.data)
            shadow.receiveResult(first, Activity.RESULT_CANCELED, null)
            assertEquals(listOf<Bitmap?>(null), results)
            val thumbnail = Bitmap.createBitmap(32, 40, Bitmap.Config.ARGB_8888)
            host.scanPairingPhoto { results += it }
            val second = shadow.nextStartedActivityForResult.intent
            shadow.receiveResult(second, Activity.RESULT_OK, Intent().putExtra("data", thumbnail))
            assertEquals(2, results.size)
            assertEquals(32, results.last()?.width)
            assertEquals(40, results.last()?.height)
            assertFalse(File(host.cacheDir, "exchange").listFiles().orEmpty().isNotEmpty())
            results.last()!!.recycle()
        } finally { controller.pause().stop().destroy() }
    }

    /** Robolectric has no PDFium renderer. The production reader UI uses rendered board pages here. */
    private class LessonPdf(
        override val supportsText: Boolean, override val recoverySource: PageInkSource? = null
    ) : PdfBook {
        val lesson = lessonBoard()
        lateinit var layoutChanged: () -> Unit
        override val originalUri = Uri.parse("content://lesson.docs/document/unit%3Alesson.pdf")
        override var copyFactory: ((PageInkSnapshot, PdfArrangement?) -> PdfCopy)? = null
        override val count = 2
        override val hasLegacy = false
        var imported: List<Int>? = null
        @Volatile var released = false
        override fun open() = Unit
        override fun close() { released = true }
        override fun pageSize(index: Int) = rasterSize(lesson.pageRatio(index), 1200)
        override fun render(index: Int, edge: Int): Bitmap {
            val size = rasterSize(lesson.pageRatio(index), edge.coerceAtMost(1200))
            return lesson.exportPageBitmap(index, size.width, size.height)
        }
        override fun search(term: String, progress: (Int) -> Unit): List<PdfMatch> {
            check(term == "sin")
            return listOf(PdfMatch(0, listOf(RectF(.63f, .17f, .73f, .22f))),
                PdfMatch(1, listOf(RectF(.1f, .2f, .2f, .3f))))
        }
        override fun pageText(index: Int) = "y = sin x"
        override fun importPages(pages: List<PdfSlot>, ink: PageInkSnapshot, progress: (Int) -> Unit): BackgroundPages {
            imported = pages.map { it.source }
            return preparePdfBoardPages(pages, ink, progress) { index, _ -> render(index, 800) }
        }
    }

    private fun await(ready: () -> Boolean) {
        val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(10)
        while (System.nanoTime() < deadline) {
            settle()
            if (ready()) return
            Thread.sleep(12)
        }
        fail("Workspace failed to reach requested state")
    }

    private fun reader(viewport: Pair<Int, Int>, searchable: Boolean, fixture: InkRecoveryFixture? = null,
                       check: (MainActivity, FeatureWindow, LessonPdf) -> Unit) {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        val book = LessonPdf(searchable, fixture?.pdf())
        val reader = PdfReader(activity, "三角函数.pdf", book, fixture?.store ?: PageInkStore.device(activity)) {}
        book.layoutChanged = reader::layoutChanged
        try {
            activity.preferences.edit().putString("locale", "zh-Hans").commit()
            activity.reloadAppearance()
            layout(activity, viewport.first, viewport.second)
            reader.show()
            val dialog = dialog() as FeatureWindow
            await { dialog.panel.walk().filterIsInstance<PagePreview>().any { it.isEnabled } }
            val size = dialog.window!!.attributes
            dialog.panel.measure(View.MeasureSpec.makeMeasureSpec(size.width, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(size.height, View.MeasureSpec.EXACTLY))
            dialog.panel.layout(0, 0, size.width, size.height)
            check(activity, dialog, book)
        } finally {
            reader.close()
            await { book.released }
            controller.pause().stop().destroy()
        }
    }

    @Test fun phoneReaderPicksThumbnailsAndImportsInTheRequestedOrder() = reader(390 to 840, false) { host, dialog, book ->
        val panel = dialog.panel
        val preview = panel.walk().filterIsInstance<PagePreview>().single()
        screenshot(panel, "pdf-phone")
        assertFalse(panel.walk().any { it.contentDescription == host.str("modules.pdf.contextMenu.searchDocument") })
        panel.tap(host.str("board.pageNavigator.overview"))
        val sheet = dialog().window!!.decorView
        await { sheet.walk().filterIsInstance<ImageView>().count { it.drawable != null } >= 2 }
        screenshot(sheet, "pdf-pages")
        sheet.tap(host.str("mobile.page", 2))
        await { preview.isEnabled && preview.contentDescription == host.str("modules.pdf.module.pageTitle", "三角函数.pdf", 2) }
        panel.tap(host.str("modules.pdf.toolbar.importToBoard"))
        val range = dialog().window!!.decorView
        val input = range.walk().filterIsInstance<EditText>().single()
        input.setText("99")
        range.tap(host.str("dialogs.common.import"))
        assertNotNull(input.error)
        input.setText("٢-١")
        range.tap(host.str("dialogs.common.import"))
        await { !dialog.isShowing }
        assertEquals(listOf(1, 0), book.imported)
        assertEquals(2, host.board.pageCount)
        host.board.undo()
        assertEquals(1, host.board.pageCount)
    }

    @Test fun compactPdfProtectsInkAndKeepsNavigationVisibleInATinySplitWindow() =
        reader(240 to 240, true) { host, window, book ->
            val scale = RuntimeEnvironment.getFontScale()
            try {
                RuntimeEnvironment.setFontScale(1.6f)
                book.copyFactory = { _, _ -> PdfCopy { output, _ -> output.writeText("preview") } }
                val root = window.panel
                val preview = root.walk().filterIsInstance<PagePreview>().single()
                val ink = checkNotNull(preview.ink)
                val pen = host.str("app.webAnnotation.annotate")
                val save = host.str("controls.pdfOrganizer.saveCopy")
                for (id in listOf("dialogs.common.close", "modules.pdf.toolbar.nextPage", "app.webAnnotation.annotate",
                    "modules.pdf.organizer.title", "board.more.title", "modules.pdf.toolbar.importToBoard"))
                    root.assertTarget(host.str(id), host)
                root.tap(host.str("modules.pdf.organizer.title"))
                val editor = dialog() as FeatureWindow
                editor.awaitTiles()
                editor.panel.assertTarget(host.str("board.more.title"), host)
                editor.panel.assertTarget(save, host)
                screenshot(editor.panel, "compact-organizer")
                editor.panel.tap(host.str("board.more.title"))
                dialog().window!!.decorView.tap(host.str("modules.pdf.organizer.rotateSelectedCounterclockwise"))
                editor.panel.tap(host.str("dialogs.common.close"))
                root.tap(host.str("modules.pdf.toolbar.nextPage"))
                await { preview.isEnabled && ink.snapshot().pages.isEmpty() }
                root.tap(pen)
                window.measurePanel()
                assertTrue(ink.active)
                assertTrue(preview.height >= host.dp(64))
                root.assertTarget(host.ui.annotationLabel(true), host)
                for (id in listOf("dialogs.common.close", "modules.pdf.toolbar.previousPage",
                    "board.more.title", "modules.pdf.toolbar.importToBoard", "controls.pdfOrganizer.saveCopy"))
                    root.assertTarget(host.str(id), host)
                for ((i, type) in listOf(MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE, MotionEvent.ACTION_UP).withIndex()) {
                    val event = MotionEvent.obtain(0, 10L * i, type, preview.width * (.4f + .1f * i), preview.height * .5f, 0)
                    try { assertTrue(preview.dispatchTouchEvent(event)) } finally { event.recycle() }
                }
                settle()
                assertEquals(setOf(1), ink.changedPages())
                window.measurePanel()
                screenshot(root, "compact-pdf-ink")
                root.tap(host.ui.annotationLabel(true))
                assertFalse(ink.active)
                assertTrue(ink.dirty)
                root.tap(host.str("dialogs.common.close"))
                dialog().window!!.decorView.tap(save)
                val shadow = shadowOf(host)
                await { shadow.peekNextStartedActivityForResult() != null }
                shadow.receiveResult(shadow.nextStartedActivityForResult.intent, Activity.RESULT_CANCELED, Intent())
                await { preview.isEnabled }
                assertTrue(ink.dirty && window.isShowing)
                window.cancel()
                settle()
                dialog().window!!.decorView.tap(host.str("modules.pdf.close.dontSave"))
                await { !window.isShowing }
            } finally { RuntimeEnvironment.setFontScale(scale) }
        }

    @Test fun tabletReaderSearchHighlightsTextAndKeepsTheSourceReadOnly() = reader(1024 to 720, true) { host, dialog, _ ->
        val panel = dialog.panel
        val preview = panel.walk().filterIsInstance<PagePreview>().single()
        screenshot(panel, "pdf-tablet")
        panel.tap(host.str("modules.pdf.contextMenu.zoomIn"))
        panel.tap(host.str("modules.pdf.toolbar.fitPage"))
        panel.tap(host.str("modules.pdf.contextMenu.searchDocument"))
        val sheet = dialog().window!!.decorView
        sheet.walk().filterIsInstance<EditText>().single().setText("sin")
        sheet.tap(host.str("modules.pdf.sidebar.tabSearch"))
        await { preview.isEnabled && panel.walk().any { it.contentDescription == host.str("modules.pdf.search.nextResult") } }
        val bounds = dialog.window!!.attributes
        panel.measure(View.MeasureSpec.makeMeasureSpec(bounds.width, View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(bounds.height, View.MeasureSpec.EXACTLY))
        panel.layout(0, 0, bounds.width, bounds.height)
        screenshot(panel, "pdf-search")
        panel.tap(host.str("modules.pdf.search.nextResult"))
        await { preview.isEnabled && preview.contentDescription == host.str("modules.pdf.module.pageTitle", "三角函数.pdf", 2) }
        panel.tap(host.str("modules.pdf.search.close"))
        await { preview.isEnabled }
        panel.tap(host.str("app.courseware.text"))
        await { ShadowDialog.getLatestDialog()?.let { it !== dialog && it.isShowing } == true }
        val text = dialog().window!!.decorView.walk().filterIsInstance<android.widget.TextView>()
        assertTrue(text.any { it.text.toString() == "y = sin x" && it.isTextSelectable })
        assertFalse(host.board.dirty)
    }

    @Test fun tabletReaderInkGoesThroughUndoRedoEraserAndAnEditableBoardImport() =
        reader(1024 to 720, true) { host, dialog, _ ->
            val panel = dialog.panel
            val view = panel.walk().filterIsInstance<PagePreview>().single()
            val ink = requireNotNull(view.ink)
            fun fit() {
                settle()
                val area = dialog.window!!.attributes
                panel.measure(View.MeasureSpec.makeMeasureSpec(area.width, View.MeasureSpec.EXACTLY),
                    View.MeasureSpec.makeMeasureSpec(area.height, View.MeasureSpec.EXACTLY))
                panel.layout(0, 0, area.width, area.height)
            }
            fun line(cancel: Boolean = false) {
                for (i in 0..30) {
                    val type = when (i) {
                        0 -> MotionEvent.ACTION_DOWN
                        30 -> if (cancel) MotionEvent.ACTION_CANCEL else MotionEvent.ACTION_UP
                        else -> MotionEvent.ACTION_MOVE
                    }
                    val x = view.width * (.28f + i * .013f)
                    val y = view.height * .74f
                    val input = MotionEvent.obtain(0L, i * 8L, type, x, y, 0)
                    try { assertTrue(view.dispatchTouchEvent(input)) } finally { input.recycle() }
                }
                settle()
            }
            panel.tap(host.str("app.webAnnotation.annotate"))
            fit()
            assertTrue(ink.active)
            line(cancel = true)
            assertFalse(ink.dirty)
            panel.tap(host.str("modules.pdf.toolbar.fitWidth"))
            line()
            assertTrue(ink.dirty)
            val original = ink.snapshot()
            val stroke = original.strokes(0, 1000f).single()
            assertEquals(280f, stroke.samples.first().pos.x, 1f)
            assertEquals(670f, stroke.samples.last().pos.x, 1f)
            panel.tap(host.str("board.toolbar.eraser"))
            line()
            assertTrue(ink.snapshot().pages.isEmpty())
            panel.tap(host.str("board.toolbar.undo"))
            assertTrue(original.sameAs(ink.snapshot()))
            panel.tap(host.str("board.toolbar.undo"))
            assertFalse(ink.dirty)
            panel.tap(host.str("board.toolbar.redo"))
            panel.tap(host.str("modules.pdf.toolbar.nextPage"))
            await { view.isEnabled && view.contentDescription == host.str("modules.pdf.module.pageTitle", "三角函数.pdf", 2) }
            panel.tap(host.str("controls.boardPenPalette.highlighter"))
            fit()
            line()
            assertEquals(setOf(0, 1), ink.snapshot().pages)
            assertTrue(ink.snapshot().strokes(1, 700f).single().style.highlighter)
            panel.tap(host.str("board.toolbar.undo"))
            assertTrue(original.sameAs(ink.snapshot()))
            panel.tap(host.str("modules.pdf.toolbar.previousPage"))
            await { view.isEnabled && view.contentDescription == host.str("modules.pdf.module.pageTitle", "三角函数.pdf", 1) }
            fit()
            screenshot(panel, "pdf-reader-ink")
            assertFalse(host.hasUnsavedBoard)
            dialog.cancel()
            settle()
            dialog().window!!.decorView.tap(host.str("modules.pdf.close.cancel"))
            assertTrue(dialog.isShowing)
            assertTrue(ink.dirty)
            panel.tap(host.str("modules.pdf.toolbar.importToBoard"))
            dialog().window!!.decorView.tap(host.str("app.office.allPages"))
            await { !dialog.isShowing }
            val imported = host.board.snapshot().document.main.pages[0]
            assertEquals(stroke.id, imported.elements.filterIsInstance<hehs.inkcanvas.qiqi.board.Stroke>().single().id)
            assertTrue(host.hasUnsavedBoard)
        }

    @Test fun phoneReaderAllowsTwoFingerPanningWithoutLeavingAStrayStroke() =
        reader(390 to 840, true) { host, window, _ ->
            val panel = window.panel
            panel.tap(host.str("app.webAnnotation.annotate"))
            val view = panel.walk().filterIsInstance<PagePreview>().single()
            val ink = checkNotNull(view.ink)
            host.board.fingerDraw = true
            val size = window.window!!.attributes
            panel.measure(View.MeasureSpec.makeMeasureSpec(size.width, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(size.height, View.MeasureSpec.EXACTLY))
            panel.layout(0, 0, size.width, size.height)
            view.zoomBy(2f)
            var time = 200L
            fun send(action: Int, vararg xs: Float) {
                val pointers = Array(xs.size) { i ->
                    MotionEvent.PointerProperties().apply { id = i; toolType = MotionEvent.TOOL_TYPE_FINGER }
                }
                val positions = Array(xs.size) { i ->
                    MotionEvent.PointerCoords().apply {
                        x = view.width * xs[i]
                        y = view.height * .5f
                        pressure = .6f
                    }
                }
                val packet = MotionEvent.obtain(200, time, action, xs.size, pointers, positions, 0, 0, 1f, 1f,
                    1, 0, android.view.InputDevice.SOURCE_TOUCHSCREEN, 0)
                try { assertTrue(view.dispatchTouchEvent(packet)) } finally { packet.recycle() }
                time += 16
            }
            val second = 1 shl MotionEvent.ACTION_POINTER_INDEX_SHIFT
            send(MotionEvent.ACTION_DOWN, .30f)
            send(MotionEvent.ACTION_POINTER_DOWN or second, .30f, .70f)
            send(MotionEvent.ACTION_MOVE, .40f, .80f)
            send(MotionEvent.ACTION_MOVE, .50f, .90f)
            send(MotionEvent.ACTION_POINTER_UP or second, .50f, .90f)
            send(MotionEvent.ACTION_UP, .50f)
            assertFalse(ink.dirty)
            send(MotionEvent.ACTION_DOWN, .50f)
            send(MotionEvent.ACTION_MOVE, .54f)
            send(MotionEvent.ACTION_UP, .58f)
            val stroke = ink.snapshot().strokes(0, INK_PAGE_WIDTH).single()
            assertEquals(400f, stroke.samples.first().pos.x, 1f)
            assertEquals(440f, stroke.samples.last().pos.x, 1f)
            ink.undo()
            assertFalse(ink.dirty)
        }

    private fun FeatureWindow.readingOption(host: MainActivity, key: String) {
        val title = host.str("modules.pdf.toolbar.readingMode")
        if (panel.walk().any { it.isShown && it.contentDescription == title }) panel.tap(title)
        else {
            panel.tap(host.str("board.more.title"))
            dialog().window!!.decorView.tap(title)
        }
        dialog().window!!.decorView.tap(host.str(key))
        val stream = panel.walk().filterIsInstance<PdfContinuousView>().single()
        val single = panel.walk().filterIsInstance<PagePreview>().single()
        if (key == "app.courseware.pdfMode.single") await { single.isEnabled && single.isShown }
        else await { stream.isEnabled && stream.isShown }
        measurePanel()
    }

    @Test fun continuousViewportDiscardsLatePagesAndQueuesOnlyOneVisibleRender() =
        reader(390 to 840, false) { host, window, _ ->
            val ink = checkNotNull(window.panel.walk().filterIsInstance<PagePreview>().single().ink)
            val pending = mutableListOf<Pair<Int, (Bitmap?) -> Unit>>()
            val binding = PdfContinuousView.Binding(host.ui, ink, {}) { page, _, done -> pending += page to done }
            val view = PdfContinuousView(host)
            val layout = PdfReadingLayout(FloatArray(1000) { 1300f }, false, false, 36f)
            fun frame() = Bitmap.createBitmap(60, 78, Bitmap.Config.ARGB_8888)
            try {
                view.layout(0, 0, 360, 480)
                view.bind(binding, layout, 0, null)
                assertEquals(0, pending.single().first)
                for (page in 1..999) view.jump(page)
                val late = frame()
                assertEquals(1, pending.size)
                pending.removeAt(0).second(late)
                assertTrue(late.isRecycled)
                assertEquals(999, pending.single().first)
                val current = frame()
                pending.removeAt(0).second(current)
                assertTrue(view.rendered(999))
                view.jump(551)
                assertTrue(current.isRecycled)
                val afterClose = frame()
                view.release()
                pending.removeAt(0).second(afterClose)
                assertTrue(afterClose.isRecycled)
                assertTrue(pending.isEmpty())
            } finally { view.release() }
        }

    private fun PdfContinuousView.drag(fromX: Float, fromY: Float, toX: Float, toY: Float, cancel: Boolean = false) {
        for (i in 0..24) {
            val action = when (i) {
                0 -> MotionEvent.ACTION_DOWN
                24 -> if (cancel) MotionEvent.ACTION_CANCEL else MotionEvent.ACTION_UP
                else -> MotionEvent.ACTION_MOVE
            }
            val x = fromX + (toX - fromX) * i / 24f
            val y = fromY + (toY - fromY) * i / 24f
            val event = MotionEvent.obtain(0, i * 10L, action, x, y, 0)
            try { assertTrue(dispatchTouchEvent(event)) } finally { event.recycle() }
        }
        settle()
    }

    @Test fun interruptedCrossPageInkRequiresConsentAndStaysSeparateFromTheBoard() {
        val fixture = recovery
        var expected = emptyMap<Int, String>()
        reader(390 to 840, true, fixture) { host, window, _ ->
            val panel = window.panel
            val view = panel.walk().filterIsInstance<PdfContinuousView>().single()
            val ink = checkNotNull(panel.walk().filterIsInstance<PagePreview>().single().ink)
            host.board.fingerDraw = true
            window.readingOption(host, "app.courseware.pdfMode.singleContinuous")
            await { view.rendered(0) && view.rendered(1) }
            panel.tap(host.str("app.webAnnotation.annotate"))
            window.measurePanel()
            view.drag(.67f * view.width, .38f * view.height, .55f * view.width, .62f * view.height)
            val snapshot = ink.snapshot()
            expected = snapshot.pages.associateWith { snapshot.strokes(it, INK_PAGE_WIDTH).single().id }
            assertEquals(setOf(0, 1), expected.keys)
            assertFalse(host.hasUnsavedBoard)
            // The helper closes the reader as onDestroy would, without pressing the exit button.
        }
        reader(390 to 840, true, fixture) { host, window, book ->
            val ink = checkNotNull(window.panel.walk().filterIsInstance<PagePreview>().single().ink)
            assertTrue(ink.snapshot().pages.isEmpty())
            val prompt = dialog().window!!.decorView
            screenshot(prompt, "pdf-ink-recovery-phone")
            layout(host, 660, 240)
            book.layoutChanged()
            settle()
            assertTrue(window.isShowing && ink.snapshot().pages.isEmpty())
            val resized = dialog().window!!.decorView
            assertNotSame(prompt, resized)
            assertTrue(resized.height <= host.dp(240))
            resized.tap(host.str("dialogs.common.cancel"))
            await { !window.isShowing }
            assertEquals(1, fixture.entries.size)
        }
        reader(1024 to 720, true, fixture) { host, window, _ ->
            val panel = window.panel
            val ink = checkNotNull(panel.walk().filterIsInstance<PagePreview>().single().ink)
            assertFalse(ink.dirty)
            dialog().window!!.decorView.tap(host.str("app.office.restoreInk"))
            assertTrue(ink.active && ink.dirty)
            val snapshot = ink.snapshot()
            assertEquals(expected, snapshot.pages.associateWith { snapshot.strokes(it, INK_PAGE_WIDTH).single().id })
            panel.tap(host.str("board.toolbar.undo"))
            assertFalse(ink.dirty)
            panel.tap(host.str("board.toolbar.redo"))
            assertTrue(snapshot.sameAs(ink.snapshot()))
            assertFalse(host.hasUnsavedBoard)
            window.cancel()
            settle()
            dialog().window!!.decorView.tap(host.str("modules.pdf.close.dontSave"))
            await { !window.isShowing && fixture.entries.isEmpty() }
        }
        reader(390 to 840, true, fixture) { _, window, _ ->
            assertSame(window, dialog())
            assertFalse(window.panel.walk().filterIsInstance<PagePreview>().single().ink!!.dirty)
        }
    }

    @Test fun phoneContinuousPagesKeepInkThroughResizeUndoAndSwitchToSingle() =
        reader(390 to 840, true) { host, window, book ->
            val panel = window.panel
            val view = panel.walk().filterIsInstance<PdfContinuousView>().single()
            val single = panel.walk().filterIsInstance<PagePreview>().single()
            val ink = checkNotNull(single.ink)
            host.board.fingerDraw = true
            window.readingOption(host, "app.courseware.pdfMode.singleContinuous")
            await { view.rendered(0) && view.rendered(1) }
            panel.tap(host.str("app.webAnnotation.annotate"))
            window.measurePanel()
            val w = view.width
            val h = view.height
            view.drag(.67f * w, .38f * h, .55f * w, .62f * h, cancel = true)
            assertFalse(ink.dirty)
            view.drag(.67f * w, .38f * h, .55f * w, .62f * h)
            val snapshot = ink.snapshot()
            assertEquals(setOf(0, 1), snapshot.pages)
            val first = snapshot.strokes(0, 1000f).single()
            val second = snapshot.strokes(1, 1000f).single()
            assertNotEquals(first.id, second.id)
            assertEquals(first.samples.last().pos.x, second.samples.first().pos.x, .001f)
            assertEquals(-14f, second.samples.first().pos.y, .01f)
            screenshot(panel, "pdf-continuous-phone")
            panel.tap(host.str("board.toolbar.undo"))
            assertFalse(ink.dirty)
            panel.tap(host.str("board.toolbar.redo"))
            assertTrue(snapshot.sameAs(ink.snapshot()))
            view.zoomBy(2f)
            view.scroll(0f, view.height.toFloat())
            await { view.contentDescription == host.str("modules.pdf.module.pageTitle", "三角函数.pdf", 2) }
            assertTrue(view.rendered(1))
            layout(host, 750, 340)
            book.layoutChanged()
            window.measurePanel()
            assertTrue(snapshot.sameAs(ink.snapshot()))
            await { view.rendered(1) }
            screenshot(panel, "pdf-continuous-landscape")
            window.readingOption(host, "app.courseware.pdfMode.single")
            assertFalse(view.rendered(1))
            assertEquals(host.str("modules.pdf.module.pageTitle", "三角函数.pdf", 2), single.contentDescription)
            assertTrue(snapshot.sameAs(ink.snapshot()))
            panel.tap(host.str("board.toolbar.undo"))
            assertFalse(ink.dirty)
            panel.tap(host.str("board.toolbar.redo"))
            assertTrue(snapshot.sameAs(ink.snapshot()))
        }

    @Test fun stylusTakesOwnershipOfTheRightPageEvenIfThePalmLandsFirstOnTheLeft() =
        reader(1024 to 720, false) { host, window, _ ->
            val panel = window.panel
            val view = panel.walk().filterIsInstance<PdfContinuousView>().single()
            val ink = checkNotNull(panel.walk().filterIsInstance<PagePreview>().single().ink)
            window.readingOption(host, "app.courseware.pdfMode.spreadContinuous")
            await { view.rendered(0) && view.rendered(1) }
            panel.tap(host.str("app.webAnnotation.annotate"))
            window.measurePanel()
            val palm = ReaderPointer(.25f * view.width, .5f * view.height, 3, MotionEvent.TOOL_TYPE_FINGER)
            val pen = ReaderPointer(.70f * view.width, .5f * view.height)
            for (draw in listOf(false, true)) {
                host.board.fingerDraw = draw
                view.contact(MotionEvent.ACTION_DOWN, 0, palm)
                view.contact(MotionEvent.ACTION_POINTER_DOWN, 15, palm, pen, index = 1)
                assertTrue(ink.stylusActive)
                view.contact(MotionEvent.ACTION_MOVE, 31, palm, pen.copy(pressure = .80f))
                view.contact(MotionEvent.ACTION_POINTER_UP, 42, palm, pen, flags = MotionEvent.FLAG_CANCELED)
                val end = pen.copy(x = .84f * view.width)
                view.contact(MotionEvent.ACTION_MOVE, 65, end)
                view.contact(MotionEvent.ACTION_UP, 82, end)
                settle()
                assertEquals(setOf(1), ink.snapshot().pages)
                val stroke = ink.snapshot().strokes(1, INK_PAGE_WIDTH).single()
                assertTrue(stroke.samples.all { it.hasPressure && it.tiltY < -19f })
                assertTrue(stroke.samples.any { it.pressure > .75f })
                assertTrue(stroke.samples.last().pos.x > stroke.samples.first().pos.x + 100f)
                val saved = ink.snapshot()
                // The pen can be cancelled while a previously rejected palm remains in contact.
                view.contact(MotionEvent.ACTION_DOWN, 200, palm, down = 200)
                view.contact(MotionEvent.ACTION_POINTER_DOWN, 210, palm, pen, index = 1, down = 200)
                view.contact(MotionEvent.ACTION_POINTER_UP, 260, palm, end, index = 1, flags = MotionEvent.FLAG_CANCELED, down = 200)
                view.contact(MotionEvent.ACTION_MOVE, 280, palm.copy(x = .75f * view.width), down = 200)
                view.contact(MotionEvent.ACTION_UP, 310, palm, down = 200)
                settle()
                assertTrue(saved.sameAs(ink.snapshot()))
                assertFalse(ink.stylusActive)
                ink.undo()
                assertFalse(ink.dirty)
            }
        }

    @Test fun areaEraserCutsBothVisiblePagesAndUndoRestoresTheExactOriginals() =
        reader(1024 to 720, true) { host, window, _ ->
            val panel = window.panel
            val view = panel.walk().filterIsInstance<PdfContinuousView>().single()
            val ink = checkNotNull(panel.walk().filterIsInstance<PagePreview>().single().ink)
            host.board.fingerDraw = true
            window.readingOption(host, "app.courseware.pdfMode.spreadContinuous")
            await { view.rendered(0) && view.rendered(1) }
            panel.tap(host.str("app.webAnnotation.annotate"))
            panel.tap(host.str("controls.boardPenPalette.highlighter"))
            window.measurePanel()
            val w = view.width
            val h = view.height
            for (x in listOf(.25f, .75f)) view.drag(x * w, .32f * h, x * w, .68f * h)
            val initial = ink.snapshot()
            assertEquals(setOf(0, 1), initial.pages)
            val eraser = host.str("board.toolbar.eraser")
            panel.tap(eraser)
            panel.tap(eraser)
            dialog().window!!.decorView.tap(host.str("controls.eraserPalette.area"))
            assertFalse(PageInkTools(host).wholeStroke)
            window.measurePanel()
            panel.assertTarget(host.str("board.more.oneFingerPan"), host)
            view.drag(.18f * w, .5f * h, .82f * w, .5f * h, cancel = true)
            assertTrue(initial.sameAs(ink.snapshot()))
            view.drag(.18f * w, .5f * h, .82f * w, .5f * h)
            val split = ink.snapshot()
            for (i in 0..1) {
                val strokes = split.strokes(i, 1000f)
                assertEquals(2, strokes.size)
                val prior = initial.strokes(i, 1000f).single()
                assertTrue(strokes.all { it.style == prior.style && it.order == prior.order && it.id != prior.id })
                assertTrue(strokes[0].samples.last().pos.y < strokes[1].samples.first().pos.y)
            }
            screenshot(panel, "pdf-spread-erase")
            panel.tap(host.str("board.toolbar.undo"))
            assertTrue(initial.sameAs(ink.snapshot()))
            panel.tap(host.str("board.toolbar.redo"))
            assertTrue(split.sameAs(ink.snapshot()))
            panel.tap(eraser)
            dialog().window!!.decorView.tap(host.str("board.dock.clearPageInk"))
            assertEquals(setOf(1), ink.snapshot().pages)
            assertSame(split.strokes(1, INK_PAGE_WIDTH), ink.snapshot().strokes(1, INK_PAGE_WIDTH))
            panel.tap(host.str("board.toolbar.undo"))
            assertTrue(split.sameAs(ink.snapshot()))
            panel.tap(host.str("board.more.oneFingerPan"))
            assertTrue(host.board.fingerDraw)
            assertEquals(false, PageInkTools(host).fingerDraw)
            view.drag(.4f * w, .4f * h, .1f * w, .4f * h)
            assertTrue(split.sameAs(ink.snapshot()))
            panel.tap(host.str("board.more.oneFingerPan"))
            assertEquals(true, PageInkTools(host).fingerDraw)
        }

    @Test fun compactEraserOffersAnAccessibleAreaOptionAndRespectsTheBoardFingerPreference() =
        reader(240 to 520, false) { host, window, book ->
            val panel = window.panel
            host.board.fingerDraw = false
            panel.tap(host.str("app.webAnnotation.annotate"))
            window.measurePanel()
            val eraser = host.str("board.toolbar.eraser")
            panel.assertTarget(eraser, host)
            panel.tap(eraser)
            panel.tap(eraser)
            fun palette(mode: String) {
                val active = dialog()
                val sheet = active.window!!.decorView as ViewGroup
                val bounds = active.window!!.attributes
                sheet.measure(View.MeasureSpec.makeMeasureSpec(bounds.width, View.MeasureSpec.EXACTLY),
                    View.MeasureSpec.makeMeasureSpec(bounds.height, View.MeasureSpec.EXACTLY))
                sheet.layout(0, 0, bounds.width, bounds.height)
                assertTrue(bounds.width <= host.dp(host.layout.width))
                assertTrue(bounds.height <= host.dp(host.layout.height))
                sheet.assertTarget(host.str("controls.eraserPalette.wholeStroke"), host)
                sheet.assertTarget(host.str("controls.eraserPalette.area"), host)
                sheet.assertTarget(host.str("board.more.oneFingerPan"), host)
                sheet.assertTarget(host.str("controls.boardPenPalette.writingInk"), host)
                assertFalse(sheet.walk().any { it.contentDescription == host.str("board.dock.clearPageInk") })
                screenshot(sheet, "pdf-eraser-palette-$mode")
                val pan = sheet.walk().single { it.contentDescription == host.str("board.more.oneFingerPan") && it.isClickable }
                assertTrue(pan.isSelected)
            }
            palette("narrow")
            for ((width, height, mode) in listOf(Triple(680, 300, "landscape"), Triple(1024, 720, "tablet"))) {
                layout(host, width, height)
                book.layoutChanged()
                window.measurePanel()
                palette(mode)
            }
            dialog().window!!.decorView.tap(host.str("controls.boardPenPalette.writingInk"))
            assertFalse(host.board.fingerDraw)
            assertEquals(true, PageInkTools(host).fingerDraw)
        }

    @Test fun spreadKeepsEditableCrossingsDuringEraserGutterChangesSearchAndImport() =
        reader(1024 to 720, true) { host, window, book ->
            val panel = window.panel
            val view = panel.walk().filterIsInstance<PdfContinuousView>().single()
            val ink = checkNotNull(panel.walk().filterIsInstance<PagePreview>().single().ink)
            host.board.fingerDraw = true
            window.readingOption(host, "app.courseware.pdfMode.spreadContinuous")
            await { view.rendered(0) && view.rendered(1) }
            window.readingOption(host, "app.courseware.singleCover")
            await { view.rendered(0) }
            assertFalse(view.rendered(1))
            window.readingOption(host, "app.courseware.spreadCover")
            await { view.rendered(0) && view.rendered(1) }
            panel.tap(host.str("app.webAnnotation.annotate"))
            panel.tap(host.str("controls.boardPenPalette.highlighter"))
            window.measurePanel()
            val w = view.width
            view.drag(.36f * w, .28f * w, .78f * w, .26f * w)
            val saved = ink.snapshot()
            assertEquals(setOf(0, 1), saved.pages)
            for (i in 0..1) assertTrue(saved.strokes(i, 1000f).single().style.highlighter)
            panel.tap(host.str("board.toolbar.eraser"))
            view.drag(.36f * w, .28f * w, .78f * w, .26f * w)
            assertTrue(ink.snapshot().pages.isEmpty())
            panel.tap(host.str("board.toolbar.undo"))
            assertTrue(saved.sameAs(ink.snapshot()))
            panel.tap(host.str("board.dock.pen"))
            window.readingOption(host, "app.courseware.wideGutter")
            assertTrue(saved.sameAs(ink.snapshot()))
            await { view.rendered(0) && view.rendered(1) }
            screenshot(panel, "pdf-spread-tablet")
            panel.tap(host.str("modules.pdf.contextMenu.searchDocument"))
            val sheet = dialog().window!!.decorView
            sheet.walk().filterIsInstance<EditText>().single().setText("sin")
            sheet.tap(host.str("modules.pdf.sidebar.tabSearch"))
            await { view.isEnabled && panel.walk().any { it.contentDescription == host.str("modules.pdf.search.nextResult") } }
            panel.tap(host.str("modules.pdf.search.nextResult"))
            await { view.rendered(1) && view.contentDescription == host.str("modules.pdf.module.pageTitle", "三角函数.pdf", 2) }
            window.measurePanel()
            screenshot(panel, "pdf-spread-search")
            panel.tap(host.str("modules.pdf.search.close"))
            panel.tap(host.str("modules.pdf.toolbar.importToBoard"))
            dialog().window!!.decorView.tap(host.str("app.office.allPages"))
            await { !window.isShowing }
            assertEquals(listOf(0, 1), book.imported)
            val pages = host.board.snapshot().document.main.pages
            assertEquals(2, pages.size)
            for (i in 0..1) {
                val stroke = pages[i].elements.filterIsInstance<hehs.inkcanvas.qiqi.board.Stroke>().single()
                assertEquals(saved.strokes(i, 1000f).single().id, stroke.id)
            }
        }

    private fun FeatureWindow.measurePanel() {
        val bounds = window!!.attributes
        panel.measure(View.MeasureSpec.makeMeasureSpec(bounds.width, View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(bounds.height, View.MeasureSpec.EXACTLY))
        panel.layout(0, 0, bounds.width, bounds.height)
        settle()
    }

    private fun FeatureWindow.awaitTiles() {
        measurePanel()
        await { panel.walk().filterIsInstance<PdfPageImage>().count { it.bitmap != null } == 2 }
        measurePanel()
        for (tile in panel.walk().filterIsInstance<PdfPageImage>()) {
            val image = checkNotNull(tile.bitmap)
            assertTrue("Transparent PDF page", image.getPixel(image.width / 2, image.height / 2) ushr 24 > 200)
            val pixels = Bitmap.createBitmap(tile.width, tile.height, Bitmap.Config.ARGB_8888)
            try {
                tile.draw(Canvas(pixels))
                val center = pixels.getPixel(tile.width / 2, tile.height / 2)
                assertTrue("Page thumbnail was transparent", center ushr 24 > 200)
            } finally { pixels.recycle() }
        }
    }

    private fun organizer(host: MainActivity, reader: FeatureWindow): FeatureWindow {
        reader.panel.tap(host.str("modules.pdf.organizer.title"))
        val window = dialog() as FeatureWindow
        window.awaitTiles()
        for (button in window.panel.walk().filter { it.isClickable && it.contentDescription != null }) {
            val label = button.contentDescription
            assertTrue("Small organizer target $label ${button.width}×${button.height}",
                button.width >= host.dp(48) && button.height >= host.dp(48))
        }
        return window
    }

    @Test fun phoneOrganizerImportsAnExplicitRangeAfterMovingAndTurningTheSelection() =
        reader(320 to 620, true) { host, reader, book ->
            val scale = RuntimeEnvironment.getFontScale()
            try {
                RuntimeEnvironment.setFontScale(1.3f)
                val window = organizer(host, reader)
                val grid = window.panel
                grid.tap(host.str("modules.pdf.organizer.moveSelectedBackward"))
                grid.tap(host.str("modules.pdf.organizer.rotateSelectedClockwise"))
                grid.tap(host.str("modules.pdf.organizer.undo"))
                grid.tap(host.str("modules.pdf.organizer.redo"))
                window.awaitTiles()
                screenshot(grid, "pdf-organizer-phone")
                grid.tap(host.str("mobile.pageRange"))
                val sheet = dialog().window!!.decorView
                val range = sheet.walk().filterIsInstance<EditText>().single()
                range.setText("٣-١")
                sheet.tap(host.str("board.toolbar.select"))
                assertNotNull(range.error)
                range.setText("١،٢")
                sheet.tap(host.str("board.toolbar.select"))
                grid.tap(host.str("modules.pdf.toolbar.importToBoard"))
                await { !reader.isShowing }
                assertEquals(listOf(1, 0), book.imported)
                val snapshot = host.board.snapshot()
                assertEquals(book.lesson.pageRatio(1), snapshot.pageRatio(0), .003f)
                assertEquals(1f / book.lesson.pageRatio(0), snapshot.pageRatio(1), .003f)
                host.board.undo()
                assertEquals(1, host.board.pageCount)
            } finally { RuntimeEnvironment.setFontScale(scale) }
        }

    @Test fun landscapeOrganizerKeepsTheSourcePageForAnnotationAndDoesNotDiscardRemovedInk() =
        reader(740 to 320, true, recovery) { host, reader, book ->
            val saved = ByteArrayOutputStream()
            val destination = Uri.parse("content://lesson.docs/document/unit%3Asubset.pdf")
            shadowOf(host.contentResolver).registerOutputStream(destination, saved)
            var order = listOf<PdfSlot>()
            book.copyFactory = { snapshot, arrangement ->
                assertEquals(setOf(1), snapshot.pages)
                order = checkNotNull(arrangement).pages
                object : PdfCopy {
                    override fun write(output: File, progress: (Int, Int) -> Unit) { output.writeText("copy") }
                    override fun close() = Unit
                }
            }
            val window = organizer(host, reader)
            val panel = window.panel
            panel.tap(host.str("modules.pdf.organizer.selectPage", 1))
            panel.tap(host.str("modules.pdf.organizer.selectPage", 2))
            panel.tap(host.str("modules.pdf.organizer.moveSelectedForward"))
            window.awaitTiles()
            screenshot(panel, "pdf-organizer-landscape")
            panel.tap(host.str("app.webAnnotation.annotate"))
            val view = reader.panel.walk().filterIsInstance<PagePreview>().single()
            val ink = checkNotNull(view.ink)
            await { view.isEnabled && view.contentDescription == host.str("modules.pdf.module.pageTitle", "三角函数.pdf", 2) }
            reader.measurePanel()
            assertTrue(ink.active)
            for ((index, type) in listOf(MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE, MotionEvent.ACTION_UP).withIndex()) {
                val event = MotionEvent.obtain(0, index * 8L, type, view.width * (.44f + index * .05f), view.height * .5f, 0)
                try { assertTrue(view.dispatchTouchEvent(event)) } finally { event.recycle() }
            }
            settle()
            assertTrue(ink.dirty)
            val second = organizer(host, reader)
            second.panel.tap(host.str("modules.pdf.organizer.deleteSelected"))
            second.panel.tap(host.str("controls.pdfOrganizer.saveCopy"))
            val shadow = shadowOf(host)
            await { shadow.peekNextStartedActivityForResult() != null }
            assertEquals(listOf(PdfSlot(0)), order)
            shadow.receiveResult(shadow.nextStartedActivityForResult.intent, Activity.RESULT_OK, Intent().setData(destination))
            await { saved.size() > 0 && view.isEnabled }
            assertEquals("copy", saved.toString("UTF-8"))
            assertTrue(ink.dirty)
            await { recovery.entries.size == 1 }
            assertEquals(host.str("app.pdf.organizerOmittedInk"),
                org.robolectric.shadows.ShadowToast.getTextOfLatestToast().toString())
            reader.cancel()
            settle()
            assertTrue(reader.isShowing)
            dialog().window!!.decorView.tap(host.str("modules.pdf.close.dontSave"))
            await { !reader.isShowing && recovery.entries.isEmpty() }
        }

    @Test fun tabletOrganizerGuardsUnsupportedCopiesAndKeepsPagesOnWriteFailure() =
        reader(1024 to 720, false) { host, reader, book ->
            val window = organizer(host, reader)
            val panel = window.panel
            panel.tap(host.str("controls.selectionPalette.selectAll"))
            panel.tap(host.str("modules.pdf.organizer.rotateSelectedCounterclockwise"))
            val grid = panel.walk().filterIsInstance<android.widget.GridView>().single()
            assertEquals(2, grid.numColumns)
            panel.tap(host.str("modules.pdf.organizer.zoomOutThumbnails"))
            window.awaitTiles()
            assertEquals(3, grid.numColumns)
            panel.tap(host.str("modules.pdf.organizer.zoomInThumbnails"))
            window.awaitTiles()
            assertEquals(2, grid.numColumns)
            screenshot(panel, "pdf-organizer-tablet")
            val deletion = panel.walk().single { it.contentDescription == host.str("modules.pdf.organizer.deleteSelected") }
            assertFalse(deletion.isEnabled)
            panel.tap(host.str("controls.pdfOrganizer.saveCopy"))
            assertTrue(window.isShowing)
            assertEquals(host.str("mobile.pdfTooLarge"), org.robolectric.shadows.ShadowToast.getTextOfLatestToast().toString())
            var staged: File? = null
            book.copyFactory = { _, plan ->
                assertEquals(listOf(PdfSlot(0, 3), PdfSlot(1, 3)), plan?.pages)
                object : PdfCopy {
                    override fun write(output: File, progress: (Int, Int) -> Unit) {
                        staged = output
                        throw java.io.IOException("Unsupported page tree")
                    }
                    override fun close() = Unit
                }
            }
            panel.tap(host.str("controls.pdfOrganizer.saveCopy"))
            val preview = reader.panel.walk().filterIsInstance<PagePreview>().single()
            await { staged != null && preview.isEnabled }
            assertFalse(staged!!.exists())
            assertNull(shadowOf(host).peekNextStartedActivityForResult())
            assertEquals(host.str("app.pdf.organizerUnsafe"),
                org.robolectric.shadows.ShadowToast.getTextOfLatestToast().toString())
            val retry = organizer(host, reader)
            retry.panel.tap(host.str("controls.pdfOrganizer.resetOrder"))
            retry.panel.tap(host.str("controls.selectionToolbar.deselect"))
            retry.panel.tap(host.str("modules.pdf.organizer.selectPage", 2))
            retry.panel.tap(host.str("modules.pdf.organizer.openSelected"))
            await { preview.isEnabled && preview.contentDescription == host.str("modules.pdf.module.pageTitle", "三角函数.pdf", 2) }
            assertFalse(checkNotNull(preview.ink).active)
        }

    @Test fun savingAPdfCopyKeepsChangesUntilASeparateDestinationIsWritten() =
        reader(390 to 840, true, recovery) { host, dialog, book ->
            val original = book.originalUri
            val alias = Uri.parse("content://0@lesson.docs/tree/unit%3A/document/unit%3Alesson.pdf?displayName=source")
            val duplicate = original.buildUpon().appendQueryParameter("hint", "new").build()
            val destination = Uri.parse("content://lesson.docs/document/unit%3Aoutput.pdf")
            assertTrue(alias.pointsToSameDocument(original))
            assertTrue(duplicate.pointsToSameDocument(original))
            assertFalse(destination.pointsToSameDocument(original))
            assertFalse(original.pointsToSameDocument(Uri.parse("content://other.docs/document/unit%3Alesson.pdf")))
            assertFalse(original.pointsToSameDocument(null))
            val blocked = ByteArrayOutputStream()
            val result = ByteArrayOutputStream()
            for (uri in listOf(original, alias, duplicate)) shadowOf(host.contentResolver).registerOutputStream(uri, blocked)
            shadowOf(host.contentResolver).registerOutputStream(destination, result)
            val exported = ByteArrayOutputStream().also { book.lesson.writeDocument(OutputKind.PDF, it) }.toByteArray()
            val prepared = mutableListOf<File>()
            var disposed = 0
            book.copyFactory = { snapshot, arrangement ->
                assertNull(arrangement)
                object : PdfCopy {
                    override fun write(output: File, progress: (Int, Int) -> Unit) {
                        check(snapshot.pages == setOf(0))
                        output.writeBytes(exported)
                        prepared += output
                        progress(1, 1)
                    }
                    override fun close() { disposed++ }
                }
            }
            val panel = dialog.panel
            val view = panel.walk().filterIsInstance<PagePreview>().single()
            val ink = checkNotNull(view.ink)
            val shadow = shadowOf(host)
            val label = host.str("controls.pdfOrganizer.saveCopy")
            fun line(fraction: Float) {
                for (index in 0..2) {
                    val type = listOf(MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE, MotionEvent.ACTION_UP)[index]
                    val event = MotionEvent.obtain(0, index * 8L, type,
                        view.width * (.25f + index * .16f), view.height * fraction, 0)
                    try { assertTrue(view.dispatchTouchEvent(event)) } finally { event.recycle() }
                }
                settle()
                assertTrue(ink.dirty)
            }
            fun pick(uri: Uri?, beforeResult: () -> Unit = {}) {
                await { shadow.peekNextStartedActivityForResult() != null }
                val request = shadow.nextStartedActivityForResult.intent
                assertEquals(Intent.ACTION_CREATE_DOCUMENT, request.action)
                assertEquals("application/pdf", request.type)
                assertTrue(request.getStringExtra(Intent.EXTRA_TITLE)!!.endsWith(".pdf"))
                assertTrue(prepared.last().isFile)
                assertEquals(prepared.size, disposed)
                beforeResult()
                shadow.receiveResult(request, if (uri == null) Activity.RESULT_CANCELED else Activity.RESULT_OK,
                    Intent().setData(uri))
                await { !prepared.last().exists() && (!dialog.isShowing || view.isEnabled) }
            }
            panel.tap(host.str("app.webAnnotation.annotate"))
            line(.5f)
            assertTrue(panel.walk().first { it.contentDescription == label }.isSelected)
            screenshot(panel, "phone-pdf-write")
            for (uri in listOf(null, original, alias, duplicate)) {
                panel.tap(label)
                pick(uri)
                if (uri != null) assertEquals(host.str("app.office.chooseDifferentTarget"),
                    org.robolectric.shadows.ShadowToast.getTextOfLatestToast().toString())
                assertTrue(dialog.isShowing && ink.dirty)
                assertEquals(0, blocked.size())
                assertEquals(0, result.size())
            }
            panel.tap(label)
            pick(destination) { line(.55f) }
            assertArrayEquals(exported, result.toByteArray())
            assertTrue("The pending copy did not include this last gesture", ink.dirty)
            assertEquals(2, ink.snapshot().strokes(0, INK_PAGE_WIDTH).size)
            await { recovery.entries.size == 1 }
            result.reset()
            dialog.cancel()
            settle()
            dialog().window!!.decorView.tap(label)
            pick(destination)
            await { !dialog.isShowing && recovery.entries.isEmpty() }
            assertArrayEquals(exported, result.toByteArray())
            assertEquals(0, blocked.size())
            assertEquals(6, disposed)
            assertTrue(prepared.none { it.exists() })
            assertFalse(host.hasUnsavedBoard)
        }

    @Test fun cloudEntryOpensAnEmptyLocalFormWithoutConnecting() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 390, 840)
            host.menus.file()
            settle()
            dialog().window!!.decorView.tap(host.str("app.module.cloudSync"))
            val login = dialog().window!!.decorView
            val fields = login.walk().filterIsInstance<EditText>().toList()
            assertEquals(3, fields.size)
            assertTrue(fields.all { it.text.isEmpty() && !it.isSaveEnabled })
            assertTrue(login.walk().any { it.contentDescription == host.str("controls.boardCloud.signIn") })
            dialog().cancel()
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun selectingAndCancellingExternalActionsDoesNotAlterTheBoard() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            layout(host, 380, 720)
            val shadow = shadowOf(host)
            val before = host.board.revision
            var count = 0
            host.pick(listOf("image/*")) { result -> assertNull(result); count++ }
            val intent = shadow.nextStartedActivityForResult.intent
            assertEquals(Intent.ACTION_OPEN_DOCUMENT, intent.action)
            assertEquals("image/*", intent.type)
            shadow.receiveResult(intent, Activity.RESULT_CANCELED, null)
            assertEquals(1, count)
            host.saveAs("test.icink", "application/octet-stream") { result -> assertNull(result); count++ }
            val save = shadow.nextStartedActivityForResult.intent
            assertEquals(Intent.ACTION_CREATE_DOCUMENT, save.action)
            shadow.receiveResult(save, Activity.RESULT_CANCELED, null)
            assertEquals(2, count)
            host.capture()
            val camera = shadow.nextStartedActivityForResult.intent
            val uri = camera.clipData!!.getItemAt(0).uri
            val target = ExchangeProvider.file(host, uri)
            assertTrue(target.exists())
            shadow.receiveResult(camera, Activity.RESULT_CANCELED, null)
            assertFalse(target.exists())
            assertEquals(before, host.board.revision)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun sharedAssetsAndSystemLanguageFallbackAreUsable() {
        val context = org.robolectric.RuntimeEnvironment.getApplication()
        val base = InkStrings(context.assets, null, Locale.US)
        assertEquals(23, base.languages.size)
        for (locale in base.languages) {
            val lang = InkStrings(context.assets, locale.tag, Locale.US)
            for (key in listOf("board.dock.pen", "board.toolbar.eraser", "mobile.share", "mobile.page",
                    "mobile.photoPages", "mobile.pdfTooLarge", "app.office.chooseDifferentTarget",
                    "board.more.file", "board.more.settings", "settings.appearance.language.title")) {
                assertNotEquals("$key in ${locale.tag}", key, lang.text(key, 3))
            }
            assertEquals(locale.tag == "ar", lang.direction == View.LAYOUT_DIRECTION_RTL)
        }
        for (filled in listOf(true, false)) {
            val ui = InkUi(context, base, filled)
            for (symbol in listOf("FitPage", "FitWidth", "Pen", "Eraser", "Laser", "Share", "Search", "ZoomOut")) {
                val text = ui.icon(symbol, 21f, ui.text).text.toString()
                assertEquals("Missing $symbol for filled=$filled", 1, text.codePointCount(0, text.length))
            }
        }
        context.assets.open("x2t.wasm.gzip").use {
            assertEquals(0x1f, it.read())
            assertEquals(0x8b, it.read())
        }
    }

    @Test fun anImmediateRecreationWaitsForTheDraftAndExplicitDiscardDeletesIt() {
        val first = Robolectric.buildActivity(MainActivity::class.java).setup()
        first.get().board.addPage()
        first.get().board.insertText("A quick note")
        first.pause().stop().destroy()
        val second = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = second.get()
        try {
            await { host.board.pageCount == 2 && host.hasUnsavedBoard }
            assertEquals(1, host.board.pageIndex)
            val draft = File(host.filesDir, "draft.icink")
            assertTrue(draft.isFile)
            host.files.newBoard()
            dialog().window!!.decorView.tap(host.str("dialogs.common.discardChanges"))
            await { !host.hasUnsavedBoard && !draft.exists() }
            assertEquals(1, host.board.pageCount)
        } finally { second.pause().stop().destroy() }
    }

    @Test fun phoneLibrarySavesFiltersPreviewsAndOpensAPrivateCopy() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        fun ready(label: String): View {
            await {
                val last = ShadowDialog.getLatestDialog()
                last != null && last.isShowing && last.window!!.decorView.walk().any {
                    it.contentDescription == label && it.isClickable
                }
            }
            return dialog().window!!.decorView
        }
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 390, 840)
            host.board.load(lessonBoard())
            host.files.library.open()
            val save = host.str("controls.boardLibrary.saveCopy")
            ready(save).tap(save)
            val editor = dialog().window!!.decorView
            val input = editor.walk().filterIsInstance<EditText>().single()
            input.setText("../escape")
            editor.tap(host.str("board.common.confirm"))
            assertNotNull(input.error)
            val name = "三角函数 · 周期"
            input.setText(name)
            editor.tap(host.str("board.common.confirm"))
            val catalog = ready(name)
            val search = catalog.walk().filterIsInstance<EditText>().single()
            search.setText("unrelated")
            settle()
            assertFalse(catalog.walk().any { it.contentDescription == name })
            search.setText("周期")
            settle()
            screenshot(catalog, "phone-library")
            catalog.tap(name)
            val open = host.str("modules.library.window.openAction")
            val preview = ready(open)
            screenshot(preview, "phone-library-preview")
            assertTrue(preview.walk().filterIsInstance<ImageView>().any { it.drawable != null })
            preview.tap(host.str("modules.library.inspector.nextPage"))
            val second = ready(open)
            assertTrue(second.walk().filterIsInstance<android.widget.TextView>().any {
                it.text.toString().contains(host.str("mobile.page", 2))
            })
            host.board.newDocument()
            second.tap(open)
            assertEquals(2, host.board.pageCount)
            assertFalse(host.hasUnsavedBoard)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun tabletNavigatorPansWithoutEditingAndHidesWithTheToolbar() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 1024, 720)
            host.board.load(lessonBoard())
            val nav = host.navigator
            nav.toggle()
            layout(host, 1024, 720)
            await { nav.ready }
            assertEquals(View.VISIBLE, nav.visibility)
            screenshot(host.chrome.parent as View, "tablet-navigator")
            val old = host.board.editor.page.view
            for (action in intArrayOf(MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE, MotionEvent.ACTION_UP)) {
                val event = MotionEvent.obtain(0, 1, action, nav.width * .68f, nav.height * .48f, 0)
                try { assertTrue(nav.dispatchTouchEvent(event)) } finally { event.recycle() }
            }
            assertNotEquals(old, host.board.editor.page.view)
            assertFalse(host.hasUnsavedBoard)
            host.chrome.toggleChrome()
            assertEquals(View.GONE, nav.visibility)
            host.chrome.toggleChrome()
            assertEquals(View.VISIBLE, nav.visibility)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun galleryReordersRotatesAndCommitsACompletePhotoBatchInOneUndoStep() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        fun photo(label: String, width: Int, height: Int, color: Int): Uri {
            val uri = Uri.parse("content://lesson.photos/$label.png")
            val image = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
            image.eraseColor(color)
            val bytes = ByteArrayOutputStream().also { image.compress(Bitmap.CompressFormat.PNG, 100, it) }.toByteArray()
            image.recycle()
            shadowOf(host.contentResolver).registerInputStreamSupplier(uri) { bytes.inputStream() }
            return uri
        }
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 390, 840)
            val first = photo("blackboard", 320, 180, 0xff28683f.toInt())
            val second = photo("notes", 180, 240, 0xffe6cba0.toInt())
            val third = photo("card", 120, 120, 0xff126a85.toInt())
            val batch = ClipData.newRawUri("lesson", first).apply {
                addItem(ClipData.Item(second))
                addItem(ClipData.Item(third))
            }
            host.files.chooseImage()
            val shadow = shadowOf(host)
            val request = shadow.nextStartedActivityForResult.intent
            assertEquals(Intent.ACTION_OPEN_DOCUMENT, request.action)
            assertTrue(request.getBooleanExtra(Intent.EXTRA_ALLOW_MULTIPLE, false))
            shadow.receiveResult(request, Activity.RESULT_OK, Intent().apply { clipData = batch })
            await { ShadowDialog.getLatestDialog()?.isShowing == true }
            val initial = dialog().window!!.decorView
            assertEquals(4, initial.walk().filterIsInstance<ImageView>().count { it.drawable != null })
            initial.tap(host.str("mobile.page", 2))
            dialog().window!!.decorView.tap(host.str("modules.pdf.organizer.moveSelectedForward"))
            dialog().window!!.decorView.tap(host.str("controls.pdfOrganizer.rotate"))
            screenshot(dialog().window!!.decorView, "phone-gallery")
            layout(host, 740, 320)
            await { ShadowDialog.getLatestDialog()?.isShowing == true }
            screenshot(dialog().window!!.decorView, "phone-gallery-landscape")
            dialog().window!!.decorView.tap(host.str("mobile.page", 3))
            dialog().window!!.decorView.tap(host.str("dialogs.common.delete"))
            assertEquals(1, host.board.pageCount)
            assertFalse(host.hasUnsavedBoard)
            dialog().window!!.decorView.tap(host.str("modules.pdf.toolbar.importToBoard"))
            await { host.board.pageCount == 2 }
            val document = host.board.snapshot()
            assertEquals(4f / 3f, document.pageRatio(0), .01f)
            assertEquals(16f / 9f, document.pageRatio(1), .01f)
            assertTrue(document.document.main.pages.all {
                (it.elements.single() as hehs.inkcanvas.qiqi.board.BoardObject).locked
            })
            host.board.undo()
            assertEquals(1, host.board.pageCount)
            assertFalse(host.hasUnsavedBoard)
            val share = Intent(Intent.ACTION_SEND_MULTIPLE).setType("image/*")
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                .putParcelableArrayListExtra(Intent.EXTRA_STREAM, arrayListOf(first, second))
            controller.newIntent(share)
            await { ShadowDialog.getLatestDialog()?.isShowing == true }
            dialog().window!!.decorView.tap(host.str("board.common.cancel"))
            assertFalse(host.hasUnsavedBoard)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun launcherActionsAndSharedTextRespectUnsavedInkAndCancellation() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 390, 840)
            val service = requireNotNull(host.getSystemService(ShortcutManager::class.java))
            shadowOf(service).setMaxShortcutCountPerActivity(5)
            LaunchAction.publish(host, host.ui)
            val actions = service.dynamicShortcuts.associateBy { it.id }
            for (item in LaunchAction.entries) {
                val shortcut = actions.getValue(item.id)
                assertEquals(host.str(item.key), shortcut.shortLabel)
                val intent = requireNotNull(shortcut.intent)
                assertEquals(host.componentName, intent.component)
                assertEquals(item, LaunchAction.from(intent))
            }
            val text = "课程速记 · 复习三角函数"
            controller.newIntent(Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, text))
            settle()
            val editor = dialog().window!!.decorView
            assertEquals(text, editor.walk().filterIsInstance<EditText>().single().text.toString())
            assertFalse(host.hasUnsavedBoard)
            editor.tap(host.str("board.common.confirm"))
            assertTrue(host.hasUnsavedBoard)
            val before = host.board.revision
            controller.newIntent(requireNotNull(actions.getValue(LaunchAction.NOTE.id).intent))
            settle()
            dialog().window!!.decorView.tap(host.str("board.common.cancel"))
            assertEquals(before, host.board.revision)
            controller.newIntent(requireNotNull(actions.getValue(LaunchAction.CAMERA.id).intent))
            val shadow = shadowOf(host)
            val camera = shadow.nextStartedActivityForResult.intent
            assertEquals(android.provider.MediaStore.ACTION_IMAGE_CAPTURE, camera.action)
            shadow.receiveResult(camera, Activity.RESULT_CANCELED, null)
            assertEquals(before, host.board.revision)
            controller.newIntent(requireNotNull(actions.getValue(LaunchAction.LIBRARY.id).intent))
            await { ShadowDialog.getLatestDialog()?.isShowing == true }
            assertTrue(dialog().window!!.decorView.walk().any {
                it.contentDescription == host.str("controls.boardLibrary.saveCopy")
            })
            dialog().cancel()
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun photoShareRejectsLocalFilesUntrustedProviderAliasesAndExcessPages() {
        val app = RuntimeEnvironment.getApplication()
        fun request(vararg uri: String) = Intent(Intent.ACTION_SEND_MULTIPLE)
            .putParcelableArrayListExtra(Intent.EXTRA_STREAM, ArrayList(uri.map(Uri::parse)))
        val valid = "content://lesson.photos/page.png"
        for (other in listOf("file:///exchange/copy.jpg", "content://hehs.inkcanvas.qiqi.exchange/test",
                "content://0@hehs.inkcanvas.qiqi.exchange/test", "https://example.org/page.png")) {
            assertThrows(IllegalArgumentException::class.java) { app.photoUris(request(valid, other)) }
        }
        assertThrows(PageLimitException::class.java) { app.photoUris(request(*Array(100) { valid })) }
        assertEquals(listOf(Uri.parse(valid)), app.photoUris(request(valid)))
    }

    @Test fun exchangeFilesStayWithinAnExplicitlyGrantedDirectory() {
        val context = org.robolectric.RuntimeEnvironment.getApplication()
        val uri = ExchangeProvider.create(context, "png")
        val file = ExchangeProvider.file(context, uri)
        assertEquals("exchange", file.parentFile!!.name)
        for (invalid in listOf(uri.buildUpon().appendPath("..").build(),
                Uri.parse("content://${uri.authority}/..%2Fsecret"),
                Uri.parse("file://${uri.authority}/${uri.lastPathSegment}"),
                uri.buildUpon().authority("other").build())) {
            assertThrows(FileNotFoundException::class.java) { ExchangeProvider.file(context, invalid) }
        }
        assertThrows(IllegalArgumentException::class.java) { ExchangeProvider.create(context, "txt") }
    }
}
