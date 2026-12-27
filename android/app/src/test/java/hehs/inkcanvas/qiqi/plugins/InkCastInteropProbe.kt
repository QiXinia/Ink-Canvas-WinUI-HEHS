package hehs.inkcanvas.qiqi.plugins

import hehs.inkcanvas.qiqi.board.ShapeSource
import java.io.File
import java.util.Base64
import kotlin.math.sqrt

/** Headless JVM probe invoked by tools/check-inkcast-interop.ps1. */
fun main(args: Array<String>) {
    val pages = args.singleOrNull() in listOf("pages", "scanPages")
    if (pages || args.size == 3 && args[0] in listOf("connect", "scan", "small")) {
        val line = requireNotNull(readlnOrNull())
        val peer = if (args[0] == "connect" || args[0] == "pages") InkCastInvitation.parse(line) else {
            // Only the module matrix travels through an anonymous pipe, never a file or a log.
            val grid = Base64.getDecoder().decode(line)
            val cells = sqrt(grid.size.toDouble()).toInt()
            check(cells * cells == grid.size)
            val width = if (args[0] == "small") 176 else 320
            val height = if (args[0] == "small") 144 else 240
            val side = height - 12
            val pixels = IntArray(width * height) { i ->
                val x = i % width - (width - side) / 2
                val y = i / width - (height - side) / 2
                if (x in 0 until side && y in 0 until side && grid[(y * cells / side) * cells + x * cells / side] == 0.toByte())
                    0xff151515.toInt() else 0xfff6f6f6.toInt()
            }
            try { InkCastScanner.decode(width, height, pixels) } finally { pixels.fill(0) }
        }
        require(pages == (peer.mode == InkCastMode.PAGES))
        if (pages) {
            // Ticket and challenge use anonymous pipes, never command line arguments.
            InkCastConnection().use { connection ->
                var state = connection.openPages(peer) { number -> println(number) }
                while (true) {
                    println("{\"Version\":2,\"Type\":\"pages\",\"Index\":${state.index}," +
                        "\"Count\":${state.count},\"Busy\":${state.busy}}")
                    val action = readlnOrNull() ?: break
                    if (action == "quit") break
                    require(action in listOf("-1", "0", "1"))
                    Thread.sleep(InkCastPageState.MIN_STEP_MS)
                    state = connection.page(action.toInt())
                }
            }
            return
        }
        val outgoing = if (peer.mode == InkCastMode.PUSH)
            InkCastAction.encode(File(args[1]).inputStream().use(InkCastAction::read)) else null
        val received = InkCastConnection().use { it.exchange(peer, outgoing) { number -> println(number) } }
        if (received != null) File(args[2]).writeBytes(InkCastAction.encode(received))
        return
    }
    require(args.size == 3 && args[0] == "edit")
    val strokes = File(args[1]).inputStream().use(InkCastAction::read).toMutableList()
    check(strokes.size == 5 && strokes.sumOf { it.samples.size } == 19)
    check(strokes[4].style.seed == 1949 && strokes[3].samples[1].hasPressure)
    strokes[1] = strokes[1].copy(
        style = strokes[1].style.copy(color = 0xffa21caf.toInt()),
        source = ShapeSource("private", "test", "never-export-me")
    )
    File(args[2]).writeBytes(InkCastAction.encode(strokes))
}
