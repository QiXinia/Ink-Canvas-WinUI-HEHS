package hehs.inkcanvas.qiqi.board

import android.os.Handler
import android.os.Looper
import java.util.concurrent.Executors

/** Coordinates background handwriting refinement with immutable board snapshots and the user's undo stack. */
internal data class SmartScriptWorkTiming(val automatic: Boolean, val contextual: Boolean,
                                         val work: Long, val writeBack: Long, val applied: Boolean)

internal data class HandwritingSpacing(val characters: Float? = null, val lines: Float? = null) {
    companion object { val STANDARD = HandwritingSpacing() }
}

internal class BoardSmartScript(private val editor: BoardEngine, private val inputActive: () -> Boolean,
                                private val timing: ((SmartScriptWorkTiming) -> Unit)? = null,
                                private val show: ((List<Stroke>, Map<String, Stroke>, Boolean) -> Unit)? = null) : AutoCloseable {
    private data class PageVersion(val side: Boolean, val index: Int, val layer: Int, val elements: List<Element>) {
        fun same(other: PageVersion) = side == other.side && index == other.index && layer == other.layer &&
            elements === other.elements
    }
    private data class Request(
        val page: PageVersion, val revision: Long, val settings: Int, val automatic: Boolean,
        val selection: Set<String>?, val calculate: () -> Map<String, Stroke>,
        val complete: ((SmartScriptEditResult) -> Unit)? = null,
        val idleTicket: Int? = null, val retrySelectionEdit: (() -> Unit)? = null,
    )
    private data class Completed(val request: Request, val changes: Map<String, Stroke>, val work: Long,
                                 val failure: SmartScriptEditResult?)
    private data class SpacingState(
        val page: PageVersion, val selection: Set<String>, val baseline: List<Element>, val spacing: HandwritingSpacing,
    )
    private data class StyleState(
        val page: PageVersion, val selection: Set<String>, val baseline: List<Element>, val style: SmartScriptStyle?,
    )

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
    private val spacingStates = ArrayDeque<SpacingState>()
    private val styleStates = ArrayDeque<StyleState>()
    private var trackedPage: PageVersion? = null
    private var idleOptions: SmartScriptOptions? = null
    private val settle = Runnable(::settleBatch)

    fun invalidate(clearHistory: Boolean = false) {
        generation++
        gestureStarted()
        val queuedEdit = queued
        val delayedEdit = delayed
        queued = null
        delayed = null
        if (clearHistory) {
            trackedPage = null
            clearContext()
        }
        queuedEdit?.complete?.invoke(SmartScriptEditResult.CANCELLED)
        delayedEdit?.request?.complete?.invoke(SmartScriptEditResult.CANCELLED)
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
        if (!SmartScriptEngine.inkCandidate(stroke)) return
        val committed = editor.page.elements.last() as Stroke
        if (committed.samples.size > SmartScriptEngine.ONLINE_STROKE_POINTS) {
            settleRecent()
            keepSettled(committed)
            return
        }
        recent += committed
        if (recent.size > SmartScriptEngine.RECENT_LIMIT) keepSettled(recent.removeAt(0))
        val contacts = contactStrokes()
        val options = settings.options()
        idleOptions = options
        val local = options.copy(levelBaseline = false, harmonizeSlant = false, harmonizeHeight = false,
            harmonizeSpacing = false, characterSpacing = 1f, lineSpacing = 1f)
        submit(Request(current, editor.revision, generation, automatic = true, selection = null,
            calculate = {
                val latest = listOf(committed)
                SmartScriptEngine.boundedOnlineContext(contacts, latest)?.let { context ->
                    SmartScriptTopology.preserve(context, SmartScriptEngine.refine(latest, local))
                }.orEmpty()
            }))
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
            calculate = {
                SmartScriptEngine.boundedOnlineContext(contacts, raw)?.let { context ->
                    val owners = if (options.tracksGlyphs) HashMap<String, String>() else null
                    SmartScriptTopology.preserve(context, SmartScriptEngine.online(newest, raw.dropLast(1), options, owners),
                        anchor = newest.id, limitShift = options.protectsPlacement, glyphOwners = owners.orEmpty(),
                        movableIds = raw.mapTo(HashSet(), Stroke::id), joinDetached = options.optimizeCjk)
                }.orEmpty()
            }))
    }

    fun arrange(settings: SmartScriptSettings, onlySelection: Boolean, complete: (SmartScriptEditResult) -> Unit) {
        val page = version()
        val selected = editor.selection.takeIf { onlySelection }
        if (selected?.isEmpty() == true) { complete(SmartScriptEditResult.NO_CHANGE); return }
        gestureStarted()
        clearContext()
        val previous = selected?.let { matchingStyle(page, it) }
        val initial = previous?.baseline ?: page.elements
        val options = settings.options(manual = true)
        // A whole-layer operation enumerates even a very large document on the worker, off the UI thread.
        submit(Request(page, editor.revision, generation, automatic = false, selection = selected,
            calculate = { arrangeFromBaseline(page, selected, initial, options) },
            complete = { result ->
                if (result.changed && selected != null) {
                    if (previous == null) rememberStyle(StyleState(page, selected, initial, null))
                    rememberStyle(StyleState(version(), selected, initial, settings.style))
                }
                complete(result)
            }, retrySelectionEdit = selected?.let { { arrange(settings, true, complete) } }))
    }

    private fun arrangeFromBaseline(page: PageVersion, selected: Set<String>?, initial: List<Element>,
                                   options: SmartScriptOptions): Map<String, Stroke> {
        val targets = initial.asSequence().filterIsInstance<Stroke>().filter { stroke ->
            if (selected == null) stroke.layer == page.layer else stroke.id in selected
        }.filter(SmartScriptEngine::inkCandidate).toList()
        val budget = SmartScriptBatch(targets)
        val owners = if (options.tracksGlyphs) HashMap<String, String>() else null
        val changes = SmartScriptEngine.refine(targets, options, owners)
        val contacts = if (selected == null) targets else budget.nearby(page.elements, changes)
        val refined = SmartScriptTopology.preserve(contacts, changes, limitShift = options.protectsPlacement,
            glyphOwners = owners.orEmpty(), movableIds = selected, joinDetached = options.optimizeCjk, budget = budget)
        if (selected == null || initial === page.elements) return refined
        if (refined.isEmpty() && (changes.isNotEmpty() || options.stylized)) return emptyMap()
        val current = page.elements.asSequence().filterIsInstance<Stroke>()
            .filter { it.id in selected }.associateBy(Stroke::id)
        return buildMap {
            for (original in targets) {
                val id = original.id
                val result = refined[id] ?: original.takeUnless { id in changes } ?: continue
                if (result != current[id]) put(id, result)
            }
        }
    }

    fun style() = matchingStyle(version(), editor.selection)?.style

    fun spacing() = matchingSpacing(version(), editor.selection)?.spacing ?: HandwritingSpacing.STANDARD

    fun spaceSelection(characters: Float?, lines: Float?, optimizeCjk: Boolean, complete: (SmartScriptEditResult) -> Unit) {
        val page = version()
        val selected = editor.selection
        if (selected.isEmpty()) { complete(SmartScriptEditResult.NO_CHANGE); return }
        gestureStarted()
        clearContext()
        val previous = matchingSpacing(page, selected)
        val initial = previous?.baseline ?: page.elements
        val before = previous?.spacing ?: HandwritingSpacing.STANDARD
        val next = HandwritingSpacing(
            characters?.takeUnless { it == 1f } ?: before.characters.takeIf { characters == null },
            lines?.takeUnless { it == 1f } ?: before.lines.takeIf { lines == null },
        )
        if (next == before) { complete(SmartScriptEditResult.NO_CHANGE); return }
        submit(Request(page, editor.revision, generation, automatic = false, selection = selected,
            calculate = { spaceFromBaseline(initial, page.elements, selected, next, optimizeCjk) },
            complete = { applied ->
                    if (applied.changed) {
                    if (previous == null) rememberSpacing(SpacingState(page, selected, initial, before))
                    rememberSpacing(SpacingState(version(), selected, initial, next))
                }
                complete(applied)
            }, retrySelectionEdit = { spaceSelection(characters, lines, optimizeCjk, complete) }))
    }

    private fun spaceFromBaseline(initial: List<Element>, current: List<Element>, selected: Set<String>,
                                  spacing: HandwritingSpacing, optimizeCjk: Boolean): Map<String, Stroke> {
        val targets = initial.asSequence().filterIsInstance<Stroke>()
            .filter { it.id in selected && SmartScriptEngine.inkCandidate(it) }.toList()
        val currentById = current.asSequence().filterIsInstance<Stroke>().filter { it.id in selected }.associateBy(Stroke::id)
        if (spacing == HandwritingSpacing.STANDARD) return targets.associateBy(Stroke::id)
            .filter { (id, original) -> currentById[id] != original }
        val budget = SmartScriptBatch(targets)
        val owners = HashMap<String, String>()
        val horizontal = spacing.characters?.let { SmartScriptEngine.adjustSpacing(targets, it, null, optimizeCjk, owners) }.orEmpty()
        val vertical = spacing.lines?.let { SmartScriptEngine.adjustSpacing(targets, null, it, optimizeCjk, owners) }.orEmpty()
        // An impossible active preset must leave the previous selection and undo record in place.
        if (spacing.characters != null && horizontal.isEmpty() || spacing.lines != null && vertical.isEmpty()) return emptyMap()
        val proposals = buildMap {
            for (stroke in targets) {
                val x = horizontal[stroke.id]
                val y = vertical[stroke.id]
                if (x == null && y == null) continue
                put(stroke.id, stroke.copy(samples = stroke.samples.mapIndexed { i, sample ->
                    sample.copy(pos = Vec(x?.samples?.get(i)?.pos?.x ?: sample.pos.x,
                        y?.samples?.get(i)?.pos?.y ?: sample.pos.y))
                }))
            }
        }
        val contacts = budget.nearby(initial, proposals)
        val adjusted = SmartScriptTopology.preserve(contacts, proposals, spacingTargets = selected, glyphOwners = owners, budget = budget)
        if (proposals.isNotEmpty() && adjusted.isEmpty()) return emptyMap()
        return targets.associate { it.id to (adjusted[it.id] ?: it) }.filter { (id, result) -> currentById[id] != result }
    }

    private fun matchingSpacing(page: PageVersion, selected: Set<String>) = spacingStates.lastOrNull {
        it.page.same(page) && it.selection == selected
    }

    private fun rememberSpacing(state: SpacingState) {
        spacingStates.addLast(state)
        if (spacingStates.size > 80) spacingStates.removeFirst()
    }

    private fun matchingStyle(page: PageVersion, selected: Set<String>) = styleStates.lastOrNull {
        it.page.same(page) && it.selection == selected
    }

    private fun rememberStyle(state: StyleState) {
        styleStates.addLast(state)
        if (styleStates.size > 80) styleStates.removeFirst()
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
            if (!request.automatic || queued?.automatic != false) {
                val previous = queued
                queued = request
                previous?.complete?.invoke(SmartScriptEditResult.CANCELLED)
            }
            return
        }
        running = true
        worker.execute {
            val started = if (timing == null) 0L else System.nanoTime()
            val calculation = runCatching(request.calculate)
            val failure = calculation.exceptionOrNull()?.let {
                if (it is SmartScriptWorkLimit) SmartScriptEditResult.WORK_LIMIT else SmartScriptEditResult.FAILED
            }
            val finished = Completed(request, calculation.getOrDefault(emptyMap()),
                if (timing == null) 0L else System.nanoTime() - started, failure)
            main.post {
                running = false
                if (closed) return@post
                val next = queued
                queued = null
                val applied = if (current(request) && !(request.automatic && next?.automatic == false)) {
                    if (inputActive()) {
                        delayed = finished
                        false
                    } else apply(finished)
                } else {
                    timing?.invoke(SmartScriptWorkTiming(request.automatic, request.idleTicket != null,
                        finished.work, 0L, applied = false))
                    request.complete?.invoke(SmartScriptEditResult.CANCELLED)
                    false
                }
                if (next != null) {
                    if (current(next)) submit(next)
                    else if (applied && request.retrySelectionEdit != null && next.retrySelectionEdit != null &&
                        next.settings == generation && next.page.same(request.page) && next.selection == editor.selection) {
                        next.retrySelectionEdit.invoke()
                    } else next.complete?.invoke(SmartScriptEditResult.CANCELLED)
                }
            }
        }
    }

    private fun current(request: Request): Boolean = !closed && request.settings == generation &&
        editor.revision == request.revision && request.page.same(version()) &&
        (request.idleTicket == null || request.idleTicket == idleGeneration) &&
        (request.selection == null || request.selection == editor.selection)

    private fun apply(result: Completed): Boolean {
        val (request, changes, work, failure) = result
        val started = if (timing == null) 0L else System.nanoTime()
        // Keep transitions short and cheap even when the user organizes an entire large layer.
        val visuals: ((List<Stroke>) -> Unit)? = if (show != null && changes.size <= 12 && changes.values.sumOf { it.samples.size } <= 640)
            { previous -> show.invoke(previous, changes, request.automatic) } else null
        val valid = current(request)
        val accepted = valid && failure == null && editor.replaceHandwriting(changes, request.automatic, visuals)
        if (accepted && visuals == null) show?.invoke(emptyList(), changes, request.automatic)
        if (accepted && request.automatic) displayed.putAll(changes)
        if (valid && request.idleTicket != null) settleRecent()
        if (accepted && trackedPage?.same(request.page) == true) trackedPage = version()
        timing?.invoke(SmartScriptWorkTiming(request.automatic, request.idleTicket != null,
            work, System.nanoTime() - started, accepted))
        val outcome = when {
            !valid -> SmartScriptEditResult.CANCELLED
            failure != null -> failure
            accepted -> SmartScriptEditResult.APPLIED
            else -> SmartScriptEditResult.NO_CHANGE
        }
        request.complete?.invoke(outcome)
        return accepted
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

    fun resetDocument() {
        invalidate(clearHistory = true)
        spacingStates.clear()
        styleStates.clear()
    }

    override fun close() {
        closed = true
        resetDocument()
        worker.shutdownNow()
    }
}
