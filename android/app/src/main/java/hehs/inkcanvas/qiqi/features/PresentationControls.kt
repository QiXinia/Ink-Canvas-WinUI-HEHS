package hehs.inkcanvas.qiqi.features

import android.animation.ValueAnimator
import android.graphics.Color
import android.os.Build
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.WindowInsets
import android.view.WindowInsetsController
import android.view.WindowManager
import android.view.animation.DecelerateInterpolator
import android.widget.FrameLayout
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkChoice
import hehs.inkcanvas.qiqi.dp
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
    val bar = ui.row().apply { visibility = View.GONE }
    var active = false
        private set

    fun show(value: Boolean) {
        if (active == value) return
        active = value
        dialog.window?.let { window ->
            if (value) window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
            else window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
            window.setDimAmount(if (value) 1f else .32f)
            if (Build.VERSION.SDK_INT >= 30) {
                window.insetsController?.apply {
                    if (value) {
                        systemBarsBehavior = WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
                        hide(WindowInsets.Type.systemBars())
                    } else show(WindowInsets.Type.systemBars())
                }
            } else {
                @Suppress("DEPRECATION")
                window.decorView.systemUiVisibility = if (value) View.SYSTEM_UI_FLAG_FULLSCREEN or
                    View.SYSTEM_UI_FLAG_HIDE_NAVIGATION or View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY else View.SYSTEM_UI_FLAG_VISIBLE
            }
        }
        header.visibility = if (value) View.GONE else View.VISIBLE
        footer.visibility = header.visibility
        bar.visibility = if (value) View.VISIBLE else View.GONE
        image.background = ui.round(if (value) Color.BLACK else ui.card, if (value) 0 else 10)
        preview.resetZoom()
        fit()
    }

    fun fit() {
        stopTransition()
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
        fun control(item: InkChoice) {
            val button = ui.action(item.title, item.glyph, caption = false, selected = item.selected,
                enabled = item.enabled, action = item.click)
            bar.addView(button, side, side)
        }
        control(InkChoice(host.str("app.courseware.exitPresentation"), "ReturnToWindow", click = leave))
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
            bar.addView(counter, activity.dp(if (roomy && progress.isNotEmpty()) 208 else (width - 240).coerceIn(54, 97)), side)
        }
        val revealing = stage < state.page.steps
        control(InkChoice(host.str(if (revealing) "app.courseware.nextAnimation" else "app.courseware.nextPage"),
            if (revealing) "Play" else "ChevronRight", selected = revealing,
            enabled = ready && state.advance(stage) != null, click = next))
        control(ui.annotationAction(annotated, ready, annotate))
        if (roomy) for (item in contextual) control(item.copy(enabled = ready))
        control(InkChoice(host.str("board.more.title"), "More", enabled = ready, click = more))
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
