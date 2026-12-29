package hehs.inkcanvas.qiqi

import android.app.Activity
import android.app.Dialog
import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.SystemClock
import android.view.MotionEvent
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.widget.Button
import android.widget.LinearLayout
import android.widget.TextView
import hehs.inkcanvas.qiqi.board.BoardFile
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.Deck
import hehs.inkcanvas.qiqi.board.InkBoard
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import java.io.File
import java.util.concurrent.Executors
import org.json.JSONArray
import org.json.JSONObject

/** Render the live board and its export on-device, with only generated ink in the probe package. */
internal class ScreenMorphProbe(private val activity: Activity) : AutoCloseable {
    private val dialog = Dialog(activity, android.R.style.Theme_Material_Light_NoActionBar)
    private val status = TextView(activity)
    private val board = InkBoard(activity)
    private val replay = Button(activity).apply { text = "Replay ink animation" }
    private val worker = Executors.newSingleThreadExecutor()
    private val snapshots = ArrayList<Pair<String, Bitmap>>(4)
    private var frames = JSONArray()
    private var initial = 0L
    private var selectedAt = 0L
    private var pointerDown = 0L
    private var drewDuringMorph = false
    private var noJump = false
    private var live: Stroke? = null
    private var target: Stroke? = null
    private val drawFrame = Runnable(::tick)

    fun show() {
        dialog.setContentView(LinearLayout(activity).apply {
            orientation = LinearLayout.VERTICAL
            addView(replay)
            addView(status)
            addView(board, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        })
        dialog.setOnDismissListener { pause() }
        dialog.show()
        dialog.window?.setLayout(MATCH_PARENT, MATCH_PARENT)
        replay.setOnClickListener { start() }
        board.post { if (dialog.isShowing && board.width > 0) start() }
    }

    private fun start() {
        if (initial != 0L || board.width == 0) return
        replay.isEnabled = false
        status.text = "Synthetic handwriting replay"
        board.tool = InkTool.PEN
        board.editor.load(BoardFile(main = Deck(listOf(BoardPage(viewport = Vec(360f, 280f))))))
        val points = listOf(Vec(62f, 60f), Vec(96f, 153f), Vec(130f, 84f), Vec(171f, 118f))
        val stroke = Stroke(points.mapIndexed { index, point ->
            Sample(point, width = 2.4f + index * .7f, pressure = .3f + index * .2f, time = index * 9L, hasPressure = true)
        }, InkStyle(0xff234975.toInt()))
        check(board.editor.append(stroke))
        val before = board.editor.exportStrokes(false).single()
        val refinedY = listOf(68f, 128f, 98f, 130f)
        val online = before.copy(samples = before.samples.mapIndexed { i, sample -> sample.copy(pos = Vec(sample.pos.x, refinedY[i])) })
        drewDuringMorph = false
        noJump = false
        frames = JSONArray()
        selectedAt = 0L
        pointerDown = 0L
        live = online
        target = online
        initial = SystemClock.uptimeMillis()
        replace(online, automatic = true)
        board.postOnAnimation(drawFrame)
    }

    private fun replace(stroke: Stroke, automatic: Boolean) {
        val changes = mapOf(stroke.id to stroke)
        check(board.editor.replaceHandwriting(changes, automatic) { board.smartPreview.begin(it, changes, automatic) })
    }

    private fun tick() {
        if (!dialog.isShowing || initial == 0L) return
        val now = SystemClock.uptimeMillis()
        val stroke = target ?: return
        val phaseStart = if (selectedAt == 0L) initial else selectedAt
        val elapsed = now - phaseStart
        val current = board.smartPreview.frame()?.samples?.invoke(stroke)
        frames.put(JSONObject().put("phase", if (selectedAt == 0L) "online" else "selection")
            .put("elapsedMs", elapsed).put("visible", current != null).put("sampleY", (current ?: stroke.samples)[1].pos.y))
        if (selectedAt == 0L && elapsed in 32..100 && pointerDown == 0L) {
            pointerDown = now
            touch(MotionEvent.ACTION_DOWN, 205f, 139f, now)
            drewDuringMorph = board.smartPreview.frame()?.samples?.invoke(stroke) != null
        }
        if (current != null && elapsed in 55..135) capture(if (selectedAt == 0L) "online" else "selection")
        if (selectedAt == 0L && elapsed >= 110) {
            if (pointerDown != 0L) {
                touch(MotionEvent.ACTION_MOVE, 254f, 161f, now)
                touch(MotionEvent.ACTION_UP, 280f, 144f, now)
                pointerDown = 0L
            }
            check(board.editor.selectPoint(stroke.samples[1].pos, 8f))
            val end = stroke.copy(samples = stroke.samples.map { it.copy(pos = it.pos + Vec(38f, -27f)) })
            selectedAt = SystemClock.uptimeMillis()
            replace(end, automatic = false)
            val begins = board.smartPreview.frame()?.samples?.invoke(end)
            noJump = current != null && begins != null && current.indices.all { i -> current[i].pos.distance(begins[i].pos) < 2f }
            target = end
        } else if (selectedAt != 0L && elapsed >= 230) {
            finishTrace(stroke)
            return
        }
        board.postOnAnimation(drawFrame)
    }

    private fun touch(action: Int, x: Float, y: Float, now: Long) {
        val pixel = board.worldToScreen(Vec(x, y))
        val event = MotionEvent.obtain(pointerDown, now, action, pixel.x, pixel.y, 0)
        try { board.dispatchTouchEvent(event) } finally { event.recycle() }
    }

    private fun capture(name: String) {
        if (snapshots.any { it.first == name }) return
        val scale = 420f / board.width
        val bitmap = Bitmap.createBitmap(420, (board.height * scale).toInt().coerceAtLeast(1), Bitmap.Config.ARGB_8888)
        val canvas = Canvas(bitmap)
        canvas.scale(scale, scale)
        board.draw(canvas)
        snapshots += name to bitmap
        if (name == "selection") snapshots += "export" to board.snapshot().exportPageBitmap(0, 360, 280)
    }

    private fun finishTrace(final: Stroke) {
        val done = board.editor.exportStrokes(false).first { it.id == final.id }
        val committed = done === final && board.smartPreview.frame() == null && board.editor.page.elements.size == 2
        val previousExport = snapshots.firstOrNull { it.first == "export" }?.second
        val exported = board.snapshot().exportPageBitmap(0, 360, 280)
        val stableExport = exported.sameAs(previousExport)
        exported.recycle()
        capture("final")
        board.undo()
        val history = board.editor.exportStrokes(true).first { it.id == final.id } === live
        board.redo()
        val visibleHit = testVisibleSelection(final)
        val trace = JSONObject().put("frames", frames).put("continuedWriting", drewDuringMorph)
            .put("retargetNoJump", noJump).put("committed", committed).put("undoKeptOnlineGeometry", history)
            .put("activeAndFinishedExportsMatch", stableExport).put("visibleSelectionHitAndCancel", visibleHit)
        val images = snapshots.toList()
        snapshots.clear()
        val folder = File(activity.cacheDir, "smartscript-morph").apply { mkdirs() }
        worker.execute {
            try {
                for ((name, image) in images) File(folder, "$name.png").outputStream().use {
                    image.compress(Bitmap.CompressFormat.PNG, 100, it)
                }
                File(folder, "metrics.json").writeText(trace.toString(2))
            } finally { images.forEach { it.second.recycle() } }
        }
        initial = 0L
        status.text = if (committed && noJump && history && drewDuringMorph && stableExport && visibleHit)
            "Morph replay passed" else "Morph replay incomplete"
        replay.isEnabled = true
    }

    private fun testVisibleSelection(original: Stroke): Boolean {
        board.tool = InkTool.SELECT
        check(board.editor.selectPoint(original.samples[1].pos, 8f))
        val moved = original.copy(samples = original.samples.map { it.copy(pos = it.pos + Vec(100f, 116f)) })
        replace(moved, automatic = false)
        // Paint the still-visible selection before tapping its centre, outside the committed shape.
        val image = Bitmap.createBitmap(board.width, board.height, Bitmap.Config.ARGB_8888)
        try { board.draw(Canvas(image)) } finally { image.recycle() }
        val point = original.bounds.center
        check(point !in moved.bounds)
        val now = SystemClock.uptimeMillis()
        pointerDown = now
        touch(MotionEvent.ACTION_DOWN, point.x, point.y, now)
        touch(MotionEvent.ACTION_MOVE, point.x + 15f, point.y + 12f, now + 2)
        touch(MotionEvent.ACTION_CANCEL, point.x + 15f, point.y + 12f, now + 4)
        pointerDown = 0L
        val kept = board.editor.selection == setOf(moved.id) && board.editor.exportStrokes(false).singleOrNull() === moved
        board.undo()
        return kept && board.editor.exportStrokes(false).singleOrNull() === original
    }

    fun pause() {
        initial = 0L
        board.removeCallbacks(drawFrame)
        board.smartPreview.clear()
        snapshots.forEach { it.second.recycle() }
        snapshots.clear()
        replay.isEnabled = true
    }

    override fun close() {
        pause()
        dialog.dismiss()
        worker.shutdown()
    }
}
