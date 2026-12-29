package hehs.inkcanvas.qiqi

import android.content.SharedPreferences
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.view.MotionEvent
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import java.util.concurrent.CancellationException
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicLong

/** Schedules foreground board copies. Recovery drafts continue to have their own lifecycle. */
internal class BoardAutoArchive(private val host: MainActivity, private val canvasReady: () -> Boolean) {
    private val main = Handler(Looper.getMainLooper())
    private val store by lazy { AutomaticBoardStore(host.filesDir, host::loadBoardWithPdf) }
    private val version = AtomicLong()
    private val publish = Any()
    private var foreground = false
    private var periodicRunning = false
    private var touching = false
    private var lastInteraction = 0L
    private var seenRevision = Long.MIN_VALUE
    @Volatile private var savedRevision = Long.MIN_VALUE
    var nextCheck: Long? = null
        private set
    private val check = Runnable(::tick)
    private val listen = SharedPreferences.OnSharedPreferenceChangeListener { _, key ->
        if (key in AutomaticArchivePolicy.keys) rearm()
    }

    fun resume() {
        if (foreground) return
        foreground = true
        host.preferences.registerOnSharedPreferenceChangeListener(listen)
        rearm()
    }

    fun pause() {
        if (!foreground) return
        foreground = false
        host.preferences.unregisterOnSharedPreferenceChangeListener(listen)
        touching = false
        rearm()
    }

    fun boardChanged() {
        val revision = host.board.revision
        if (seenRevision == revision) return
        seenRevision = revision
        lastInteraction = SystemClock.uptimeMillis()
    }

    fun touch(event: MotionEvent) {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> touching = true
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                touching = false
                lastInteraction = SystemClock.uptimeMillis()
            }
        }
    }

    fun requestExit(finish: () -> Unit): Boolean {
        val policy = policy()
        if (!policy.onExit) return false
        val snapshot = host.board.snapshot()
        if (savedRevision != snapshot.revision && !policy.eligible(snapshot, host.hasUnsavedBoard, savedRevision)) return false
        val proceed = {
            if (savedRevision == host.board.revision) finish() else saveBeforeExit(finish)
        }
        if (host.preferences.getBoolean("confirmExit", false))
            host.confirm(host.str("app.shell.exitConfirm"), host.str("board.more.exit"), proceed)
        else proceed()
        return true
    }

    private fun policy() = AutomaticArchivePolicy.read(host.preferences)

    private fun rearm() {
        version.incrementAndGet()
        main.removeCallbacks(check)
        nextCheck = null
        val policy = policy()
        if (foreground && policy.periodic) queue(policy.intervalMs)
    }

    private fun queue(after: Long) {
        nextCheck = System.currentTimeMillis() + after
        main.postDelayed(check, after)
    }

    private fun tick() {
        nextCheck = null
        val settings = policy()
        if (!foreground || !settings.periodic) return
        if (!canvasReady() || touching || periodicRunning || SystemClock.uptimeMillis() - lastInteraction < QUIET_MS) {
            queue(QUIET_MS)
            return
        }
        val snapshot = host.board.snapshot()
        if (!settings.eligible(snapshot, host.hasUnsavedBoard, savedRevision)) {
            queue(settings.intervalMs)
            return
        }
        val ticket = version.get()
        periodicRunning = true
        writer.execute {
            runCatching { save(snapshot, settings.onlyChanged, ticket, forExit = false) }
            main.post {
                periodicRunning = false
                if (foreground && nextCheck == null) {
                    val next = policy()
                    if (next.periodic) queue(next.intervalMs)
                }
            }
        }
    }

    private fun save(snapshot: BoardSnapshot, skipDuplicate: Boolean, ticket: Long, forExit: Boolean) = synchronized(publish) {
        fun allowed(): Boolean = version.get() == ticket && if (forExit) policy().onExit else policy().periodic
        if (!allowed()) throw CancellationException()
        if (skipDuplicate && savedRevision == snapshot.revision) return@synchronized
        store.save(snapshot, ::allowed) { if (allowed()) policy().keep else null }
        savedRevision = snapshot.revision
    }

    private fun saveBeforeExit(finish: () -> Unit) {
        val snapshot = host.board.snapshot()
        val ticket = version.incrementAndGet()
        host.task("dialogs.toast.saveFailed", {
            runCatching { save(snapshot, skipDuplicate = true, ticket = ticket, forExit = true) }
        }) { result ->
            val error = result.exceptionOrNull()
            when {
                error is CancellationException || error is InterruptedException -> Unit
                error != null -> exitSaveFailed(finish)
                host.board.revision != snapshot.revision -> host.message(host.str("board.exit.stillChanging"))
                else -> finish()
            }
        }
    }

    private fun exitSaveFailed(finish: () -> Unit) {
        host.sheet(host.str("dialogs.toast.saveFailed")) {
            choices(
                InkChoice(host.str("app.media.retry")) { dismiss(); saveBeforeExit(finish) },
                InkChoice(host.str("modules.infinite.command.saveAs"), "Save") {
                    dismiss()
                    host.files.export(OutputKind.BOARD, afterSave = finish)
                },
                InkChoice(host.str("dialogs.common.discardChanges"), color = host.ui.danger) { dismiss(); finish() },
                InkChoice(host.str("board.common.cancel")) { dismiss() },
                columns = 1,
            )
        }
    }

    private companion object {
        const val QUIET_MS = 1500L
        val writer = Executors.newSingleThreadExecutor()
    }
}
