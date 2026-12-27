package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Matrix
import android.net.Uri
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.HorizontalScrollView
import android.widget.ImageView
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.board.BackgroundPages
import hehs.inkcanvas.qiqi.board.BoardImages
import hehs.inkcanvas.qiqi.board.MAX_MEDIA
import hehs.inkcanvas.qiqi.features.target
import java.io.ByteArrayOutputStream
import kotlin.math.max

/** A multi-photo import stays private and reversible until every selected page is ready. */
internal class PhotoPages(private val host: MainActivity) : AutoCloseable {
    private val ui get() = host.ui
    private val board get() = host.board
    private var sheet: InkSheet? = null
    private var selected = 0
    private var photos = mutableListOf<Photo>()
    private fun tr(key: String, vararg args: Any) = host.str(key, *args)
    private fun dp(value: Int) = host.dp(value)

    private class Photo(val data: ByteArray, var preview: Bitmap, var turns: Int = 0) {
        fun rotate() {
            turns = (turns + 1) % 4
            preview = Bitmap.createBitmap(preview, 0, 0, preview.width, preview.height,
                Matrix().apply { setRotate(90f) }, true)
        }

        /** Re-encode once after confirmation, regardless of how many times the thumbnail was turned. */
        fun normalized(): ByteArray {
            if (turns == 0) return data
            val original = checkNotNull(BoardImages.decode(data))
            try {
                val image = Bitmap.createBitmap(original, 0, 0, original.width, original.height,
                    Matrix().apply { setRotate(90f * turns) }, true)
                try {
                    val output = ByteArrayOutputStream()
                    val format = if (image.hasAlpha()) Bitmap.CompressFormat.PNG else Bitmap.CompressFormat.JPEG
                    check(image.compress(format, 93, output))
                    return output.toByteArray()
                } finally { if (image !== original) image.recycle() }
            } finally { original.recycle() }
        }
    }

    fun open(uris: List<Uri>) {
        if (uris.size > board.availableBackgroundPages) {
            host.message(tr("modules.pdf.pageRange.exceedsCapacity"))
            return
        }
        val target = host.target()
        val doc = board.snapshot().document
        host.task("board.image.insertFailed", {
            var budget = MAX_MEDIA - (doc.main.pages + doc.side?.pages.orEmpty()).sumOf { it.mediaBytes }
            uris.map { uri ->
                if (Thread.currentThread().isInterrupted) throw InterruptedException()
                check(host.acceptsDocument(uri))
                val file = stageFile(host, uri, MAX_MEDIA)
                val bytes = try { readPhoto(file) } finally { file.delete() }
                budget -= bytes.size
                if (budget < 0) throw MediaLimitException()
                val info = BoardImages.inspect(bytes)
                val longest = max(info.size.x, info.size.y)
                val options = BitmapFactory.Options().apply {
                    inSampleSize = 1
                    while (longest / inSampleSize > 320f) inSampleSize *= 2
                }
                Photo(bytes, checkNotNull(BitmapFactory.decodeByteArray(bytes, 0, bytes.size, options)))
            }
        }) { batch ->
            if (host.target() != target) host.message(tr("modules.other.visualizer.export.boardChanged"))
            else {
                close()
                photos = batch.toMutableList()
                selected = 0
                show()
            }
        }
    }

    fun layoutChanged() { if (sheet != null && photos.isNotEmpty()) show() }

    private fun show() {
        sheet?.onClose = null
        sheet?.dismiss()
        val next = InkSheet(ui, tr("mobile.photoPages"), host.layout)
        sheet = next
        next.onClose = {
            if (sheet === next) {
                photos.clear()
                sheet = null
            }
        }
        val photo = photos[selected]
        next.mediaColumns({
            val preview = ImageView(host).apply {
                setImageBitmap(photo.preview)
                contentDescription = tr("modules.other.visualizer.window.photoName", selected + 1)
                scaleType = ImageView.ScaleType.FIT_CENTER
                background = ui.round(ui.card, 12)
                val height = dp(when {
                    host.layout.side -> (host.layout.height - 190).coerceIn(72, 220)
                    host.layout.tablet -> 250
                    else -> 184
                })
                minimumHeight = height
                maxHeight = height
                adjustViewBounds = true
            }
            if (host.layout.height >= 370 || host.layout.width >= 600) add(preview)
            val strip = ui.row()
            val scroll = HorizontalScrollView(host).apply {
                layoutDirection = ui.strings.direction
                addView(strip, WRAP_CONTENT, WRAP_CONTENT)
            }
            for ((index, item) in photos.withIndex()) {
                val cell = ui.row(vertical = true).apply {
                    background = ui.clickable(if (selected == index) ui.highlight else ui.card)
                    isSelected = index == selected
                    isFocusable = true
                    contentDescription = tr("mobile.page", index + 1)
                    val edge = dp(4)
                    setPadding(edge, edge, edge, edge)
                    addView(ImageView(host).also { it.setImageBitmap(item.preview) }, MATCH_PARENT, dp(50))
                    addView(ui.label(ui.strings.number(index + 1), 12f,
                        if (selected == index) ui.accent else ui.secondary).apply { gravity = Gravity.CENTER },
                        MATCH_PARENT, WRAP_CONTENT)
                    setOnClickListener { if (index != selected) { selected = index; this@PhotoPages.show() } }
                }
                strip.addView(cell, LinearLayout.LayoutParams(dp(76), WRAP_CONTENT).apply { marginEnd = dp(5) })
                if (index == selected) scroll.post {
                    scroll.scrollTo((cell.left + cell.right - scroll.width) / 2, 0)
                }
            }
            add(scroll)
        }, {
            val info = listOf(tr("mobile.page", selected + 1),
                tr("board.pageNavigator.pageCount", photos.size)).joinToString(" · ")
            text(info).gravity = Gravity.CENTER
            fun move(delta: Int) {
                val index = selected + delta
                photos.add(index, photos.removeAt(selected))
                selected = index
                this@PhotoPages.show()
            }
            choices(
                InkChoice(tr("modules.pdf.organizer.moveSelectedForward"),
                    if (ui.strings.direction == View.LAYOUT_DIRECTION_RTL) "ChevronRight" else "ChevronLeft",
                    enabled = selected > 0) { move(-1) },
                InkChoice(tr("modules.pdf.organizer.moveSelectedBackward"),
                    if (ui.strings.direction == View.LAYOUT_DIRECTION_RTL) "ChevronLeft" else "ChevronRight",
                    enabled = selected < photos.lastIndex) { move(1) },
                InkChoice(tr("controls.pdfOrganizer.rotate"), "Rotate") { photo.rotate(); this@PhotoPages.show() },
                InkChoice(tr("dialogs.common.delete"), "Delete", enabled = photos.size > 1, color = ui.danger) {
                    photos.removeAt(selected)
                    selected = selected.coerceAtMost(photos.lastIndex)
                    this@PhotoPages.show()
                }
            )
            choices(
                InkChoice(tr("board.common.cancel")) { close() },
                InkChoice(tr("modules.pdf.toolbar.importToBoard"), "Import", selected = true) {
                    val batch = photos.toList()
                    close()
                    publish(batch)
                }
            )
        })
        next.show()
    }

    private fun publish(batch: List<Photo>) {
        val target = host.target()
        host.task("board.image.insertFailed", {
            var budget = MAX_MEDIA
            val images = batch.map {
                if (Thread.currentThread().isInterrupted) throw InterruptedException()
                val data = it.normalized()
                budget -= data.size
                if (budget < 0) throw MediaLimitException()
                data
            }
            BackgroundPages.prepare(images)
        }) { prepared ->
            if (host.target() != target) host.message(tr("modules.other.visualizer.export.boardChanged"))
            else if (!board.addBackgroundPages(prepared)) throw PageLimitException()
        }
    }

    override fun close() {
        sheet?.onClose = null
        sheet?.dismiss()
        sheet = null
        photos.clear()
    }
}
