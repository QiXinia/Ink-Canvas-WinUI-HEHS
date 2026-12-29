package hehs.inkcanvas.qiqi.classroom

import android.app.Dialog
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Rect
import android.net.Uri
import android.os.Looper
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.TextView
import hehs.inkcanvas.qiqi.BoardLayout
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.MainActivity
import hehs.inkcanvas.qiqi.features.FeatureWindow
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
import java.util.concurrent.TimeUnit

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w390dp-h840dp-port-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class ClassroomUiTest {
    private class Host(val owner: MainActivity) : FeatureHost by owner {
        override var layout = BoardLayout.forSize(390, 840)
        val notices = mutableListOf<String>()
        var roster: Uri? = null
        override fun message(text: String) { notices += text }
        override fun pick(mimes: List<String>, result: (Uri?) -> Unit) { result(roster) }
    }

    private fun runTest(body: (Host, ClassroomTools) -> Unit) {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val owner = controller.get()
        val initial = RuntimeEnvironment.getFontScale()
        owner.preferences.edit().putString("locale", "zh-Hans").commit()
        owner.reloadAppearance()
        settle()
        val host = Host(owner)
        val tools = ClassroomTools(host)
        try {
            body(host, tools)
        } finally {
            tools.close()
            settle()
            controller.pause().stop().destroy()
            RuntimeEnvironment.setFontScale(initial)
        }
    }

    private fun View.walk(): Sequence<View> = sequence {
        if (visibility != View.VISIBLE) return@sequence
        yield(this@walk)
        if (this@walk is ViewGroup) for (i in 0 until childCount) yieldAll(getChildAt(i).walk())
    }

    private fun settle(ms: Long = 50) = shadowOf(Looper.getMainLooper()).idleFor(ms, TimeUnit.MILLISECONDS)

    private fun sheet(): View = requireNotNull(ShadowDialog.getLatestDialog()).window!!.decorView
    private fun dialog(): Dialog = requireNotNull(ShadowDialog.getLatestDialog()).also { assertTrue(it.isShowing) }
    private fun panel(): View = (dialog() as FeatureWindow).panel

    private fun View.button(name: String): View = requireNotNull(
        walk().firstOrNull { it.isClickable && it.contentDescription?.toString() == name }
    ) { "Missing button $name in " + walk().filter { it.isClickable }.mapNotNull { it.contentDescription }.toList() }

    private fun View.tap(name: String) {
        val control = button(name)
        assertTrue("Disabled $name", control.isEnabled)
        assertTrue(control.performClick())
        settle()
    }

    private fun View.has(text: String) = walk().filterIsInstance<TextView>().any { it.text.toString() == text }

    private fun open(host: Host, tools: ClassroomTools, key: String): View {
        tools.open()
        settle()
        sheet().tap(host.str(key))
        return panel()
    }

    private fun View.capture(w: Int, h: Int, name: String) {
        measure(View.MeasureSpec.makeMeasureSpec(w, View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(h, View.MeasureSpec.EXACTLY))
        layout(0, 0, w, h)
        val controls = walk().filter { it.isClickable && it.contentDescription != null && it !is EditText }.toList()
        assertTrue(controls.isNotEmpty())
        for (button in controls) {
            assertTrue("$name ${button.contentDescription} is ${button.width} × ${button.height}",
                button.width >= 48 && button.height >= 48)
            val bounds = Rect(0, 0, button.width, button.height)
            (this as ViewGroup).offsetDescendantRectToMyCoords(button, bounds)
            assertTrue("$name " + button.contentDescription + " outside window: " + bounds,
                bounds.left >= 0 && bounds.top >= 0 && bounds.right <= w && bounds.bottom <= h)
        }
        val folder = System.getProperty("ink.evidence")?.let(::File) ?: return
        check(folder.isDirectory || folder.mkdirs())
        val raster = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888)
        try {
            draw(Canvas(raster))
            File(folder, "classroom-$name.png").outputStream().use {
                check(raster.compress(Bitmap.CompressFormat.PNG, 100, it))
            }
        } finally { raster.recycle() }
    }

    private fun View.resize(host: Host, tools: ClassroomTools, w: Int, h: Int, name: String) {
        host.layout = BoardLayout.forSize(w, h)
        tools.layoutChanged()
        settle()
        val margin = if (host.layout.tablet) 28 else 0
        capture(w - margin, h - margin, name)
    }

    private fun View.touch(action: Int, x: Float, y: Float) {
        val input = MotionEvent.obtain(0L, 20L, action, x, y, 0)
        try { assertTrue(dispatchTouchEvent(input)) } finally { input.recycle() }
    }

    @Test fun timerKeepsItsTimeAcrossModesAndTheBadgeOnlyCoversItsBounds() = runTest { host, tools ->
        val root = open(host, tools, "dialogs.countdown.mode.countdown")
        val window = dialog()
        assertFalse(root.button(host.str("app.countdown.minusOneMinute")).isEnabled)
        root.tap(host.str("dialogs.countdown.addMinuteAccessible"))
        assertTrue(root.has("02:00"))
        root.tap(host.str("app.countdown.minusOneMinute"))
        assertTrue(root.has("01:00"))
        root.tap(host.str("dialogs.countdown.customDuration"))
        sheet().tap(host.str("dialogs.countdown.preset30Seconds"))
        root.tap(host.str("dialogs.countdown.action.start"))
        settle(1010)
        root.tap(host.str("dialogs.countdown.action.pause"))
        assertTrue(root.has("00:29"))
        root.resize(host, tools, 320, 620, "timer-phone")
        root.resize(host, tools, 1024, 720, "timer-tablet")
        root.tap(host.str("dialogs.countdown.mode.stopwatch"))
        root.tap(host.str("dialogs.countdown.action.start"))
        settle(400)
        root.tap(host.str("dialogs.countdown.lap"))
        assertTrue(root.has(host.str("dialogs.countdown.lapsRecorded", 1)))
        root.tap(host.str("dialogs.countdown.fullScreen"))
        root.resize(host, tools, 740, 320, "timer-full")
        root.tap(host.str("dialogs.countdown.exitFullScreen"))
        root.tap(host.str("app.countdown.compact"))
        assertFalse(window.isShowing)
        val boardArea = host.board.parent as ViewGroup
        val badge = boardArea.walk().filterIsInstance<TimerBadge>().single()
        badge.touch(MotionEvent.ACTION_DOWN, 4f, 4f)
        badge.touch(MotionEvent.ACTION_MOVE, 2000f, 2000f)
        badge.touch(MotionEvent.ACTION_UP, 2000f, 2000f)
        assertTrue(badge.x + badge.width <= boardArea.width)
        assertTrue(badge.y + badge.height <= boardArea.height)
        badge.performClick()
        settle()
        assertNull(badge.parent)
        panel().tap(host.str("dialogs.countdown.action.pause"))
        panel().tap(host.str("dialogs.countdown.mode.countdown"))
        assertTrue(panel().has("00:29"))
    }

    @Test fun rosterImportProtectsQuotedNamesAndNoRepeatSurvivesSettings() = runTest { host, tools ->
        val root = open(host, tools, "board.more.lottery")
        val file = File(host.activity.cacheDir, "students.csv")
        file.writeText("\uFEFF序号,姓名,列\n1,\"林,晨\",A\n2,小阳,B")
        host.roster = Uri.fromFile(file)
        root.tap(host.str("dialogs.lottery.rosterManage"))
        val editor = sheet().walk().filterIsInstance<EditText>().first()
        sheet().tap(host.str("dialogs.lottery.importAccessible"))
        val end = System.nanoTime() + TimeUnit.SECONDS.toNanos(5)
        while (editor.text.isEmpty() && System.nanoTime() < end) {
            settle()
            Thread.sleep(5)
        }
        val previous = "\"林,晨\"\n小阳"
        assertEquals(previous, editor.text.toString())
        file.writeBytes(byteArrayOf(65, 0, 1, 0))
        sheet().tap(host.str("dialogs.lottery.importAccessible"))
        val timeout = System.nanoTime() + TimeUnit.SECONDS.toNanos(5)
        while (!editor.isEnabled && System.nanoTime() < timeout) {
            settle()
            Thread.sleep(5)
        }
        assertTrue(sheet().has(host.str("dialogs.lottery.rosterLoadFailed")))
        assertEquals(previous, editor.text.toString())
        sheet().tap(host.str("dialogs.roster.save"))
        root.tap(host.str("dialogs.lottery.settings"))
        sheet().tap(host.str("settings.lottery.noRepeat.title"))
        sheet().tap(host.str("dialogs.common.save"))
        root.tap(host.str("dialogs.lottery.roll"))
        settle(800)
        val first = listOf("林,晨", "小阳").single { root.has(it) }
        root.tap(host.str("dialogs.lottery.rosterManage"))
        sheet().tap(host.str("dialogs.roster.save"))
        root.tap(host.str("app.lottery.drawAgain"))
        settle(800)
        assertFalse(root.has(first))
        assertTrue(root.has(host.str("dialogs.lottery.roundExhausted")))
        root.resize(host, tools, 390, 840, "lottery-phone")
        root.resize(host, tools, 1024, 720, "lottery-tablet")
        root.tap(host.str("dialogs.lottery.resetRound"))
        root.tap(host.str("dialogs.lottery.increase"))
        root.tap(host.str("dialogs.lottery.roll"))
        settle(800)
        assertTrue(root.has("林,晨\n小阳") || root.has("小阳\n林,晨"))
        val revision = host.board.revision
        root.tap(host.str("app.construction.insertBoard"))
        assertTrue(host.board.revision > revision)
    }

    @Test fun scoresUndoRenamingAndRealBoardInsertion() = runTest { host, tools ->
        val root = open(host, tools, "app.classroom.scoreboard")
        val team = host.str("app.classroom.team", 1)
        val add = host.str("app.classroom.addPoint")
        root.tap("$team $add")
        root.tap("$team $add")
        root.tap(host.str("app.classroom.resetScores"))
        assertFalse(root.has("2"))
        root.tap(host.str("board.toolbar.undo"))
        assertTrue(root.has("2"))
        root.tap(host.str("app.classroom.teams"))
        val names = sheet().walk().filterIsInstance<EditText>().toList()
        names[0].setText("一队")
        names[1].setText("二队")
        sheet().tap(host.str("dialogs.common.save"))
        root.tap("一队 $add")
        assertTrue(root.has("3"))
        root.resize(host, tools, 320, 620, "scores-phone")
        root.resize(host, tools, 1024, 720, "scores-tablet")
        val revision = host.board.revision
        root.tap(host.str("app.construction.insertBoard"))
        assertTrue(host.board.revision > revision)
        assertTrue(host.board.canUndo)
    }

    @Test fun calculatorCatchesBadArithmeticAndKeepsFormulaDuringResize() = runTest { host, tools ->
        val root = open(host, tools, "app.classroom.calculator")
        for (key in "1÷0=") root.tap(key.toString())
        assertTrue(root.has(host.str("app.classroom.invalidCalculation")))
        assertFalse(root.button(host.str("app.construction.insertBoard")).isEnabled)
        root.tap(host.str("dialogs.common.reset"))
        for (key in "(7+5)×2.58") root.tap(key.toString())
        val backspace = host.str("dialogs.common.delete")
        val face = root.button(backspace).walk().filterIsInstance<TextView>().single()
        assertEquals("\uF1B2", face.text.toString())
        root.tap(backspace)
        root.tap("=")
        assertTrue(root.has("30"))
        root.resize(host, tools, 320, 620, "calculator-phone")
        root.resize(host, tools, 740, 320, "calculator-landscape")
        root.resize(host, tools, 1024, 720, "calculator-tablet")
        assertTrue(root.has("30"))
        val revision = host.board.revision
        root.tap(host.str("app.construction.insertBoard"))
        assertTrue(host.board.revision > revision)
    }

    @Test fun spotlightHoleFollowsTouchAndCanBeRecalledWithoutEditingTheBoard() = runTest { host, tools ->
        val revision = host.board.revision
        tools.open()
        settle()
        sheet().tap(host.str("app.window.spotlight"))
        val overlay = dialog()
        val root = overlay.window!!.decorView
        val mask = root.walk().filterIsInstance<SpotlightMask>().single()
        mask.touch(MotionEvent.ACTION_DOWN, 100f, 200f)
        mask.touch(MotionEvent.ACTION_UP, 100f, 200f)
        val stored = mask.focus
        root.tap(host.str("app.spotlight.saveRegion"))
        mask.touch(MotionEvent.ACTION_DOWN, 195f, 590f)
        mask.touch(MotionEvent.ACTION_UP, 195f, 590f)
        assertNotEquals(stored, mask.focus)
        root.tap(host.str("board.toolbar.more"))
        sheet().tap(host.str("app.spotlight.previousRegion"))
        assertEquals(stored, mask.focus)
        val image = Bitmap.createBitmap(mask.width, mask.height, Bitmap.Config.ARGB_8888)
        try {
            mask.draw(Canvas(image))
            assertEquals(0, Color.alpha(image.getPixel(100, 200)))
            assertTrue(Color.alpha(image.getPixel(2, 2)) > 128)
        } finally { image.recycle() }
        root.tap(host.str("board.toolbar.more"))
        sheet().tap(host.str("app.spotlight.rectangle"))
        assertTrue(mask.focus.rectangle)
        root.tap(host.str("app.spotlight.exitSpotlight"))
        assertFalse(overlay.isShowing)
        assertEquals(revision, host.board.revision)
    }

    @Test fun compactArabicNightModeStillExposesAllActions() = runTest { host, tools ->
        host.owner.preferences.edit().putString("locale", "ar").commit()
        RuntimeEnvironment.setQualifiers("+night")
        RuntimeEnvironment.setFontScale(1.3f)
        host.owner.reloadAppearance()
        host.layout = BoardLayout.forSize(320, 648)
        settle()
        val root = open(host, tools, "dialogs.countdown.mode.countdown")
        assertEquals(View.LAYOUT_DIRECTION_RTL, root.layoutDirection)
        root.capture(320, 648, "timer-ar-130")
        root.tap(host.str("dialogs.countdown.action.start"))
        root.tap(host.str("dialogs.countdown.action.pause"))
        root.tap(host.str("dialogs.common.back"))
        val scoreboard = open(host, tools, "app.classroom.scoreboard")
        scoreboard.capture(320, 648, "scores-ar-130")
        val heading = scoreboard.walk().filterIsInstance<TextView>().first {
            it.text.toString() == host.str("app.classroom.scoreboard")
        }.layout
        for (line in 0 until heading.lineCount) assertEquals(0, heading.getEllipsisCount(line))
    }
}
