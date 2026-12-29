package hehs.inkcanvas.qiqi.features

import android.animation.ValueAnimator
import android.graphics.Color
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.WindowManager
import android.view.animation.DecelerateInterpolator
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkChoice
import hehs.inkcanvas.qiqi.dp
import hehs.inkcanvas.qiqi.paperInset
import hehs.inkcanvas.qiqi.toolbarLabelsEnabled
import java.text.NumberFormat
import java.util.Locale

/** Fullscreen reuses the reader's actual page and ink surface, including the undo history. */
internal class PresentationControls(
    private val host: FeatureHost,
    private val dialog: FeatureWindow,
    private val preview: PagePreview,
    private val image: FrameLayout,
    private val header: View,
    private val footer: View
) {
    private val activity = host.activity
    private val ui = host.ui
    private val numbers = NumberFormat.getIntegerInstance(Locale.forLanguageTag(ui.strings.tag))
        .apply { isGroupingUsed = false }
    val bar = ui.row().apply {
        visibility = View.GONE
        setBackgroundColor(ui.card)
    }
    var active = false
        private set

    fun show(value: Boolean) {
        if (active == value) return
        active = value
        dialog.window?.let { window ->
            if (value) window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON or
                WindowManager.LayoutParams.FLAG_DIM_BEHIND)
            else window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
            window.setDimAmount(if (value) 1f else 0f)
        }
        dialog.immersive = value
        header.visibility = if (value) View.GONE else View.VISIBLE
        footer.visibility = header.visibility
        bar.visibility = if (value) View.VISIBLE else View.GONE
        image.background = if (value) ui.round(Color.BLACK, 0) else ui.round(ui.card, 6, ui.border)
        preview.resetZoom()
        fit()
    }

    fun fit() {
        stopTransition()
        preview.setPaperInset(if (active) 0 else host.layout.paperInset)
        if (active) {
            dialog.window?.setLayout(MATCH_PARENT, MATCH_PARENT)
            dialog.panel.setPadding(0, 0, 0, 0)
            dialog.panel.setBackgroundColor(ui.surface)
        } else dialog.fit()
    }

    /** A compact phone has five touch targets and one page counter. On wider windows add
     * contextual controls for the speaker, while keeping every action within reach in More. */
    fun render(
        state: OfficeView, stage: Int, ready: Boolean, annotated: Boolean,
        leave: () -> Unit, previous: () -> Unit, jump: () -> Unit, next: () -> Unit,
        annotate: () -> Unit, contextual: List<InkChoice>, more: () -> Unit
    ) {
        bar.removeAllViews()
        val width = host.layout.width
        val side = activity.dp(48)
        val roomy = width >= 660
        // Reserve the same centre for navigation even when the next slide has a different set
        // of animations, audio or notes. A second tap must still hit the same control.
        val counterWidth = if (roomy) 208 else (width - 240).coerceIn(54, 97)
        val space = (width - counterWidth - 96) / 2
        fun group(edge: Int): LinearLayout {
            if (!roomy) return bar
            val row = ui.row().apply { gravity = edge or Gravity.CENTER_VERTICAL }
            bar.addView(row, LinearLayout.LayoutParams(0, side, 1f))
            return row
        }
        fun control(item: InkChoice, parent: LinearLayout = bar, available: Int = 48, label: String = item.title) {
            val caption = activity.toolbarLabelsEnabled && available >= 96 &&
                activity.resources.configuration.fontScale <= 1.45f
            val button = ui.action(label, item.glyph, caption = caption, selected = item.selected,
                enabled = item.enabled, action = item.click)
            button.contentDescription = item.title
            button.tooltipText = item.title
            if (caption) (button.getChildAt(button.childCount - 1) as? TextView)?.apply {
                maxLines = 2
                setAutoSizeTextTypeUniformWithConfiguration(10, 14, 1, TypedValue.COMPLEX_UNIT_SP)
            }
            parent.addView(button, if (caption) activity.dp(available.coerceAtMost(132)) else side, side)
        }
        val leading = group(Gravity.START)
        val exitWidth = (space - contextual.size * 48).coerceAtMost(132)
        control(InkChoice(host.str("app.courseware.exitPresentation"), "ReturnToWindow", click = leave),
            leading, if (roomy) exitWidth else 48)
        if (roomy && contextual.isNotEmpty()) {
            val cell = (space - exitWidth.coerceAtLeast(48)) / contextual.size
            for (item in contextual) control(item.copy(enabled = ready && item.enabled), leading, cell)
        }
        control(InkChoice(host.str("app.courseware.previousPage"), "ChevronLeft",
            enabled = ready && state.index > 0, click = previous))
        if (width >= 294) {
            val page = listOf(state.index + 1, state.count).joinToString(" / ") { numbers.format(it) }
            val progress = if (state.page.steps > 0) {
                val step = listOf(stage, state.page.steps).joinToString("/") { numbers.format(it) }
                host.str("app.courseware.animation", step)
            } else ""
            val title = if (progress.isEmpty()) page else listOf(page, progress).joinToString(if (roomy) "   ·   " else "\n")
            val counter = ui.label(title, 15f, ui.accent, true).apply {
                background = ui.clickable(ui.highlight)
                gravity = Gravity.CENTER
                maxLines = if (roomy) 1 else 2
                setAutoSizeTextTypeUniformWithConfiguration(9, 15, 1, TypedValue.COMPLEX_UNIT_SP)
                contentDescription = listOf(host.str("app.courseware.page"), title).joinToString(" ")
                isFocusable = true
                setOnClickListener { jump() }
                isEnabled = ready
            }
            bar.addView(counter, activity.dp(counterWidth), side)
        }
        val revealing = stage < state.page.steps
        control(InkChoice(host.str(if (revealing) "app.courseware.nextAnimation" else "app.courseware.nextPage"),
            if (revealing) "Play" else "ChevronRight", selected = revealing,
            enabled = ready && state.advance(stage) != null, click = next))
        val trailing = group(Gravity.END)
        val penWidth = if (roomy) (space - 48).coerceAtMost(132) else 48
        val annotation = ui.annotationAction(annotated, ready, annotate)
        control(annotation, trailing, penWidth, if (annotated) host.str("modules.geometry.workbench.done") else annotation.title)
        control(InkChoice(host.str("board.more.title"), "More", enabled = ready, click = more),
            trailing, if (roomy) (space - penWidth).coerceAtMost(104) else 48)
    }

    fun stopTransition() {
        preview.animate().cancel()
        preview.alpha = 1f
        preview.translationX = 0f
        preview.translationY = 0f
    }

    /** Animate one composite View so the pen never drifts relative to the moving slide. */
    fun transition(effect: SlideTransition?) {
        stopTransition()
        if (effect == null || !ValueAnimator.areAnimatorsEnabled() || preview.width == 0) return
        preview.alpha = 0f
        preview.translationX = preview.width * effect.horizontal
        preview.translationY = preview.height * effect.vertical
        preview.animate().alpha(1f).translationX(0f).translationY(0f)
            .setInterpolator(DecelerateInterpolator()).setDuration(effect.duration).start()
    }
}
