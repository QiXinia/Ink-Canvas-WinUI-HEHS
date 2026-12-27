package hehs.inkcanvas.qiqi

import android.os.Handler
import android.os.Looper
import android.util.AtomicFile
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import java.io.File
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger

/** Debounced local crash recovery. Only the latest unsaved board is retained. */
internal class DraftStore(private val host: MainActivity) {
    private val file by lazy { AtomicFile(File(host.filesDir, "draft.icink")) }
    private val main = Handler(Looper.getMainLooper())
    private var submitted = -1L
    private var closed = false
    private val save = Runnable { flush() }
    var recovered = false
        private set

    private fun exists() = file.baseFile.exists() || File(file.baseFile.path + ".bak").exists()

    fun restore(ready: () -> Unit) {
        // An activity can be recreated while the previous pause snapshot is still being written.
        // Queue the read behind both saves and deletions, including when the first file isn't visible yet.
        if (pending.get() == 0 && !exists()) {
            ready()
            return
        }
        val read = writer.submit<Result<BoardSnapshot?>> {
            runCatching { if (exists()) file.openRead().use { BoardSnapshot.load(it) } else null }
        }
        host.task("app.board.restoreSnapshotFailed", { read.get() }) { snapshot ->
            snapshot.onSuccess {
                if (it != null) {
                    host.board.load(it)
                    recovered = true
                    submitted = host.board.revision
                }
            }.onFailure {
                host.message(host.str("app.board.restoreSnapshotFailed"))
            }
            ready()
        }
    }

    fun schedule() {
        if (closed || submitted == host.board.revision) return
        main.removeCallbacks(save)
        main.postDelayed(save, 1500)
    }

    fun flush() {
        main.removeCallbacks(save)
        if (closed || submitted == host.board.revision) return
        if (!host.board.dirty && !recovered) {
            if (submitted != -1L) reset()
            return
        }
        val snapshot = host.board.snapshot()
        submitted = snapshot.revision
        val target = file
        enqueue {
            val failure = runCatching {
                val output = target.startWrite()
                try {
                    snapshot.save(output)
                    target.finishWrite(output)
                } catch (error: Throwable) {
                    target.failWrite(output)
                    throw error
                }
            }.exceptionOrNull()
            if (failure != null) main.post {
                if (!closed && submitted == snapshot.revision) {
                    submitted = -1L
                    host.message(host.str("app.notice.resumeSaveFailed.title"))
                }
            }
        }
    }

    fun reset() {
        main.removeCallbacks(save)
        submitted = -1L
        recovered = false
        val target = file
        enqueue { target.delete() }
    }

    fun close() {
        closed = true
        main.removeCallbacks(save)
    }

    companion object {
        // Application lifetime and strict serialization prevent an old save overwriting a newer document.
        private val writer = Executors.newSingleThreadExecutor()
        private val pending = AtomicInteger()

        private fun enqueue(operation: () -> Unit) {
            pending.incrementAndGet()
            writer.execute { try { operation() } finally { pending.decrementAndGet() } }
        }
    }
}
