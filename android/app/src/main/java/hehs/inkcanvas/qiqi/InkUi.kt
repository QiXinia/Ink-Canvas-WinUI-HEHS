package hehs.inkcanvas.qiqi

import android.app.Activity
import android.content.Context
import android.content.res.ColorStateList
import android.content.res.Configuration
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.drawable.Icon
import android.graphics.Paint
import android.graphics.Point
import android.graphics.Rect
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.os.Build
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.Window
import android.view.WindowInsetsController
import android.widget.LinearLayout
import android.widget.TextView
import hehs.inkcanvas.qiqi.board.InkTaper
import org.json.JSONObject
import kotlin.math.roundToInt

internal fun Context.dp(value: Int) = (value * resources.displayMetrics.density).roundToInt()

internal class InkUi(val context: Context, val strings: InkStrings, useFilled: Boolean) {
    val dark = context.resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK ==
        Configuration.UI_MODE_NIGHT_YES
    val surface = Color.parseColor(if (dark) "#2B2C2F" else "#FFFFFF")
    val card = Color.parseColor(if (dark) "#36373B" else "#F4F6F9")
    val border = Color.parseColor(if (dark) "#26FFFFFF" else "#20000000")
    val text = Color.parseColor(if (dark) "#F2FFFFFF" else "#E4000000")
    val secondary = Color.parseColor(if (dark) "#BFFFFFFF" else "#9E000000")
    val accent = Color.parseColor(if (dark) "#60CDFF" else "#0067C0")
    val highlight = Color.parseColor(if (dark) "#363E5769" else "#1A0067C0")
    val danger = Color.parseColor(if (dark) "#FFB4AB" else "#B42318")
    // A reader can itself open another feature, such as the PDF page organizer.
    // The panel in front is the one to dim when a sheet opens.
    private val panels = mutableListOf<View>()
    var workspaceFrame: Rect? = null
    val frontPanel: View? get() = panels.lastOrNull()
    fun showPanel(panel: View) { panels.add(panel) }
    fun hidePanel(panel: View) { panels.remove(panel) }

    /** Dialog gravity is relative to the platform frame. A fold or asymmetric safe area moves our pane within it. */
    fun workspaceOffset(gravity: Int): Point {
        val frame = visibleWindowFrame() ?: return Point()
        val area = visibleWorkspace(frame) ?: return Point()
        val horizontal = Gravity.getAbsoluteGravity(gravity, strings.direction) and Gravity.HORIZONTAL_GRAVITY_MASK
        val vertical = gravity and Gravity.VERTICAL_GRAVITY_MASK
        val x = when (horizontal) {
            Gravity.LEFT -> area.left - frame.left
            Gravity.RIGHT -> frame.right - area.right
            else -> area.centerX() - frame.centerX()
        }
        val y = when (vertical) {
            Gravity.TOP -> area.top - frame.top
            Gravity.BOTTOM -> frame.bottom - area.bottom
            else -> area.centerY() - frame.centerY()
        }
        return Point(x, y)
    }

    fun visibleWindowFrame(): Rect? = (context as? Activity)?.window?.decorView?.let { decor ->
        Rect().apply { decor.getWindowVisibleDisplayFrame(this) }.takeUnless { it.isEmpty }
    }

    fun visibleWorkspace(frame: Rect? = visibleWindowFrame()): Rect? = workspaceFrame?.let { workspace ->
        Rect(workspace).apply { if (frame != null && !intersect(frame)) set(frame) }
    }

    private val iconFace = Typeface.createFromAsset(context.assets,
        if (useFilled) "FluentSystemIcons.ttf" else "FluentSystemIcons-Regular.ttf")
    private val icons = context.assets.open("icon-map.json").bufferedReader().use { reader ->
        val symbols = JSONObject(reader.readText()).getJSONArray("segoe")
        val glyphs = context.assets.open("glyphs.json").bufferedReader().use {
            JSONObject(it.readText()).getJSONArray("glyphs")
        }
        val font = Paint().apply { typeface = iconFace }
        buildMap {
            for (i in 0 until symbols.length()) {
                val entry = symbols.getJSONObject(i)
                val cp = entry.optString(if (useFilled) "fluentCodepoint" else "fluentRegularCodepoint")
                if (cp.startsWith("U+")) put(entry.getString("name"),
                    String(Character.toChars(cp.substring(2).toInt(16))))
            }
            // A named Windows glyph takes precedence over the legacy Segoe alias.
            for (i in 0 until glyphs.length()) {
                val entry = glyphs.optJSONObject(i) ?: continue
                val name = entry.optString("name")
                val code = entry.optString("codepoint")
                if (name.isBlank() || !code.startsWith("U+")) continue
                val value = code.substring(2).toIntOrNull(16) ?: continue
                if (!Character.isValidCodePoint(value) || Character.getType(value) != Character.PRIVATE_USE.toInt()) continue
                val glyph = String(Character.toChars(value))
                if (font.hasGlyph(glyph)) put(name, glyph)
            }
            val fluent = mapOf("Formula" to "\uE7F1", "MultiSelect" to "\uE85B",
                "LayerToFront" to "\uF1A5", "LayerToBack" to "\uF151")
            for ((name, glyph) in fluent) if (font.hasGlyph(glyph)) put(name, glyph)
        }
    }

    fun tr(key: String, vararg args: Any) = strings.text(key, *args)

    /** Dialog windows own their system icon contrast, including on Android 8–10. */
    @Suppress("DEPRECATION")
    fun styleSystemBars(window: Window) {
        if (Build.VERSION.SDK_INT >= 30) {
            val light = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS or
                WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS
            window.insetsController?.setSystemBarsAppearance(if (dark) 0 else light, light)
        } else {
            val light = View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR or View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR
            val decor = window.decorView
            val previous = decor.systemUiVisibility
            decor.systemUiVisibility = if (dark) previous and light.inv() else previous or light
        }
    }

    fun round(fill: Int, radius: Int = 10, stroke: Int? = null) = GradientDrawable().apply {
        setColor(fill)
        cornerRadius = context.dp(radius).toFloat()
        stroke?.let { setStroke(context.dp(1).coerceAtLeast(1), it) }
    }

    fun clickable(fill: Int, radius: Int = 9, stroke: Int? = null) = RippleDrawable(
        ColorStateList.valueOf(if (dark) 0x36ffffff else 0x190067c0), round(fill, radius, stroke), null
    )

    fun label(title: String, size: Float = 14f, color: Int = text, bold: Boolean = false) =
        TextView(context).apply {
            setTextSize(TypedValue.COMPLEX_UNIT_SP, size)
            text = title
            setTextColor(color)
            gravity = Gravity.CENTER_VERTICAL
            if (bold) typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
        }

    /** A fixed palette keeps adaptive launcher shortcuts legible across system themes. */
    fun launcherIcon(name: String): Icon {
        val side = context.dp(108).coerceIn(108, 432)
        val image = Bitmap.createBitmap(side, side, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(image)
        canvas.drawColor(0xff0067c0.toInt())
        val brush = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            typeface = iconFace
            textSize = side * .46f
            textAlign = Paint.Align.CENTER
            color = Color.WHITE
        }
        val baseline = (side - brush.ascent() - brush.descent()) / 2f
        canvas.drawText(icons.getValue(name), side / 2f, baseline, brush)
        return Icon.createWithAdaptiveBitmap(image)
    }

    fun icon(name: String, size: Float, color: Int): View =
        if (name == "LassoSelect") SelectionOutline(context, size).also { it.color = color }
        else toolVectorGlyph(context, name, size, color)
        ?: label(icons[name].orEmpty(), size, color).apply {
            typeface = iconFace
            setTextSize(TypedValue.COMPLEX_UNIT_DIP, size)
            includeFontPadding = false
            layoutDirection = View.LAYOUT_DIRECTION_LTR
            if (strings.direction == View.LAYOUT_DIRECTION_RTL && (name == "ChevronLeft" || name == "ChevronRight")) {
                scaleX = -1f
            }
            gravity = Gravity.CENTER
            importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
        }

    fun row(vertical: Boolean = false) = LinearLayout(context).apply {
        orientation = if (vertical) LinearLayout.VERTICAL else LinearLayout.HORIZONTAL
        gravity = Gravity.CENTER
        layoutDirection = strings.direction
    }

    fun bar(vertical: Boolean = false) = row(vertical).apply {
        val inset = context.dp(5)
        setPadding(inset, inset, inset, inset)
        background = round(surface, 16, border)
        elevation = context.dp(6).toFloat()
    }

    fun commandBar(vertical: Boolean = false) = bar(vertical).apply {
        background = round(if (dark) surface else card, 8, border)
        elevation = context.dp(2).toFloat()
        // Own gestures that start in padding or on a separator, including drags off the bar.
        isClickable = true
        importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
    }

    fun swatch(color: Int, selected: Boolean, diameter: Int = 30, marker: Boolean = false, click: () -> Unit) = row().apply {
        val name = hexColor(color)
        isSelected = selected
        isFocusable = true
        contentDescription = name
        tooltipText = name
        background = clickable(if (selected) highlight else Color.TRANSPARENT)
        val dot = icon(if (selected) "CheckMark" else "", 17f,
            if (Color.luminance(color) > .35f) Color.BLACK else Color.WHITE)
        dot.background = round(color, if (marker) 5 else 28, border)
        addView(dot, context.dp(if (marker) diameter + 8 else diameter), context.dp(if (marker) diameter - 6 else diameter))
        setOnClickListener { click() }
    }

    fun annotationLabel(active: Boolean): String {
        val mode = tr("app.webAnnotation.annotate")
        return if (active) listOf(tr("modules.geometry.workbench.done"), mode).joinToString(" · ") else mode
    }

    fun annotationAction(active: Boolean, enabled: Boolean = true, toggle: () -> Unit) =
        InkChoice(annotationLabel(active), if (active) "CheckMark" else "Pen", selected = active,
            enabled = enabled, click = toggle)

    fun action(
        label: String, glyph: String, stacked: Boolean = false, caption: Boolean = true,
        selected: Boolean = false, enabled: Boolean = true, tinted: Boolean = false,
        color: Int? = null, action: () -> Unit
    ): LinearLayout = row(stacked).apply {
        isFocusable = true
        contentDescription = label
        tooltipText = label
        importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_YES
        background = clickable(when {
            selected -> highlight
            tinted -> card
            else -> Color.TRANSPARENT
        })
        val tint = color ?: if (selected) accent else text
        if (glyph == "InkWashStroke") addView(InkStrokeIcon(context, InkTaper.INK_WASH, tint), context.dp(26), context.dp(22))
        else if (glyph.isNotEmpty()) addView(icon(glyph, if (stacked) 23f else 21f, tint))
        if (caption) {
            val title = label(label, if (stacked) 11f else 14f, tint, selected).apply {
                gravity = Gravity.CENTER
                importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
                maxLines = if (stacked) 1 else 3
                ellipsize = TextUtils.TruncateAt.END
                if (glyph.isNotEmpty()) {
                    setPaddingRelative(if (stacked) 0 else context.dp(6), if (stacked) context.dp(2) else 0, 0, 0)
                }
            }
            addView(title)
        }
        val horizontal = context.dp(if (stacked) 2 else if (caption) 8 else 0)
        setPaddingRelative(horizontal, context.dp(4), horizontal, context.dp(4))
        minimumHeight = context.dp(48)
        isSelected = selected
        setOnClickListener { action() }
        isEnabled = enabled
        alpha = if (enabled) 1f else 0.38f
    }
}
