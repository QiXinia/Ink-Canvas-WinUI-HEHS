package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.text.InputType
import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import java.util.concurrent.Future
import java.util.concurrent.atomic.AtomicInteger

/** A small, reusable grid avoids decoding an entire PDF or board when only one page is needed. */
internal fun FeatureHost.pagePicker(
    current: Int, count: Int, worker: ExecutorService? = null,
    inside: InkSheet? = null,
    pageTitle: (Int) -> String = { str("mobile.page", it + 1) },
    commands: List<InkChoice> = emptyList(),
    thumbnail: (Int, Int) -> Bitmap, choose: (Int) -> Unit
): InkSheet {
    require(current in 0 until count)
    fun dp(value: Int) = activity.dp(value)
    fun overview(content: InkSheet.() -> Unit): InkSheet {
        if (inside != null) return inside.apply(content)
        val title = str("board.pageNavigator.overview")
        return if (this is MainActivity) sheet(title, content)
        else InkSheet(ui, title, layout).apply { content(); show() }
    }
    val executor = worker ?: Executors.newSingleThreadExecutor()
    val columns = minOf(count, if (layout.panelWidth >= 380) 3 else 2)
    val rows = if (inside != null || layout.height < 460 || count <= columns) 1 else 2
    val capacity = rows * columns
    val imageHeight = if (layout.height < 460) 68 else 110
    val edge = dp(150).coerceIn(156, 384)
    return overview {
        val bar = ui.row()
        val pageRangeLabel = ui.label("", 13f, ui.secondary).apply { gravity = Gravity.CENTER }
        val cells = mutableListOf<Triple<LinearLayout, ImageView, TextView>>()
        val tileRows = mutableListOf<LinearLayout>()
        var group = current / capacity
        val generation = AtomicInteger()
        var job: Future<*>? = null
        lateinit var previous: View
        lateinit var next: View
        var loaded = false

        fun load(index: Int) {
            group = index
            val start = group * capacity
            val length = minOf(capacity, count - start)
            pageRangeLabel.text = ui.strings.pageSpan(start + 1, minOf(count, start + capacity), count)
            val round = generation.incrementAndGet()
            // A supplied worker may own a stateful native or WebView renderer. Finish its current
            // page and abandon the rest before another request can take over the same channel.
            job?.cancel(worker == null)
            for ((control, enabled) in listOf(previous to (start > 0), next to (start + capacity < count))) {
                control.isEnabled = enabled
                control.alpha = if (enabled) 1f else .35f
            }
            var resize = false
            for ((row, tiles) in tileRows.withIndex()) {
                val visibility = if (row * columns < length) View.VISIBLE else View.GONE
                if (tiles.visibility != visibility) {
                    tiles.visibility = visibility
                    resize = true
                }
            }
            for ((position, cell) in cells.withIndex()) {
                val (button, image, title) = cell
                val page = start + position
                image.setImageDrawable(null)
                button.visibility = if (page < count) View.VISIBLE else View.INVISIBLE
                if (page >= count) continue
                val name = pageTitle(page)
                title.text = name
                title.setTextColor(if (page == current) ui.accent else ui.text)
                button.contentDescription = name
                button.tooltipText = name
                button.isSelected = page == current
                button.background = ui.clickable(if (page == current) ui.highlight else ui.card,
                    stroke = if (page == current) ui.accent else ui.border)
                button.setOnClickListener { dismiss(); choose(page) }
            }
            if (resize && loaded) fit(this@pagePicker.layout)
            loaded = true
            job = executor.submit {
                for (i in 0 until length) {
                    if (generation.get() != round || Thread.currentThread().isInterrupted) break
                    val bitmap = try { thumbnail(start + i, edge) }
                        catch (_: InterruptedException) { break }
                        catch (_: OutOfMemoryError) { break }
                        catch (_: Exception) { continue }
                    activity.runOnUiThread {
                        if (generation.get() == round && !activity.isDestroyed && !activity.isFinishing) cells[i].second.setImageBitmap(bitmap)
                        else bitmap.recycle()
                    }
                }
            }
        }

        previous = ui.action(str("app.office.previousGroup"), "ChevronLeft", caption = false) { load(group - 1) }
        next = ui.action(str("app.office.nextGroup"), "ChevronRight", caption = false) { load(group + 1) }
        bar.addView(previous, dp(48), dp(48))
        val jumpControls: InkSheet.() -> Unit = {
            val title = str("modules.pdf.contextMenu.goToPage")
            val jump = editor(ui.strings.number(current + 1), title).apply {
                inputType = InputType.TYPE_CLASS_NUMBER
                gravity = Gravity.CENTER
                contentDescription = str("app.courseware.page")
                setSelectAllOnFocus(true)
                selectAll()
            }
            val warning = fieldWarning(jump, str("modules.ai.archiveRender.invalidPageRange") +
                " " + ui.strings.number(1) + "–" + ui.strings.number(count))
            fun submit() {
                val page = runCatching { pageRange(jump.text.toString(), count, 1).single() }.getOrNull()
                if (page == null) {
                    showWarning(warning)
                    jump.requestFocus()
                    jump.selectAll()
                } else { dismiss(); choose(page) }
            }
            jump.setOnEditorActionListener { _, _, _ -> submit(); true }
            add(ui.row().apply {
                addView(jump, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                addView(ui.label("/ " + ui.strings.number(count), 14f, ui.secondary).apply {
                    setPaddingRelative(dp(6), 0, dp(12), 0)
                    maxLines = 1
                }, WRAP_CONTENT, WRAP_CONTENT)
                val caption = layout.panelWidth >= 300
                addView(ui.action(title, if (caption) "" else "ChevronRight", caption = caption,
                    selected = true, action = ::submit), dp(if (caption) 112 else 48), WRAP_CONTENT)
            })
            add(warning)
        }
        bar.addView(pageRangeLabel, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        bar.addView(next, dp(48), dp(48))
        repeat(rows) {
            val row = ui.row().apply { gravity = Gravity.CENTER_HORIZONTAL }
            tileRows += row
            repeat(columns) {
                val image = ImageView(activity).apply {
                    scaleType = ImageView.ScaleType.FIT_CENTER
                    importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
                }
                val label = ui.label("", 12f).apply {
                    gravity = Gravity.CENTER
                    maxLines = 1
                    ellipsize = TextUtils.TruncateAt.END
                    importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
                }
                val button = ui.row(true).apply {
                    isFocusable = true
                    setPadding(dp(6), dp(6), dp(6), dp(5))
                    addView(image, MATCH_PARENT, dp(imageHeight))
                    addView(label, MATCH_PARENT, WRAP_CONTENT)
                }
                cells += Triple(button, image, label)
                val params = if (columns == 1 && layout.panelWidth >= 300) {
                    LinearLayout.LayoutParams(dp(216), WRAP_CONTENT)
                } else LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f)
                params.setMargins(dp(3), dp(3), dp(3), dp(3))
                row.addView(button, params)
            }
            add(row)
        }
        if (count > capacity) add(bar)
        if (inside == null) actions(top = false) {
            jumpControls()
            if (commands.isNotEmpty()) shortcuts(*commands.map { item ->
                item.copy(click = { dismiss(); item.click() })
            }.toTypedArray())
        }
        val previousClose = onClose
        onClose = {
            generation.incrementAndGet()
            job?.cancel(worker == null)
            cells.forEach { it.second.setImageDrawable(null) }
            if (worker == null) executor.shutdownNow()
            previousClose?.invoke()
        }
        load(group)
    }
}
