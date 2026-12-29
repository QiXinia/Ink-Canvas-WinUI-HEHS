package hehs.inkcanvas.qiqi

import android.os.Handler
import android.os.Looper
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicLong

/** Shared by both readers. The main thread captures immutable page lists only after completed gestures. */
internal class PageInkRecovery(private val host: FeatureHost, private val store: PageInkStore) {
    private val main = Handler(Looper.getMainLooper())
    private val save = Runnable { flush() }
    private val submitted = AtomicLong()
    @Volatile private var record: PageInkStore.Record? = null
    private var draft: PageInkDraft? = null
    private var sheet: InkSheet? = null
    val awaitingDecision get() = sheet != null
    var onDecision: (() -> Unit)? = null
    private var refit: (() -> Unit)? = null
    private var pending: PageInkSnapshot? = null
    private var scheduled = false
    private var unavailable = false
    private var warned = false
    private var closed = false

    /** Called on the document worker. Reads queue behind any save from an activity being recreated. */
    fun prepare(source: PageInkSource?, count: Int, initial: InkPages = emptyMap(), former: InkPages = emptyMap(),
                wordPage: (Int) -> ByteArray = { error("No Word renderer") }) {
        if (source == null) return
        try {
            val target = PageInkTarget(source, count, initial, former)
            val (entry, saved) = writer.submit<Pair<PageInkStore.Record, PageInkDraft?>> { store.read(target) }.get()
            saved?.verify(target, wordPage)
            record = entry
            draft = saved
        } catch (error: InterruptedException) {
            throw error
        } catch (_: Exception) {
            // A different layout or an unreadable record must never be overwritten in this session.
            unavailable = true
        }
    }

    fun noteLayout(index: Int, image: ByteArray) {
        record?.target?.takeIf { it.source.word }?.noteLayout(index, image)
    }

    fun offer(restore: (InkPages) -> Boolean, cancel: () -> Unit) {
        if (unavailable) warn()
        val found = draft ?: return
        draft = null
        val ui = host.ui
        var decided = false
        val layout = host.layout
        val prompt = InkSheet(ui, host.str("app.office.inkRecoveryTitle"), layout)
        sheet = prompt
        prompt.text(host.str("app.office.inkRecoveryMessage", found.changes.size))
        prompt.choices(
            InkChoice(host.str("app.office.restoreInk"), "Undo", selected = true) {
                if (closed || decided) return@InkChoice
                decided = restore(found.changes)
                if (!decided) warn()
                prompt.dismiss()
            },
            InkChoice(host.str("dialogs.common.discardChanges"), "Delete", color = ui.danger) {
                if (closed || decided) return@InkChoice
                decided = true
                clear()
                prompt.dismiss()
            },
            InkChoice(host.str("dialogs.common.cancel"), "Cancel") { prompt.dismiss() },
            columns = 1
        )
        // Back, tapping outside and Cancel leave the draft intact and close the document.
        prompt.onClose = {
            sheet = null
            refit = null
            if (!closed) {
                if (!decided) cancel() else onDecision?.invoke()
            }
        }
        refit = {
            if (!closed && !decided && host.layout != layout) {
                prompt.onClose = null
                prompt.dismiss()
                draft = found
                offer(restore, cancel)
            }
        }
        prompt.show()
    }

    fun layoutChanged() { refit?.invoke() }

    private fun warn() {
        if (warned || host.activity.isFinishing || host.activity.isDestroyed) return
        warned = true
        host.message(host.str("app.office.inkRecoveryUnavailable"))
    }

    fun changed(snapshot: PageInkSnapshot?) {
        if (closed || record == null) return
        if (snapshot == null) return clear()
        if (!scheduled) scheduled = main.postDelayed(save, 400)
        pending = snapshot
    }

    fun flush() {
        main.removeCallbacks(save)
        scheduled = false
        val snapshot = pending ?: return
        pending = null
        submit(snapshot)
    }

    fun clear(disable: Boolean = false) {
        main.removeCallbacks(save)
        scheduled = false
        pending = null
        submit(null)
        if (disable) record = null
    }

    private fun submit(snapshot: PageInkSnapshot?) {
        val entry = record ?: return
        val ticket = submitted.incrementAndGet()
        writer.execute {
            if (snapshot != null && ticket != submitted.get()) return@execute
            runCatching { store.write(entry, snapshot) }.onFailure {
                main.post {
                    if (ticket == submitted.get()) {
                        if (pending == null && !closed && entry === record) pending = snapshot
                        warn()
                    }
                }
            }
        }
    }

    fun close() {
        closed = true
        onDecision = null
        refit = null
        sheet?.dismiss()
        sheet = null
        flush()
        record = null
        draft = null
    }

    companion object {
        private val writer = Executors.newSingleThreadExecutor()
    }
}
