package hehs.inkcanvas.qiqi

import kotlin.math.min

/** Reserve real touch targets before assigning any remaining space to page numbers. */
internal data class PhoneHeaderSlots(
    val pageWidth: Int, val undo: Boolean, val redo: Boolean, val addPage: Boolean
) {
    val buttons get() = 2 + listOf(undo, redo, addPage).count { it }
    val required get() = buttons * MobileSizing.TOOL + pageWidth + 2 * MobileSizing.RAIL_PADDING
}

internal val BoardLayout.phoneHeaderWidth get() = width - 2 * margin - if (side) 70 else 0

internal fun BoardLayout.phoneHeaderSlots(): PhoneHeaderSlots {
    val target = MobileSizing.TOOL
    val available = phoneHeaderWidth - 2 * MobileSizing.RAIL_PADDING
    val minimumNumber = 62
    val page = available >= 3 * target + minimumNumber
    val slots = (available - if (page) minimumNumber else 0) / target
    val extra = (slots - 2).coerceIn(0, 3)
    val pageWidth = if (page) min(92, available - (2 + extra) * target) else 0
    return PhoneHeaderSlots(pageWidth, extra >= 1, extra >= 2, extra >= 3)
}

internal val BoardLayout.readerWidth get() = width - if (tablet) 52 else 10
internal val BoardLayout.readerHeight get() = height - if (tablet) 52 else 10
internal val BoardLayout.shortReader get() = readerHeight < 300
internal val BoardLayout.inlinePdfPen get() = readerWidth >= 5 * MobileSizing.TOOL
internal val BoardLayout.readerCapacity get() = (readerWidth / MobileSizing.TOOL).coerceAtLeast(1)
internal val BoardLayout.compactSelection get() = !tablet && (height < 332 || (width < 300 && !side))
