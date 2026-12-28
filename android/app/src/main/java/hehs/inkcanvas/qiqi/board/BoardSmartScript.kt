package hehs.inkcanvas.qiqi.board

import android.os.Handler
import android.os.Looper
import java.util.concurrent.Executors

/** Coordinates background handwriting refinement with immutable board snapshots and the user's undo stack. */
internal data class SmartScriptWorkTiming(val automatic: Boolean, val contextual: Boolean,
                                         val work: Long, val writeBack: Long, val applied: Boolean)

internal class BoardSmartScript(private val editor: BoardEngine, private val inputActive: () -> Boolean,
                                private val timing: ((SmartScriptWorkTiming) -> Unit)? = null,
                                private val show: ((List<Stroke>, Map<String, Stroke>, Boolean) -> Unit)? = null) : AutoCloseable {
    private data class PageVersion(val side: Boolean, val index: Int, val layer: Int, val elements: List<Element>) {
        fun same(other: PageVersion) = side == other.side && index == other.index && layer == other.layer &&
            elements === other.elements
    }
    private data class Request(
        val page: PageVersion, val revision: Long, val settings: Int, val automatic: Boolean,
        val selection: Set<String>?, val calculate: () -> Map<String, Stroke>, val complete: ((Boolean) -> Unit)? = null,
        val idleTicket: Int? = null,
    )
    private data class Completed(val request: Request, val changes: Map<String, Stroke>, val work: Long)

    private val main = Handler(Looper.getMainLooper())
    private val worker = Executors.newSingleThreadExecutor()
    private var closed = false
    private var running = false
    private var generation = 0
    private var idleGeneration = 0
    private var queued: Request? = null
    private var delayed: Completed? = null
    private val recent = ArrayList<Stroke>(SmartScriptEngine.RECENT_LIMIT)
    private val settled = ArrayDeque<Stroke>()
    private val displayed = HashMap<String, Stroke>()
    private var trackedPage: PageVersion? = null
    private var idleOptions: SmartScriptOptions? = null
    private val settle = Runnable(::settleBatch)

    fun invalidate(clearHistory: Boolean = false) {
        generation++
        gestureStarted()
        queued = null
        delayed = null
        if (clearHistory) {
            trackedPage = null
            clearContext()
        }
    }

    fun gestureStarted() {
        idleGeneration++
        main.removeCallbacks(settle)
    }

    fun commit(stroke: Stroke, settings: SmartScriptSettings) {
        val previous = version()
        if (!editor.append(stroke)) return
        gestureStarted()
        val current = version()
        if (trackedPage?.same(previous) != true) clearContext()
        trackedPage = current
        if (stroke.shape || stroke.style.highlighter || stroke.source != null) return
        val committed = editor.page.elements.last() as Stroke
        recent += committed
        if (recent.size > SmartScriptEngine.RECENT_LIMIT) keepSettled(recent.removeAt(0))
        val contacts = contactStrokes()
        val options = settings.options()
        idleOptions = options
        val local = options.copy(levelBaseline = false, harmonizeSlant = false, harmonizeHeight = false,
            harmonizeSpacing = false, characterSpacing = 1f, lineSpacing = 1f)
        submit(Request(current, editor.revision, generation, automatic = true, selection = null,
            calculate = { SmartScriptTopology.preserve(contacts, SmartScriptEngine.refine(listOf(committed), local)) }))
        main.postDelayed(settle, 360)
    }

    private fun settleBatch() {
        val page = version()
        val options = idleOptions ?: return
        if (closed || recent.isEmpty() || trackedPage?.same(page) != true) return
        if (running || inputActive()) {
            main.postDelayed(settle, 48)
            return
        }
        if (recent.size < 3) {
            settleRecent()
            return
        }
        // Contextual alignment consumes untouched samples once, after the writer has paused.
        val raw = recent.toList()
        val contacts = contactStrokes()
        val newest = raw.last()
        submit(Request(page, editor.revision, generation, automatic = true, selection = null, idleTicket = idleGeneration,
            calculate = { SmartScriptTopology.preserve(contacts,
                SmartScriptEngine.online(newest, raw.dropLast(1), options), anchor = newest.id,
                limitShift = options.characterSpacing == 1f && options.lineSpacing == 1f) }))
    }

    fun arrange(settings: SmartScriptSettings, onlySelection: Boolean, spacingOnly: Boolean,
                characterSpacing: Float?, lineSpacing: Float?, complete: (Boolean) -> Unit) {
        gestureStarted()
        clearContext()
        val version = version()
        val selected = editor.selection.takeIf { onlySelection }
        val options = settings.options(manual = true)
        // A whole-layer operation enumerates even a very large document on the worker, off the UI thread.
        submit(Request(version, editor.revision, generation, automatic = false, selection = selected, calculate = {
            val strokes = version.elements.filterIsInstance<Stroke>()
            val targets = strokes.filter { stroke ->
                if (selected == null) stroke.layer == version.layer else stroke.id in selected
            }
            val changes = if (spacingOnly) SmartScriptEngine.adjustSpacing(targets, characterSpacing, lineSpacing, settings.optimizeCjk)
                else SmartScriptEngine.refine(targets, options)
            val contacts = if (selected == null || changes.isEmpty()) targets else {
                val layers = changes.values.mapTo(HashSet(), Stroke::layer)
                strokes.filter { it.layer in layers }
            }
            SmartScriptTopology.preserve(contacts, changes,
                limitShift = !spacingOnly && options.characterSpacing == 1f && options.lineSpacing == 1f,
                spacingTargets = if (spacingOnly) targets.mapTo(HashSet(), Stroke::id) else null)
        }, complete = complete))
    }

    fun gestureFinished() {
        val result = delayed ?: return
        delayed = null
        apply(result)
    }

    private fun submit(request: Request) {
        if (closed) return
        if (!request.automatic && delayed?.request?.automatic == true) delayed = null
        if (running) {
            if (!request.automatic || queued?.automatic != false) queued = request
            return
        }
        running = true
        worker.execute {
            val started = if (timing == null) 0L else System.nanoTime()
            val changes = runCatching(request.calculate).getOrDefault(emptyMap())
            val finished = Completed(request, changes, if (timing == null) 0L else System.nanoTime() - started)
            main.post {
                running = false
                if (closed) return@post
                val next = queued
                queued = null
                if (current(request) && !(request.automatic && next?.automatic == false)) {
                    if (inputActive()) delayed = finished
                    else apply(finished)
                } else {
                    timing?.invoke(SmartScriptWorkTiming(request.automatic, request.idleTicket != null,
                        finished.work, 0L, applied = false))
                    request.complete?.invoke(false)
                }
                if (next != null) {
                    if (current(next)) submit(next) else next.complete?.invoke(false)
                }
            }
        }
    }

    private fun current(request: Request): Boolean = !closed && request.settings == generation &&
        editor.revision == request.revision && request.page.same(version()) &&
        (request.idleTicket == null || request.idleTicket == idleGeneration) &&
        (request.selection == null || request.selection == editor.selection)

    private fun apply(result: Completed) {
        val (request, changes, work) = result
        val started = if (timing == null) 0L else System.nanoTime()
        // Keep transitions short and cheap even when the user organizes an entire large layer.
        val visuals: ((List<Stroke>) -> Unit)? = if (show != null && changes.size <= 12 && changes.values.sumOf { it.samples.size } <= 640)
            { previous -> show.invoke(previous, changes, request.automatic) } else null
        val valid = current(request)
        val accepted = valid && editor.replaceHandwriting(changes, request.automatic, visuals)
        if (accepted && request.automatic) displayed.putAll(changes)
        if (valid && request.idleTicket != null) settleRecent()
        if (accepted && trackedPage?.same(request.page) == true) trackedPage = version()
        timing?.invoke(SmartScriptWorkTiming(request.automatic, request.idleTicket != null,
            work, System.nanoTime() - started, accepted))
        request.complete?.invoke(accepted)
    }

    private fun version() = PageVersion(editor.file.inSide, editor.file.deck.index, editor.page.layer, editor.page.elements)

    private fun contactStrokes() = settled.toList() + recent.map { displayed[it.id] ?: it }

    private fun keepSettled(source: Stroke) {
        settled.addLast(displayed.remove(source.id) ?: source)
        if (settled.size > SmartScriptEngine.RECENT_LIMIT) settled.removeFirst()
    }

    private fun settleRecent() {
        for (stroke in recent) keepSettled(stroke)
        recent.clear()
    }

    private fun clearContext() {
        recent.clear()
        displayed.clear()
        settled.clear()
    }

    override fun close() {
        closed = true
        invalidate(clearHistory = true)
        worker.shutdownNow()
    }
}
