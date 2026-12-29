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
import android.widget.TextView
import android.view.ViewGroup
import android.widget.EditText
import android.widget.ImageView
import hehs.inkcanvas.qiqi.board.BackgroundPages
import hehs.inkcanvas.qiqi.board.InkTaper
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.isShape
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

    private fun measuredSheet(): ViewGroup {
        val window = dialog().window!!
        val view = window.decorView as ViewGroup
        val params = window.attributes
        view.measure(View.MeasureSpec.makeMeasureSpec(params.width, View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(params.height, View.MeasureSpec.EXACTLY))
        view.layout(0, 0, params.width, params.height)
        return view
    }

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
                for (id in listOf("dialogs.common.back", "board.more.file", "board.dock.pen", "board.toolbar.undo", "board.toolbar.more"))
                    chrome.assertTarget(host.str(id), host)
                if (host.layout.phoneHeaderSlots().share) chrome.assertTarget(host.str("mobile.share"), host)
                host.board.selectAll()
                settle()
                chrome.assertTarget(host.str("board.toolbar.selectionOptions"), host)
                chrome.assertTarget(host.str("controls.selectionToolbar.deselect"), host)
                val bars = List(chrome.childCount) { chrome.getChildAt(it) }.filter(View::isShown)
                fun bounds(view: View) = Rect(view.x.toInt(), view.y.toInt(),
                    (view.x + view.width).toInt(), (view.y + view.height).toInt())
                for ((index, bar) in bars.withIndex()) {
                    for (other in bars.drop(index + 1))
                        assertFalse("Bars overlap on $width x $height", Rect.intersects(bounds(bar), bounds(other)))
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

    @Test fun phoneToolbarOwnsPaddingAndLetsTheUserChangePagesAndInkInPlace() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            layout(host, 360, 616)
            val viewport = host.chrome.parent as View
            val header = host.chrome.walk().first { it.contentDescription == host.str("board.more.file") }.parent as View
            val x = header.left + host.dp(2).toFloat()
            val y = (header.top + header.bottom) / 2f
            val start = android.os.SystemClock.uptimeMillis()
            fun stroke(action: Int, offset: Int) {
                val event = MotionEvent.obtain(start, start + offset, action, x + offset, y + offset * 2, 0)
                try { assertTrue(viewport.dispatchTouchEvent(event)) } finally { event.recycle() }
            }
            stroke(MotionEvent.ACTION_DOWN, 0)
            stroke(MotionEvent.ACTION_MOVE, 50)
            stroke(MotionEvent.ACTION_UP, 100)
            assertFalse("A drag starting on the toolbar marked the board", host.board.canUndo)
            host.chrome.tap(host.str("board.dock.pen"))
            val palette = dialog().window!!.decorView
            assertTrue(palette.height < viewport.height)
            palette.tap("#D13438")
            assertEquals(0xffd13438.toInt(), host.board.inkColor)
            host.chrome.tap(host.str("board.toolbar.addPage"))
            for (width in listOf(320, 360, 412, 500)) {
                layout(host, width, 640)
                host.chrome.assertTarget(host.str("board.toolbar.previousPage"), host)
                host.chrome.assertTarget(host.str("board.toolbar.nextPage"), host)
                host.chrome.tap(host.str("board.toolbar.previousPage"))
                assertEquals(0, host.board.pageIndex)
                host.chrome.tap(host.str("board.toolbar.nextPage"))
                assertEquals(1, host.board.pageIndex)
            }
            host.chrome.tap(host.str("board.toolbar.more"))
            val geometry = dialog().window!!.decorView.walk().first { it.contentDescription == host.str("app.construction.title") }
            val glyph = geometry.walk().filterIsInstance<android.widget.TextView>().first().text.toString()
            assertEquals(1, glyph.codePointCount(0, glyph.length))
            assertEquals(Character.PRIVATE_USE.toInt(), Character.getType(glyph.codePointAt(0)))
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun launcherOffersAQuietStartOnAnEmptyCanvasOnly() {
        val main = Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
        val controller = Robolectric.buildActivity(MainActivity::class.java, main).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            for ((w, h) in listOf(320 to 640, 960 to 643, 1280 to 800)) {
                layout(host, w, h)
                for (key in listOf("board.more.openTooltip", "board.canvas.whiteboard", "app.module.library",
                    "app.scan.title", "dialogs.common.close")) host.chrome.assertTarget(host.str(key), host)
                val whiteboard = host.chrome.walk().first { it.contentDescription == host.str("board.canvas.whiteboard") }
                val icon = whiteboard.walk().filterIsInstance<android.widget.TextView>().first().text
                assertEquals(Character.PRIVATE_USE.toInt(), Character.getType(Character.codePointAt(icon, 0)))
                screenshot(host.chrome.parent as View, "start-${w}x$h")
            }
            val before = host.board.revision
            host.chrome.tap(host.str("board.canvas.whiteboard"))
            assertEquals(before, host.board.revision)
            assertEquals(InkTool.PEN, host.board.tool)
            layout(host, 390, 844)
            assertFalse(host.chrome.walk().any {
                it.isShown && it.contentDescription == host.str("board.more.openTooltip")
            })
            host.chrome.offerStart()
            host.board.addPage()
            settle()
            assertFalse(host.chrome.walk().any { it.isShown && it.contentDescription == host.str("app.scan.title") })
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun tabletFileAndSettingsReturnToParentAndSwitchVisibleTools() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            layout(host, 960, 643)
            val before = host.board.revision
            fun root() = dialog().window!!.decorView
            fun has(key: String) = root().walk().any { it.isShown && it.contentDescription == host.str(key) }
            fun click(key: String) = root().tap(host.str(key))
            host.menus.file()
            settle()
            assertTrue(has("modules.infinite.command.insert"))
            assertFalse(has("board.file.insertPdf"))
            click("modules.infinite.command.insert")
            assertTrue(has("board.file.insertPdf"))
            val formula = root().walk().first {
                it.isShown && it.contentDescription == host.str("modules.infinite.objects.insertFormula")
            }
            assertTrue(formula.walk().filterIsInstance<TextView>().any { it.text.toString() == "\uE7F1" })
            @Suppress("DEPRECATION")
            dialog().onBackPressed()
            settle()
            assertTrue(has("mobile.share"))
            click("dialogs.common.close")
            host.menus.settings()
            settle()
            click("settings.nav.appearance")
            click("settings.appearance.language.title")
            assertTrue(has("settings.appearance.language.auto"))
            click("dialogs.common.back")
            assertTrue(has("settings.appearance.language.title"))
            click("settings.nav.writing")
            assertTrue(has("controls.boardPenPalette.inkOptionsTitle"))
            assertFalse(has("dialogs.common.close"))
            click("dialogs.common.back")
            host.menus.more()
            settle()
            val tools = dialog()
            assertTrue(has("board.file.insertPdf"))
            assertFalse(has("app.construction.title"))
            click("board.more.subjectsAndExtensions")
            assertSame(tools, dialog())
            assertTrue(has("app.construction.title"))
            assertFalse(has("board.file.insertPdf"))
            click("board.more.quickTools")
            click("board.more.settings")
            click("settings.nav.appearance")
            click("settings.appearance.language.title")
            click("dialogs.common.back")
            assertTrue(has("settings.appearance.language.title"))
            click("settings.nav.writing")
            assertTrue(has("controls.boardPenPalette.inkOptionsTitle"))
            click("dialogs.common.back")
            assertTrue(has("board.file.insertPdf"))
            click("board.more.canvasAndView")
            assertTrue(has("board.toolbar.collapse"))
            assertFalse(has("board.file.insertPdf"))
            click("board.more.pageManagement")
            click("board.page.renameTitle")
            click("dialogs.common.back")
            assertTrue(has("board.page.renameTitle"))
            click("dialogs.common.back")
            assertTrue(has("app.module.inkLayers"))
            click("board.more.quickTools")
            assertTrue(has("board.file.insertPdf"))
            click("dialogs.common.back")
            assertEquals(before, host.board.revision)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun changingBrushDefaultsDoesNotSwitchToolsOrDropTheSelection() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").apply()
            host.reloadAppearance()
            layout(host, 960, 643)
            assertTrue(host.board.insertText("Selected ink"))
            host.board.selectAll()
            assertTrue(host.board.hasSelection)
            val revision = host.board.revision
            val color = host.board.inkColor
            val width = host.board.penWidth
            fun tap(key: String) = measuredSheet().tap(host.str(key))
            host.menus.settings()
            settle()
            tap("settings.nav.writing")
            screenshot(measuredSheet(), "tablet-settings")
            tap("board.toolbar.eraser")
            assertFalse(measuredSheet().walk().any { it.contentDescription == host.str("board.toolbar.clear") })
            tap("controls.eraserPalette.area")
            assertFalse(host.board.eraseWholeStroke)
            tap("controls.boardPenPalette.inkOptionsTitle")
            tap("mobile.pencil")
            measuredSheet().tap("#D13438")
            tap("controls.boardPenPalette.highlighter")
            measuredSheet().tap("#1877FF")
            tap("dialogs.common.back")
            tap("dialogs.common.back")
            assertEquals(InkTool.SELECT, host.board.tool)
            assertTrue(host.board.hasSelection)
            assertEquals(revision, host.board.revision)
            assertEquals(color, host.board.inkColor)
            assertEquals(width, host.board.penWidth)
            host.menus.tool(InkTool.PENCIL)
            assertEquals(0xffd13438.toInt(), host.board.inkColor)
            host.menus.pickHighlighter()
            assertEquals(0xff1877ff.toInt(), host.board.inkColor)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun toolbarLabelsFollowAvailableSpaceAndRememberTheChosenSetting() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").remove("toolLabels").apply()
            host.reloadAppearance()
            layout(host, 360, 616)
            fun captions() = host.chrome.walk().filterIsInstance<android.widget.TextView>()
                .any { it.isShown && it.text == host.str("board.dock.pen") }
            assertFalse(captions())
            host.menus.settings()
            settle()
            measuredSheet().tap(host.str("settings.nav.appearance"))
            val root = measuredSheet()
            screenshot(root, "phone-settings")
            val labels = root.walk().filterIsInstance<android.widget.Switch>().single {
                it.text == host.str("settings.appearance.floatBarText.title")
            }
            assertFalse(labels.isChecked)
            assertTrue(labels.performClick())
            settle()
            assertTrue(captions())
            layout(host, 720, 320)
            assertTrue(labels.isEnabled && labels.isChecked)
            assertFalse(captions())
            layout(host, 960, 640)
            assertTrue(labels.isEnabled && labels.isChecked)
            assertTrue(captions())
            assertTrue(labels.performClick())
            settle()
            dialog().dismiss()
            host.reloadAppearance()
            settle()
            assertFalse(captions())
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun hardwarePressureSettingIsIndependentAndRestoresTheChosenValue() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").remove("useHardwarePressure").apply()
            host.reloadAppearance()
            host.menus.restorePreferences()
            layout(host, 360, 725)
            val selectedCurve = host.board.writingOptions.curve
            host.menus.settings()
            settle()
            measuredSheet().tap(host.str("settings.nav.writing"))
            val root = measuredSheet()
            val control = root.walk().filterIsInstance<android.widget.Switch>().single {
                it.text == host.str("settings.writing.hardwarePressure.title")
            }
            assertTrue(control.isChecked)
            assertTrue(control.performClick())
            assertFalse(host.board.useHardwarePressure)
            assertEquals(selectedCurve, host.board.writingOptions.curve)
            assertFalse(host.preferences.getBoolean("useHardwarePressure", true))
            control.requestRectangleOnScreen(Rect(0, 0, control.width, control.height), true)
            settle()
            screenshot(root, "phone-hardware-pressure-setting")
            dialog().dismiss()
            host.board.useHardwarePressure = true
            host.menus.restorePreferences()
            assertFalse(host.board.useHardwarePressure)
        } finally { controller.pause().stop().destroy() }
    }

    @Test
    @Config(sdk = [29, 35])
    fun settingsExposeHeldShapeGroupsAndRememberTheFiftyMillisecondStep() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            host.menus.restorePreferences()
            layout(host, 360, 725)
            host.menus.settings()
            settle()
            val query = measuredSheet().walk().filterIsInstance<android.widget.EditText>().single()
            val cube = host.str("settings.canvas.cube.title")
            query.setText(cube)
            settle()
            measuredSheet().tap(cube)
            val pane = measuredSheet()
            fun control(id: String) = pane.walk().filterIsInstance<android.widget.Switch>().single {
                it.isShown && it.text == host.str("settings.canvas.$id.title")
            }
            val axes = control("axes")
            val round = control("roundShapes")
            val polygons = control("polygons")
            assertTrue(axes.isChecked && round.isChecked && polygons.isChecked && control("inkToShape").isChecked)
            assertTrue(control("cube").performClick())
            assertFalse(host.board.inkToShape.cube)
            assertTrue(host.board.inkToShape.axes)
            assertFalse(control("autoAlign").isChecked)
            assertTrue(control("autoAlign").performClick())
            assertTrue(host.board.inkToShape.autoAlign)
            val bars = pane.walk().filterIsInstance<android.widget.SeekBar>().filter { it.isShown }.toList()
            val hold = bars.single { it.contentDescription == host.str("settings.canvas.holdDelay.title") }
            assertEquals(24, hold.max)
            assertEquals(3, hold.progress)
            val angle = bars.single { it.contentDescription == host.str("settings.canvas.alignAngle.title") }
            assertEquals(11, angle.max)
            assertEquals(4, angle.progress)
            hold.requestRectangleOnScreen(Rect(0, 0, hold.width, hold.height), true)
            settle()
            assertTrue(hold.onKeyDown(android.view.KeyEvent.KEYCODE_DPAD_RIGHT,
                android.view.KeyEvent(android.view.KeyEvent.ACTION_DOWN, android.view.KeyEvent.KEYCODE_DPAD_RIGHT)))
            settle()
            assertEquals(500, host.board.inkToShape.holdMillis)
            screenshot(measuredSheet(), "phone-shape-settings")
            measuredSheet().tap(host.str("dialogs.common.back"))
            assertEquals(cube, query.text.toString())
            dialog().dismiss()
            host.board.inkToShape = hehs.inkcanvas.qiqi.board.InkToShapeOptions()
            host.menus.restorePreferences()
            assertFalse(host.board.inkToShape.cube)
            assertTrue(host.board.inkToShape.autoAlign)
            assertEquals(500, host.board.inkToShape.holdMillis)
            layout(host, 1024, 768)
            host.menus.settings()
            settle()
            measuredSheet().tap(host.str("settings.nav.canvas"))
            val tablet = measuredSheet()
            assertEquals(1, tablet.walk().filterIsInstance<android.widget.Switch>().count { it.text == cube && !it.isChecked })
            screenshot(tablet, "tablet-shape-settings")
        } finally { controller.pause().stop().destroy() }
    }

    @Test
    @Config(sdk = [29, 35])
    fun shortLandscapeQuickToolCaptionsFitAboveThePaneEdgeAfterRotation() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 360, 725)
            host.menus.more()
            settle()
            val original = dialog()
            for ((w, h) in listOf(640 to 336, 360 to 725, 640 to 336)) {
                layout(host, w, h)
                assertSame(original, dialog())
                val root = measuredSheet()
                for (key in listOf("app.module.visualizer", "board.file.insertPdf", "app.desktopToolbar.inkWindowTitle",
                        "board.more.laser", "modules.infinite.command.pan", "board.toolbar.undo", "board.toolbar.redo")) {
                    val label = host.str(key)
                    root.assertTarget(label, host)
                    val title = root.walk().filterIsInstance<android.widget.TextView>().single { it.isShown && it.text == label }
                    val bounds = Rect()
                    assertTrue("Hidden caption $label / $w", title.getGlobalVisibleRect(bounds))
                    assertEquals("Clipped $label / $w", title.height, bounds.height())
                }
                if (w > h) screenshot(root, "phone-quick-short-fit")
            }
        } finally { controller.pause().stop().destroy() }
    }

    @Test
    @Config(sdk = [29, 35])
    fun settingsSeparateCanvasRotationFromTheSelectionAndExposeAllPivots() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 360, 725)
            host.menus.settings()
            settle()
            measuredSheet().tap(host.str("settings.nav.touch"))
            fun toggle(name: String) = measuredSheet().walk().filterIsInstance<android.widget.Switch>().single {
                it.isShown && it.text == host.str("settings.touch.$name.title")
            }
            assertFalse(toggle("twoFingerRotate").isChecked)
            assertTrue(toggle("twoFingerRotateSelection").isChecked)
            assertTrue(toggle("twoFingerRotate").performClick())
            assertTrue(toggle("twoFingerRotateSelection").isChecked)
            val name = host.str("settings.touch.transformCenter.title")
            fun pivot(key: String) = host.str("settings.touch.transformCenter.$key")
            measuredSheet().tap(name + ", " + pivot("canvas"))
            val list = measuredSheet()
            for (key in listOf("canvas", "content", "gesture")) list.assertTarget(pivot(key), host)
            screenshot(list, "phone-pinch-pivots")
            list.tap(pivot("content"))
            assertEquals(1, host.preferences.getInt("gesture.matrixTransformCenterPoint", -1))
            assertTrue(host.preferences.getBoolean("gesture.twoFingerRotate", false))
            assertTrue(toggle("twoFingerRotate").isChecked)
            val pane = measuredSheet()
            assertTrue(pane.walk().any { it.isShown && it.contentDescription == name + ", " + pivot("content") })
            screenshot(pane, "phone-pinch-settings")
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun settingsSearchNavigatesActualRowsAndRestoresTheQueryOnBack() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").remove("requireFullRegionSelection").apply()
            host.reloadAppearance()
            host.menus.restorePreferences()
            layout(host, 360, 725)
            host.menus.settings()
            settle()
            val dialog = dialog()
            val root = measuredSheet()
            fun click(key: String) = root.tap(host.str(key))
            fun search() = root.walk().filterIsInstance<android.widget.EditText>().single()
            fun shown(key: String) = root.walk().any { it.isShown && it.contentDescription == host.str(key) }
            assertTrue(SettingsPage.entries.all { shown(it.title) })
            screenshot(root, "phone-settings-categories")
            val revision = host.board.revision
            val key = "settings.canvas.fullRegion.title"
            search().setText("完全框住")
            settle()
            assertTrue(shown(key))
            assertFalse(shown("settings.nav.writing"))
            screenshot(measuredSheet(), "phone-settings-search")
            click(key)
            val field = measuredSheet().walk().filterIsInstance<android.widget.Switch>().single {
                it.isShown && it.text == host.str(key)
            }
            assertTrue(field.isChecked)
            assertNotNull((field.parent as View).background)
            assertTrue(field.performClick())
            assertFalse(host.board.requireFullRegionSelection)
            assertFalse(host.preferences.getBoolean("requireFullRegionSelection", true))
            screenshot(measuredSheet(), "phone-settings-match")
            click("dialogs.common.back")
            assertEquals("完全框住", search().text.toString())
            @Suppress("DEPRECATION")
            dialog.onBackPressed()
            settle()
            assertEquals("", search().text.toString())
            assertFalse(field.isShown)
            assertTrue(shown("settings.nav.shortcuts"))
            click("settings.nav.canvas")
            assertTrue(measuredSheet().walk().filterIsInstance<android.widget.Switch>().single {
                it.isShown && it.text == host.str(key)
            }.let { !it.isChecked })
            click("dialogs.common.back")
            layout(host, 960, 670)
            click("settings.nav.shortcuts")
            search().setText("ＣＴＲＬ＋Ｙ")
            settle()
            assertTrue(shown("board.toolbar.redo"))
            click("board.toolbar.redo")
            assertTrue(measuredSheet().walk().any { it.isShown && it.tag == "shortcuts.redo" && it.background != null })
            assertEquals(revision, host.board.revision)
            screenshot(measuredSheet(), "tablet-settings-shortcuts")
            search().setText("missing-setting-12345")
            settle()
            assertTrue(root.walk().filterIsInstance<android.widget.TextView>().any {
                it.isShown && it.text == host.str("settings.search.noResults")
            })
            assertSame(dialog, this.dialog())
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun settingsDistinguishLaunchAndInstallForTheSameTranslatedTitle() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").apply()
            host.reloadAppearance()
            layout(host, 960, 680)
            host.menus.settings()
            settle()
            val root = measuredSheet()
            val search = root.walk().filterIsInstance<android.widget.EditText>().single()
            val title = host.str("app.module.visualizer")
            assertEquals(title, host.str("modules.other.visualizer.module.name"))
            search.setText(title)
            settle()
            fun result(page: SettingsPage) = title + ", " + host.str(page.title)
            fun checkRows() {
                for (page in listOf(SettingsPage.PRESENTATION, SettingsPage.MODULES)) {
                    val hit = measuredSheet().walk().single { it.isShown && it.contentDescription == result(page) }
                    assertTrue(hit.height >= host.dp(48))
                    assertTrue(hit.walk().filterIsInstance<android.widget.TextView>().any {
                        it.isShown && it.text == host.str(page.title) && it.layout.getEllipsisCount(0) == 0
                    })
                }
            }
            checkRows()
            screenshot(measuredSheet(), "tablet-settings-presenter-search")
            root.tap(result(SettingsPage.MODULES))
            assertTrue(measuredSheet().walk().any { it.isShown && it.tag == "inkcanvas.visualizer" && it.background != null })
            root.tap(host.str("dialogs.common.back"))
            assertEquals(title, search.text.toString())
            layout(host, 320, 635)
            settle()
            checkRows()
            screenshot(measuredSheet(), "phone-settings-presenter-search")
            root.tap(result(SettingsPage.PRESENTATION))
            assertTrue(measuredSheet().walk().any { it.isShown && it.tag == "app.module.visualizer" && it.background != null })
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun settingsUseDesktopGroupsAndDriveRealSessionPreferences() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            layout(host, 1024, 725)
            assertEquals(listOf("general", "writing", "canvas", "touch", "appearance", "shortcuts", "presentation",
                "lottery", "modules", "archive", "storage", "about"), SettingsPage.entries.map { it.id })
            val rows = host.menus.settingsRows(SettingsState()) {}
            assertEquals(SettingsPage.entries.toSet(), rows.map { it.page }.toSet())
            assertEquals(rows.size, rows.map { it.id }.distinct().size)
            for (item in rows) assertNotEquals(item.title, host.str(item.title))
            host.menus.settings()
            settle()
            val root = measuredSheet()
            fun click(key: String) = root.tap(host.str(key))
            fun switch(key: String) = root.walk().filterIsInstance<android.widget.Switch>().single {
                it.isShown && it.text == host.str(key)
            }
            for (page in SettingsPage.entries) {
                click(page.title)
                assertTrue(measuredSheet().walk().any { it.isShown && it.tag == rows.first { r -> r.page == page }.id })
            }
            click("settings.nav.lottery")
            assertTrue(switch("settings.lottery.noRepeat.title").performClick())
            assertTrue(host.features.lottery.noRepeat)
            click("settings.nav.touch")
            assertTrue(switch("settings.touch.twoFingerZoom.title").performClick())
            assertFalse(host.preferences.getBoolean("gesture.twoFingerZoom", true))
            click("settings.nav.archive")
            assertTrue(switch("settings.archive.clearSaveInk.title").performClick())
            assertTrue(host.preferences.getBoolean("clearSaveInk", false))
            click("settings.nav.general")
            assertTrue(switch("settings.general.confirmExit.title").performClick())
            click("dialogs.common.back")
            host.exitWorkspace()
            settle()
            assertFalse(host.isFinishing)
            measuredSheet().tap(host.str("board.common.cancel"))
            assertFalse(host.isFinishing)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun phoneMenuKeepsTabsAndShortcutsInReachAndCanScrollInAShortWindow() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").apply()
            host.reloadAppearance()
            layout(host, 360, 330)
            host.menus.more()
            settle()
            val root = measuredSheet()
            val sheet = dialog()
            fun scroll() = root.walk().filterIsInstance<android.widget.ScrollView>().single()
            val height = root.height
            assertTrue(scroll().canScrollVertically(1))
            scroll().scrollTo(0, 10000)
            assertTrue(scroll().scrollY > 0)
            root.assertTarget(host.str("board.more.settings"), host)
            root.assertTarget(host.str("board.more.canvasAndView"), host)
            root.assertTarget(host.str("board.more.quickTools"), host)
            screenshot(root, "phone-more-scrolled")
            root.tap(host.str("board.more.subjectsAndExtensions"))
            assertEquals(height, measuredSheet().height)
            assertEquals(0, scroll().scrollY)
            root.assertTarget(host.str("app.construction.title"), host)
            layout(host, 676, 290)
            assertSame(sheet, dialog())
            measuredSheet()
            scroll().scrollTo(0, 10000)
            root.assertTarget(host.str("board.more.settings"), host)
            scroll().scrollTo(0, 0)
            root.assertTarget(host.str("board.more.quickTools"), host)
            layout(host, 360, 616)
            assertSame(sheet, dialog())
            measuredSheet()
            root.tap(host.str("board.more.quickTools"))
            val quick = measuredSheet()
            val tiles = listOf("modules.other.visualizer.toolbar.capture", "app.module.visualizer",
                "board.more.insertImage", "board.file.insertPdf", "board.file.insertVideo",
                "app.courseware.text", "modules.infinite.objects.insertFormula", "mobile.quickNote")
            val insert = tiles.take(4).map { key ->
                quick.walk().single { it.isShown && it.contentDescription == host.str(key) }
            }
            assertEquals(1, insert.map { it.top }.distinct().size)
            assertEquals(insert.map { it.left }.sorted(), insert.map { it.left })
            for (key in tiles) {
                val tile = quick.walk().single { it.isShown && it.contentDescription == host.str(key) }
                assertTrue(tile.height >= host.dp(48) && tile.width >= host.dp(48))
            }
            val formula = quick.walk().first { it.isShown && it.contentDescription == host.str("modules.infinite.objects.insertFormula") }
            assertTrue(formula.walk().filterIsInstance<TextView>().any { it.text.toString() == "\uE7F1" })
            screenshot(quick, "phone-more-360")
            root.tap(host.str("board.more.subjectsAndExtensions"))
            screenshot(measuredSheet(), "phone-more-extensions")
            dialog().dismiss()
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun layerListOpensOnTheSelectedLayerAndKeepsLayerActionsVisible() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").apply()
            host.reloadAppearance()
            layout(host, 960, 643)
            repeat(19) { host.board.addLayer() }
            host.board.selectLayer(0)
            host.menus.layers()
            settle()
            val root = measuredSheet()
            val scroll = root.walk().filterIsInstance<android.widget.ScrollView>().single()
            assertTrue(scroll.scrollY > 0)
            root.assertTarget(host.str("modules.other.inkLayers.layer.base"), host)
            root.assertTarget(host.str("app.board.newLayer"), host)
            screenshot(root, "tablet-layers-current")
            scroll.scrollTo(0, 0)
            root.assertTarget(host.str("app.board.newLayer"), host)
            root.assertTarget(host.str("modules.other.inkLayers.layer.name", 20), host)
            root.tap(host.str("modules.other.inkLayers.layer.name", 20))
            assertEquals(19, host.board.layerIndex)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun modalDimmingStaysInsideTheBoardAndClearsOnResizeAndDismissal() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            val viewport = host.board.parent as View
            layout(host, 960, 643)
            host.menus.canvas()
            settle()
            assertNull(viewport.foreground)
            layout(host, 374, 790)
            settle()
            assertNotNull(viewport.foreground)
            assertEquals(0, dialog().window!!.attributes.flags and
                android.view.WindowManager.LayoutParams.FLAG_DIM_BEHIND)
            layout(host, 960, 643)
            settle()
            assertNull(viewport.foreground)
            host.menus.pages()
            settle()
            assertNotNull(viewport.foreground)
            dialog().cancel()
            settle()
            assertNull(viewport.foreground)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun jumpErrorStaysInlineAndTheFrontReaderKeepsTheSheetScrimUntilDismissal() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        val reader = FeatureWindow(host, "Reader") {}
        try {
            layout(host, 960, 643)
            reader.document = true
            reader.show()
            reader.fit()
            settle()
            var chosen = -1
            host.pagePicker(0, 2000, thumbnail = { _, _ -> Bitmap.createBitmap(8, 10, Bitmap.Config.ARGB_8888) }) {
                chosen = it
            }
            settle()
            val sheet = dialog()
            val root = sheet.window!!.decorView
            assertNotNull(reader.panel.foreground)
            assertNull((host.board.parent as View).foreground)
            val input = root.walk().filterIsInstance<EditText>().single()
            val warning = root.walk().filterIsInstance<android.widget.TextView>().single {
                it.text.startsWith(host.str("modules.ai.archiveRender.invalidPageRange"))
            }
            assertFalse(warning.isShown)
            input.setText("2001")
            root.tap(host.str("modules.pdf.contextMenu.goToPage"))
            assertEquals(-1, chosen)
            assertTrue(sheet.isShowing && warning.isShown)
            assertNull(input.error)
            assertEquals(0, minOf(input.selectionStart, input.selectionEnd))
            assertEquals(4, maxOf(input.selectionStart, input.selectionEnd))
            screenshot(root, "tablet-page-warning")
            input.setText("2000")
            assertFalse(warning.isShown)
            input.onEditorAction(android.view.inputmethod.EditorInfo.IME_ACTION_DONE)
            settle()
            assertEquals(1999, chosen)
            assertFalse(sheet.isShowing)
            assertNull(reader.panel.foreground)
            reader.dismiss()
            settle()
            assertNull(host.ui.frontPanel)
        } finally {
            reader.dismiss()
            controller.pause().stop().destroy()
        }
    }

    @Test fun paperSamplesAndLayerCommandsStayInContextOnTabletsAndPhones() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 960, 643)
            fun root() = dialog().window!!.decorView
            fun click(key: String) = root().tap(host.str(key))
            host.menus.canvas()
            settle()
            assertEquals(8, root().walk().filterIsInstance<ImageView>().count { it.drawable != null })
            val paper = dialog()
            click("modules.infinite.command.zoomIn")
            assertSame(paper, dialog())
            assertTrue(host.board.zoom > 1f)
            click("board.more.resetCanvas")
            assertEquals(1f, host.board.zoom, .01f)
            screenshot(root(), "tablet-paper-samples")
            click("board.canvas.gridPaper")
            assertEquals(hehs.inkcanvas.qiqi.board.BoardBackground.GRID, host.board.backgroundStyle)
            host.menus.canvas()
            layout(host, 370, 790)
            settle()
            screenshot(root(), "phone-paper-samples")
            assertEquals(8, root().walk().filterIsInstance<ImageView>().count { it.isShown })
            click("dialogs.common.close")
            host.menus.layers()
            settle()
            click("app.board.newLayer")
            assertEquals(1, host.board.layerIndex)
            screenshot(root(), "phone-layers")
            click("dialogs.common.delete")
            click("board.common.cancel")
            assertEquals(2, host.board.layerCount)
            click("modules.other.inkLayers.layer.base")
            assertEquals(0, host.board.layerIndex)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun boardManagerPreviewsContentAndOffersOnlyApplicableActions() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            layout(host, 960, 643)
            fun root() = dialog().window!!.decorView
            fun images() = root().walk().filterIsInstance<ImageView>().count { it.drawable != null }
            host.menus.pages()
            await { images() == 1 }
            assertFalse(root().walk().any { it.contentDescription == host.str("board.page.deleteTitle") })
            root().tap(host.str("board.page.renameTitle"))
            val input = root().walk().filterIsInstance<EditText>().single()
            input.setText("Geometry")
            input.setSelection(4)
            layout(host, 365, 690)
            assertSame(input, root().walk().filterIsInstance<EditText>().single())
            assertEquals("Geometry", input.text.toString())
            assertEquals(4, input.selectionStart)
            root().tap(host.str("board.common.confirm"))
            host.board.addPage()
            host.menus.pages()
            await { images() == 2 }
            assertTrue(root().walk().any { it.contentDescription == host.str("board.page.deleteTitle") })
            root().tap("Geometry")
            assertEquals(0, host.board.pageIndex)
            assertEquals(2, host.board.pageCount)
        } finally { controller.pause().stop().destroy() }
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
            host.chrome.tap(host.str("board.more.file"))
            measuredSheet().tap(host.str("mobile.share"))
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

    @Test fun brushOptionsRenderAllStrokeAndNibIconsAndKeepSelectionOnTheSameSheet() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 360, 740)
            val pen = host.chrome.walk().first { it.contentDescription == host.str("board.dock.pen") && it.isShown }
            assertTrue(pen.performLongClick())
            settle()
            val palette = dialog()
            val root = measuredSheet()
            val washTool = host.str("settings.writing.section.inkWash")
            fun strokeIcons(sheet: View) = sheet.walk().filterIsInstance<InkStrokeIcon>()
                .filter { (it.parent as View).contentDescription != washTool }.toList()
            val icons = strokeIcons(root)
            assertEquals(10, icons.size)
            for (icon in icons) {
                assertTrue(icon.width > 0 && icon.height > 0)
                val image = Bitmap.createBitmap(icon.width, icon.height, Bitmap.Config.ARGB_8888)
                try {
                    icon.draw(Canvas(image))
                    assertTrue((0 until image.width).any { x -> (0 until image.height).any { y -> image.getPixel(x, y) ushr 24 > 0 } })
                } finally { image.recycle() }
            }
            root.tap(host.str("settings.inkOptions.style.calligraphy"))
            root.tap(host.str("controls.penPalette.slantedEllipse"))
            assertSame(palette, dialog())
            assertEquals(InkTaper.CALLIGRAPHY, host.board.penTaper)
            assertTrue(host.board.ellipticalNib)
            assertEquals(2, icons.count { (it.parent as View).isSelected })
            val scroll = root.walk().filterIsInstance<android.widget.ScrollView>().single()
            scroll.fullScroll(View.FOCUS_DOWN)
            settle()
            screenshot(root, "phone-ink-options-styles")
            root.tap(host.str("settings.inkOptions.style.inkWash"))
            assertEquals(InkTool.INK_WASH, host.board.tool)
            assertEquals(8, strokeIcons(measuredSheet()).size)
            screenshot(measuredSheet(), "phone-ink-options-wash")
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun tabletPinKeepsThePaletteOpenWithoutBlockingTheBoardOutsideIt() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 1024, 720)
            host.chrome.tap(host.str("board.dock.pen"))
            val palette = dialog()
            val window = palette.window!!
            val nonModal = android.view.WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL
            assertEquals(0, window.attributes.flags and nonModal)
            val pin = host.str("controls.popupHeader.pin")
            measuredSheet().tap(pin)
            assertSame(palette, dialog())
            assertEquals(nonModal, window.attributes.flags and nonModal)
            assertTrue(window.attributes.width <= host.dp(host.layout.width * 3 / 5))
            assertNull((host.chrome.parent as View).foreground)
            for ((i, action) in listOf(MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE, MotionEvent.ACTION_UP).withIndex()) {
                val event = MotionEvent.obtain(0, 16L * i, action, host.dp(130 + 20 * i).toFloat(), host.dp(260).toFloat(), 0)
                try { assertTrue(host.board.dispatchTouchEvent(event)) } finally { event.recycle() }
            }
            assertTrue(host.board.canUndo)
            assertSame(palette, dialog())
            screenshot(measuredSheet(), "tablet-pin-ink-options")
            measuredSheet().tap(host.str("controls.popupHeader.unpinTooltip"))
            assertEquals(0, window.attributes.flags and nonModal)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun shapeMenuRendersANativePreviewForEveryAvailableTool() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 390, 840)
            host.chrome.tap(host.str("board.toolbar.shape"))
            val roundedName = host.str("controls.shape.roundedRectangle")
            val library = host.str("controls.shapeMenu.chooseLibrary")
            val quick = measuredSheet()
            assertFalse(quick.walk().filterIsInstance<TextView>().any { it.isShown && it.text.toString() == roundedName })
            assertFalse(quick.walk().any { it is android.widget.SeekBar })
            assertTrue(quick.height < host.dp(280))
            screenshot(quick, "phone-shape-presets")
            quick.tap(library)
            val categories = listOf("controls.shapeMenu.category.linesAndCoordinates", "controls.shapeMenu.category.plane",
                "controls.shapeMenu.category.curves", "controls.shapeMenu.category.solids", "controls.shapeMenu.extensions")
            val icons = categories.flatMap { key ->
                measuredSheet().tap(host.str(key))
                measuredSheet().walk().filterIsInstance<BoardShapePreview>().toList()
            }
            assertEquals(InkTool.entries.count { it.isShape }, icons.size)
            assertEquals(66, icons.size)
            measuredSheet().tap(host.str("controls.shapeMenu.extensions"))
            val panel = measuredSheet()
            assertTrue(panel.walk().filterIsInstance<TextView>().any { it.text.toString() == roundedName })
            for (icon in icons) {
                val pixels = Bitmap.createBitmap(icon.width, icon.height, Bitmap.Config.ARGB_8888)
                try {
                    icon.draw(Canvas(pixels))
                    assertTrue("Empty icon for ${(icon.parent as View).contentDescription}",
                        (0 until pixels.width).any { x -> (0 until pixels.height).any { y -> pixels.getPixel(x, y) ushr 24 > 0 } })
                } finally { pixels.recycle() }
            }
            screenshot(panel, "phone-shape-library")
            panel.tap(roundedName)
            assertEquals(InkTool.ROUNDED_RECTANGLE, host.board.tool)
            assertFalse(host.board.repeatShape)
            layout(host, 1024, 720)
            host.chrome.tap(host.str("board.toolbar.shape"))
            val tabletQuick = measuredSheet()
            assertTrue(tabletQuick.walk().first { it.contentDescription == roundedName }.isSelected)
            screenshot(tabletQuick, "tablet-shape-presets")
            tabletQuick.tap(library)
            val extras = measuredSheet()
            assertTrue(extras.walk().filterIsInstance<TextView>().any { it.text.toString() == roundedName })
            assertTrue(extras.walk().first { it.contentDescription == roundedName }.isSelected)
            extras.tap(host.str("controls.shapeMenu.category.solids"))
            val tablet = measuredSheet()
            screenshot(tablet, "tablet-shape-library")
            val cube = host.str("controls.shape.cube")
            val cubeButton = tablet.walk().first { it.contentDescription == cube }
            assertTrue(cubeButton.tooltipText.toString().contains(host.str("controls.shapeMenu.hintCube")))
            assertTrue(cubeButton.performLongClick())
            assertEquals(InkTool.CUBE, host.board.tool)
            assertTrue(host.board.repeatShape)
            settle()
            val toolbarShape = host.chrome.walk().first { it.contentDescription == host.str("board.toolbar.shape") }
            assertTrue(toolbarShape.walk().any { it is BoardShapePreview })
            assertTrue(toolbarShape.tooltipText.toString().contains(host.str("controls.a11y.continuousDraw")))
            screenshot(host.chrome.parent as View, "tablet-shape-toolbar")
            host.chrome.tap(host.str("board.toolbar.shape"))
            val pinned = measuredSheet()
            assertTrue(pinned.walk().first { it.contentDescription == host.str("controls.a11y.continuousDraw") }.isSelected)
            screenshot(pinned, "tablet-shape-continuous")
            pinned.tap(library)
            val beforeWidth = host.board.penWidth
            val slider = measuredSheet().walk().filterIsInstance<android.widget.SeekBar>().single()
            val time = android.os.SystemClock.uptimeMillis()
            for (action in listOf(MotionEvent.ACTION_DOWN, MotionEvent.ACTION_UP)) {
                val event = MotionEvent.obtain(time, time + action, action, slider.width * .75f, slider.height / 2f, 0)
                try { slider.onTouchEvent(event) } finally { event.recycle() }
            }
            assertTrue(host.board.penWidth > beforeWidth)
            measuredSheet().tap("#D13438")
            assertEquals(0xffd13438.toInt(), host.board.inkColor)
            assertEquals(InkTool.CUBE, host.board.tool)
            assertTrue(host.board.repeatShape)
            val toggle = measuredSheet().walk().filterIsInstance<android.widget.Switch>().single()
            assertTrue(toggle.isChecked)
            toggle.performClick()
            assertFalse(host.board.repeatShape)
            measuredSheet().tap(host.str("dialogs.common.back"))
            assertTrue(measuredSheet().walk().any { it.contentDescription == library })
            host.back()
            settle()
            host.back()
            assertEquals(InkTool.PEN, host.board.tool)
            assertFalse(host.isFinishing)
            layout(host, 390, 840)
            host.menus.shapes()
            measuredSheet().tap(host.str("controls.shapeMenu.extensions"))
            measuredSheet().tap(host.str("controls.shapeMenu.polygons"))
            val polygonOptions = measuredSheet()
            assertEquals(14, polygonOptions.walk().filterIsInstance<BoardShapePreview>().count())
            screenshot(polygonOptions, "phone-polygon-options")
            polygonOptions.tap(host.str("controls.shapeMenu.verticesFormat", 16))
            assertEquals(InkTool.POLYGON, host.board.tool)
            assertEquals(16, host.board.polygonSides)
            assertFalse(host.board.repeatShape)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun compactToolbarRetapsSelectedToolsAndKeepsOverflowActionsReachable() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 320, 620)
            val chrome = host.chrome
            fun tap(key: String) = chrome.tap(host.str(key))
            fun selected(key: String) = chrome.walk().first { it.contentDescription == host.str(key) }.isSelected
            fun backFromSheet() {
                @Suppress("DEPRECATION")
                dialog().onBackPressed()
                settle()
            }
            tap("board.dock.pen")
            assertTrue(selected("board.dock.pen"))
            assertTrue(measuredSheet().walk().any { it.contentDescription == host.str("controls.boardPenPalette.inkOptionsTitle") })
            backFromSheet()
            tap("controls.boardPenPalette.highlighter")
            assertEquals(InkTool.HIGHLIGHTER, host.board.tool)
            assertTrue(selected("controls.boardPenPalette.highlighter"))
            tap("controls.boardPenPalette.highlighter")
            assertTrue(measuredSheet().walk().any { it.contentDescription == host.str("controls.boardPenPalette.highlighterWidth") })
            backFromSheet()
            tap("board.toolbar.eraser")
            assertTrue(selected("board.toolbar.eraser"))
            tap("board.toolbar.eraser")
            measuredSheet().tap(host.str("controls.eraserPalette.area"))
            assertEquals(InkTool.ERASER, host.board.tool)
            assertFalse(host.board.eraseWholeStroke)
            tap("board.toolbar.shape")
            measuredSheet().tap(host.str("controls.shape.roundedRectangle"))
            assertTrue(selected("board.toolbar.shape"))
            tap("board.toolbar.shape")
            assertTrue(measuredSheet().walk().first { it.contentDescription == host.str("controls.shape.roundedRectangle") }.isSelected)
            backFromSheet()
            tap("board.dock.pen")
            assertEquals(InkTool.PEN, host.board.tool)
            tap("board.toolbar.shape")
            assertEquals(InkTool.PEN, host.board.tool)
            measuredSheet().tap(host.str("controls.shape.roundedRectangle"))
            assertEquals(InkTool.ROUNDED_RECTANGLE, host.board.tool)
            tap("board.toolbar.shape")
            assertTrue(dialog().isShowing)
            backFromSheet()
            tap("board.toolbar.more")
            val more = measuredSheet()
            assertTrue(more.walk().any { it.isShown && it.contentDescription == host.str("board.more.insertImage") })
            assertTrue(more.walk().any { it.isShown && it.contentDescription == host.str("board.more.settings") })
            screenshot(more, "phone-toolbar-quick-tools")
            backFromSheet()
            assertFalse(host.isFinishing)
            assertFalse(host.hasUnsavedBoard)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun tabletWritingLayoutCanBeChangedFromSettingsAndSurvivesCompactWindows() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 1024, 720)
            assertEquals(TabletWritingLayout.FLOATING, host.chrome.tabletWritingLayout)
            host.chrome.tap(host.str("board.more.settings"))
            measuredSheet().tap(host.str("settings.nav.appearance"))
            measuredSheet().tap(host.str("settings.appearance.toolbar.layout"))
            measuredSheet().tap(host.str(TabletWritingLayout.TOP.label))
            dialog().dismiss()
            settle()
            assertEquals(TabletWritingLayout.TOP.name, host.preferences.getString("tabletWritingLayout", ""))
            host.board.addPage()
            assertEquals(2, host.board.pageCount)
            host.board.goToPage(0)
            settle()
            for (width in listOf(650, 900, 1024)) {
                layout(host, width, 620)
                val chrome = host.chrome
                chrome.assertTarget(host.str("board.dock.pen"), host)
                chrome.assertTarget(host.str("board.toolbar.shape"), host)
                chrome.assertTarget(host.str("board.toolbar.nextPage"), host)
                chrome.assertTarget(host.str("board.toolbar.more"), host)
                if (width == 650) {
                    chrome.tap(host.str("board.toolbar.nextPage"))
                    assertEquals(1, host.board.pageIndex)
                    chrome.tap(host.str("board.toolbar.previousPage"))
                    assertEquals(0, host.board.pageIndex)
                }
                val pen = chrome.walk().first { it.contentDescription == host.str("board.dock.pen") }
                val position = Rect(0, 0, pen.width, pen.height)
                chrome.offsetDescendantRectToMyCoords(pen, position)
                assertTrue(position.top < host.dp(64))
            }
            host.chrome.assertTarget(host.str("board.toolbar.clear"), host)
            host.chrome.assertTarget(host.str("app.shell.fingerMode"), host)
            screenshot(host.chrome.parent as View, "tablet-top-writing")
            host.chrome.tap(host.str("app.shell.fingerMode"))
            measuredSheet().tap(host.str("board.more.oneFingerPan"))
            assertFalse(host.board.fingerDraw)
            host.chrome.tap(host.str("app.shell.fingerMode"))
            measuredSheet().tap(host.str("controls.boardPenPalette.writingInk"))
            assertTrue(host.board.fingerDraw)
            host.chrome.tap(host.str("board.toolbar.more"))
            val gravity = dialog().window!!.attributes.gravity
            assertEquals(android.view.Gravity.TOP, gravity and android.view.Gravity.VERTICAL_GRAVITY_MASK)
            val more = measuredSheet()
            for (key in listOf("board.toolbar.clear", "app.shell.fingerMode", "board.more.settings"))
                assertTrue(more.walk().any { it.contentDescription == host.str(key) })
            screenshot(more, "tablet-top-writing-more")
            dialog().dismiss()
            settle()
            host.board.toggleSideBoard()
            settle()
            host.chrome.tap(host.str("dialogs.common.back"))
            assertFalse(host.board.isSideBoard)
            host.chrome.tap(host.str("board.dock.pen"))
            assertTrue(measuredSheet().walk().any { it is InkSamplePreview })
            dialog().dismiss()
            settle()
            layout(host, 390, 840)
            assertEquals(TabletWritingLayout.TOP, host.chrome.tabletWritingLayout)
            host.chrome.tabletWritingLayout = TabletWritingLayout.FOCUS
            settle()
            layout(host, 950, 700)
            assertEquals(TabletWritingLayout.FOCUS.name, host.preferences.getString("tabletWritingLayout", ""))
            assertFalse(host.chrome.walk().any { it.contentDescription == host.str("board.toolbar.shape") })
            host.chrome.assertTarget(host.str("board.toolbar.more"), host)
            screenshot(host.chrome.parent as View, "tablet-focus-writing")
            host.onKeyDown(android.view.KeyEvent.KEYCODE_ESCAPE,
                android.view.KeyEvent(android.view.KeyEvent.ACTION_DOWN, android.view.KeyEvent.KEYCODE_ESCAPE))
            settle()
            host.chrome.assertTarget(host.str("board.toolbar.shape"), host)
            assertEquals(TabletWritingLayout.FOCUS, host.chrome.tabletWritingLayout)
            assertFalse(host.isFinishing)
        } finally { controller.pause().stop().destroy() }
    }

    @Suppress("DEPRECATION")
    @Test fun visualizerBackRestoresItsSourceAndSuccessfulSharingDoesNotReopenMenus() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").apply()
            host.reloadAppearance()
            layout(host, 360, 760)
            val shadow = shadowOf(host)
            val original = host.board.revision
            fun tap(key: String) = measuredSheet().tap(host.str(key))
            fun back() { dialog().onBackPressed(); settle() }
            fun active(key: String) = measuredSheet().walk().any {
                it.isShown && it.isSelected && it.contentDescription == host.str(key)
            }
            host.menus.more(false)
            settle()
            tap("app.module.visualizer")
            measuredSheet().assertTarget(host.str("dialogs.common.back"), host)
            back()
            assertTrue(active("board.more.quickTools"))
            tap("board.more.subjectsAndExtensions")
            assertTrue(active("board.more.subjectsAndExtensions"))
            assertFalse(measuredSheet().walk().any {
                it.isShown && it.contentDescription == host.str("app.module.visualizer")
            })
            tap("settings.nav.modules")
            tap("app.module.visualizer")
            tap("app.extensions.mobileInstallBundled")
            await { host.hasLivePresentation() }
            tap("dialogs.common.open")
            val opened = requireNotNull(shadow.nextStartedActivityForResult)
            shadow.receiveResult(opened.intent, Activity.RESULT_CANCELED, null)
            settle()
            measuredSheet().assertTarget(host.str("dialogs.common.open"), host)
            back()
            back()
            assertTrue(active("board.more.subjectsAndExtensions"))
            tap("board.more.quickTools")
            tap("app.module.visualizer")
            val direct = requireNotNull(shadow.nextStartedActivityForResult)
            shadow.receiveResult(direct.intent, Activity.RESULT_CANCELED, null)
            settle()
            assertTrue(active("board.more.quickTools"))
            tap("dialogs.common.back")
            var shared = false
            host.openVisualizer({ file -> assertNull(file); shared = true }, { fail("Sharing restored a menu") })
            shadow.receiveResult(requireNotNull(shadow.nextStartedActivityForResult).intent,
                hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract.REQUEST_SHARE, null)
            settle()
            assertTrue(shared)
            assertFalse(ShadowDialog.getLatestDialog().isShowing)
            assertNull(shadow.lastRequestedPermission)
            assertEquals(original, host.board.revision)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun visualizerCanBeInstalledDisabledAndRemovedWithoutStartingTheCamera() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 360, 760)
            val activity = shadowOf(host)
            val original = host.board.revision
            host.features.showVisualizer()
            settle()
            screenshot(measuredSheet(), "phone-presenter-install")
            measuredSheet().tap(host.str("app.extensions.mobileInstallBundled"))
            await { host.hasLivePresentation() }
            screenshot(measuredSheet(), "phone-presenter-installed")
            assertNull(activity.lastRequestedPermission)
            assertNull(activity.nextStartedActivityForResult)
            val toggle = measuredSheet().walk().filterIsInstance<android.widget.Switch>().single()
            assertTrue(toggle.isChecked)
            toggle.performClick()
            settle()
            assertFalse(host.hasLivePresentation())
            assertFalse(measuredSheet().walk().first { it.contentDescription == host.str("dialogs.common.open") }.isEnabled)
            measuredSheet().walk().filterIsInstance<android.widget.Switch>().single().performClick()
            settle()
            assertTrue(host.hasLivePresentation())
            host.menus.pluginDirectory()
            settle()
            screenshot(measuredSheet(), "phone-plugin-directory")
            measuredSheet().tap(host.str("app.module.visualizer"))
            measuredSheet().tap(host.str("app.extensions.mobileRemovePackage"))
            measuredSheet().tap(host.str("board.common.cancel"))
            assertTrue(host.hasLivePresentation())
            measuredSheet().tap(host.str("app.extensions.mobileRemovePackage"))
            measuredSheet().tap(host.str("app.extensions.mobileRemovePackage"))
            assertFalse(host.hasLivePresentation())
            assertTrue(host.hasLiveScan())
            assertNull(activity.lastRequestedPermission)
            assertNull(activity.nextStartedActivityForResult)
            assertEquals(original, host.board.revision)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun visualizerSearchFindsTheActualModuleAndBackReturnsToTheSameCategory() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").commit()
            host.reloadAppearance()
            layout(host, 1024, 768)
            host.menus.settings()
            settle()
            val search = measuredSheet().walk().filterIsInstance<EditText>().first()
            search.setText("视频展台")
            settle()
            val title = host.str("app.module.visualizer")
            val installResult = title + ", " + host.str("settings.nav.modules")
            measuredSheet().tap(installResult)
            settle()
            val modules = measuredSheet()
            assertTrue(modules.walk().any { it.tag == "inkcanvas.visualizer" && it.isShown })
            screenshot(modules, "tablet-plugin-settings")
            modules.tap(title)
            measuredSheet().tap(host.str("dialogs.common.back"))
            assertTrue(measuredSheet().walk().any { it.tag == "inkcanvas.visualizer" && it.isShown })
            assertNull(shadowOf(host).lastRequestedPermission)
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun pairingCameraReceivesOnlyATemporaryInMemoryThumbnail() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            val shadow = shadowOf(host)
            val results = mutableListOf<Bitmap?>()
            shadowOf(host.application).grantPermissions(android.Manifest.permission.CAMERA)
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
        override val supportsText: Boolean, override val recoverySource: PageInkSource? = null,
        override val canAnnotate: Boolean = true
    ) : PdfBook {
        val lesson = lessonBoard()
        lateinit var layoutChanged: () -> Unit
        override val originalUri = Uri.parse("content://lesson.docs/document/unit%3Alesson.pdf")
        override var copyFactory: ((PageInkSnapshot, PdfArrangement?) -> PdfCopy)? = null
        override val count = 2
        override val hasLegacy = false
        override val supportsPageImport get() = canAnnotate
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
                       readOnly: Boolean = false,
                       check: (MainActivity, FeatureWindow, LessonPdf) -> Unit) {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        val book = LessonPdf(searchable, fixture?.pdf(), canAnnotate = !readOnly)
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

    @Test fun tabletReaderUsesTheWindowAndKeepsInkChoicesBesideThePage() = reader(960 to 643, false) { host, window, _ ->
        val panel = window.panel
        assertEquals(host.dp(host.layout.width), window.window!!.attributes.width)
        assertEquals(0f, window.window!!.attributes.dimAmount, 0f)
        val margins = panel.walk().filterIsInstance<PagePreview>().single().layoutParams as ViewGroup.MarginLayoutParams
        assertEquals(host.dp(9), margins.topMargin)
        assertEquals(margins.topMargin, margins.bottomMargin)
        assertTrue(panel.walk().filterIsInstance<android.widget.TextView>().any { it.isShown && it.text == "PDF" })
        panel.tap(host.ui.annotationLabel(false))
        panel.tap("#0067C0")
        assertTrue(panel.walk().any { it.contentDescription == "#0067C0" && it.isSelected })
        assertTrue(panel.walk().any { it.contentDescription == host.ui.annotationLabel(true) && it.isShown })
        panel.tap(host.ui.annotationLabel(true))
        assertFalse(panel.walk().any { it.contentDescription == "#0067C0" && it.isShown })
    }

    @Test fun tabletAnnotationTargetsStayPutAcrossPenEraserAndCustomColor() {
        val custom = 0xff934011.toInt()
        reader(960 to 640, false) { host, window, _ ->
            val panel = window.panel
            fun position(key: String): Int {
                val v = panel.walk().first { it.isShown && it.contentDescription == host.str(key) }
                return IntArray(2).also { v.getLocationInWindow(it) }[0]
            }
            fun positions(): List<Int> {
                window.measurePanel()
                return listOf("board.dock.pen", "controls.boardPenPalette.highlighter", "board.toolbar.eraser",
                    "board.toolbar.undo", "board.toolbar.redo", "board.more.oneFingerPan").map(::position)
            }
            panel.tap(host.ui.annotationLabel(false))
            val baseline = positions()
            assertEquals(6, baseline.distinct().size)
            panel.tap(host.str("board.toolbar.eraser"))
            assertEquals(baseline, positions())
            panel.tap(host.str("controls.eraserPalette.area"))
            assertFalse(PageInkTools(host).wholeStroke)
            assertEquals(baseline, positions())
            screenshot(panel, "tablet-eraser-modes")
            panel.tap(host.str("controls.eraserPalette.wholeStroke"))
            assertTrue(PageInkTools(host).wholeStroke)
            panel.tap(host.str("controls.boardPenPalette.highlighter"))
            assertEquals(baseline, positions())
            PageInkTools(host).apply { penColor = custom; save() }
        }
        reader(960 to 640, false) { host, window, _ ->
            val panel = window.panel
            panel.tap(host.ui.annotationLabel(false))
            window.measurePanel()
            assertTrue(panel.walk().any { it.isShown && it.contentDescription == "#934011" && it.isSelected })
            assertEquals(4, panel.walk().count { it.isShown && it.contentDescription?.startsWith("#") == true })
        }
    }

    @Test fun toolbarLabelsFollowThePreferenceAcrossPdfDocumentsAndTheBoard() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = controller.get()
        try {
            host.preferences.edit().putString("locale", "zh-Hans").remove("toolLabels").commit()
            host.reloadAppearance()
            layout(host, 960, 640)
            val pen = host.str("board.dock.pen")
            fun View.captions(label: String) = walk().filterIsInstance<TextView>().any { it.isShown && it.text == label }
            assertFalse(host.chrome.captions(pen))
            assertFalse(host.preferences.contains("toolLabels"))
            for ((index, labels) in listOf(false, true, true).withIndex()) {
                if (index == 1) host.chrome.showToolLabels = true
                val book = LessonPdf(false)
                val reader = PdfReader(host, "Toolbar fixture ${index + 1}.pdf", book) {}
                try {
                    reader.show()
                    val window = dialog() as FeatureWindow
                    val panel = window.panel
                    await { panel.walk().filterIsInstance<PagePreview>().any { it.isEnabled } }
                    window.measurePanel()
                    val fit = host.str("modules.pdf.toolbar.fitPage")
                    val target = panel.walk().first { it.isShown && it.isClickable && it.contentDescription == fit }
                    assertTrue(target.width >= host.dp(48) && target.height >= host.dp(48))
                    assertEquals(fit, target.tooltipText)
                    assertEquals(labels, target.captions(fit))
                    panel.tap(host.ui.annotationLabel(false))
                    window.measurePanel()
                    val tool = panel.walk().first { it.isShown && it.isClickable && it.contentDescription == pen }
                    assertTrue(tool.height >= host.dp(48) && tool.width >= host.dp(48))
                    assertEquals(labels, tool.captions(pen))
                    panel.tap(host.ui.annotationLabel(true))
                } finally {
                    reader.close()
                    await { book.released }
                }
                assertEquals(labels, host.chrome.captions(pen))
            }
            assertTrue(host.preferences.getBoolean("toolLabels", false))
        } finally { controller.pause().stop().destroy() }
    }

    @Test fun readOnlyPdfOffersPageNavigationAndBlocksAnnotationAndOutput() =
        reader(390 to 840, false, readOnly = true) { host, window, _ ->
            val panel = window.panel
            val preview = panel.walk().filterIsInstance<PagePreview>().single()
            val ink = checkNotNull(preview.ink)
            assertTrue(panel.walk().any { it.isShown && it.tooltipText == host.str("modules.pdf.file.viewOnly") })
            for (key in listOf("app.webAnnotation.annotate", "modules.pdf.toolbar.importToBoard", "controls.pdfOrganizer.saveCopy"))
                assertFalse(panel.walk().any { it.isShown && it.isEnabled && it.contentDescription == host.str(key) })
            panel.tap(host.str("board.pageNavigator.overview"))
            val overview = measuredSheet()
            assertFalse(overview.walk().any { it.contentDescription == host.str("modules.pdf.organizer.title") })
            overview.tap(host.str("mobile.page", 2))
            await { preview.isEnabled && preview.contentDescription == host.str("modules.pdf.module.pageTitle", "三角函数.pdf", 2) }
            assertFalse(ink.active)
            assertFalse(ink.dirty)
            screenshot(panel, "pdf-phone-read-only")
        }

    @Test fun pdfReaderBrushStyleAndNibStayIndependentOfTheWhiteboard() = reader(960 to 640, false) { host, window, _ ->
        val panel = window.panel
        assertEquals(InkTaper.TAIL, host.board.penTaper)
        assertFalse(host.board.ellipticalNib)
        panel.tap(host.ui.annotationLabel(false))
        panel.tap(host.str("board.dock.pen"))
        val palette = measuredSheet()
        assertEquals(10, palette.walk().filterIsInstance<InkStrokeIcon>().count())
        assertEquals(1, palette.walk().filterIsInstance<InkSamplePreview>().count())
        palette.tap(host.str("settings.inkOptions.style.calligraphy"))
        palette.tap(host.str("controls.penPalette.slantedEllipse"))
        screenshot(measuredSheet(), "tablet-reader-ink-options")
        dialog().dismiss()
        settle()
        assertEquals(InkTaper.CALLIGRAPHY, PageInkTools(host).penTaper)
        assertEquals(true, PageInkTools(host).ellipticalNib)
        assertEquals(InkTaper.TAIL, host.board.penTaper)
        assertFalse(host.board.ellipticalNib)
        window.measurePanel()
        val preview = panel.walk().filterIsInstance<PagePreview>().single()
        for ((i, action) in listOf(MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE, MotionEvent.ACTION_UP).withIndex()) {
            val event = MotionEvent.obtain(0, 16L * i, action, preview.width * (.4f + i * .08f), preview.height * .5f, 0)
            try { assertTrue(preview.dispatchTouchEvent(event)) } finally { event.recycle() }
        }
        val stroke = checkNotNull(preview.ink).snapshot().strokes(0, INK_PAGE_WIDTH).single()
        assertEquals(InkTaper.CALLIGRAPHY, stroke.style.taper)
        assertTrue(stroke.style.elliptical)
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

    @Test fun pagePickerResizesWhenTheLastGroupHasOnlyOneRow() = reader(960 to 640, false) { host, _, book ->
        host.pagePicker(13, 14, thumbnail = { page, edge -> book.render(page % 2, edge) }, choose = {})
        fun tiles() = measuredSheet().walk().filterIsInstance<ImageView>().count { it.isShown }
        assertEquals(2, tiles())
        val short = dialog().window!!.attributes.height
        await { dialog().window!!.decorView.walk().filterIsInstance<ImageView>().count { it.isShown && it.drawable != null } == 2 }
        screenshot(measuredSheet(), "pdf-pages-last-group")
        measuredSheet().tap(host.str("app.office.previousGroup"))
        assertEquals(6, tiles())
        assertTrue(dialog().window!!.attributes.height > short)
        measuredSheet().tap(host.str("app.office.nextGroup"))
        assertEquals(short, dialog().window!!.attributes.height)
        assertEquals(2, tiles())
    }

    @Test fun phonePdfPageManagementBackReturnsToTheThumbnailOverview() =
        reader(390 to 840, false) { host, reader, _ ->
            reader.panel.tap(host.str("board.pageNavigator.overview"))
            val first = dialog()
            val overview = measuredSheet()
            await { overview.walk().filterIsInstance<ImageView>().count { it.drawable != null } == 2 }
            screenshot(overview, "pdf-phone-page-menu")
            overview.tap(host.str("modules.pdf.organizer.title"))
            val organizer = dialog() as FeatureWindow
            organizer.awaitTiles()
            organizer.cancel()
            settle()
            val thumbnails = dialog()
            assertNotSame(first, thumbnails)
            assertTrue(reader.isShowing)
            thumbnails.cancel()
            settle()
            assertTrue(reader.isShowing)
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
                for (id in listOf("dialogs.common.back", "modules.pdf.toolbar.nextPage", "app.webAnnotation.annotate",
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
                for (id in listOf("dialogs.common.back", "modules.pdf.toolbar.previousPage",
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
                root.tap(host.str("dialogs.common.back"))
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
            assertTrue(dialog.isShowing && !ink.active && ink.dirty)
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

    @Test fun continuousReaderPrefetchesAndKeepsTheAdjacentPageWhileScrolling() =
        reader(390 to 840, false) { host, window, _ ->
            val ink = checkNotNull(window.panel.walk().filterIsInstance<PagePreview>().single().ink)
            val pending = mutableListOf<Pair<Int, (Bitmap?) -> Unit>>()
            val pageChanges = mutableListOf<Int>()
            val binding = PdfContinuousView.Binding(host.ui, ink, { pageChanges += it }) { page, _, done -> pending += page to done }
            val view = PdfContinuousView(host)
            val layout = PdfReadingLayout(FloatArray(8) { 1300f }, false, false, 36f)
            fun finish(index: Int): Bitmap {
                assertEquals(index, pending.single().first)
                return Bitmap.createBitmap(60, 78, Bitmap.Config.ARGB_8888).also { pending.removeAt(0).second(it) }
            }
            try {
                view.layout(0, 0, 360, 360)
                view.bind(binding, layout, 1, null)
                val initial = finish(1)
                val prefetched = finish(2)
                finish(0)
                assertFalse(view.rendered(2))
                assertTrue(view.performAccessibilityAction(android.view.accessibility.AccessibilityNodeInfo.ACTION_SCROLL_FORWARD, null))
                assertEquals(2, pageChanges.last())
                assertTrue(view.rendered(2))
                assertFalse(initial.isRecycled)
                assertFalse(prefetched.isRecycled)
                view.jump(7)
                assertTrue(initial.isRecycled)
                assertTrue(prefetched.isRecycled)
                view.scroll(0f, 10_000f)
                assertFalse(view.canScrollVertically(1))
                assertTrue(view.canScrollVertically(-1))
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
            assertTrue(window.isShowing && !ink.active && ink.dirty)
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
        val organizer = host.str("modules.pdf.organizer.title")
        if (reader.panel.walk().any { it.isShown && it.contentDescription == organizer }) reader.panel.tap(organizer)
        else {
            reader.panel.tap(host.str("board.more.title"))
            dialog().window!!.decorView.tap(organizer)
        }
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
            assertTrue(reader.isShowing && !ink.active && ink.dirty)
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
            if (ink.active) panel.tap(host.str("dialogs.common.back"))
            panel.tap(host.str("dialogs.common.back"))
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
            shadowOf(host.application).denyPermissions(android.Manifest.permission.CAMERA)
            host.capture()
            val permission = requireNotNull(shadow.lastRequestedPermission)
            assertEquals("android.content.pm.action.REQUEST_PERMISSIONS", shadow.nextStartedActivityForResult.intent.action)
            assertNull(shadow.nextStartedActivityForResult)
            shadowOf(host.application).grantPermissions(android.Manifest.permission.CAMERA)
            host.onRequestPermissionsResult(permission.requestCode, permission.requestedPermissions,
                intArrayOf(android.content.pm.PackageManager.PERMISSION_GRANTED))
            val camera = shadow.nextStartedActivityForResult.intent
            assertEquals(android.provider.MediaStore.ACTION_IMAGE_CAPTURE, camera.action)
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
                val text = (ui.icon(symbol, 21f, ui.text) as TextView).text.toString()
                assertEquals("Missing $symbol for filled=$filled", 1, text.codePointCount(0, text.length))
            }
            for ((name, code) in mapOf("Pen" to 0xF3DD, "Select" to 0xF6A1, "SelectWpf" to 0xF6A1,
                "SelectAll" to 0xF6A1, "LRSwitch" to 0xF18E, "Tools" to 0xF467, "Formula" to 0xE7F1,
                "Emoji" to 0xF3E0, "EmojiDrag" to 0xF3C1, "PositionToFront" to 0xE9C1,
                "PositionForward" to 0xE9BD, "PositionBackward" to 0xE9BB, "PositionToBack" to 0xE9BF,
                "Color" to 0xF2F6, "Rotate" to 0xF13E, "MapLayers" to 0xF7BE)) {
                val glyph = ui.icon(name, 21f, ui.text) as TextView
                assertEquals("Wrong $name for filled=$filled", String(Character.toChars(code)), glyph.text.toString())
                assertTrue(name, glyph.paint.hasGlyph(glyph.text.toString()))
            }
            assertEquals("", (ui.icon("unknown-tool-name", 21f, ui.text) as TextView).text.toString())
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
            catalog.tap(host.str("modules.library.layout.clearFilters"))
            assertTrue(search.text.isEmpty())
            assertTrue(catalog.walk().any { it.contentDescription == name })
            search.setText("周期")
            settle()
            screenshot(catalog, "phone-library")
            catalog.tap(name)
            val open = host.str("modules.library.window.openAction")
            val preview = ready(open)
            screenshot(preview, "phone-library-preview")
            assertTrue(preview.walk().filterIsInstance<ImageView>().any { it.drawable != null })
            fun nextPage(view: View) {
                view.tap(host.str("modules.library.inspector.nextPage"))
                await { view.walk().filterIsInstance<android.widget.TextView>().any {
                    it.text.toString().contains(host.str("mobile.page", 2))
                } }
                assertTrue(dialog().window!!.decorView === view)
                assertFalse(view.walk().first {
                    it.contentDescription == host.str("modules.library.inspector.nextPage")
                }.isEnabled)
            }
            nextPage(preview)
            preview.tap(host.str("dialogs.common.back"))
            val results = ready(name)
            assertEquals("周期", results.walk().filterIsInstance<EditText>().single().text.toString())
            layout(host, 960, 643)
            results.tap(name)
            val second = ready(open)
            nextPage(second)
            screenshot(second, "tablet-library-preview")
            host.board.newDocument()
            second.tap(open)
            assertEquals(2, host.board.pageCount)
            assertEquals(1, host.board.pageIndex)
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
            host.onKeyDown(android.view.KeyEvent.KEYCODE_ESCAPE,
                android.view.KeyEvent(android.view.KeyEvent.ACTION_DOWN, android.view.KeyEvent.KEYCODE_ESCAPE))
            assertEquals(View.GONE, nav.visibility)
            assertFalse(host.isFinishing)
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
            shadowOf(host.application).grantPermissions(android.Manifest.permission.CAMERA)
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
