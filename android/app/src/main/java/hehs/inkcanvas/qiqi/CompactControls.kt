package hehs.inkcanvas.qiqi

import kotlin.math.min

/** Reserve real touch targets before assigning any remaining space to page numbers. */
internal data class PhoneHeaderSlots(
    val pageWidth: Int, val undo: Boolean, val redo: Boolean, val addPage: Boolean,
    val pageTurns: Boolean, val share: Boolean,
) {
    val buttons get() = 2 + listOf(share, undo, redo, addPage).count { it } + if (pageTurns) 2 else 0
    val required get() = buttons * MobileSizing.TOOL + pageWidth + 2 * MobileSizing.RAIL_PADDING
}

internal val BoardLayout.phoneHeaderWidth get() = width - 2 * margin - if (side) 70 else 0

internal fun BoardLayout.phoneHeaderSlots(multiplePages: Boolean = false): PhoneHeaderSlots {
    val target = MobileSizing.TOOL
    val actionWidth = phoneHeaderWidth - 2 * MobileSizing.RAIL_PADDING
    // Back, file and undo stay visible. Show both directions together when they fit.
    val pageTurns = multiplePages && actionWidth >= 6 * target
    val share = actionWidth >= (if (pageTurns) 7 else 4) * target
    val fixed = 2 + (if (share) 1 else 0) + (if (pageTurns) 2 else 0)
    val minimumNumber = if (pageTurns) target else 62
    val page = actionWidth >= (fixed + 1) * target + minimumNumber
    val slots = (actionWidth - if (page) minimumNumber else 0) / target
    val extra = (slots - fixed).coerceIn(0, 3)
    val pageWidth = if (page) min(92, actionWidth - (fixed + extra) * target) else 0
    return PhoneHeaderSlots(pageWidth, undo = extra >= 1, redo = extra >= 3,
        addPage = extra >= 2, pageTurns = pageTurns, share = share)
}

internal data class WritingHeaderSlots(val swatches: Int, val pageTurns: Boolean)

/** Reserve Back, the drawing tools, Undo, More, the page number and its separators before optional controls. */
internal fun BoardLayout.compactWritingSlots(showShape: Boolean): WritingHeaderSlots {
    val action = MobileSizing.TOOL
    val available = width - 2 * (margin + MobileSizing.RAIL_PADDING)
    val fixed = (if (showShape) 7 else 6) * action + 66 + 3 * 5
    val pageTurns = available >= fixed + 2 * action
    val colors = ((available - fixed - if (pageTurns) 2 * action else 0) / action).coerceIn(0, 2)
    return WritingHeaderSlots(colors, pageTurns)
}

internal val BoardLayout.readerInset get() = if (tablet) 12 else 5
internal val BoardLayout.readerWidth get() = width - readerInset * 2
internal val BoardLayout.readerHeight get() = height - 8
internal val BoardLayout.shortReader get() = readerHeight < 300
internal val BoardLayout.inlinePdfPen get() = readerWidth >= 5 * MobileSizing.TOOL
internal val BoardLayout.readerCapacity get() = (readerWidth / MobileSizing.TOOL).coerceAtLeast(1)
internal val BoardLayout.compactSelection get() = !tablet && (height < 332 || (width < 300 && !side))
