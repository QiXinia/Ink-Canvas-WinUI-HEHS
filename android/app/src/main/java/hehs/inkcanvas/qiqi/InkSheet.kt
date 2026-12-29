package hehs.inkcanvas.qiqi

import android.app.Dialog
import android.graphics.Color
import android.graphics.drawable.ColorDrawable
import android.os.Build
import android.text.Editable
import android.text.InputType
import android.text.TextUtils
import android.text.TextWatcher
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.Window
import android.view.WindowInsets
import android.view.WindowManager
import android.window.OnBackInvokedCallback
import android.window.OnBackInvokedDispatcher
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.TextView
import hehs.inkcanvas.qiqi.board.InkTaper

internal data class InkChoice(
    val title: String,
    val glyph: String = "",
    val selected: Boolean = false,
    val enabled: Boolean = true,
    val color: Int? = null,
    val click: () -> Unit,
)

internal enum class SheetAnchor { CENTER, FILE, TOOLS, TOP_TOOLS, SETTINGS }

/** A bottom sheet on a narrow phone and an anchored palette on a desktop-sized window. */
internal class InkSheet(
    private val ui: InkUi,
    title: String,
    private val layout: BoardLayout,
    boardViewport: View? = null,
) {
    private val context = ui.context
    private var navigateUp: (() -> Unit)? = null
    var onNavigateUp: (() -> Boolean)? = null
    var onFind: (() -> Unit)? = null
    private val scrim = ColorDrawable(Color.TRANSPARENT)
    private val surface = ui.frontPanel ?: boardViewport

    private fun clearScrim() {
        surface?.let { if (it.foreground === scrim) it.foreground = null }
    }

    private val dialog = object : Dialog(context) {
        private var unregisterBack: (() -> Unit)? = null

        override fun onStart() {
            super.onStart()
            if (Build.VERSION.SDK_INT >= 33 && navigateUp != null) {
                val dispatcher = onBackInvokedDispatcher
                val callback = OnBackInvokedCallback { navigateUp?.invoke() }
                dispatcher.registerOnBackInvokedCallback(OnBackInvokedDispatcher.PRIORITY_DEFAULT, callback)
                unregisterBack = { dispatcher.unregisterOnBackInvokedCallback(callback) }
            }
        }

        override fun onStop() {
            unregisterBack?.invoke()
            unregisterBack = null
            clearScrim()
            super.onStop()
        }

        @Suppress("DEPRECATION", "OVERRIDE_DEPRECATION")
        override fun onBackPressed() {
            val parent = navigateUp
            if (parent != null) parent() else super.onBackPressed()
        }
    }.apply {
        requestWindowFeature(Window.FEATURE_NO_TITLE)
        setCanceledOnTouchOutside(true)
    }
    var anchor = SheetAnchor.CENTER
    var alignWith: View? = null
    var preferredWidth: Int? = null
    private var keyboardVisible = false
    private var currentBounds = layout
    private var workspaceTiles: MutableList<LinearLayout>? = null
    private var allowSideBySide = false
    private var landscapePanes = false
    private val header = ui.row()
    private var pin: LinearLayout? = null
    var pinned = false
        private set
    val staysOpenWhileDrawing get() = pinned && currentBounds.tablet
    private var content = ui.row(vertical = true).apply {
        gravity = Gravity.START or Gravity.TOP
        setPadding(context.dp(12), 0, context.dp(12), context.dp(12))
    }
    private val body = ScrollView(context).apply {
        addView(content)
    }
    private var navigation: LinearLayout? = null
    private var searchBox: View? = null
    private var fixedTop: LinearLayout? = null
    private var fixedBottom: LinearLayout? = null
    private var reveal: View? = null
    private val headerRule = View(context).apply { setBackgroundColor(ui.border) }
    private val root = ui.row(vertical = true).apply {
        gravity = Gravity.TOP
        background = ui.round(ui.surface, if (layout.tablet) 12 else 16, ui.border)
        setPadding(0, context.dp(6), 0, context.dp(4))
    }
    var onClose: (() -> Unit)? = null
    var onResize: (() -> Unit)? = null

    init {
        header.setPaddingRelative(context.dp(18), 0, context.dp(8), context.dp(4))
        val heading = ui.label(title, 18f, bold = true).apply {
            maxLines = 2
            ellipsize = TextUtils.TruncateAt.END
            tooltipText = title
            contentDescription = title
            val largest = (18f * resources.configuration.fontScale).toInt().coerceIn(18, 26)
            setAutoSizeTextTypeUniformWithConfiguration(11, largest, 1, TypedValue.COMPLEX_UNIT_DIP)
        }
        header.addView(heading, LinearLayout.LayoutParams(0, context.dp(if (layout.height < 340) 48 else 58), 1f))
        header.addView(ui.action(ui.tr("dialogs.common.close"), "Cancel", caption = false) { dismiss() },
            context.dp(48), context.dp(48))
        root.addView(header, MATCH_PARENT, WRAP_CONTENT)
        root.addView(headerRule, MATCH_PARENT, context.dp(1))
        body.setPadding(0, context.dp(6), 0, context.dp(2))
        body.clipToPadding = true
        body.addOnLayoutChangeListener { _, _, top, _, bottom, _, oldTop, _, oldBottom ->
            if (bottom - top != oldBottom - oldTop) {
                reveal?.let { scrollToRow(it) }
            }
        }
        root.addView(body, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT, 1f))
        dialog.setContentView(root)
        dialog.setOnDismissListener { onClose?.invoke() }
        dialog.setTitle(title)
    }

    fun parent(back: (() -> Unit)?) = parent(back, showClose = true)

    fun parent(back: (() -> Unit)?, showClose: Boolean) {
        if (back == null) return
        fun leave() {
            if (!dialog.isShowing || onNavigateUp?.invoke() == true) return
            dismiss()
            back()
        }
        navigateUp = ::leave
        header.setPaddingRelative(context.dp(6), 0, context.dp(8), context.dp(4))
        if (!showClose) header.removeViewAt(header.childCount - 1)
        header.addView(ui.action(ui.tr("dialogs.common.back"), "ChevronLeft", caption = false, action = ::leave),
            0, LinearLayout.LayoutParams(context.dp(48), context.dp(48)))
        dialog.setOnKeyListener { _, key, event ->
            if (key == android.view.KeyEvent.KEYCODE_F && event.isCtrlPressed && onFind != null) {
                if (event.action == android.view.KeyEvent.ACTION_DOWN && event.repeatCount == 0) onFind?.invoke()
                true
            } else if (key != android.view.KeyEvent.KEYCODE_ESCAPE) false else {
                if (event.action == android.view.KeyEvent.ACTION_UP && !event.isCanceled) leave()
                true
            }
        }
    }

    /** A pinned tablet inspector only owns touches inside its own window. */
    fun allowPin(initiallyPinned: Boolean = false) {
        pinned = initiallyPinned
        val button = ui.action(ui.tr("controls.popupHeader.pin"), "Pin", caption = false) {
            pinned = !pinned
            fit(currentBounds)
        }
        pin = button
        header.addView(button, header.childCount - 1, LinearLayout.LayoutParams(context.dp(48), context.dp(48)))
    }

    fun show() {
        val window = requireNotNull(dialog.window)
        window.setBackgroundDrawable(ColorDrawable(Color.TRANSPARENT))
        @Suppress("DEPRECATION")
        window.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        if (Build.VERSION.SDK_INT >= 30) {
            root.setOnApplyWindowInsetsListener { _, insets ->
                val visible = insets.isVisible(WindowInsets.Type.ime())
                if (visible != keyboardVisible) {
                    keyboardVisible = visible
                    root.post { updateSize() }
                }
                insets
            }
        }
        fit(layout)
        dialog.show()
        ui.styleSystemBars(window)
    }

    /** Resize the same editor window so a rotation retains drafts, focus and selection. */
    fun fit(bounds: BoardLayout) {
        currentBounds = bounds
        onResize?.invoke()
        val window = requireNotNull(dialog.window)
        val docked = staysOpenWhileDrawing
        val position = if (docked) SheetAnchor.TOOLS else anchor
        val tools = position == SheetAnchor.TOOLS || position == SheetAnchor.TOP_TOOLS
        val compactTools = tools && header.visibility == View.GONE && alignWith != null && !bounds.side &&
            bounds.height >= 420
        val anchored = (bounds.tablet || compactTools) && position != SheetAnchor.CENTER
        val offset = if (docked || compactTools || anchored && (position == SheetAnchor.TOP_TOOLS || bounds.height >= 570)) {
            bounds.button + if (tools) 30 else 20
        } else 0
        pin?.apply {
            visibility = if (bounds.tablet) View.VISIBLE else View.GONE
            isSelected = docked
            val name = ui.tr(if (docked) "controls.popupHeader.unpinTooltip" else "controls.popupHeader.pin")
            contentDescription = name
            tooltipText = name
            background = ui.clickable(if (docked) ui.highlight else Color.TRANSPARENT)
            removeAllViews()
            addView(ui.icon(if (docked) "Unpin" else "Pin", 21f, if (docked) ui.accent else ui.text))
        }
        dialog.setCanceledOnTouchOutside(!docked)
        val touchModal = WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL
        if (docked) window.addFlags(touchModal) else window.clearFlags(touchModal)
        val panes = allowSideBySide && (bounds.tablet && bounds.width >= 760 ||
            landscapePanes && (bounds.tablet || bounds.side) && bounds.width >= 600)
        val widthDp = (preferredWidth ?: when {
            docked -> minOf(592, bounds.width * 3 / 5)
            panes -> minOf(748, bounds.width - bounds.margin * 2)
            !anchored -> bounds.panelWidth
            position == SheetAnchor.FILE -> 312
            tools -> 464
            else -> 400
        }).coerceIn(1, (bounds.width - bounds.margin * 2).coerceAtLeast(1))
        // A dimmed floating window forces white system icons on Android 10, even on a
        // nearly white board. Shade only the workspace, leaving the system bars untouched.
        if (anchored || surface != null) {
            window.clearFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND)
            if (anchored) clearScrim()
            else if (surface != null) {
                scrim.color = if (bounds.tablet) 0x29000000 else 0x42000000
                surface.foreground = scrim
            }
        } else {
            window.addFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND)
            window.setDimAmount(if (bounds.tablet) 0.16f else 0.26f)
        }
        val width = context.dp(widthDp)
        searchBox?.let { field ->
            val inHeader = widthDp >= 640 || bounds.height < 370
            val container = if (inHeader) header else requireNotNull(fixedTop)
            if (field.parent !== container) {
                (field.parent as? ViewGroup)?.removeView(field)
                container.addView(field, LinearLayout.LayoutParams(if (inHeader) context.dp(minOf(324, widthDp / 2))
                    else MATCH_PARENT, WRAP_CONTENT))
            } else if (inHeader) field.layoutParams.width = context.dp(minOf(324, widthDp / 2))
        }
        val workspace = ui.visibleWorkspace()
        val alignment = if (anchored) alignWith?.takeIf { it.isAttachedToWindow && it.width > 0 }?.let { target ->
            val targetPosition = IntArray(2)
            val rootPosition = IntArray(2)
            target.getLocationOnScreen(targetPosition)
            target.rootView.getLocationOnScreen(rootPosition)
            val available = workspace?.width() ?: context.dp(bounds.width)
            val center = targetPosition[0] - (workspace?.left ?: rootPosition[0]) + target.width / 2
            val margin = ((available - width) / 2 - context.dp(bounds.margin)).coerceAtLeast(0)
            (center - available / 2).coerceIn(-margin, margin)
        } else null
        val gravity = when {
            alignment != null -> Gravity.CENTER_HORIZONTAL or if (position == SheetAnchor.TOOLS) Gravity.BOTTOM else Gravity.TOP
            anchored && position == SheetAnchor.FILE -> Gravity.START or Gravity.TOP
            anchored && position == SheetAnchor.TOOLS -> Gravity.END or Gravity.BOTTOM
            anchored -> Gravity.END or Gravity.TOP
            bounds.side -> Gravity.END or Gravity.CENTER_VERTICAL
            bounds.tablet -> Gravity.CENTER
            else -> Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL
        }
        window.setGravity(gravity)
        val positionOffset = ui.workspaceOffset(gravity)
        window.attributes = window.attributes.apply {
            x = positionOffset.x + (alignment ?: if (bounds.side || anchored) context.dp(bounds.margin) else 0)
            y = positionOffset.y + when {
                anchored -> context.dp(bounds.margin + offset)
                !bounds.tablet && !bounds.side -> context.dp(bounds.margin)
                else -> 0
            }
        }
        val visibleHeight = workspace?.height()?.minus(context.dp(bounds.margin * 2 + offset)) ?: Int.MAX_VALUE
        val usable = minOf(context.dp((bounds.panelHeight - offset).coerceAtLeast(1)), visibleHeight.coerceAtLeast(1))
        val height = if (navigation == null) usable else minOf(usable, context.dp(720))
        placeActions(width, height)
        root.measure(View.MeasureSpec.makeMeasureSpec(width, View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(height, if (navigation == null) View.MeasureSpec.AT_MOST else View.MeasureSpec.EXACTLY))
        window.setLayout(width, root.measuredHeight.coerceAtMost(height))
    }

    val showing: Boolean get() = dialog.isShowing
    fun dismiss() = dialog.dismiss()

    fun hideHeader() {
        header.visibility = View.GONE
        headerRule.visibility = View.GONE
    }

    fun updateSize() { if (dialog.isShowing) fit(currentBounds) }

    /** Master and detail lists keep independent scroll offsets while a window changes size. */
    fun navigation(rail: ScrollView) {
        check(navigation == null)
        val index = root.indexOfChild(body)
        root.removeView(body)
        val panels = ui.row().apply {
            gravity = Gravity.TOP
            layoutDirection = ui.strings.direction
            addView(rail)
            addView(body, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f))
        }
        navigation = panels
        root.addView(panels, index, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
    }

    fun navigationSearch(field: View) {
        check(navigation != null)
        searchBox = field
        actions { add(field) }
    }

    fun detailVisible(visible: Boolean) {
        body.visibility = if (visible) View.VISIBLE else View.GONE
    }

    fun title(text: String) {
        val heading = (0 until header.childCount).map(header::getChildAt).filterIsInstance<TextView>().first()
        heading.text = text
        heading.tooltipText = text
        heading.contentDescription = text
        dialog.setTitle(text)
    }

    /** Populate a custom container using the same accessible command, switch and slider rows. */
    fun rows(target: LinearLayout, build: InkSheet.() -> Unit) {
        val previous = content
        content = target
        try { build() } finally { content = previous }
    }

    /** Keep a search result together when the label, slider and preview are separate views. */
    fun <T> setting(target: String?, key: String, build: InkSheet.(String) -> T): T {
        val label = ui.tr(key)
        if (target != key) return build(label)
        val group = ui.row(vertical = true).apply {
            tag = key
            gravity = Gravity.TOP
            background = ui.round(ui.highlight, 8, ui.accent)
            setPaddingRelative(context.dp(5), context.dp(4), context.dp(5), context.dp(4))
        }
        add(group)
        reveal = group
        val parent = content
        content = group
        return try { build(label) } finally { content = parent }
    }

    fun scrollToRow(row: View? = null) {
        if (row == null) body.scrollTo(0, 0)
        else body.post {
            if (!row.isAttachedToWindow) return@post
            val rect = android.graphics.Rect(0, 0, row.width, row.height)
            body.offsetDescendantRectToMyCoords(row, rect)
            val available = body.height - body.paddingTop - body.paddingBottom
            val top = if (rect.height() >= available) rect.top - body.paddingTop
                else rect.centerY() - body.height / 2
            body.scrollTo(0, top.coerceAtLeast(0))
        }
    }

    /** Keep actions reachable over a long list, but let the whole page scroll in a short window. */
    fun actions(top: Boolean = true, build: InkSheet.() -> Unit) {
        val list = content
        val panel = ui.row(vertical = true)
        if (top) fixedTop = panel else fixedBottom = panel
        content = panel
        try { build() } finally { content = list }
    }

    private fun placeActions(width: Int, height: Int) {
        if (fixedTop == null && fixedBottom == null) return
        val list = body.getChildAt(0) as LinearLayout
        val pad = context.dp(12)
        val groups = listOfNotNull(fixedTop, fixedBottom)
        val needed = groups.sumOf { group ->
            group.setPadding(pad, 0, pad, if (group === fixedBottom) context.dp(6) else 0)
            group.measure(View.MeasureSpec.makeMeasureSpec(width, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED))
            group.measuredHeight
        }
        val pin = navigation != null || height - needed >= context.dp(224)
        for (group in groups) {
            if (!pin) group.setPadding(0, 0, 0, 0)
            val parent = if (pin) root else list
            if (group.parent === parent) continue
            (group.parent as? ViewGroup)?.removeView(group)
            val top = group === fixedTop
            val at = when {
                pin && top -> root.indexOfChild(navigation ?: body)
                pin -> root.indexOfChild(navigation ?: body) + 1
                top -> 0
                else -> list.childCount
            }
            parent.addView(group, at, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
        }
    }

    /** Keep independent tool groups side by side only while both have room. */
    fun columns(first: InkSheet.() -> Unit, second: InkSheet.() -> Unit) = panes(false, first, second)

    fun mediaColumns(first: InkSheet.() -> Unit, second: InkSheet.() -> Unit) = panes(true, first, second)

    private fun panes(landscape: Boolean, first: InkSheet.() -> Unit, second: InkSheet.() -> Unit) {
        val parent = content
        allowSideBySide = true
        landscapePanes = landscape
        val grid = InkGrid(context, 2, if (landscape) 260 else 315, spacingDp = 14, topAligned = true)
        grid.layoutDirection = ui.strings.direction
        for (build in listOf(first, second)) {
            val section = ui.row(true).apply { gravity = Gravity.TOP }
            content = section
            build()
            grid.addView(section)
        }
        content = parent
        add(grid)
    }

    /** A single command row can show the current value or open a child menu. */
    fun command(item: InkChoice, detail: String = "", opensMenu: Boolean = false, revealSelected: Boolean = false,
                subtitle: String = "") {
        val tint = item.color ?: if (item.selected) ui.accent else ui.text
        val row = ui.row().apply {
            gravity = Gravity.START or Gravity.CENTER_VERTICAL
            minimumHeight = context.dp(48)
            setPaddingRelative(context.dp(10), context.dp(5), context.dp(10), context.dp(5))
            background = ui.clickable(if (item.selected) ui.highlight else Color.TRANSPARENT, 6)
            if (item.glyph.isNotEmpty()) {
                val icon = if (item.glyph == "InkWashStroke") InkStrokeIcon(context, InkTaper.INK_WASH, tint)
                    else ui.icon(item.glyph, 20f, tint)
                addView(icon, context.dp(24), context.dp(24))
            }
            val label = ui.label(item.title, 14f, tint, item.selected).apply {
                importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
            }
            val titles = if (subtitle.isBlank()) label else ui.row(true).apply {
                gravity = Gravity.START or Gravity.CENTER_VERTICAL
                addView(label, MATCH_PARENT, WRAP_CONTENT)
                addView(ui.label(subtitle, 12f, ui.secondary).apply {
                    importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
                }, MATCH_PARENT, WRAP_CONTENT)
            }
            titles.setPaddingRelative(context.dp(if (item.glyph.isEmpty()) 4 else 12), 0, context.dp(8), 0)
            addView(titles, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            if (detail.isNotEmpty()) addView(ui.label(detail, 13f, ui.secondary).apply {
                maxWidth = context.dp(130)
                maxLines = 2
                ellipsize = TextUtils.TruncateAt.END
                setPaddingRelative(0, 0, context.dp(8), 0)
            })
            if (item.selected && navigation != null) {
                val stripe = ui.round(ui.accent, 2).apply { setSize(context.dp(3), context.dp(20)) }
                foreground = stripe
                foregroundGravity = Gravity.START or Gravity.CENTER_VERTICAL
            }
            if (opensMenu || item.selected && navigation == null) addView(ui.icon(if (opensMenu) "ChevronRight" else "CheckMark",
                if (opensMenu) 15f else 18f, if (opensMenu) ui.secondary else ui.accent), context.dp(20), context.dp(20))
            isSelected = item.selected
            contentDescription = if (subtitle.isBlank()) item.title else item.title + ", " + subtitle
            isFocusable = true
            setOnClickListener { item.click() }
            isEnabled = item.enabled
            alpha = if (item.enabled) 1f else .38f
        }
        if (revealSelected && item.selected) reveal = row
        add(row)
    }

    fun divider() {
        val edge = context.dp(6)
        content.addView(View(context).apply { setBackgroundColor(ui.border) },
            LinearLayout.LayoutParams(MATCH_PARENT, context.dp(1)).apply { setMargins(edge, edge, edge, edge) })
    }

    fun primary(item: InkChoice) {
        val foreground = if (ui.dark) android.graphics.Color.BLACK else android.graphics.Color.WHITE
        add(ui.action(item.title, item.glyph, enabled = item.enabled, color = foreground,
            action = item.click).apply { background = ui.clickable(ui.accent, 7) })
    }

    fun shortcuts(vararg actions: InkChoice) {
        val grid = InkGrid(context, actions.size, minCellDp = 68, spacingDp = 4, balance = true)
        grid.layoutDirection = ui.strings.direction
        for (item in actions) {
            val button = ui.action(item.title, item.glyph, stacked = true, enabled = item.enabled,
                selected = item.selected, color = item.color, action = item.click)
            (button.getChildAt(button.childCount - 1) as? TextView)?.apply {
                textSize = 13f
                maxLines = 2
            }
            grid.addView(button)
        }
        add(grid)
    }

    /** Compact icon actions reflow in split screen and when the system font is enlarged. */
    fun toolTiles(items: List<InkChoice>, columns: Int = 4, highlight: Pair<Int, String>? = null,
                  icon: ((String, Int) -> View?)? = null) {
        if (items.isEmpty()) return
        val scale = context.resources.configuration.fontScale.coerceIn(1f, 2f)
        val minCell = ((if (columns == 4) 65 else 88) * scale).toInt()
        val grid = InkGrid(context, columns, minCell, spacingDp = 4, balance = true).apply {
            layoutDirection = ui.strings.direction
            val inset = context.dp(3)
            setPadding(inset, inset, inset, inset)
        }
        for ((index, item) in items.withIndex()) {
            val customIcon = icon?.invoke(item.glyph, item.color ?: if (item.selected) ui.accent else ui.text)
            val button = ui.action(item.title, if (customIcon == null) item.glyph else "", stacked = true, selected = item.selected,
                enabled = item.enabled, color = item.color, action = item.click)
            if (customIcon != null) {
                button.addView(customIcon, 0, LinearLayout.LayoutParams(context.dp(24), context.dp(24)))
            }
            if (highlight != null && highlight.first == index) {
                button.tag = highlight.second
                button.foreground = ui.round(Color.TRANSPARENT, 8, ui.accent)
                reveal = button
            }
            button.minimumHeight = context.dp(62)
            workspaceTiles?.add(button)
            (button.getChildAt(button.childCount - 1) as? TextView)?.apply {
                textSize = 13f
                maxLines = 2
                setPadding(0, context.dp(4), 0, 0)
            }
            grid.addView(button)
        }
        add(grid)
    }

    /** Keep workspace categories and settings visible while their tools scroll. */
    fun workspaceTabs(titles: List<String>, initially: Int, settings: InkChoice,
                      groups: List<InkSheet.() -> Unit>, changed: (Int) -> Unit) {
        require(titles.size == groups.size)
        val heading = header.getChildAt(0)
        parent({}, showClose = false)
        header.addView(ui.action(settings.title, settings.glyph, caption = false, action = settings.click),
            context.dp(48), context.dp(48))
        val buttons = ui.row().apply {
            layoutDirection = ui.strings.direction
            background = ui.round(ui.card, 9)
        }
        val tiles = mutableListOf<LinearLayout>()
        val belowHeader = ui.row().apply {
            setPaddingRelative(context.dp(12), context.dp(6), context.dp(12), 0)
        }
        root.addView(belowHeader, root.indexOfChild(body), LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
        onResize = {
            val compact = currentBounds.height < 400
            val container = if (compact) header else belowHeader
            if (buttons.parent !== container) {
                // Keep all four quick-tool rows above the lower edge on 360 dp landscapes.
                // Large labels can still expand their own row and the content remains scrollable.
                for (button in tiles) {
                    val caption = button.getChildAt(button.childCount - 1) as? TextView
                    button.minimumHeight = context.dp(if (compact) 50 else 62)
                    val inset = context.dp(if (compact) 2 else 4)
                    button.setPaddingRelative(button.paddingStart, inset, button.paddingEnd, inset)
                    caption?.setPadding(0, context.dp(if (compact) 2 else 4), 0, 0)
                }
                (buttons.parent as? ViewGroup)?.removeView(buttons)
                if (compact) {
                    header.addView(buttons, 2, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                } else belowHeader.addView(buttons, MATCH_PARENT, WRAP_CONTENT)
                heading.visibility = if (compact) View.GONE else View.VISIBLE
                belowHeader.visibility = if (compact) View.GONE else View.VISIBLE
            }
        }
        val pages = groups.map { ui.row(true) }
        var current = -1
        fun showTab(index: Int) {
            if (current == index) return
            current = index
            changed(index)
            for (i in titles.indices) {
                val button = buttons.getChildAt(i) as LinearLayout
                button.isSelected = i == index
                button.background = ui.clickable(if (button.isSelected) ui.surface else Color.TRANSPARENT, 7,
                    if (button.isSelected) ui.border else null)
                (button.getChildAt(0) as TextView).setTextColor(if (button.isSelected) ui.accent else ui.text)
            }
            pages.forEachIndexed { i, page -> page.visibility = if (i == index) View.VISIBLE else View.GONE }
            if (dialog.isShowing) {
                body.scrollTo(0, 0)
                fit(currentBounds)
            }
        }
        for ((index, title) in titles.withIndex()) {
            buttons.addView(ui.action(title, "", action = { showTab(index) }).apply {
                setPaddingRelative(context.dp(3), context.dp(2), context.dp(3), context.dp(2))
                (getChildAt(0) as TextView).apply {
                    maxLines = 2
                    gravity = Gravity.CENTER
                    val largest = (13f * resources.configuration.fontScale).toInt().coerceIn(13, 22)
                    setAutoSizeTextTypeUniformWithConfiguration(10, largest, 1, TypedValue.COMPLEX_UNIT_DIP)
                }
            }, LinearLayout.LayoutParams(0, context.dp(48), 1f))
        }
        // Keep a bottom-anchored menu stable when changing categories.
        val deck = FrameLayout(context).apply { setMeasureAllChildren(true) }
        for ((index, build) in groups.withIndex()) {
            val page = pages[index]
            workspaceTiles = tiles
            try { rows(page, build) } finally { workspaceTiles = null }
            deck.addView(page, MATCH_PARENT, WRAP_CONTENT)
        }
        add(deck)
        showTab(initially)
    }

    /** Keep the toolbar and category controls in place while swapping a compact picker grid. */
    fun pickerTabs(titles: List<String>, initially: Int, toolbar: InkSheet.() -> Unit,
                   contentFor: (Int) -> View, changed: (Int) -> Unit) {
        val tabStrip = ui.row().apply { layoutDirection = ui.strings.direction }
        val deck = FrameLayout(context)
        var active = -1
        fun show(index: Int) {
            if (active == index) return
            active = index
            changed(index)
            for (item in 0 until tabStrip.childCount) {
                tabStrip.getChildAt(item).apply {
                    isSelected = item == active
                    background = ui.clickable(if (isSelected) ui.highlight else ui.card, 7)
                }
            }
            deck.removeAllViews()
            deck.addView(contentFor(index), MATCH_PARENT, WRAP_CONTENT)
            if (dialog.isShowing) {
                body.scrollTo(0, 0)
                fit(currentBounds)
            }
        }
        for ((index, title) in titles.withIndex()) {
            val cell = LinearLayout.LayoutParams(0, context.dp(48), if (index == 0) 1.7f else 1f)
            if (index > 0) cell.marginStart = context.dp(3)
            tabStrip.addView(ui.action(title, "", action = { show(index) }).apply {
                minimumHeight = context.dp(48)
                setPaddingRelative(context.dp(2), context.dp(2), context.dp(2), context.dp(2))
                (getChildAt(0) as TextView).apply {
                    maxLines = if (index == 0 || title.length > 6) 2 else 1
                    setAutoSizeTextTypeUniformWithConfiguration(10, 13, 1, TypedValue.COMPLEX_UNIT_DIP)
                }
            }, cell)
        }
        actions {
            toolbar()
            add(tabStrip)
        }
        add(deck)
        show(initially.coerceIn(titles.indices))
    }

    fun segments(vararg items: InkChoice) {
        val width = if (items.any { it.glyph.isNotEmpty() }) 120 else 84
        val tabs = InkGrid(context, items.size, width, spacingDp = 3).apply {
            layoutDirection = ui.strings.direction
            background = ui.round(ui.card, 9)
            setPadding(context.dp(3), context.dp(3), context.dp(3), context.dp(3))
        }
        for (item in items) {
            tabs.addView(ui.action(item.title, item.glyph, selected = item.selected, enabled = item.enabled,
                action = item.click).apply {
                background = ui.clickable(if (item.selected) ui.surface else Color.TRANSPARENT, 6,
                    if (item.selected) ui.border else null)
            })
        }
        content.addView(tabs, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply {
            setMargins(0, context.dp(5), 0, context.dp(8))
        })
    }

    fun emptyState(glyph: String, label: String) {
        val block = ui.row(true).apply {
            setPadding(context.dp(12), context.dp(26), context.dp(12), context.dp(26))
            addView(ui.icon(glyph, 34f, ui.secondary), context.dp(48), context.dp(48))
            addView(ui.label(label, 15f, ui.secondary).apply {
                gravity = Gravity.CENTER
                setPadding(0, context.dp(8), 0, 0)
            })
        }
        add(block)
    }

    fun section(text: String) {
        content.addView(ui.label(text, 12f, ui.secondary, true).apply {
            setPaddingRelative(context.dp(7), context.dp(12), context.dp(7), context.dp(4))
        })
    }

    @Suppress("UseSwitchCompatOrMaterialCode")
    fun toggle(label: String, checked: Boolean, change: (Boolean) -> Unit): android.widget.Switch {
        val control = android.widget.Switch(context).apply {
            text = label
            setTextColor(ui.text)
            textSize = 14f
            minimumHeight = context.dp(50)
            setPaddingRelative(context.dp(10), context.dp(4), context.dp(10), context.dp(4))
            switchPadding = context.dp(16)
            layoutDirection = ui.strings.direction
            isChecked = checked
            setOnClickListener { change(isChecked) }
        }
        add(control)
        return control
    }

    fun text(text: String, accent: Boolean = false): TextView =
        ui.label(text, 14f, if (accent) ui.danger else ui.secondary).also {
            it.setPadding(context.dp(6), context.dp(8), context.dp(6), context.dp(8))
            content.addView(it, MATCH_PARENT, WRAP_CONTENT)
        }

    fun input(initial: String, hintText: String = "", singleLine: Boolean = true): EditText =
        editor(initial, hintText, singleLine).also { content.addView(it, MATCH_PARENT, WRAP_CONTENT) }

    /** Keep validation in the sheet so the OS error popup cannot cover the next action. */
    fun fieldWarning(field: EditText, message: String, shown: Boolean = false): TextView {
        val notice = ui.label(message, 13f, ui.danger).apply {
            visibility = if (shown) View.VISIBLE else View.GONE
            setPaddingRelative(context.dp(4), context.dp(4), context.dp(4), context.dp(2))
            accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
        }
        field.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) = Unit
            override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) = Unit
            override fun afterTextChanged(s: Editable?) {
                if (notice.visibility == View.GONE) return
                notice.visibility = View.GONE
                if (dialog.isShowing) fit(currentBounds)
            }
        })
        return notice
    }

    fun showWarning(notice: TextView) {
        notice.visibility = View.VISIBLE
        if (dialog.isShowing) fit(currentBounds)
    }

    fun editor(initial: String, hintText: String, singleLine: Boolean = true): EditText =
        EditText(context).apply {
            background = android.graphics.drawable.StateListDrawable().apply {
                addState(intArrayOf(android.R.attr.state_focused), ui.round(ui.surface, 7, ui.accent))
                addState(intArrayOf(), ui.round(ui.card, 7, ui.border))
            }
            setPaddingRelative(context.dp(12), context.dp(8), context.dp(12), context.dp(8))
            setText(initial)
            hint = hintText
            setTextColor(ui.text)
            setHintTextColor(ui.secondary)
            setTextSize(16f)
            isSingleLine = singleLine
            inputType = if (singleLine) InputType.TYPE_CLASS_TEXT else
                InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE
            minLines = if (singleLine) 1 else if (this@InkSheet.layout.height < 360) 2 else 3
            maxLines = if (singleLine) 1 else if (this@InkSheet.layout.height < 360) 3 else 9
            minimumHeight = context.dp(48)
            setSelection(initial.length)
            imeOptions = imeOptions or android.view.inputmethod.EditorInfo.IME_FLAG_NO_EXTRACT_UI
        }

    fun add(view: View) {
        content.addView(view, MATCH_PARENT, WRAP_CONTENT)
    }

    fun choices(vararg actions: InkChoice, columns: Int = 2) = choices(actions.toList(), columns)

    fun choices(actions: List<InkChoice>, columns: Int = 2) {
        val scale = context.resources.configuration.fontScale.coerceIn(1f, 2f)
        val minimum = when {
            actions.any { it.glyph.isNotEmpty() && it.title.isNotBlank() } -> (52 + 62 * scale).toInt()
            actions.any { it.title.length > 3 } -> (32 + 48 * scale).toInt()
            else -> 56
        }
        val grid = InkGrid(context, columns.coerceAtLeast(1), minimum, spacingDp = 6).apply {
            layoutDirection = ui.strings.direction
            setPadding(context.dp(3), context.dp(3), context.dp(3), context.dp(3))
        }
        for (item in actions) {
            val button = ui.action(item.title, item.glyph, selected = item.selected, enabled = item.enabled,
                tinted = true, color = item.color, action = item.click)
            if (item.glyph.isNotEmpty() && item.title.isNotBlank()) {
                button.gravity = Gravity.START or Gravity.CENTER_VERTICAL
                button.setPaddingRelative(context.dp(12), button.paddingTop, context.dp(8), button.paddingBottom)
                (button.getChildAt(1) as? TextView)?.gravity = Gravity.START or Gravity.CENTER_VERTICAL
            }
            grid.addView(button)
        }
        add(grid)
    }

    fun swatches(
        colors: IntArray, selected: Int, hold: ((Int) -> Unit)? = null, marker: Boolean = false, click: (Int) -> Unit
    ) {
        val grid = InkGrid(context, if (marker) 4 else 8, 48, balance = true).apply { layoutDirection = ui.strings.direction }
        for (color in colors) {
            val button = ui.swatch(color, selected == color, marker = marker) { click(color) }
            button.minimumHeight = context.dp(48)
            if (hold != null) {
                button.tooltipText = ui.tr("controls.colorPalette.swatchHelp")
                button.setOnLongClickListener { hold(color); true }
            }
            grid.addView(button)
        }
        add(grid)
    }

    fun slider(title: String, value: Int, range: IntRange, suffix: String = "", inline: Boolean = false,
               step: Int = 1, changed: (Int) -> Unit): (Int) -> Unit {
        require(step > 0 && (range.last - range.first) % step == 0)
        fun tick(value: Int) = (value.coerceIn(range) - range.first + step / 2) / step
        val row = ui.row()
        val current = range.first + tick(value) * step
        val number = ui.label(ui.strings.number(current) + suffix, 14f, ui.accent, true)
        val slider = SeekBar(context).apply {
            max = (range.last - range.first) / step
            progress = tick(current)
            contentDescription = title
            setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                override fun onProgressChanged(seekBar: SeekBar, progress: Int, fromUser: Boolean) {
                    if (!fromUser) return
                    val result = progress * step + range.first
                    number.text = ui.strings.number(result) + suffix
                    changed(result)
                }

                override fun onStartTrackingTouch(seekBar: SeekBar) = Unit
                override fun onStopTrackingTouch(seekBar: SeekBar) = Unit
            })
        }
        if (inline) {
            row.addView(ui.label(title, 13f))
            row.addView(slider, LinearLayout.LayoutParams(0, context.dp(48), 1f))
            row.addView(number)
            content.addView(row, MATCH_PARENT, WRAP_CONTENT)
        } else {
            row.addView(ui.label(title, 13f), LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            row.addView(number)
            row.setPadding(context.dp(6), context.dp(10), context.dp(6), 0)
            content.addView(row, MATCH_PARENT, WRAP_CONTENT)
            content.addView(slider, MATCH_PARENT, context.dp(48))
        }
        return { value ->
            val shown = range.first + tick(value) * step
            slider.progress = tick(shown)
            number.text = ui.strings.number(shown) + suffix
        }
    }
}
