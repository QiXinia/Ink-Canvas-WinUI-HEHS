package hehs.inkcanvas.qiqi

import android.app.Activity
import android.graphics.Color
import android.graphics.Rect
import android.os.Build
import android.view.RoundedCorner
import android.view.View
import android.view.Window
import android.view.WindowInsets
import android.view.WindowManager
import androidx.window.layout.FoldingFeature
import androidx.window.layout.WindowInfoTracker
import kotlin.math.ceil
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.catch
import kotlinx.coroutines.launch

internal data class SafeEdges(val left: Int = 0, val top: Int = 0, val right: Int = 0, val bottom: Int = 0) {
    fun union(other: SafeEdges) = SafeEdges(maxOf(left, other.left), maxOf(top, other.top),
        maxOf(right, other.right), maxOf(bottom, other.bottom))
}

/** A fold pane can already be clear of one or more system gesture edges. */
internal fun toolbarGestureMargins(window: Rect, pane: Rect, gestures: SafeEdges) = SafeEdges(
    (gestures.left - (pane.left - window.left).coerceAtLeast(0)).coerceAtLeast(0),
    (gestures.top - (pane.top - window.top).coerceAtLeast(0)).coerceAtLeast(0),
    (gestures.right - (window.right - pane.right).coerceAtLeast(0)).coerceAtLeast(0),
    (gestures.bottom - (window.bottom - pane.bottom).coerceAtLeast(0)).coerceAtLeast(0),
)

@Suppress("DEPRECATION")
internal fun WindowInsets.workspaceGestureEdges(): SafeEdges {
    val gestures = when {
        Build.VERSION.SDK_INT >= 30 -> getInsets(WindowInsets.Type.systemGestures())
        Build.VERSION.SDK_INT >= 29 -> systemGestureInsets
        else -> return SafeEdges()
    }
    return SafeEdges(gestures.left, gestures.top, gestures.right, gestures.bottom)
}

/** Legacy windows can report an empty inset dispatch even while the status bar covers the view.
 * Both rectangles use screen coordinates. Ignore the bottom edge because it can include a keyboard. */
internal fun legacyVisibleEdges(pane: Rect, frame: Rect): SafeEdges {
    if (pane.isEmpty || frame.isEmpty || !Rect.intersects(pane, frame)) return SafeEdges()
    return SafeEdges((frame.left - pane.left).coerceAtLeast(0), (frame.top - pane.top).coerceAtLeast(0),
        (pane.right - frame.right).coerceAtLeast(0))
}

/** A flat crease leaves the full work area usable. An occluding or separating hinge does not. */
internal data class WorkspaceFold(val bounds: Rect, val vertical: Boolean)

internal fun workspaceRegion(width: Int, height: Int, edges: SafeEdges,
                             folds: List<WorkspaceFold>, rtl: Boolean): Rect {
    val left = edges.left.coerceIn(0, (width - 1).coerceAtLeast(0))
    val top = edges.top.coerceIn(0, (height - 1).coerceAtLeast(0))
    val safe = Rect(left, top, (width - edges.right).coerceIn(left, width),
        (height - edges.bottom).coerceIn(top, height))
    var regions = listOf(safe)
    for ((gap, vertical) in folds) {
        regions = regions.flatMap { pane ->
            when {
                vertical && gap.top <= pane.top && gap.bottom >= pane.bottom &&
                    gap.left in (pane.left + 1) until pane.right && gap.right < pane.right ->
                    listOf(Rect(pane.left, pane.top, gap.left, pane.bottom),
                        Rect(gap.right, pane.top, pane.right, pane.bottom))
                !vertical && gap.left <= pane.left && gap.right >= pane.right &&
                    gap.top in (pane.top + 1) until pane.bottom && gap.bottom < pane.bottom ->
                    listOf(Rect(pane.left, pane.top, pane.right, gap.top),
                        Rect(pane.left, gap.bottom, pane.right, pane.bottom))
                else -> listOf(pane)
            }
        }
    }
    return regions.maxWithOrNull(compareBy<Rect> { it.width().toLong() * it.height() }
        .thenBy { -it.top }.thenBy { if (rtl) it.right else -it.left }) ?: safe
}

@Suppress("DEPRECATION")
internal fun Window.drawBehindSystemBars(cutouts: Boolean = true) {
    if (Build.VERSION.SDK_INT >= 30) setDecorFitsSystemWindows(false)
    else decorView.systemUiVisibility = decorView.systemUiVisibility or View.SYSTEM_UI_FLAG_LAYOUT_STABLE or
        View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN or View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION
    statusBarColor = Color.TRANSPARENT
    navigationBarColor = Color.TRANSPARENT
    if (Build.VERSION.SDK_INT >= 29) isStatusBarContrastEnforced = false
    if (cutouts && Build.VERSION.SDK_INT >= 28) attributes = attributes.apply {
        layoutInDisplayCutoutMode = if (Build.VERSION.SDK_INT >= 30)
            WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS
        else WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES
    }
}

@Suppress("DEPRECATION")
internal fun WindowInsets.workspaceEdges(): SafeEdges {
    var bars = if (Build.VERSION.SDK_INT >= 30) {
        val insets = getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout()
            or WindowInsets.Type.mandatorySystemGestures())
        SafeEdges(insets.left, insets.top, insets.right, insets.bottom)
    } else {
        // Some Android 10 decor views consume stable insets before dispatching to content.
        // The bottom system inset can contain the IME and must not resize the drawing surface.
        var legacy = SafeEdges(maxOf(stableInsetLeft, systemWindowInsetLeft), maxOf(stableInsetTop, systemWindowInsetTop),
            maxOf(stableInsetRight, systemWindowInsetRight), stableInsetBottom)
        if (Build.VERSION.SDK_INT >= 29) {
            val mandatory = mandatorySystemGestureInsets
            legacy = legacy.union(SafeEdges(mandatory.left, mandatory.top, mandatory.right, mandatory.bottom))
        }
        legacy
    }
    if (Build.VERSION.SDK_INT >= 28) displayCutout?.let { cutout ->
        bars = bars.union(SafeEdges(cutout.safeInsetLeft, cutout.safeInsetTop,
            cutout.safeInsetRight, cutout.safeInsetBottom))
        if (Build.VERSION.SDK_INT >= 30) {
            val curved = cutout.waterfallInsets
            bars = bars.union(SafeEdges(curved.left, curved.top, curved.right, curved.bottom))
        }
    }
    if (Build.VERSION.SDK_INT < 31) return bars
    fun curve(edge: Int) = getRoundedCorner(edge)?.radius?.let { ceil(it * .293).toInt() } ?: 0
    val topLeft = curve(RoundedCorner.POSITION_TOP_LEFT)
    val topRight = curve(RoundedCorner.POSITION_TOP_RIGHT)
    val bottomLeft = curve(RoundedCorner.POSITION_BOTTOM_LEFT)
    val bottomRight = curve(RoundedCorner.POSITION_BOTTOM_RIGHT)
    return bars.union(SafeEdges(maxOf(topLeft, bottomLeft), maxOf(topLeft, topRight),
        maxOf(topRight, bottomRight), maxOf(bottomLeft, bottomRight)))
}

internal class WorkspaceInsetsController(private val activity: Activity, private val root: View) {
    private var edges = SafeEdges()
    private val location = IntArray(2)
    private val visibleFrame = Rect()
    private val onScreen = Rect()
    private var folds = emptyList<WorkspaceFold>()
    private var observation: Job? = null

    init {
        activity.window.drawBehindSystemBars()
        root.setOnApplyWindowInsetsListener { _, insets ->
            edges = insets.workspaceEdges()
            fit()
            insets
        }
        root.addOnLayoutChangeListener { _, left, top, right, bottom, oldLeft, oldTop, oldRight, oldBottom ->
            if (left != oldLeft || top != oldTop || right != oldRight || bottom != oldBottom) fit()
        }
    }

    fun start() {
        if (observation == null) observation = CoroutineScope(Dispatchers.Main.immediate).launch {
            WindowInfoTracker.getOrCreate(activity).windowLayoutInfo(activity).catch {
                folds = emptyList()
                fit()
            }.collect { info ->
                folds = info.displayFeatures.filterIsInstance<FoldingFeature>()
                    .filter { it.isSeparating || it.occlusionType == FoldingFeature.OcclusionType.FULL }
                    .map { WorkspaceFold(Rect(it.bounds), it.orientation == FoldingFeature.Orientation.VERTICAL) }
                fit()
            }
        }
        root.requestApplyInsets()
    }

    fun stop() {
        observation?.cancel()
        observation = null
    }

    fun fit() {
        // Android may dispatch its only insets before the first measurement. Apply them now
        // so a static launch screen never waits for a second layout or a touch to move its header.
        if (root.width <= 0 || root.height <= 0) {
            if (edges != SafeEdges()) applyPadding(edges)
            return
        }
        // Recover only the part still overlapping this content view. An inset already applied
        // by the decor or a parent pane must not create a second blank strip.
        val window = root.rootView
        val raw = root.rootWindowInsets
        var safe = if (raw != null && window.width > 0 && window.height > 0) {
            root.getLocationInWindow(location)
            val pane = Rect(location[0], location[1], location[0] + root.width, location[1] + root.height)
            edges.union(toolbarGestureMargins(Rect(0, 0, window.width, window.height), pane, raw.workspaceEdges()))
        } else edges
        if (Build.VERSION.SDK_INT < 30) {
            root.getLocationOnScreen(location)
            onScreen.set(location[0], location[1], location[0] + root.width, location[1] + root.height)
            root.getWindowVisibleDisplayFrame(visibleFrame)
            safe = safe.union(legacyVisibleEdges(onScreen, visibleFrame))
        }
        val area = workspaceRegion(root.width, root.height, safe, folds, root.layoutDirection == View.LAYOUT_DIRECTION_RTL)
        applyPadding(SafeEdges(area.left, area.top, root.width - area.right, root.height - area.bottom))
    }

    private fun applyPadding(value: SafeEdges) {
        if (root.paddingLeft == value.left && root.paddingTop == value.top &&
            root.paddingRight == value.right && root.paddingBottom == value.bottom) return
        root.setPadding(value.left, value.top, value.right, value.bottom)
        // A child can already have been placed before its parent's layout change listener fires.
        if (root.isInLayout) root.post { if (root.isAttachedToWindow) root.requestLayout() }
    }
}
