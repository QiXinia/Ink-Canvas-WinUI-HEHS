package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.RectF
import android.graphics.Rect
import android.os.Looper
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.ImageView
import android.widget.TextView
import hehs.inkcanvas.qiqi.assistant.*
import hehs.inkcanvas.qiqi.board.BoardArchive
import hehs.inkcanvas.qiqi.board.BoardObject
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.FormulaDrawing
import hehs.inkcanvas.qiqi.board.FormulaSource
import hehs.inkcanvas.qiqi.features.FeatureWindow
import java.io.ByteArrayOutputStream
import java.io.File
import java.net.URL
import java.security.cert.Certificate
import java.util.concurrent.TimeUnit
import javax.net.ssl.HttpsURLConnection
import org.json.JSONObject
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
@Config(sdk = [35])
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class FormulaUiTest {
    private val quadratic = "x=\\frac{-b\\pm\\sqrt{b^2-4ac}}{2a}"
    private val matrix = "\\begin{bmatrix}a&b\\\\c&d\\end{bmatrix}"

    private fun settle() = shadowOf(Looper.getMainLooper()).idleFor(100, TimeUnit.MILLISECONDS)

    private fun await(test: () -> Boolean) {
        val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(10)
        do {
            settle()
            if (test()) return
            Thread.sleep(10)
        } while (System.nanoTime() < deadline)
        fail("No reply from the local assistant fixture")
    }

    private fun withHost(block: (MainActivity) -> Unit) {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        try {
            val host = controller.get()
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            settle()
            block(host)
        } finally { controller.pause().stop().destroy() }
    }

    private fun dialog() = checkNotNull(ShadowDialog.getLatestDialog()).also { assertTrue(it.isShowing) }
    private fun sheet() = dialog().window!!.decorView as ViewGroup
    private fun View.walk(): Sequence<View> = sequence {
        yield(this@walk)
        if (this@walk is ViewGroup) for (i in 0 until childCount) yieldAll(getChildAt(i).walk())
    }

    private fun View.tap(label: String) {
        val action = walk().firstOrNull { it.contentDescription == label && it.isClickable && it.isShown }
        assertNotNull("Missing action $label", action)
        assertTrue("Disabled action $label", action!!.isEnabled)
        assertTrue(action.performClick())
        settle()
    }

    private fun ViewGroup.visible(target: View) {
        val rect = Rect(0, 0, target.width, target.height)
        offsetDescendantRectToMyCoords(target, rect)
        assertTrue("Element $rect outside ${width}x${height}", Rect(0, 0, width, height).contains(rect))
        assertTrue("Tiny element $rect", rect.width() >= 48 && rect.height() >= 48)
    }

    private fun evidence(name: String, bytes: ByteArray) {
        val folder = System.getProperty("ink.evidence")?.let(::File) ?: return
        check(folder.isDirectory || folder.mkdirs())
        File(folder, "formula-$name").writeBytes(bytes)
    }

    private fun capture(root: View, name: String) {
        val image = Bitmap.createBitmap(root.width, root.height, Bitmap.Config.ARGB_8888)
        try {
            root.draw(Canvas(image))
            val output = ByteArrayOutputStream()
            assertTrue(image.compress(Bitmap.CompressFormat.PNG, 100, output))
            evidence("$name.png", output.toByteArray())
        } finally { image.recycle() }
    }

    @Test @Config(qualifiers = "w390dp-h844dp-port-mdpi")
    fun phoneOpensEditorFromMoreAndEditsOnSelection() = editing(false)

    @Test @Config(qualifiers = "w1280dp-h800dp-land-mdpi")
    fun tabletOpensEditorFromDockAndEditsOnSelection() = editing(true)

    @Test @Config(qualifiers = "w240dp-h530dp-port-mdpi")
    fun narrowLargeTypeKeepsEveryMathKeyReachable() = compactEditor(true)

    @Test @Config(qualifiers = "w740dp-h320dp-land-mdpi")
    fun landscapePhoneUsesColumnsForTheMathKeys() = compactEditor(false)

    private fun compactEditor(narrow: Boolean) {
        val previous = RuntimeEnvironment.getFontScale()
        try {
            RuntimeEnvironment.setFontScale(if (narrow) 1.6f else 1f)
            withHost { host ->
                host.menus.formulaEditor()
                settle()
                val root = sheet()
                val field = root.walk().filterIsInstance<EditText>().single()
                if (narrow) capture(root, "narrow-editor")
                field.setText("x_i^2")
                settle()
                val preview = root.walk().filterIsInstance<FormulaPreview>().single()
                root.visible(preview)
                root.visible(field)
                if (!narrow) capture(root, "landscape")
                val symbols = listOf("a⁄b", "√x", "x²", "xᵢ", "π", "θ", "±", "≤", "∑", "∫", "( )", "2×2")
                for (label in symbols + host.str("board.common.confirm")) {
                    val button = root.walk().single { it.isClickable && it.contentDescription == label }
                    button.requestRectangleOnScreen(Rect(0, 0, button.width, button.height), true)
                    settle()
                    root.visible(button)
                    val caption = button.walk().filterIsInstance<TextView>().single { it.text.toString() == label }
                    if (label in symbols) assertEquals(label, 1, caption.lineCount)
                    for (line in 0 until caption.lineCount) assertEquals(label, 0, caption.layout.getEllipsisCount(line))
                    if (narrow && label == "2×2") capture(root, "narrow-keys")
                }
                root.tap(host.str("board.common.confirm"))
                assertEquals("x_i^2", host.board.selectedFormula?.text)
            }
        } finally { RuntimeEnvironment.setFontScale(previous) }
    }

    @Test @Config(qualifiers = "w390dp-h844dp-port-mdpi")
    fun assistantOffersOneFormulaWithoutChangingTheTextAction() = assistant(false)

    private class LocalResponse(url: URL, val reply: String) : HttpsURLConnection(url) {
        val sent = ByteArrayOutputStream()
        var closed = false
        override fun getOutputStream() = sent
        override fun getInputStream() = reply.byteInputStream()
        override fun getResponseCode() = 200
        override fun connect() = Unit
        override fun disconnect() { closed = true }
        override fun usingProxy() = false
        override fun getCipherSuite() = ""
        override fun getLocalCertificates(): Array<Certificate>? = null
        override fun getServerCertificates(): Array<Certificate> = emptyArray()
    }

    @Test @Config(qualifiers = "w390dp-h844dp-port-mdpi")
    fun imageRecognitionRequiresExplicitAttachmentModeAndSendThenPastesTheGatewayFormula() = withHost { host ->
        val endpoint = "https://example.invalid/assistant"
        val formulaFrame = JSONObject().put("latex", quadratic)
        val response = LocalResponse(URL(endpoint),
            "event: token\ndata: 原式\n\nevent: formula\ndata: $formulaFrame\n\ndata: [DONE]\n\n")
        val profiles = AssistantProfiles(LocalAssistantSettings(host, "formula.image-model"), AndroidProfileSecrets())
        profiles.upsert(ModelProfile("local", "课堂助手", endpoint, "demo", AssistantProtocol.Gateway), "")
        val draft = AssistantDraft()
        var calls = 0
        val panel = AssistantPanel(host, profiles, AssistantArchive(LocalAssistantSettings(host, "formula.image-archive")),
            draft, {}, client = { calls++; AssistantCall { response } })
        try {
            host.board.insertText("Private notes under the selection")
            assertTrue(host.board.putFormula(quadratic, 34f))
            host.board.rotateSelection(5f)
            val chosen = checkNotNull(host.board.selectionSnapshot())
            val selected = chosen.document.page.elements.single() as BoardObject
            assertEquals(quadratic, selected.text)
            val expected = AssistantFiles.board(chosen, "selection.jpg").image
            panel.show()
            settle()
            val root = (dialog() as FeatureWindow).panel
            val mode = host.str(AssistantMode.FORMULA.label)
            assertFalse(root.walk().any { it.contentDescription == mode && it.isClickable })
            root.tap(host.str("controls.assistantLibrary.attachments"))
            sheet().tap(host.str("controls.assistant.status.capturing"))
            await { draft.hasImage }
            root.tap(mode)
            val name = draft.files.single().name
            val thumbnail = root.walk().filterIsInstance<ImageView>().single { it.contentDescription == name }
            root.visible(thumbnail)
            assertTrue(thumbnail.drawable.intrinsicWidth > 0)
            assertTrue(checkNotNull(draft.files.single().thumbnail).size in 1..192 * 1024)
            root.tap(name)
            await { ShadowDialog.getLatestDialog().let { it.isShowing && it !is FeatureWindow } }
            val preview = sheet()
            val enlarged = preview.walk().filterIsInstance<ImageView>().single { it.contentDescription == name }
            assertTrue(enlarged.drawable.intrinsicWidth > thumbnail.drawable.intrinsicWidth)
            preview.visible(preview.walk().single {
                it.isClickable && it.contentDescription == host.str("controls.panel.remove")
            })
            capture(preview, "assistant-preview")
            preview.tap(host.str("controls.panel.remove"))
            assertTrue(draft.files.isEmpty())
            assertEquals(AssistantMode.CHAT, draft.mode)
            assertFalse(root.walk().any { it.contentDescription == mode })
            root.tap(host.str("controls.assistantLibrary.attachments"))
            sheet().tap(host.str("controls.assistant.status.capturing"))
            await { draft.hasImage }
            root.tap(mode)
            assertEquals(0, calls)
            assertEquals(0, response.sent.size())
            assertEquals(AssistantMode.FORMULA, draft.mode)
            for (value in AssistantMode.entries) root.visible(root.walk().single {
                it.isClickable && it.contentDescription == host.str(value.label)
            })
            capture(root, "assistant-mode")
            root.tap(host.str("controls.assistant.send"))
            await { draft.messages.size == 2 }
            assertEquals(1, calls)
            assertTrue(response.closed)
            val payload = JSONObject(response.sent.toString("UTF-8"))
            assertFalse(payload.toString().contains("thumbnail"))
            assertEquals("formula", payload.getString("mode"))
            assertTrue(payload.getString("imageBase64").startsWith("/9j/"))
            assertEquals(expected, payload.getString("imageBase64"))
            assertEquals(0, payload.getJSONArray("attachments").length())
            assertEquals("原式$quadratic", draft.messages.last().text)
            assertEquals(AssistantMode.CHAT, draft.mode)
            root.tap(host.str("modules.infinite.assistant.insertFormula"))
            val pasted = checkNotNull(host.board.selectedFormula)
            assertNotEquals(selected.id, pasted.id)
            assertEquals(quadratic, pasted.text)
            assertEquals("ai", JSONObject(pasted.attributes!!).getString("Source"))
            host.board.deselect()
            assertNull(host.board.selectionSnapshot())
        } finally { panel.close() }
    }

    @Test fun overlappingIdentifiersCannotLeakIntoSelectionAttachment() = withHost { host ->
        val editor = host.board.editor
        assertTrue(host.board.insertText("chosen"))
        val selected = editor.page.elements.single() as BoardObject
        assertTrue(editor.insertObject(selected.copy(text = "unrelated")))
        assertNull(host.board.selectionSnapshot())
    }

    @Test @Config(qualifiers = "w1280dp-h800dp-land-mdpi")
    fun tabletAssistantLetsTheTeacherChooseAmongFormulas() = assistant(true)

    private fun assistant(multiple: Boolean) = withHost { host ->
        val draft = AssistantDraft()
        val text = if (multiple) "先化简 \\(x^2\\)，再代入 \\[$quadratic\\]" else "解得 \\[$quadratic\\]"
        draft.finish(draft.request("写出求根公式"), text)
        val panel = AssistantPanel(host,
            AssistantProfiles(LocalAssistantSettings(host.activity, "formula.models"), AndroidProfileSecrets()),
            AssistantArchive(LocalAssistantSettings(host.activity, "formula.archive")), draft, {},
            client = { throw AssertionError("No network") })
        try {
            panel.show()
            settle()
            val dialog = dialog() as FeatureWindow
            val root = dialog.panel
            val insert = host.str("modules.infinite.assistant.insertFormula")
            assertEquals(text, draft.messages.last().text)
            assertFalse(host.board.hasSelection)
            root.visible(root.walk().single { it.isClickable && it.contentDescription == insert })
            root.visible(root.walk().single { it.isClickable && it.contentDescription == host.str("controls.assistant.pasteBack") })
            if (!multiple) {
                root.visible(root.walk().filterIsInstance<FormulaPreview>().single())
                capture(root, "assistant-phone")
            }
            root.tap(insert)
            if (multiple) {
                assertFalse(host.board.hasSelection)
                val chooser = sheet()
                chooser.walk().filterIsInstance<FormulaPreview>().forEach { chooser.visible(it) }
                capture(chooser, "assistant-choice")
                chooser.tap("$insert 2")
            }
            assertFalse(dialog.isShowing)
            val item = checkNotNull(host.board.selectedFormula)
            assertEquals(quadratic, item.text)
            assertEquals("ai", JSONObject(item.attributes!!).getString("Source"))
            host.board.undo()
            assertTrue(host.board.snapshot().document.page.elements.isEmpty())
        } finally { panel.close() }
    }

    private fun editing(tablet: Boolean) = withHost { host ->
        val board = host.board
        assertEquals(tablet, host.layout.tablet)
        val insert = host.str("modules.infinite.objects.insertFormula")
        if (tablet) {
            host.chrome.visible(host.chrome.walk().single { it.isClickable && it.contentDescription == insert })
            host.chrome.tap(insert)
        } else {
            host.chrome.tap(host.str("board.toolbar.more"))
            sheet().tap(insert)
        }
        val root = sheet()
        val field = root.walk().filterIsInstance<EditText>().single()
        val preview = root.walk().filterIsInstance<FormulaPreview>().single()
        val confirm = host.str("board.common.confirm")
        root.tap(confirm)
        assertNotNull(field.error)
        assertFalse(board.hasSelection)
        root.tap("a⁄b")
        assertEquals("\\frac{a}{b}", field.text.toString())
        assertEquals("a", field.text.substring(field.selectionStart, field.selectionEnd))
        root.tap("√x")
        assertEquals("\\frac{\\sqrt{a}}{b}", field.text.toString())
        field.setText(quadratic)
        settle()
        assertTrue(preview.contentDescription.endsWith(quadratic))
        root.visible(preview)
        root.visible(field)
        root.visible(root.walk().single { it.isClickable && it.contentDescription == confirm })
        root.visible(root.walk().single { it.isClickable && it.contentDescription == "2×2" })
        capture(root, if (tablet) "tablet" else "phone")
        root.tap(confirm)
        val first = checkNotNull(board.selectedFormula)
        assertEquals(quadratic, first.text)
        assertEquals("manual", JSONObject(first.attributes!!).getString("Source"))
        assertTrue(JSONObject(first.attributes).getLong("CreatedAt") > 0)
        assertNull(board.selectedText)
        board.deselect()
        val point = board.worldToScreen(first.bounds.center)
        fun touch(action: Int, time: Long, x: Float, y: Float) {
            val event = MotionEvent.obtain(100L, time, action, x, y, 0)
            try { assertTrue(board.onTouchEvent(event)) } finally { event.recycle() }
        }
        touch(MotionEvent.ACTION_DOWN, 100L, point.x, point.y)
        touch(MotionEvent.ACTION_MOVE, 120L, point.x + 12f, point.y - 32f)
        touch(MotionEvent.ACTION_UP, 150L, point.x + 12f, point.y - 32f)
        settle()
        val moved = checkNotNull(board.selectedFormula)
        assertEquals(first.id, moved.id)
        val next = board.worldToScreen(moved.bounds.center)
        assertEquals(point.x + 12f, next.x, .5f)
        assertEquals(point.y - 32f, next.y, .5f)
        capture(host.chrome.parent as View, if (tablet) "board-tablet" else "board-phone")
        val revision = board.revision
        board.rotateSelection(12f)
        if (tablet) {
            host.chrome.tap(host.str("controls.selectionToolbar.transform"))
            sheet().tap(host.str("controls.selectionToolbar.shrink"))
            dialog().dismiss()
            settle()
        } else board.scaleSelection(.9f)
        val rotated = checkNotNull(board.selectedFormula)
        assertFalse(board.putFormula("x", editing = moved))
        assertEquals(revision + 2, board.revision)
        val editFormula = host.str("modules.infinite.objects.editFormula")
        host.chrome.visible(host.chrome.walk().single { it.isClickable && it.contentDescription == editFormula })
        if (tablet) {
            host.chrome.tap(host.str("board.toolbar.selectionOptions"))
            assertFalse(sheet().walk().any { it.contentDescription == host.str("controls.selectionToolbar.thicker") })
            sheet().tap(editFormula)
        } else host.chrome.tap(editFormula)
        val edit = sheet().walk().filterIsInstance<EditText>().single()
        assertEquals(quadratic, edit.text.toString())
        edit.setText("")
        sheet().tap("2×2")
        assertEquals(matrix, edit.text.toString())
        sheet().tap(confirm)
        val updated = checkNotNull(board.selectedFormula)
        assertEquals(first.id, updated.id)
        assertEquals(first.attributes, updated.attributes)
        assertEquals(rotated.transform, updated.transform)
        assertEquals(matrix, updated.text)
        assertEquals(revision + 3, board.revision)
        board.undo()
        board.selectAll()
        assertSame(rotated, board.selectedFormula)
        board.redo()
        board.selectAll()
        assertSame(updated, board.selectedFormula)
    }

    private fun BoardSnapshot.bytes(kind: OutputKind) =
        ByteArrayOutputStream().also { writeDocument(kind, it) }.toByteArray()

    private fun Bitmap.assertNonBlank() {
        val pixels = IntArray(width * height)
        getPixels(pixels, 0, width, 0, 0, width, height)
        assertTrue("No visible formula on paper", pixels.count { it != pixels[0] } > 150)
    }

    @Test fun formulasRemainVisibleOnImportedPaperWithoutChangingTheirSourceOrInk() = withHost { host ->
        for (color in listOf(Color.WHITE, Color.BLACK)) {
            val page = Bitmap.createBitmap(680, 242, Bitmap.Config.ARGB_8888)
            try {
                val canvas = Canvas(page)
                canvas.drawColor(color)
                val frame = RectF(10f, 10f, 670f, 232f)
                val drawing = FormulaDrawing("A=$matrix\\quad \\sum_{i=1}^n \\sqrt[3]{x_i}", 44f, color)
                drawing.draw(canvas, frame, paper = color)
                page.assertNonBlank()
                val output = ByteArrayOutputStream()
                assertTrue(page.compress(Bitmap.CompressFormat.PNG, 100, output))
                evidence(if (color == Color.WHITE) "white-ink.png" else "black-ink.png", output.toByteArray())
            } finally { page.recycle() }
        }
        val board = host.board
        board.inkColor = Color.WHITE
        assertTrue(board.putFormula(quadratic))
        val original = board.selectedFormula!!
        val bitmap = board.snapshot().exportPageBitmap(0, 720, 720, false)
        try { bitmap.assertNonBlank() } finally { bitmap.recycle() }
        board.load(board.snapshot().bytes(OutputKind.BOARD).inputStream())
        board.selectAll()
        assertEquals(original.color, board.selectedFormula!!.color)
        assertEquals(original.text, board.selectedFormula!!.text)
    }

    @Test @Config(qualifiers = "w1280dp-h800dp-land-mdpi")
    fun formulaRemainsVisibleInPdfBasePngAndEditableBoard() = withHost { host ->
        val board = host.board
        assertTrue(board.putFormula(quadratic, 68f))
        val item = checkNotNull(board.selectedFormula)
        val snapshot = board.snapshot()
        val bare = snapshot.exportPageBitmap(0, 1000, 640, includeInk = false)
        val all = snapshot.exportPageBitmap(0, 1000, 640)
        try {
            bare.assertNonBlank()
            assertTrue("Formula must be in the PDF background", bare.sameAs(all))
        } finally { bare.recycle(); all.recycle() }
        val png = snapshot.bytes(OutputKind.IMAGE)
        val image = checkNotNull(BitmapFactory.decodeByteArray(png, 0, png.size))
        try { image.assertNonBlank() } finally { image.recycle() }
        evidence("page.png", png)
        val pdf = snapshot.bytes(OutputKind.PDF)
        assertEquals("%PDF-", String(pdf, 0, 5, Charsets.US_ASCII))
        assertFalse(String(pdf, Charsets.ISO_8859_1).contains("/Subtype /Stamp"))
        evidence("page.pdf", pdf)
        val icink = snapshot.bytes(OutputKind.BOARD)
        evidence("page.icink", icink)
        val json = JSONObject(String(BoardArchive.read(icink.inputStream()).getValue("board.json")))
        val saved = json.getJSONArray("Pages").getJSONObject(0).getJSONArray("FormulaObjects").getJSONObject(0)
        assertEquals(item.id, saved.getString("Id"))
        assertEquals(quadratic, saved.getString("Latex"))
        assertEquals(68, saved.getInt("FontSize"))
        board.load(icink.inputStream())
        board.selectAll()
        val restored = checkNotNull(board.selectedFormula)
        assertEquals(item.text, restored.text)
        assertEquals(item.id, restored.id)
        assertEquals(item.color, restored.color)
        assertTrue(board.putFormula(matrix, 42f, restored))
        board.undo()
        board.selectAll()
        assertEquals(quadratic, board.selectedFormula?.text)
    }

    @Test fun importedLongFormulaKeepsExactSourceAndUnknownMetadataAfterEditing() = withHost { host ->
        val source = " \n" + "x".repeat(4096) + "\\notACommand{} "
        val item = JSONObject().put("Latex", source).put("Source", "ai")
            .put("VendorField", JSONObject().put("version", 13))
            .put("Instruction", "题目").put("CreatedAt", 10L).put("Color", "#1F3044")
        val json = JSONObject().put("Strokes", org.json.JSONArray())
            .put("FormulaObjects", org.json.JSONArray().put(item))
        val board = host.board
        board.load(json.toString().byteInputStream())
        board.selectAll()
        val restored = checkNotNull(board.selectedFormula)
        assertEquals(source, restored.text)
        val bare = board.snapshot().exportPageBitmap(0, 1024, 768, includeInk = false)
        bare.recycle()
        assertFalse(board.putFormula("x".repeat(FormulaSource.MAX_EDITABLE + 1), editing = restored))
        assertTrue(board.putFormula("  $matrix \n", 36f, restored))
        board.load(board.snapshot().bytes(OutputKind.BOARD).inputStream())
        board.selectAll()
        val result = checkNotNull(board.selectedFormula)
        val fields = JSONObject(result.attributes!!)
        assertEquals(restored.id, result.id)
        assertEquals("  $matrix \n", result.text)
        assertEquals("ai", fields.getString("Source"))
        assertEquals("题目", fields.getString("Instruction"))
        assertEquals(10L, fields.getLong("CreatedAt"))
        assertEquals(13, fields.getJSONObject("VendorField").getInt("version"))
    }

    @Test fun oversizedImportedSourceSurvivesPreviewCancellationAndResaveAlongsideOtherObjects() = withHost { host ->
        val source = "A".repeat(239) + "😀" + "B".repeat(60_000)
        val item = JSONObject().put("Latex", source).put("Left", 90).put("Top", 90)
        val json = JSONObject().put("Strokes", org.json.JSONArray())
            .put("FormulaObjects", org.json.JSONArray().put(item))
        val board = host.board
        board.load(json.toString().byteInputStream())
        board.selectAll()
        val original = checkNotNull(board.selectedFormula)
        host.menus.formulaEditor(original)
        settle()
        val root = sheet()
        val preview = root.walk().filterIsInstance<FormulaPreview>().single()
        assertTrue(preview.contentDescription.endsWith("A".repeat(239) + "…"))
        assertTrue(root.walk().filterIsInstance<EditText>().single().text.isEmpty())
        root.tap(host.str("dialogs.common.replace"))
        root.tap(host.str("dialogs.common.close"))
        assertSame(original, board.selectedFormula)
        assertTrue(board.insertText("still editable"))
        board.load(board.snapshot().bytes(OutputKind.BOARD).inputStream())
        val items = board.snapshot().document.page.elements.filterIsInstance<BoardObject>()
        assertEquals(listOf("still editable", source), items.map { it.text })
        val previewImage = board.snapshot().exportPageBitmap(0, 400, 600, false)
        try { previewImage.assertNonBlank() } finally { previewImage.recycle() }
    }
}
