package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.Affine
import hehs.inkcanvas.qiqi.board.BoardObject
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.board.readEnb
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

/** Device-only round trip through the same Android archive and editable board as the production UI. */
internal fun ScreenProbeActivity.proveSlideInterop() {
    val root = filesDir
    fun file(name: String) = File(root, "qa-slide-$name")
    task("app.board.openFailed", {
        val source = readEnb(file("source.enb"))
        val native = file("windows.icink").inputStream().use(BoardSnapshot::load)
        val windowsReturn = readEnb(file("windows-return.enb"))
        fun dimensions(snapshot: BoardSnapshot) = snapshot.document.main.pages.map { checkNotNull(it.slide) }
        check(dimensions(source) == dimensions(native) && dimensions(native) == dimensions(windowsReturn))
        check(dimensions(native).map { it.size } == listOf(Vec(1234.5f, 678.25f), Vec(612.25f, 958.5f), Vec(692f, 1024f)))
        check(native.document.main.pages.all { it.viewport == Vec(820f, 1180f) })
        check(source.document.main.pages.all { it.viewport == Vec(0f, 0f) })
        check(native.document.main.pages.map { it.pageBackground != null } == listOf(true, false, false))
        for (snapshot in listOf(source, windowsReturn)) {
            val overlay = snapshot.document.main.pages[1].elements.single() as BoardObject
            check(!overlay.isPageBackground && !overlay.locked)
            check(snapshot.document.main.pages[0].pageBackground?.data?.contentEquals(native.document.main.pages[0].pageBackground?.data) == true)
        }
        native
    }) { native ->
        board.load(native)
        savedOrReplaced()
        val editor = board.editor
        editor.selectAll()
        check(editor.selection.isEmpty())
        val copied = editor.page.duplicate()
        check(copied.slide?.id != editor.page.slide?.id && copied.slide?.size == editor.page.slide?.size)
        check(copied.pageBackground?.locked == true)
        editor.goTo(1)
        val picture = editor.page.elements.single() as BoardObject
        check(!picture.isPageBackground && editor.selectPoint(picture.bounds.center, 2f))
        editor.transformSelection(Affine.translate(Vec(28f, 19f)))
        check((editor.page.elements.single() as BoardObject).transform == Affine.translate(Vec(28f, 19f)))
        editor.undo()
        check(editor.page.elements.single() == picture)
        editor.deselect()
        editor.goTo(0)
        val snapshot = board.snapshot()
        task("dialogs.toast.saveFailed", {
            file("native.icink").outputStream().use(snapshot::save)
            val loaded = file("native.icink").inputStream().use(BoardSnapshot::load)
            file("return.enb").outputStream().use { loaded.saveEnb(it) }
            val returned = readEnb(file("return.enb"))
            val pages = loaded.document.main.pages
            check(pages.map { it.slide } == returned.document.main.pages.map { it.slide })
            check(pages.map { it.pageBackground != null } == returned.document.main.pages.map { it.pageBackground != null })
            check(pageMetadata(loaded).length() == 3)
            JSONObject().put("pages", pageMetadata(loaded)).put("backgroundProtected", true)
                .put("ordinaryPictureMoveUndo", true).put("duplicatedSlideIdChanged", true)
                .put("enbReturnedWithCorrectRoles", true)
        }) { evidence ->
            File(root, "enb-slide-proof.json").writeText(evidence.toString(2))
            editor.goTo(intent.getIntExtra("slide-page", 0).coerceIn(0, 2))
        }
    }
}

private fun pageMetadata(snapshot: BoardSnapshot) = JSONArray(snapshot.document.main.pages.map { page ->
    val slide = checkNotNull(page.slide)
    JSONObject().put("id", slide.id).put("size", JSONArray(listOf(slide.size.x, slide.size.y)))
        .put("viewport", JSONArray(listOf(page.viewport.x, page.viewport.y)))
        .put("picture", if (page.pageBackground != null) "background"
            else if (page.elements.any { it is BoardObject }) "picture" else "none")
})
