package hehs.inkcanvas.qiqi.board

import java.util.Locale
import java.util.UUID
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin
import kotlin.math.sqrt

enum class InkTool(internal val shapeLabel: String? = null) {
    PEN, PENCIL, INK_WASH, HIGHLIGHTER, ERASER, SELECT, LASSO, HAND,
    LINE("line"), RECTANGLE("rectangle"), ELLIPSE("ellipse"), TRIANGLE("triangle"), ARROW("arrow"), LASER,
    DASHED_LINE("dashedLine"), DOTTED_LINE("dottedLine"), PARALLEL_LINES("parallelLine"),
    COORDINATE_BOTH("coordinateBoth"), COORDINATE_X("coordinateXOneWay"), COORDINATE_Y("coordinateYOneWay"),
    COORDINATE_FIRST_QUADRANT("coordinateFirstQuadrant"), COORDINATE_3D("coordinate3D"),
    SQUARE("square"), CIRCLE("circle"), CENTER_RECTANGLE("centerRectangle"), CENTER_CIRCLE("centerCircle"),
    CENTER_ELLIPSE("centerEllipse"), DASHED_CIRCLE("dashedCircle"), CENTER_DASHED_CIRCLE("centerDashedCircle"),
    RIGHT_TRIANGLE("rightTriangle"), DIAMOND("diamond"), PARALLELOGRAM("parallelogram"), TRAPEZOID("trapezoid"),
    ROUNDED_RECTANGLE("roundedRectangle"), SUPER_ROUNDED_RECTANGLE("superRoundedRectangle"),
    ROUNDED_RECTANGLE_RING("roundedRectangleRing"),
    HYPERBOLA("hyperbola"), HYPERBOLA_FOCI("hyperbolaWithFoci"), HYPERBOLA_ASYMPTOTES("hyperbolaWithAsymptotes"),
    HYPERBOLA_FOCI_ASYMPTOTES("hyperbolaWithFociAndAsymptotes"),
    PARABOLA_VERTICAL("parabolaVertical"), PARABOLA_HORIZONTAL("parabolaHorizontal"),
    CUBOID("cuboid"), CUBE("cube"), CYLINDER("cylinder"), CONE("cone"), TETRAHEDRON("tetrahedron"),
    COORDINATE_TWO_POINT("coordinateTwoPoint"), ELLIPSE_FOCI("ellipseWithFoci"),
    CENTER_ELLIPSE_FOCI("centerEllipseWithFoci"), SECTOR("sector"),
    PARABOLA_VERTICAL_FOCUS("parabolaVerticalWithFocus"), PARABOLA_HORIZONTAL_FOCUS("parabolaHorizontalWithFocus"),
    CONE_FRUSTUM("coneFrustum"), SPHERE("sphere"), HEMISPHERE("hemisphere"),
    TRIANGULAR_PRISM("triangularPrism"), PENTAGONAL_PRISM("pentagonalPrism"), HEXAGONAL_PRISM("hexagonalPrism"),
    SQUARE_PYRAMID("squarePyramid"), TRIANGULAR_FRUSTUM("triangularFrustum"), SQUARE_FRUSTUM("squareFrustum"),
    PENTAGONAL_FRUSTUM("pentagonalFrustum"), HEXAGONAL_FRUSTUM("hexagonalFrustum"),
    SQUARE_GRID("grid"), RULED_LINES("ruledLines"), TABLE_GRID("table"), POLAR_GRID("polarGrid"),
    NUMBER_LINE("numberLine"), ISOSCELES_TRIANGLE("isoscelesTriangle"), EQUILATERAL_TRIANGLE("equilateralTriangle"),
    RIGHT_TRAPEZOID("rightTrapezoid"), CIRCULAR_ARC("circularArc"), CIRCULAR_SEGMENT("circularSegment"), POLYGON("polygon"),
}

enum class BoardBackground(internal val wireName: String) {
    WHITE("White"), BLACK("Black"), GRID("Grid"), DOTS("Grid"), RULED("Lined"),
    COORDINATE("Coordinate"), GREEN("Green"), CREAM("Cream");

    internal companion object {
        fun parse(value: String, fallback: BoardBackground) =
            entries.firstOrNull { it.wireName.equals(value, true) } ?: fallback
    }
}

/** Numeric order is shared by Windows and HarmonyOS .icink files. */
enum class InkTaper { NONE, TAIL, VELOCITY, SMOOTH, SOFT, NATURAL, CALLIGRAPHY, INK_WASH }

internal const val MAX_PAGES = 99
internal const val MAX_LAYERS = 64
internal const val MAX_POINTS = 250_000
internal const val MAX_ELEMENTS = 32_000
internal const val MAX_COORDINATE = 10_000_000f
internal const val MAX_MEDIA = 64 * 1024 * 1024

internal fun newId(): String = UUID.randomUUID().toString()

private val enbSlideIdPattern = Regex("[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}", RegexOption.IGNORE_CASE)

internal fun enbSlideId(raw: String): String? = raw.trim().takeIf {
    enbSlideIdPattern.matches(it) && it != "00000000-0000-0000-0000-000000000000"
}?.lowercase(Locale.ROOT)

/** Source paper geometry is independent of the local viewport and its magnification. */
internal data class BoardSlide(val id: String, val size: Vec)

internal fun Vec.validSlideSize() = x in 1f..100_000f && y in 1f..100_000f

internal data class Vec(val x: Float, val y: Float) {
    operator fun plus(other: Vec) = Vec(x + other.x, y + other.y)
    operator fun minus(other: Vec) = Vec(x - other.x, y - other.y)
    operator fun times(factor: Float) = Vec(x * factor, y * factor)
    fun distance(other: Vec) = hypot(x - other.x, y - other.y)
    fun length() = hypot(x, y)
    fun valid() = abs(x) <= MAX_COORDINATE && abs(y) <= MAX_COORDINATE
}

internal data class Box(val left: Float, val top: Float, val right: Float, val bottom: Float) {
    val width get() = right - left
    val height get() = bottom - top
    val center get() = Vec((left + right) * .5f, (top + bottom) * .5f)
    operator fun contains(p: Vec) = p.x in left..right && p.y in top..bottom
    fun intersects(b: Box) = left <= b.right && top <= b.bottom && right >= b.left && bottom >= b.top
    fun inflated(amount: Float) = Box(left - amount, top - amount, right + amount, bottom + amount)
    fun union(other: Box) = Box(
        min(left, other.left), min(top, other.top), max(right, other.right), max(bottom, other.bottom)
    )
    fun corners() = listOf(Vec(left, top), Vec(right, top), Vec(right, bottom), Vec(left, bottom))
    fun transformed(by: Affine): Box = corners().map { at(by(it)) }.reduce(Box::union)

    companion object {
        fun at(point: Vec) = Box(point.x, point.y, point.x, point.y)
        fun between(a: Vec, b: Vec) = at(a).union(at(b))
    }
}

/** Matrix3x2 wire order. A.then(B) means apply A first, then B. */
internal data class Affine(
    val a: Float = 1f, val b: Float = 0f, val c: Float = 0f, val d: Float = 1f,
    val x: Float = 0f, val y: Float = 0f
) {
    val determinant get() = a * d - b * c
    val scale get() = sqrt(abs(determinant))
    operator fun invoke(p: Vec) = Vec(a * p.x + c * p.y + x, b * p.x + d * p.y + y)
    fun then(next: Affine) = Affine(
        a * next.a + b * next.c, a * next.b + b * next.d,
        c * next.a + d * next.c, c * next.b + d * next.d,
        x * next.a + y * next.c + next.x, x * next.b + y * next.d + next.y
    )
    fun inverse(): Affine {
        val det = determinant
        require(det.isFinite() && abs(det) > 1e-8f) { "Singular board transform" }
        return Affine(d / det, -b / det, -c / det, a / det,
            (c * y - d * x) / det, (b * x - a * y) / det)
    }
    fun valid() = scale in 0.001f..1000f && abs(x) <= MAX_COORDINATE && abs(y) <= MAX_COORDINATE &&
        abs(a) <= 1000f && abs(b) <= 1000f && abs(c) <= 1000f && abs(d) <= 1000f

    companion object {
        val IDENTITY = Affine()
        fun translate(delta: Vec) = Affine(x = delta.x, y = delta.y)
        fun scale(factor: Float) = Affine(a = factor, d = factor)
        fun rotate(radians: Float) = Affine(cos(radians), sin(radians), -sin(radians), cos(radians))
        fun about(center: Vec, transform: Affine) =
            translate(center * -1f).then(transform).then(translate(center))

        fun fit(source: Box, destination: Box, margin: Float = 1f): Affine {
            val s = min(destination.width / max(1f, source.width),
                destination.height / max(1f, source.height)) * margin
            return translate(source.center * -1f).then(scale(s)).then(translate(destination.center))
        }
    }
}

internal data class Sample(
    val pos: Vec, val pressure: Float = .5f, val width: Float = 0f, val time: Long = 0L,
    val tiltX: Float = 0f, val tiltY: Float = 0f, val hasPressure: Boolean = false, val subMillisecond: Float = 0f,
) {
    val preciseTime get() = time.toDouble() + subMillisecond

    fun atTime(millis: Double): Sample {
        val whole = millis.toLong()
        val part = millis - whole.toDouble()
        return copy(time = whole, subMillisecond = part.toFloat())
    }
}

internal fun normalizeAngle(degrees: Float): Float = ((degrees % 360f + 540f) % 360f) - 180f

internal data class InkWash(val dryness: Float = .42f, val angle: Float = 44f, val flatness: Float = .44f)

internal data class InkStyle(
    val color: Int = 0xff101828.toInt(), val width: Float = 3f, val taper: InkTaper = InkTaper.TAIL,
    val highlighter: Boolean = false, val highlighterAlpha: Int = 96,
    val elliptical: Boolean = false, val nibRotation: Float = 0f,
    val wash: InkWash? = null, val seed: Int = 0, val writing: InkWritingOptions = InkWritingOptions.DEFAULT,
) {
    val displayColor get() = if (highlighter) (highlighterAlpha shl 24) or (color and 0xffffff) else color
    val effectiveTaper get() = if (highlighter) InkTaper.NONE else taper
}

internal data class ShapeSource(
    val group: String, val provider: String, val definition: String, val contours: List<Int> = emptyList()
)

internal data class ObjectFrame(val bounds: Box, val transform: Affine)

internal data class LabImageChange(val before: BoardFile, val after: BoardFile, val id: String)

internal sealed interface Element {
    val id: String
    val order: Long?
    val bounds: Box
    val group: String?
    fun reordered(order: Long): Element
    fun duplicated(groups: MutableMap<String, String>): Element
    fun transformed(by: Affine): Element
}

internal data class Stroke(
    val samples: List<Sample>, val style: InkStyle, val layer: Int = 0, val shape: Boolean = false,
    val source: ShapeSource? = null, val frame: ObjectFrame? = null,
    override val order: Long? = null, override val id: String = newId()
) : Element {
    override val group get() = source?.group?.ifBlank { null }
    override val bounds: Box by lazy {
        var left = Float.POSITIVE_INFINITY
        var top = Float.POSITIVE_INFINITY
        var right = Float.NEGATIVE_INFINITY
        var bottom = Float.NEGATIVE_INFINITY
        for (s in samples) {
            val r = max(.025f, s.width * .5f)
            left = min(left, s.pos.x - r)
            top = min(top, s.pos.y - r)
            right = max(right, s.pos.x + r)
            bottom = max(bottom, s.pos.y + r)
        }
        Box(left, top, right, bottom)
    }
    override fun reordered(order: Long) = copy(order = order)
    override fun duplicated(groups: MutableMap<String, String>) = copy(
        id = newId(), source = source?.let { it.copy(group = groups.getOrPut(it.group, ::newId)) }
    )

    override fun transformed(by: Affine): Stroke = transformed(by, scaleWidth = true)

    fun transformed(by: Affine, scaleWidth: Boolean): Stroke {
        val scale = if (scaleWidth) by.scale else 1f
        fun angleAfter(angle: Float): Float = kotlin.math.atan2(
            cos(angle) * by.b + sin(angle) * by.d, cos(angle) * by.a + sin(angle) * by.c)
        val nib = kotlin.math.PI.toFloat() / 4
        val wash = style.wash ?: InkWash()
        val targetStyle = style.copy(
            width = style.width * scale,
            nibRotation = if (style.elliptical) angleAfter(style.nibRotation - nib) + nib else style.nibRotation,
            wash = if (style.effectiveTaper == InkTaper.INK_WASH) {
                val direction = angleAfter(-Math.toRadians(wash.angle.toDouble()).toFloat())
                wash.copy(angle = -Math.toDegrees(direction.toDouble()).toFloat())
            } else style.wash
        )
        val transformed = samples.map { point ->
            val tx = by.a * point.tiltX + by.c * point.tiltY
            val ty = by.b * point.tiltX + by.d * point.tiltY
            val tiltLength = hypot(tx, ty)
            val f = if (tiltLength > .01f) hypot(point.tiltX, point.tiltY) / tiltLength else 1f
            point.copy(pos = by(point.pos), width = point.width * scale, tiltX = tx * f, tiltY = ty * f)
        }
        return copy(samples = transformed, style = targetStyle, source = source?.transformed(by), frame = ObjectFrame(
            frame?.bounds ?: bounds, (frame?.transform ?: Affine.IDENTITY).then(by)))
    }
}

internal enum class ObjectKind { IMAGE, VIDEO, TEXT, FORMULA }

/** Bytes are privately owned by the document, shared unchanged across snapshots and history. */
internal data class BoardObject(
    val kind: ObjectKind, val rect: Box, val transform: Affine = Affine.IDENTITY,
    val data: ByteArray? = null, val poster: ByteArray? = null, val contentType: String = "image/png",
    val name: String = "", val opacity: Float = 1f, val locked: Boolean = false,
    val text: String = "", val textSize: Float = 24f, val color: Int = 0xff101828.toInt(),
    val metadata: String? = null, val attributes: String? = null,
    override val order: Long? = null, override val id: String = newId(),
    override val group: String? = null, val isPageBackground: Boolean = false,
    val pdfSource: BoardPdfSource? = null,
) : Element {
    override val bounds by lazy { rect.transformed(transform) }
    override fun reordered(order: Long) = copy(order = order)
    override fun duplicated(groups: MutableMap<String, String>) =
        copy(id = newId(), group = group?.let { groups.getOrPut(it, ::newId) })
    override fun transformed(by: Affine) = copy(transform = transform.then(by))
}

private val pageBitmapTypes = setOf("image/png", "image/jpeg", "image/bmp", "image/gif", "image/webp")

internal fun BoardObject.coversSlide(size: Vec): Boolean =
    kind == ObjectKind.IMAGE && data?.isNotEmpty() == true && contentType.lowercase(Locale.ROOT) in pageBitmapTypes &&
        order == 0L && rect.left == 0f && rect.top == 0f && rect.right == size.x && rect.bottom == size.y &&
        transform.a == 1f && transform.b == 0f && transform.c == 0f && transform.d == 1f &&
        transform.x == 0f && transform.y == 0f && opacity == 1f

internal data class BoardPage(
    val elements: List<Element> = emptyList(), val layers: Int = 1, val layer: Int = 0,
    val paper: BoardBackground = BoardBackground.WHITE, val spacing: Float = 40f,
    val name: String = "", val viewport: Vec = Vec(0f, 0f), val view: Affine = Affine.IDENTITY,
    val slide: BoardSlide? = null,
) {
    val nextOrder get() = (elements.maxOfOrNull { it.order ?: 0L } ?: 0L).coerceAtMost(Long.MAX_VALUE - MAX_ELEMENTS) + 1L
    val pointCount by lazy { elements.sumOf { (it as? Stroke)?.samples?.size ?: 0 } }
    val mediaBytes by lazy { elements.sumOf { if (it is BoardObject) {
        (it.data?.size?.toLong() ?: 0L) + (it.poster?.size ?: 0)
    } else 0L } }
    val pdfReferences by lazy { elements.filterIsInstance<BoardObject>().mapNotNull { it.pdfSource?.reference } }
    val ordered by lazy {
        elements.sortedWith(compareBy<Element> {
            when (it) {
                is Stroke -> it.layer
                is BoardObject -> if (it.isPageBackground) -1 else 0
            }
        }.thenBy { it.order ?: 0L })
    }
    fun active(element: Element) = if (element is Stroke) element.layer == layer
        else element is BoardObject && !element.locked && layer == 0
    fun withViewport(fallback: Vec) = if (viewport.x > 0f && viewport.y > 0f) viewport else fallback
    fun frame(fallback: Vec): Box = Box.at(Vec(0f, 0f)).union(Box.at(slide?.size ?: withViewport(fallback)))
    val outputView get() = if (slide == null) view else Affine.IDENTITY
    val pageBackground by lazy {
        slide?.size?.let { size -> elements.filterIsInstance<BoardObject>().firstOrNull { it.isPageBackground && it.coversSlide(size) } }
    }

    // The canvas remains writable in the margins when a portrait board is opened on a tablet.
    // Keep that ink in previews, image exports and the PDF overlay without changing the live view
    // or the original document's page coordinates. Imported locked pages have a fixed paper size.
    private val outputBounds: Box? by lazy {
        if (slide == null && elements.any { it is BoardObject && it.locked }) null
        else elements.asSequence().map { it.bounds.transformed(outputView) }.reduceOrNull(Box::union)
    }

    fun outputFrame(fallback: Vec): Box {
        val paper = frame(fallback)
        val bounds = outputBounds ?: return paper
        if (bounds.left >= paper.left && bounds.top >= paper.top &&
            bounds.right <= paper.right && bounds.bottom <= paper.bottom) return paper
        val bleed = if (slide == null) min(paper.width, paper.height) * .025f else 16f
        return paper.union(bounds.inflated(bleed))
    }

    fun duplicate() = copy(slide = slide?.copy(id = newId()), elements = mutableMapOf<String, String>().let { groups ->
        elements.map { it.duplicated(groups) }
    })
}

internal data class Deck(val pages: List<BoardPage> = listOf(BoardPage()), val index: Int = 0) {
    val current get() = pages[index]
    fun changed(page: BoardPage) = copy(pages = pages.toMutableList().also { it[index] = page })
}

internal data class BoardFile(
    val main: Deck = Deck(), val side: Deck? = null, val inSide: Boolean = false,
    val extensions: Map<String, ByteArray> = emptyMap()
) {
    val deck get() = if (inSide) checkNotNull(side) else main
    val page get() = deck.current
    val pdfSourceBytes by lazy {
        (main.pages + side?.pages.orEmpty()).asSequence().flatMap { it.pdfReferences.asSequence() }
            .distinct().sumOf { it.length.toLong() }
    }
    fun withinLimits(): Boolean {
        val pages = main.pages + side?.pages.orEmpty()
        return pages.sumOf { it.elements.size } <= MAX_ELEMENTS && pages.sumOf { it.pointCount } <= MAX_POINTS &&
            pages.sumOf { it.mediaBytes } <= MAX_MEDIA && pdfSourceBytes <= MAX_BOARD_PDF_BYTES
    }
    fun replacing(deck: Deck) = if (inSide) copy(side = deck) else copy(main = deck)
    fun changing(page: BoardPage) = replacing(deck.changed(page))
}
