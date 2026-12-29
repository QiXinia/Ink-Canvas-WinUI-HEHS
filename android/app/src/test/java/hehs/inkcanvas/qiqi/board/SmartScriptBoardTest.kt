package hehs.inkcanvas.qiqi.board

import android.app.Activity
import android.os.Looper
import android.view.MotionEvent
import java.io.ByteArrayOutputStream
import java.io.File
import java.util.concurrent.TimeUnit
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w390dp-h840dp-mdpi")
class SmartScriptBoardTest {
    private fun withBoard(block: (InkBoard) -> Unit) {
        val owner = Robolectric.buildActivity(Activity::class.java).setup()
        val board = InkBoard(owner.get())
        owner.get().setContentView(board)
        board.layout(0, 0, 390, 840)
        try { block(board) } finally { owner.pause().stop().destroy() }
    }

    private fun turn(x: Float, y: Float, marker: Boolean = false, shape: Boolean = false, color: Int = 0xff121212.toInt()): Stroke {
        val points = (0..8).map { i -> Vec(x + i * 7.5f, y + jitter(i)) } +
            (1..8).map { i -> Vec(x + 60f + jitter(i), y + i * 7.5f) }
        val samples = points.mapIndexed { i, p ->
            Sample(p, pressure = .4f + i * .02f, width = 2f + i * .1f, time = 10L * i,
                tiltX = -12f, tiltY = 19f, hasPressure = true)
        }
        return Stroke(samples, InkStyle(color = color, highlighter = marker), shape = shape)
    }

    private fun jitter(i: Int) = if (i in 1..7) if (i % 2 == 0) 2.5f else -2.5f else 0f

    private fun waitFor(condition: () -> Boolean) {
        repeat(250) {
            shadowOf(Looper.getMainLooper()).idleFor(12, TimeUnit.MILLISECONDS)
            if (condition()) return
            Thread.sleep(8)
        }
        fail("Timed out waiting for the Android handwriting worker")
    }

    @Test fun automaticInkAppearsImmediatelyAndRefinedNeighborsShareTheLatestUndoEntry() = withBoard { board ->
        board.smartScriptSettings = SmartScriptSettings(mode = SmartScriptMode.STRONG)
        val first = turn(20f, 85f)
        board.commitInk(first)
        val immediate = board.exportStrokes().single()
        assertEquals(first.samples, immediate.samples)
        waitFor { board.exportStrokes().single().samples != first.samples }
        val firstRefined = board.exportStrokes().single()
        val second = turn(91f, 88f)
        board.commitInk(second)
        val raw = board.exportStrokes().last()
        assertEquals(second.samples, raw.samples)
        waitFor { board.exportStrokes().last().samples != second.samples }
        val after = board.exportStrokes()
        assertEquals(listOf(first.id, second.id), after.map(Stroke::id))
        assertEquals(listOf(firstRefined.order, raw.order), after.map(Stroke::order))
        fun metadata(samples: List<Sample>) = samples.map { it.copy(pos = Vec(0f, 0f), width = 0f) }
        assertEquals(metadata(second.samples), metadata(after.last().samples))
        assertEquals(second.samples.first().width, after.last().samples.first().width)
        assertEquals(second.samples.last().width, after.last().samples.last().width)
        board.undo()
        assertEquals(listOf(firstRefined), board.exportStrokes())
        board.redo()
        assertEquals(after, board.exportStrokes())
        board.undo()
        board.undo()
        assertTrue(board.exportStrokes().isEmpty())
    }

    @Test fun manualSelectionPreservesObjectsLayersAndOldFilesAndRemainsUndoableWithAutomaticOff() = withBoard { board ->
        board.commitInk(turn(20f, 75f))
        board.commitInk(turn(97f, 74f, marker = true))
        board.commitInk(turn(174f, 75f, shape = true))
        val old = ByteArrayOutputStream().also(board::save).toByteArray()
        board.load(old.inputStream())
        val restored = board.exportStrokes()
        assertFalse(board.canUndo)
        board.selectAll()
        val selection = board.editor.selection
        var changed: Boolean? = null
        board.refineHandwriting(selectionOnly = true) { changed = it.changed }
        waitFor { changed != null }
        assertEquals(true, changed)
        val after = board.exportStrokes()
        assertTrue(after[0].samples != restored[0].samples)
        assertEquals(restored.drop(1), after.drop(1))
        assertEquals(selection, board.editor.selection)
        board.undo()
        assertEquals(restored, board.exportStrokes())
        board.redo()
        assertEquals(after, board.exportStrokes())
    }

    @Test fun oversizedRefinementReportsWorkLimitAndAnEmptyEditReportsNoChange() = withBoard { board ->
        val original = turn(45f, 82f)
        val dense = original.copy(samples = List(8_193) { i ->
            original.samples[i % original.samples.size].copy(time = i.toLong())
        })
        board.editor.load(BoardFile(Deck(listOf(BoardPage(elements = listOf(dense))))))
        board.selectAll()
        val selection = board.editor.selection
        val revision = board.revision
        var result: SmartScriptEditResult? = null
        board.refineHandwriting(selectionOnly = true) { result = it }
        waitFor { result != null }
        assertEquals(SmartScriptEditResult.WORK_LIMIT, result)
        assertEquals(revision, board.revision)
        assertEquals(selection, board.editor.selection)
        assertSame(dense, board.editor.page.elements.single())
        assertFalse(board.canUndo)

        board.editor.load(BoardFile(Deck(listOf(BoardPage(elements = listOf(turn(45f, 82f, marker = true)))))))
        board.selectAll()
        result = null
        board.refineHandwriting(selectionOnly = true) { result = it }
        waitFor { result != null }
        assertEquals(SmartScriptEditResult.NO_CHANGE, result)
        assertFalse(board.canUndo)
    }

    @Test fun fiveSelectionStylesReplayTheSameOriginalAndKeepTheirOwnUndoSteps() = withBoard { board ->
        val source = turn(24f, 72f)
        val marker = turn(160f, 72f, marker = true)
        val shape = turn(244f, 72f, shape = true)
        val fixedInk = turn(91f, 202f)
        val elements = listOf(source, marker, shape, fixedInk)
        board.editor.load(BoardFile(Deck(listOf(BoardPage(elements = elements)))))
        board.editor.selectRegion(full = true) { it.id != fixedInk.id }
        val selected = board.editor.selection

        fun apply(style: SmartScriptStyle): SmartScriptEditResult {
            var outcome: SmartScriptEditResult? = null
            board.refineSelectionStyle(style) { outcome = it }
            waitFor { outcome != null }
            return requireNotNull(outcome)
        }

        val states = SmartScriptStyle.entries.map { style ->
            val options = SmartScriptSettings(style = style).options(manual = true)
            val expected = SmartScriptEngine.refine(listOf(source), options).getValue(source.id)
            assertEquals(SmartScriptEditResult.APPLIED, apply(style))
            assertEquals(style, board.handwritingStyle())
            assertEquals(selected, board.editor.selection)
            assertEquals(listOf(expected, marker, shape, fixedInk), board.editor.page.elements)
            assertEquals(SmartScriptMode.OFF, board.smartScriptSettings.mode)
            assertEquals(SmartScriptStyle.NATURAL, board.smartScriptSettings.style)
            board.editor.page.elements
        }
        val version = board.revision
        assertEquals(SmartScriptEditResult.NO_CHANGE, apply(SmartScriptStyle.ROUNDED))
        assertEquals(version, board.revision)
        for (i in states.lastIndex downTo 0) {
            assertEquals(states[i], board.editor.page.elements)
            assertEquals(SmartScriptStyle.entries[i], board.handwritingStyle())
            board.undo()
        }
        assertEquals(elements, board.editor.page.elements)
        assertNull(board.handwritingStyle())
        for (state in states) {
            board.redo()
            assertEquals(state, board.editor.page.elements)
            assertEquals(selected, board.editor.selection)
        }
        val archive = ByteArrayOutputStream().also(board::save).toByteArray()
        board.load(archive.inputStream())
        assertEquals(states.last(), board.editor.page.elements)
        assertNull(board.handwritingStyle())
    }

    @Test fun switchingPagesCancelsPendingRefinementWithoutChangingEitherPage() = withBoard { board ->
        val first = turn(45f, 82f)
        val second = turn(160f, 112f)
        board.editor.load(BoardFile(Deck(listOf(BoardPage(elements = listOf(first)), BoardPage(elements = listOf(second))))))
        var result: SmartScriptEditResult? = null
        board.refineHandwriting(selectionOnly = false) { result = it }
        board.goToPage(1)
        waitFor { result != null }
        assertEquals(SmartScriptEditResult.CANCELLED, result)
        assertSame(second, board.editor.page.elements.single())
        board.goToPage(0)
        assertSame(first, board.editor.page.elements.single())
        assertFalse(board.canUndo)
    }

    @Test fun pageToolAndEraserChangesRejectTheQueuedResultWhileZoomPreservesCoordinates() = withBoard { board ->
        val stroke = turn(35f, 115f)
        board.smartScriptSettings = SmartScriptSettings(mode = SmartScriptMode.STRONG)
        board.commitInk(stroke)
        board.addPage()
        board.goToPage(0)
        board.tool = InkTool.ERASER
        board.clearLayer()
        board.tool = InkTool.PEN
        val replacement = turn(80f, 95f)
        board.commitInk(replacement)
        val order = board.exportStrokes().single().order
        board.zoomBy(1.35f)
        val transform = board.snapshot().document.deck.current.view
        waitFor { board.exportStrokes().single().samples != replacement.samples }
        val refined = board.exportStrokes().single()
        assertEquals(replacement.id, refined.id)
        assertEquals(order, refined.order)
        assertEquals(transform, board.snapshot().document.deck.current.view)
        board.undo()
        assertTrue(board.exportStrokes().isEmpty())
        assertEquals(2, board.pageCount)
    }

    @Test fun cancelledMotionAndMarkerNeverTriggerAnAutomaticEdit() = withBoard { board ->
        board.smartScriptSettings = SmartScriptSettings(mode = SmartScriptMode.STRONG)
        val before = board.revision
        motion(board, MotionEvent.ACTION_DOWN, 1, Vec(20f, 80f))
        motion(board, MotionEvent.ACTION_MOVE, 16, Vec(70f, 85f))
        motion(board, MotionEvent.ACTION_CANCEL, 32, Vec(80f, 105f))
        assertEquals(before, board.revision)
        assertTrue(board.exportStrokes().isEmpty())
        val marker = turn(25f, 75f, marker = true)
        board.commitInk(marker)
        shadowOf(Looper.getMainLooper()).idleFor(150, TimeUnit.MILLISECONDS)
        assertEquals(marker.samples, board.exportStrokes().single().samples)
        assertEquals(before + 1, board.revision)
    }

    @Test fun widthAndSettingsChangesDiscardPendingRefinementAndKeepCompletedInkIntact() = withBoard { board ->
        val timings = mutableListOf<SmartScriptWorkTiming>()
        board.smartScriptTiming = { timings += it }
        board.smartScriptSettings = SmartScriptSettings(mode = SmartScriptMode.STRONG)

        val first = turn(25f, 75f)
        board.commitInk(first)
        board.penWidth = 6f
        waitFor { timings.size == 1 }
        assertFalse(timings.single().applied)
        assertEquals(first.samples, board.exportStrokes().single().samples)

        val second = turn(70f, 80f).let { it.copy(style = it.style.copy(width = board.penWidth)) }
        board.commitInk(second)
        board.smartScriptSettings = board.smartScriptSettings.copy(optimizeCjk = false)
        waitFor { timings.size == 2 }
        assertFalse(timings.last().applied)
        assertEquals(listOf(first.samples, second.samples), board.exportStrokes().map(Stroke::samples))

        val third = turn(160f, 90f).let { it.copy(style = it.style.copy(width = board.penWidth)) }
        board.commitInk(third)
        waitFor { timings.size == 3 }
        assertTrue(timings.last().applied)
        shadowOf(Looper.getMainLooper()).idleFor(400, TimeUnit.MILLISECONDS)
        assertTrue(timings.none(SmartScriptWorkTiming::contextual))
        board.undo()
        assertEquals(listOf(first.samples, second.samples), board.exportStrokes().map(Stroke::samples))
    }

    @Test fun oversizedInkIsCommittedVerbatimAndProtectsNearbyInkWhileFarInkCanRefine() = withBoard { board ->
        val timings = mutableListOf<SmartScriptWorkTiming>()
        board.smartScriptTiming = { timings += it }
        val settings = SmartScriptSettings(mode = SmartScriptMode.STRONG)
        board.smartScriptSettings = settings
        val oversized = dense(turn(25f, 75f), SmartScriptEngine.ONLINE_STROKE_POINTS + 1)
        val nearby = turn(46f, 88f)
        val distant = turn(165f, 370f)
        assertTrue(SmartScriptEngine.online(oversized, emptyList(), settings.options()).isEmpty())
        assertTrue(SmartScriptEngine.online(nearby, listOf(oversized), settings.options()).isEmpty())

        board.commitInk(oversized)
        assertEquals(oversized.samples, board.exportStrokes().single().samples)
        assertTrue(timings.isEmpty())
        board.commitInk(nearby)
        waitFor { timings.size == 1 }
        assertFalse(timings.single().applied)
        assertEquals(nearby.samples, board.exportStrokes().last().samples)

        board.commitInk(distant)
        waitFor { timings.size == 2 }
        assertTrue(timings.last().applied)
        assertNotEquals(distant.samples, board.exportStrokes().last().samples)
        board.undo()
        assertEquals(listOf(oversized.samples, nearby.samples), board.exportStrokes().map(Stroke::samples))
    }

    @Test fun onlinePointBudgetAccepts12000AndSkipsMoreWithoutEditingRawInk() {
        val latest = dense(turn(60f, 85f), 1_000)
        val recent = List(11) { index -> dense(turn(15f + index * 9f, 77f), 1_000) }
        val shape = dense(turn(22f, 83f, shape = true), 2_000)
        val otherLayer = dense(turn(60f, 82f), 2_000).copy(layer = 1)
        val exact = recent + listOf(latest, shape, otherLayer)
        assertEquals(recent + latest, SmartScriptEngine.boundedOnlineContext(exact, listOf(latest)))
        val excessive = recent + turn(90f, 85f)
        assertNull(SmartScriptEngine.boundedOnlineContext(excessive + latest, listOf(latest)))
        val options = SmartScriptSettings(mode = SmartScriptMode.STRONG).options()
        assertTrue(SmartScriptEngine.online(latest, excessive, options).isEmpty())
    }

    private fun dense(stroke: Stroke, count: Int): Stroke = stroke.copy(samples = List(count) { index ->
        val position = index * stroke.samples.lastIndex.toFloat() / (count - 1)
        val a = stroke.samples[position.toInt()]
        val b = stroke.samples[minOf(position.toInt() + 1, stroke.samples.lastIndex)]
        a.copy(pos = a.pos + (b.pos - a.pos) * (position % 1f), time = index.toLong())
    })

    @Test fun largeExistingBoardKeepsPointerDownAndUpIndependentOfWorkerCompletion() = withBoard { board ->
        val existing = List(3_000) { i -> turn(x = 96f * (i % 40), y = 88f * (i / 40)) }
        board.editor.load(BoardFile(Deck(listOf(BoardPage(elements = existing)))))
        for (mode in listOf(SmartScriptMode.OFF, SmartScriptMode.BALANCED)) {
            board.smartScriptSettings = SmartScriptSettings(mode = mode)
            val before = board.editor.page.elements.size
            val down = mutableListOf<Long>()
            val up = mutableListOf<Long>()
            repeat(32) { i ->
                val elapsed = i * 180L
                val origin = Vec(35f + (i % 6) * 54f, 150f + (i / 6) * 72f)
                val started = System.nanoTime()
                motion(board, MotionEvent.ACTION_DOWN, elapsed, origin)
                down += System.nanoTime() - started
                for (j in 1..8) motion(board, MotionEvent.ACTION_MOVE, elapsed + j * 10,
                    origin + Vec(j * 4f, jitter(j)))
                val finishing = System.nanoTime()
                motion(board, MotionEvent.ACTION_UP, elapsed + 100, origin + Vec(32f, 25f))
                up += System.nanoTime() - finishing
            }
            assertEquals(before + 32, board.editor.page.elements.size)
            fun report(values: List<Long>) = values.sorted()[(values.size * .95).toInt()] / 1_000_000.0
            println("SmartScript $mode, $before existing strokes: pointer-down p95 ${report(down)} ms, pointer-up p95 ${report(up)} ms (JVM)")
        }
        var complete: Boolean? = null
        board.refineHandwriting(selectionOnly = false) { complete = it.changed }
        waitFor { complete != null }
        assertEquals(true, complete)
        assertEquals(3064, board.editor.page.elements.size)
        assertTrue(board.canUndo)
    }

    @Test fun continuousCjkPreservesContactsDuringWritingAfterIdleAndAcrossOneUndo() {
        val fixture = CjkFixture()
        for (scale in fixture.scales) for (mode in fixture.modes) {
            var idle: SmartScriptWorkTiming? = null
            // Each fresh board uses the same narrow contacts, orientations and sampling from the shared input.
            val settings = SmartScriptSettings(mode)
            val strokes = fixture.strokes(scale)
            val engine = BoardEngine()
            val script = BoardSmartScript(engine, { false }, { event -> if (event.contextual) idle = event })
            try {
                var beforeLast = emptyList<Stroke>()
                for ((index, stroke) in strokes.withIndex()) {
                    if (index == strokes.lastIndex) beforeLast = engine.page.elements.filterIsInstance<Stroke>()
                    script.gestureStarted()
                    script.commit(stroke, settings)
                    shadowOf(Looper.getMainLooper()).idle()
                    fixture.assertContacts(engine.page.elements.filterIsInstance<Stroke>(), scale)
                }
                waitFor { idle != null }
                val completed = engine.page.elements.filterIsInstance<Stroke>()
                fixture.assertContacts(completed, scale)
                assertEquals(strokes.map(Stroke::id), completed.map(Stroke::id))
                engine.undo()
                assertEquals(beforeLast, engine.page.elements)
                engine.redo()
                assertEquals(completed, engine.page.elements)
                idle = null
                repeat(3) { index ->
                    script.gestureStarted()
                    script.commit(turn(1625f * scale + index * 55f, 680f * scale), settings)
                }
                waitFor { idle != null }
                assertEquals("Earlier characters at scale $scale must stay anchored after another pause",
                    completed, engine.page.elements.take(completed.size))
            } finally { script.close() }
        }
    }

    @Test fun cjkContactsSurviveLayerSelectionAndBothSpacingCommands() = withBoard { board ->
        val fixture = CjkFixture()
        for (scale in fixture.scales) for (mode in fixture.modes) {
            val raw = fixture.strokes(scale)
            board.smartScriptSettings = SmartScriptSettings(mode)
            fun selectStem() {
                assertTrue(board.editor.selectPoint(raw[3].samples[8].pos, 2f))
                assertEquals(setOf(raw[3].id), board.editor.selection)
            }
            val tests: List<((SmartScriptEditResult) -> Unit) -> Unit> = listOf(
                { done -> board.refineHandwriting(selectionOnly = false, done) },
                { done -> board.selectAll(); board.refineHandwriting(selectionOnly = true, done) },
                { done -> board.selectAll(); board.adjustHandwritingSpacing(1.20f, null, done) },
                { done -> board.selectAll(); board.adjustHandwritingSpacing(null, 1.18f, done) },
                { done -> selectStem(); board.refineHandwriting(selectionOnly = true, done) },
                { done -> selectStem(); board.adjustHandwritingSpacing(1.20f, null, done) }
            )
            for (apply in tests) {
                board.editor.load(BoardFile(Deck(listOf(BoardPage(elements = raw)))))
                var applied: Boolean? = null
                apply { applied = it.changed }
                waitFor { applied != null }
                val after = board.editor.page.ordered.filterIsInstance<Stroke>()
                assertEquals(raw.map(Stroke::id), after.map(Stroke::id))
                fixture.assertContacts(after, scale)
                if (applied == true) board.undo()
                assertEquals(raw, board.editor.page.ordered.filterIsInstance<Stroke>())
            }
        }
    }

    @Test fun spacingMovesEntireCharactersWithoutDraggingUnselectedInkOrOverlappingNeighbors() {
        val raw = CjkFixture().strokes(.25f)
        val middle = raw.subList(2, 5)
        val all = raw.mapTo(HashSet(), Stroke::id)
        fun move(stroke: Stroke, offset: Float) = stroke.copy(samples = stroke.samples.map {
            it.copy(pos = it.pos + Vec(offset, 0f))
        })
        val proposed = mapOf(middle[1].id to move(middle[1], 12f))
        val spaced = SmartScriptTopology.preserve(raw, proposed, spacingTargets = all)
        assertEquals(middle.map(Stroke::id).toSet(), spaced.keys)
        for (stroke in middle) assertEquals(move(stroke, 12f), spaced[stroke.id])
        assertTrue(SmartScriptTopology.preserve(raw, proposed, spacingTargets = proposed.keys).isEmpty())
        assertTrue(SmartScriptTopology.preserve(raw, mapOf(middle[1].id to move(middle[1], 51f)), spacingTargets = all).isEmpty())
        val limited = SmartScriptTopology.preserve(raw, middle.associate { it.id to move(it, 12f) }, limitShift = true)
        assertEquals(middle.map(Stroke::id).toSet(), limited.keys)
        val offset = limited.getValue(middle.first().id).bounds.center.x - middle.first().bounds.center.x
        assertTrue(offset in 0f..12f && offset < 12f)
        for (stroke in middle) assertEquals(offset, limited.getValue(stroke.id).bounds.center.x - stroke.bounds.center.x, .001f)
    }

    @Test fun repeatedSpacingUsesOneBaselineAndUndoRestoresTheSelectionAndBothPresets() = withBoard { board ->
        val firstLine = CjkFixture().strokes(.25f)
        val secondLine = firstLine.mapIndexed { i, stroke -> stroke.copy(id = newId(), order = 9L + i,
            samples = stroke.samples.map { it.copy(pos = it.pos + Vec(0f, 115f)) }) }
        val original = firstLine + secondLine
        board.editor.load(BoardFile(Deck(listOf(BoardPage(elements = original)))))
        board.selectAll()
        val selection = board.editor.selection
        fun adjust(characters: Float?, lines: Float?): Boolean {
            var applied: Boolean? = null
            board.adjustHandwritingSpacing(characters, lines) { applied = it.changed }
            waitFor { applied != null }
            return applied == true
        }
        fun x(ink: List<Stroke>) = ink.map { it.samples.map { point -> point.pos.x } }
        fun y(ink: List<Stroke>) = ink.map { it.samples.map { point -> point.pos.y } }

        assertTrue(adjust(1.20f, null))
        val characters = board.exportStrokes()
        assertTrue(x(original) != x(characters))
        assertEquals(y(original), y(characters))
        val revision = board.revision
        assertEquals(false, adjust(1.20f, null))
        assertEquals(revision, board.revision)
        assertTrue(adjust(null, 1.18f))
        val combined = board.exportStrokes()
        assertEquals(x(characters), x(combined))
        assertTrue(y(characters) != y(combined))
        assertEquals(HandwritingSpacing(1.20f, 1.18f), board.handwritingSpacing())
        assertTrue(adjust(1f, null))
        assertEquals(x(original), x(board.exportStrokes()))
        assertEquals(y(combined), y(board.exportStrokes()))
        assertTrue(adjust(null, 1f))
        assertEquals(original, board.exportStrokes())
        board.undo()
        assertEquals(selection, board.editor.selection)
        assertEquals(HandwritingSpacing(lines = 1.18f), board.handwritingSpacing())
        board.undo()
        assertEquals(selection, board.editor.selection)
        assertEquals(combined, board.exportStrokes())
        board.redo()
        board.redo()
        assertEquals(selection, board.editor.selection)
        assertEquals(original, board.exportStrokes())
    }

    @Test fun arrangingHalfABoxWithAdjacentCharactersLeavesUnselectedEdgesAndCanRestoreTheOriginal() = withBoard { board ->
        val scale = .25f
        val fixture = CjkFixture()
        val original = fixture.strokes(scale)
        val intended = original.take(7).mapTo(HashSet(), Stroke::id)
        val untouched = original.drop(7)
        board.editor.load(BoardFile(Deck(listOf(BoardPage(elements = original)))))
        board.smartScriptSettings = SmartScriptSettings(SmartScriptMode.STRONG)
        board.editor.selectLasso(listOf(Vec(575f, 550f), Vec(1500f, 550f), Vec(1500f, 800f),
            Vec(1320f, 800f), Vec(1320f, 935f), Vec(575f, 935f)).map { it * scale })
        assertEquals(intended, board.editor.selection)
        fun pageInk() = board.editor.page.ordered.filterIsInstance<Stroke>()
        fun adjust(multiplier: Float) {
            var applied: Boolean? = null
            board.adjustHandwritingSpacing(multiplier, null) { applied = it.changed }
            waitFor { applied != null }
            assertEquals(true, applied)
            assertEquals(intended, board.editor.selection)
        }
        adjust(1.2f)
        val wider = pageInk()
        assertNotEquals(original[2], wider[2])
        assertEquals(original.drop(5), wider.drop(5))
        adjust(1f)
        assertEquals(original, pageInk())
        board.undo()
        assertEquals(wider, pageInk())
        board.undo()
        assertEquals(original, pageInk())
        assertEquals(intended, board.editor.selection)
        var refined: Boolean? = null
        board.refineHandwriting(selectionOnly = true) { refined = it.changed }
        waitFor { refined != null }
        assertEquals(untouched, pageInk().drop(7))
        fixture.assertContacts(pageInk(), scale)
        if (refined == true) board.undo()
        assertEquals(original, pageInk())
        assertEquals(intended, board.editor.selection)
    }

    @Test fun aRejectedPresetLeavesThePreviouslyAppliedSpacingAndUndoRecordInPlace() = withBoard { board ->
        val original = listOf(75f, 79.45f).mapIndexed { index, x ->
            val samples = List(5) { i -> Sample(Vec(x, 80f + i * 2.75f), width = 3f, time = i * 16L) }
            Stroke(samples, InkStyle(width = 3f, taper = InkTaper.NONE), order = index.toLong())
        }
        board.editor.load(BoardFile(Deck(listOf(BoardPage(elements = original)))))
        board.smartScriptSettings = SmartScriptSettings(SmartScriptMode.BALANCED, optimizeCjk = false)
        board.selectAll()
        val selection = board.editor.selection
        fun spacing(value: Float): Boolean? {
            var result: Boolean? = null
            board.adjustHandwritingSpacing(value, null) { result = it.changed }
            waitFor { result != null }
            return result
        }
        assertEquals(true, spacing(1.20f))
        val widened = board.exportStrokes()
        assertNotEquals(original, widened)
        val revision = board.revision
        assertEquals(false, spacing(.85f))
        assertEquals(revision, board.revision)
        assertEquals(HandwritingSpacing(characters = 1.20f), board.handwritingSpacing())
        assertEquals(widened, board.exportStrokes())
        assertEquals(selection, board.editor.selection)
        assertEquals(true, spacing(1f))
        assertEquals(original, board.exportStrokes())
        board.undo()
        assertEquals(widened, board.exportStrokes())
        board.undo()
        assertEquals(original, board.exportStrokes())
        assertFalse(board.canUndo)
    }

    @Test fun allPenPathModesFlushThroughInputWithoutActivatingSmartScript() = withBoard { board ->
        val points = listOf(Vec(48f, 112f), Vec(76f, 115f), Vec(102f, 105f), Vec(121f, 123f), Vec(137f, 146f))
        assertEquals(SmartScriptMode.OFF, board.smartScriptSettings.mode)
        for (path in StrokePathMode.entries) {
            board.newDocument()
            board.writingOptions = InkWritingOptions(path, PressureCurve.CONSTANT, PressureCalibration(.1f, .85f, 1.2f))
            motion(board, MotionEvent.ACTION_DOWN, 0, points.first())
            for (i in 1..3) motion(board, MotionEvent.ACTION_MOVE, i * 15L, points[i])
            assertTrue(board.exportStrokes().isEmpty())
            motion(board, MotionEvent.ACTION_UP, 60, points.last())
            val ink = board.exportStrokes().single()
            assertEquals(board.writingOptions, ink.style.writing)
            assertTrue(ink.samples.last().pos.distance(points.last()) < .08f)
            assertEquals(path == StrokePathMode.SIMPLE, ink.samples.size == points.size)
            shadowOf(Looper.getMainLooper()).idleFor(450, TimeUnit.MILLISECONDS)
            assertEquals(ink, board.exportStrokes().single())
        }
    }

    private class CjkFixture {
        private val data = run {
            val name = "shared/mobile/ink-continuous.json"
            JSONObject(listOf(File(name), File("../../$name")).first(File::isFile).readText())
        }
        val scales = data.getJSONArray("scales").let { numbers -> List(numbers.length()) { numbers.number(it) } }
        val modes = data.getJSONArray("modes").let { numbers -> List(numbers.length()) { SmartScriptMode.entries[numbers.getInt(it)] } }

        fun strokes(scale: Float): List<Stroke> {
            val segments = data.getJSONArray("segments")
            val count = data.getInt("pointsPerSegment")
            return List(segments.length()) { i ->
                val row = segments.getJSONArray(i)
                val start = Vec(row.number(0), row.number(1)) * scale
                val end = Vec(row.number(2), row.number(3)) * scale
                Stroke(List(count) { j -> Sample(mix(start, end, j / (count - 1f)), width = 3f, time = 16L * j) },
                    InkStyle(color = -1, taper = InkTaper.NONE), order = i.toLong())
            }
        }

        fun assertContacts(ink: List<Stroke>, scale: Float) {
            val contacts = data.getJSONArray("contacts")
            val tolerance = maxOf(5.2f, 21f * scale)
            for (i in 0 until contacts.length()) {
                val pair = contacts.getJSONArray(i)
                val first = pair.getInt(0)
                val second = pair.getInt(1)
                if (first >= ink.size || second >= ink.size) continue
                assertTrue("十 工 口, scale $scale, stroke contact $first–$second",
                    SmartScriptTopology.near(ink[first].samples.map(Sample::pos), ink[second].samples.map(Sample::pos), tolerance))
            }
        }
    }

    private fun motion(board: InkBoard, action: Int, time: Long, position: Vec) {
        val event = MotionEvent.obtain(0L, time, action, position.x, position.y, 0)
        try { assertTrue(board.onTouchEvent(event)) } finally { event.recycle() }
    }
}
