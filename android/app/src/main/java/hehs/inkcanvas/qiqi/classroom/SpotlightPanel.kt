package hehs.inkcanvas.qiqi.classroom

import android.app.Dialog
import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.graphics.drawable.ColorDrawable
import android.view.Gravity
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.ScaleGestureDetector
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.Window
import android.view.WindowManager
import android.widget.FrameLayout
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkChoice
import hehs.inkcanvas.qiqi.InkSheet
import hehs.inkcanvas.qiqi.dp

/** A translucent window over the board. It never requests or stores screen captures. */
internal class SpotlightPanel(private val host: FeatureHost) : AutoCloseable {
    private val ui get() = host.ui
    private val activity get() = host.activity
    private var dialog: Dialog? = null
    private var settings: InkSheet? = null
    private var sequence = FocusSequence()
    private var surface: SpotlightMask? = null
    private fun tr(key: String, vararg args: Any) = host.str(key, *args)

    fun open() {
        if (dialog != null) return
        val window = Dialog(activity)
        dialog = window
        window.requestWindowFeature(Window.FEATURE_NO_TITLE)
        window.setTitle(tr("app.window.spotlight"))
        window.setCanceledOnTouchOutside(false)
        window.setOnDismissListener { if (window === dialog) close() }
        window.setOnKeyListener { _, key, event ->
            val mask = surface ?: return@setOnKeyListener false
            if (key == KeyEvent.KEYCODE_ESCAPE) {
                if (event.action == KeyEvent.ACTION_UP) close()
                return@setOnKeyListener true
            }
            if (event.action != KeyEvent.ACTION_DOWN) return@setOnKeyListener false
            when (key) {
                KeyEvent.KEYCODE_PAGE_DOWN -> step(true)
                KeyEvent.KEYCODE_PAGE_UP -> step(false)
                KeyEvent.KEYCODE_PLUS, KeyEvent.KEYCODE_EQUALS -> mask.focus = mask.focus.scale(1.2f)
                KeyEvent.KEYCODE_MINUS -> mask.focus = mask.focus.scale(1f / 1.2f)
                KeyEvent.KEYCODE_DPAD_UP -> mask.move(0f, -.05f)
                KeyEvent.KEYCODE_DPAD_LEFT -> mask.move(-.05f, 0f)
                KeyEvent.KEYCODE_DPAD_RIGHT -> mask.move(.05f, 0f)
                KeyEvent.KEYCODE_DPAD_DOWN -> mask.move(0f, .05f)
                else -> return@setOnKeyListener false
            }
            true
        }
        window.window?.apply {
            setBackgroundDrawable(ColorDrawable(Color.TRANSPARENT))
            clearFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND)
        }
        layoutChanged()
        window.show()
    }

    fun layoutChanged() {
        val window = dialog ?: return
        val content = FrameLayout(activity)
        val controls = ui.bar()
        val mask = SpotlightMask(activity) { y ->
            // Move the toolbar away from the highlighted content, including on short phones.
            val params = controls.layoutParams as? FrameLayout.LayoutParams
            if (params != null) {
                val gravity = Gravity.CENTER_HORIZONTAL or (if (y > .66f) Gravity.TOP else Gravity.BOTTOM)
                if (params.gravity != gravity) controls.layoutParams = params.apply { this.gravity = gravity }
            }
        }
        val previous = surface
        surface = mask
        content.addView(mask, MATCH_PARENT, MATCH_PARENT)
        fun add(key: String, glyph: String, action: () -> Unit) {
            controls.addView(ui.action(tr(key), glyph, caption = false, action = action),
                activity.dp(48), activity.dp(48))
        }
        val wide = host.layout.width >= 580
        if (wide) {
            add("app.spotlight.previousRegion", "ChevronLeft") { step(false) }
            add("app.spotlight.nextRegion", "ChevronRight") { step(true) }
            add("app.spotlight.maskDarker", "QuietHours") { mask.shade += 24 }
            add("app.spotlight.maskBrighter", "Brightness") { mask.shade -= 24 }
        }
        if (host.layout.width >= 314) {
            add("app.spotlight.saveRegion", "Save", ::save)
        }
        add("controls.selectionToolbar.shrink", "CalculatorSubtract") { mask.focus = mask.focus.scale(1f / 1.2f) }
        add("controls.selectionToolbar.enlarge", "CalculatorAddition") { mask.focus = mask.focus.scale(1.2f) }
        add("board.toolbar.more", "More", ::options)
        add("app.spotlight.exitSpotlight", "Cancel", ::close)
        val barParams = FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT,
            Gravity.CENTER_HORIZONTAL or Gravity.BOTTOM)
        barParams.setMargins(0, activity.dp(8), 0, activity.dp(8))
        content.addView(controls, barParams)
        mask.contentDescription = tr("app.window.spotlight")
        mask.focus = previous?.focus ?: FocusRegion()
        mask.shade = previous?.shade ?: 182
        window.setContentView(content)
        window.window?.setLayout(MATCH_PARENT, MATCH_PARENT)
    }

    private fun save() {
        val focus = surface?.focus ?: return
        val added = sequence.add(focus)
        host.message(if (added) tr("app.notice.focusRegion.saved", ui.strings.number(sequence.size), sequence.size)
            else tr("app.notice.focusRegion.limit", FocusSequence.MAX))
    }

    private fun step(forward: Boolean) {
        val mask = surface ?: return
        mask.focus = sequence.step(forward) ?: return host.message(tr("app.notice.focusRegion.none"))
        host.message(tr("app.notice.focusRegion.switched", ui.strings.number(sequence.index + 1),
            sequence.index + 1, sequence.size))
    }

    private fun options() {
        val mask = surface ?: return
        settings?.dismiss()
        val next = InkSheet(ui, tr("app.window.spotlight"), host.layout)
        settings = next
        next.apply {
            choices(
                InkChoice(tr("app.spotlight.circle"), selected = !mask.focus.rectangle) {
                    mask.focus = mask.focus.copy(rectangle = false)
                    dismiss()
                },
                InkChoice(tr("app.spotlight.rectangle"), selected = mask.focus.rectangle) {
                    mask.focus = mask.focus.copy(rectangle = true)
                    dismiss()
                }
            )
            slider(tr("app.spotlight.maskDarker"), mask.shade * 100 / 255, 10..100) {
                mask.shade = it * 255 / 100
            }
            section(tr("app.notice.focusRegion.title"))
            choices(
                InkChoice(tr("app.spotlight.previousRegion"), enabled = sequence.size > 0) { step(false); dismiss() },
                InkChoice(tr("app.spotlight.nextRegion"), enabled = sequence.size > 0) { step(true); dismiss() },
                InkChoice(tr("app.spotlight.saveRegion"), "Save") { save(); dismiss() },
                InkChoice(tr("dialogs.common.delete"), "Delete", enabled = sequence.size > 0, color = ui.danger) {
                    mask.focus = sequence.remove() ?: FocusRegion()
                    dismiss()
                }
            )
            onClose = { if (settings === next) settings = null }
            show()
        }
    }

    override fun close() {
        settings?.dismiss()
        settings = null
        dialog?.dismiss()
        dialog = null
        surface = null
        sequence = FocusSequence()
    }
}

internal class SpotlightMask @JvmOverloads constructor(
    context: Context, private val onMove: (Float) -> Unit = {}
) : View(context) {
    private val path = Path()
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val box = RectF()
    private var scaling = false
    var focus = FocusRegion()
        set(value) {
            field = value
            onMove(value.y)
            invalidate()
        }
    var shade = 182
        set(value) { field = value.coerceIn(25, 255); invalidate() }

    private val pinch = ScaleGestureDetector(context, object : ScaleGestureDetector.SimpleOnScaleGestureListener() {
        override fun onScale(detector: ScaleGestureDetector): Boolean {
            if (width <= 0 || height <= 0) return false
            val factor = detector.scaleFactor
            if (!factor.isFinite() || factor <= 0f) return false
            focus = focus.scale(factor).copy(x = detector.focusX / width, y = detector.focusY / height)
            return true
        }
    }).apply { isQuickScaleEnabled = false }

    fun move(dx: Float, dy: Float) {
        if (width <= 0 || height <= 0) return
        val projected = focus.project(width, height)
        focus = focus.copy(x = projected.x / width + dx, y = projected.y / height + dy)
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (width <= 0 || height <= 0) return false
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> scaling = false
            MotionEvent.ACTION_POINTER_DOWN -> scaling = true
        }
        pinch.onTouchEvent(event)
        if (!scaling && (event.actionMasked == MotionEvent.ACTION_DOWN || event.actionMasked == MotionEvent.ACTION_MOVE)) {
            focus = focus.copy(x = (event.x / width).coerceIn(0f, 1f), y = (event.y / height).coerceIn(0f, 1f))
        }
        if (!scaling && event.actionMasked == MotionEvent.ACTION_UP) performClick()
        return true
    }

    override fun performClick() = super.performClick()

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val area = focus.project(width, height)
        box.set(area.x - area.rx, area.y - area.ry, area.x + area.rx, area.y + area.ry)
        path.rewind()
        path.fillType = Path.FillType.EVEN_ODD
        path.addRect(0f, 0f, width.toFloat(), height.toFloat(), Path.Direction.CW)
        if (focus.rectangle) path.addRoundRect(box, 12f, 12f, Path.Direction.CW)
        else path.addOval(box, Path.Direction.CW)
        paint.color = Color.argb(shade, 0, 0, 0)
        canvas.drawPath(path, paint)
    }
}
