package hehs.inkcanvas.qiqi

import kotlin.math.min

/** Dimensions are available dp after system insets, including split screen and freeform windows. */
internal enum class CanvasLayout { PHONE, SIDE, TABLET, WIDE }

internal data class BoardLayout(
    val mode: CanvasLayout,
    val width: Int,
    val height: Int,
    val button: Int,
    val margin: Int,
) {
    val tablet get() = mode == CanvasLayout.TABLET || mode == CanvasLayout.WIDE
    val side get() = mode == CanvasLayout.SIDE
    val wide get() = mode == CanvasLayout.WIDE
    val compact get() = width < MobileSizing.NARROW_EDGE
    val panelWidth get() = min(width - 2 * margin, if (tablet) 440 else 400).coerceAtLeast(1)
    val panelHeight get() = (height - 2 * margin).coerceAtLeast(1)
    val barCapacity get() = (((if (side) height else width) - 2 * margin - 2 * MobileSizing.RAIL_PADDING) / button).coerceAtLeast(1)

    companion object {
        fun forSize(width: Int, height: Int): BoardLayout {
            val mode = when {
                height < MobileSizing.TABLET_HEIGHT && width > height -> CanvasLayout.SIDE
                width >= MobileSizing.WIDE_WIDTH && height >= MobileSizing.WIDE_HEIGHT -> CanvasLayout.WIDE
                width >= MobileSizing.TABLET_WIDTH && height >= MobileSizing.TABLET_HEIGHT -> CanvasLayout.TABLET
                else -> CanvasLayout.PHONE
            }
            val margin = if (min(width, height) < MobileSizing.NARROW_EDGE) MobileSizing.NARROW_MARGIN else MobileSizing.MARGIN
            val button = if (mode == CanvasLayout.WIDE) MobileSizing.WIDE_TOOL else MobileSizing.TOOL
            return BoardLayout(mode, width, height, button, margin)
        }
    }
}
