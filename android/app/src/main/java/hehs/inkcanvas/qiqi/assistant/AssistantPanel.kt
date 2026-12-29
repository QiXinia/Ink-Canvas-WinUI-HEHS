package hehs.inkcanvas.qiqi.assistant

import android.graphics.BitmapFactory
import android.text.InputFilter
import android.text.InputType
import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import hehs.inkcanvas.qiqi.*
import hehs.inkcanvas.qiqi.features.FeatureWindow
import hehs.inkcanvas.qiqi.features.OfficeBridge
import hehs.inkcanvas.qiqi.features.RendererConnection
import hehs.inkcanvas.qiqi.features.writeCopy
import java.util.concurrent.CompletableFuture
import java.util.concurrent.Executors
import java.util.concurrent.Future
import java.util.concurrent.TimeUnit

internal class AssistantTools(private val host: FeatureHost) : AutoCloseable {
    private val profiles by lazy { AssistantProfiles(LocalAssistantSettings(host.activity), AndroidProfileSecrets()) }
    private val archive by lazy { AssistantArchive(LocalAssistantSettings(host.activity, "archive.v1")) }
    private val draft = AssistantDraft()
    private var current: AssistantPanel? = null

    fun open() {
        if (current != null || host.activity.isDestroyed || host.activity.isFinishing) return
        current = AssistantPanel(host, profiles, archive, draft, { current = null }).also { it.show() }
    }
    fun layoutChanged() { current?.layoutChanged() }
    override fun close() { current?.close(); draft.reset() }
}

internal class AssistantPanel(
    val host: FeatureHost,
    val profiles: AssistantProfiles,
    val archive: AssistantArchive,
    val draft: AssistantDraft,
    private val onDismiss: () -> Unit,
    private val client: () -> AssistantCall = { AssistantCall() },
    private val web: () -> RendererConnection = { OfficeBridge(host.activity) }
) : AutoCloseable {
    val activity get() = host.activity
    val ui get() = host.ui
    fun tr(key: String, vararg args: Any) = host.str(key, *args)
    val modelTitle get() = profiles.active?.name ?: tr("app.assistant.offline")
    private val sidebar get() = host.layout.tablet && host.layout.width >= 820
    private val worker = Executors.newSingleThreadExecutor()
    private val window = FeatureWindow(host, tr("controls.assistant.title"), ::close)
    private var activeSheet: InkSheet? = null
    private var task: Future<*>? = null
    private var pending: AssistantCall? = null
    @Volatile private var renderer: RendererConnection? = null
    @Volatile private var closed = false
    @Volatile private var generation = 0
    private var busy = false
    private var error = ""
    private var streaming = ""
    private var prompt = ""
    private var reply: TextView? = null
    private var editor: EditText? = null
    private var renderedUi: InkUi? = null
    private var renderedSidebar = false
    private var scroll: ScrollView? = null
    private val unit get() = activity.dp(48)

    fun show() {
        draft.bind(profiles.active)
        window.show()
        window.followKeyboard()
        rebuild()
    }

    fun layoutChanged() {
        if (closed) return
        // An IME resize must not replace a composing EditText and restart the keyboard.
        if (ui === renderedUi && sidebar == renderedSidebar) {
            window.fit()
            editor?.maxLines = if (host.layout.height < 450) 2 else 5
            return
        }
        val field = editor?.takeIf { it.hasFocus() && it.isEnabled }
        val start = field?.selectionStart ?: -1
        val end = field?.selectionEnd ?: -1
        rebuild()
        if (field != null) editor?.let { next ->
            next.requestFocus()
            if (start >= 0 && end >= 0) next.setSelection(start.coerceAtMost(next.length()), end.coerceAtMost(next.length()))
        }
    }

    override fun close() {
        if (closed) return
        remember()
        closed = true
        stop()
        activeSheet?.dismiss()
        window.dismiss()
        worker.shutdownNow()
        onDismiss()
    }

    private fun stop() {
        generation++
        task?.cancel(true)
        pending?.cancel()
        renderer?.close()
        renderer = null
        task = null
        pending = null
        busy = false
        streaming = ""
        prompt = ""
        if (!closed) rebuild()
    }

    fun sheet(title: String, setup: InkSheet.() -> Unit) {
        if (closed || busy) return
        activeSheet?.dismiss()
        val next = InkSheet(ui, title, host.layout)
        activeSheet = next
        next.onClose = { if (next === activeSheet) activeSheet = null }
        next.setup()
        next.show()
    }

    fun confirm(title: String, message: String, action: () -> Unit) {
        sheet(title) {
            text(message)
            choices(InkChoice(tr("dialogs.common.cancel")) { dismiss() },
                InkChoice(tr("board.common.confirm"), "CheckMark", selected = true) { dismiss(); action() })
        }
    }

    private fun remember() { editor?.let { draft.input = it.text.toString() } }

    fun replaceContext(title: String, change: () -> Unit) {
        remember()
        if (draft.hasContext) confirm(title, tr("app.assistant.switchNotice"), change) else change()
    }

    fun reset() {
        editor = null
        draft.reset()
        draft.bind(profiles.active)
        error = ""
        rebuild()
    }

    fun restore(record: Conversation) {
        editor = null
        draft.restore(record, profiles.active)
        error = ""
        rebuild()
    }

    private fun newConversation() {
        remember()
        val title = tr("modules.ai.agent.newConversation")
        if (draft.hasContext) confirm(title, tr("dialogs.common.discardChanges"), ::reset) else reset()
    }

    fun <T> work(failure: String, background: () -> T, complete: (T) -> Unit) {
        if (busy || closed) return
        remember()
        activeSheet?.dismiss()
        val ticket = ++generation
        busy = true
        error = ""
        rebuild()
        task = worker.submit {
            val result = runCatching { background() }
            activity.runOnUiThread {
                if (closed || generation != ticket) return@runOnUiThread
                renderer = null
                pending = null
                task = null
                busy = false
                streaming = ""
                prompt = ""
                result.fold({ value ->
                    runCatching { complete(value) }.onFailure { error = tr(failure) }
                }, { cause ->
                    error = when (cause) {
                        is AssistantHttpException -> tr("modules.ai.providerClient.httpStatusPrefix") + cause.status
                        is UnsupportedAssistantAction -> tr("app.assistant.toolUnavailable")
                        is AssistantResponseException -> tr("modules.ai.providerStream.noValidAnswer")
                        is MediaLimitException -> tr("modules.ai.attachments.textTooLarge")
                        else -> tr(failure)
                    }
                })
                if (!closed) rebuild()
            }
        }
    }

    private fun bridge(): RendererConnection {
        val ticket = generation
        val ready = CompletableFuture<RendererConnection>()
        activity.runOnUiThread {
            if (closed || ticket != generation || ready.isCancelled) ready.cancel(false)
            else try {
                val next = web()
                renderer = next
                if (!ready.complete(next)) next.close()
            } catch (failure: Exception) { ready.completeExceptionally(failure) }
        }
        return try { ready.get(10, TimeUnit.SECONDS) }
        catch (failure: Exception) { ready.cancel(false); throw failure }
    }

    private fun send() {
        if (closed || busy) return
        remember()
        val question = draft.input.trim().ifEmpty {
            when {
                draft.hasImage && draft.mode != AssistantMode.CHAT -> tr(draft.mode.label)
                draft.files.isNotEmpty() -> tr("modules.ai.agent.summarizeReferenceRequest")
                else -> return
            }
        }
        val profile = profiles.active
        if (!draft.boundTo(profile)) { reset(); return }
        val request = draft.request(question)
        if (profile == null) {
            draft.finish(request, tr("app.assistant.sample"))
            editor = null
            error = ""
            rebuild()
            return
        }
        val call = client()
        pending = call
        prompt = question
        work("modules.ai.providerStream.requestFailed", {
            val key = profiles.key(profile)
            val buffer = StringBuilder()
            var frame = 0L
            val formulas = call.execute(profile, key, request) { part ->
                buffer.append(part)
                val time = System.nanoTime()
                if (time - frame > 70_000_000L) {
                    frame = time
                    val chunk = buffer.toString()
                    activity.runOnUiThread {
                        if (closed || pending !== call) return@runOnUiThread
                        val follow = scroll?.canScrollVertically(1) != true
                        streaming = chunk
                        reply?.text = chunk
                        if (follow) bottom()
                    }
                }
            }
            buffer.toString().also { if (it.isBlank()) throw AssistantResponseException() } to formulas
        }) { (answer, formulas) ->
            draft.finish(request, answer, formulas)
            editor = null
        }
    }

    private fun addFile() {
        if (draft.files.size >= 4) { host.message(tr("modules.ai.attachments.textTooLarge")); return }
        sheet(tr("controls.assistantLibrary.attachments")) {
            choices(listOfNotNull(
                InkChoice(tr("dialogs.common.open"), "OpenFile") {
                    dismiss()
                    host.pick(AssistantFiles.mimeTypes) { uri ->
                        if (uri != null && !closed) work("dialogs.toast.attachmentReadFailed",
                            { AssistantFiles.open(host, uri, ::bridge) }, draft::add)
                    }
                },
                InkChoice(tr("app.scan.title"), "Camera") {
                    dismiss()
                    host.capturePhoto { file ->
                        if (file != null) {
                            if (closed) file.delete()
                            else work("dialogs.toast.attachmentReadFailed", {
                                try { AssistantFiles.photo("Photo.jpg", file) } finally { file.delete() }
                            }, draft::add)
                        }
                    }
                },
                InkChoice(tr("app.menu.screenshot"), "ImageExport") {
                    dismiss()
                    val snapshot = host.board.snapshot()
                    val name = tr("modules.pdf.view.pageLabel", snapshot.pageIndex + 1) + ".jpg"
                    work("dialogs.toast.attachmentReadFailed", { AssistantFiles.board(snapshot, name) }, draft::add)
                },
                if (host.board.hasSelection) InkChoice(tr("controls.assistant.status.capturing"), "Click") {
                    dismiss()
                    val snapshot = host.board.selectionSnapshot()
                    val name = tr("controls.assistant.status.capturing") + ".jpg"
                    if (snapshot == null) host.message(tr("dialogs.toast.screenshotFailed"))
                    else work("dialogs.toast.attachmentReadFailed", { AssistantFiles.board(snapshot, name) }, draft::add)
                } else null
            ), columns = 1)
        }
    }

    private fun export(text: String) {
        host.saveAs("InkCanvas.pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation") { uri ->
            if (uri != null && !closed) {
                work("dialogs.toast.saveFailed", {
                    host.writeCopy(uri, bridge().use { AssistantFiles.slides(it, text) })
                }) { host.message(tr("dialogs.toast.slidesSaved")) }
            }
        }
    }

    private fun removeAttachment(file: Attachment) {
        if (closed || busy) return
        val index = draft.files.indexOfFirst { it === file }
        if (index < 0) return
        draft.removeFile(index)
        rebuild()
    }

    private fun viewAttachment(file: Attachment) {
        work("dialogs.toast.attachmentReadFailed", { AssistantFiles.preview(file) }) { image ->
            if (draft.files.none { it === file }) {
                image.recycle()
                return@work
            }
            sheet(file.name) {
                add(ImageView(activity).apply {
                    contentDescription = file.name
                    scaleType = ImageView.ScaleType.FIT_CENTER
                    adjustViewBounds = true
                    maxHeight = activity.dp((host.layout.panelHeight - 148).coerceAtLeast(96))
                    setImageBitmap(image)
                })
                choices(InkChoice(tr("dialogs.common.cancel"), "Cancel") { dismiss() },
                    InkChoice(tr("controls.panel.remove"), "Delete", color = ui.danger) {
                        dismiss()
                        removeAttachment(file)
                    })
            }
        }
    }

    private fun bottom() {
        scroll?.let { view -> view.post {
            if (scroll === view && !closed) view.scrollTo(0, view.getChildAt(0)?.height ?: 0)
        } }
    }

    private fun LinearLayout.tool(label: String, icon: String, enabled: Boolean = !busy,
                                  selected: Boolean = false, click: () -> Unit) {
        addView(ui.action(label, icon, caption = false, enabled = enabled, selected = selected, action = click), unit, unit)
    }

    private fun pasteFormula(source: String) {
        if (busy || closed) return
        if (host.board.putFormula(source, fromAssistant = true)) {
            host.message(tr("app.assistant.insertedFormula"))
            close()
        } else host.message(tr("dialogs.toast.saveFailed"))
    }

    private fun LinearLayout.formulaAction(text: String, ranges: List<IntRange>) {
        val candidates = AssistantFormulas.candidates(text, ranges)
        if (candidates.isEmpty()) return
        val title = tr("modules.infinite.assistant.insertFormula")
        fun preview(source: String) = FormulaPreview(ui, 86).apply { show(source) }
        if (candidates.size == 1) addView(preview(candidates.first()), MATCH_PARENT, WRAP_CONTENT)
        addView(ui.action(title, "Formula", enabled = !busy, tinted = true) {
            if (candidates.size == 1) pasteFormula(candidates.first())
            else sheet(title) {
                candidates.forEachIndexed { index, source ->
                    add(preview(source))
                    choices(InkChoice("$title ${index + 1}", "Formula") { pasteFormula(source) }, columns = 1)
                }
            }
        }, MATCH_PARENT, WRAP_CONTENT)
    }

    private fun message(text: String, user: Boolean, live: Boolean = false,
                        formulas: List<IntRange> = emptyList()) = ui.row(true).apply {
        val pad = activity.dp(12)
        gravity = Gravity.START
        setPadding(pad, pad, pad, if (user || live) pad else activity.dp(4))
        background = ui.round(if (user) ui.highlight else ui.card, 12)
        val body = ui.label(text, 16f).apply {
            setTextIsSelectable(true)
            setLineSpacing(0f, 1.16f)
        }
        addView(body, MATCH_PARENT, WRAP_CONTENT)
        if (live) reply = body
        else if (!user) {
            formulaAction(text, formulas)
            val actions = ui.row()
            actions.addView(ui.action(tr("controls.assistant.pasteBack"), "Paste", enabled = !busy && text.length <= 20000) {
                if (host.board.insertText(text)) { host.message(tr("app.assistant.insertedText")); close() }
                else host.message(tr("dialogs.toast.saveFailed"))
            }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            actions.addView(ui.action(tr("controls.assistant.exportPptx"), "Slideshow", enabled = !busy && text.length <= 24000) {
                export(text)
            }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            addView(actions, MATCH_PARENT, WRAP_CONTENT)
        }
    }

    private fun transcript(): ScrollView {
        val area = ui.row(true).apply { gravity = Gravity.TOP or Gravity.START }
        fun item(view: View) {
            area.addView(view, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply {
                bottomMargin = activity.dp(10)
            })
        }
        if (profiles.active == null) item(ui.label(tr("controls.assistant.demo"), 13f, ui.secondary))
        if (draft.messages.isEmpty() && pending == null) {
            item(ui.label(tr("modules.ai.window.emptyPrompt"), if (sidebar) 25f else 21f, bold = true).apply {
                setPadding(0, activity.dp(if (host.layout.height < 450) 4 else 22), 0, activity.dp(5))
            })
            if (profiles.active == null) item(message(tr("app.assistant.sample"), false))
            if (!sidebar) item(ui.action(tr("modules.ai.module.connectionsTitle"), "Settings", enabled = !busy,
                tinted = true) { connections() })
        }
        for (turn in draft.messages) item(message(turn.text, turn.user, formulas = turn.formulas))
        if (pending != null) {
            item(message(prompt, true))
            item(message(streaming.ifBlank { tr("controls.assistant.status.streaming") }, false, live = true))
        } else if (busy) item(android.widget.ProgressBar(activity))
        if (error.isNotBlank()) item(ui.label(error, 14f, ui.danger))
        if (draft.files.isNotEmpty()) {
            item(ui.label(tr("controls.assistantLibrary.attachments"), 13f, ui.secondary, true))
            for (file in draft.files) {
                val row = ui.row()
                row.background = ui.round(ui.card)
                file.thumbnail?.let { bytes ->
                    val preview = ImageView(activity).apply {
                        contentDescription = file.name
                        scaleType = ImageView.ScaleType.FIT_CENTER
                        setImageBitmap(BitmapFactory.decodeByteArray(bytes, 0, bytes.size))
                        val inset = activity.dp(4)
                        setPadding(inset, inset, inset, inset)
                        isFocusable = true
                        setOnClickListener { viewAttachment(file) }
                        isEnabled = !busy
                    }
                    row.addView(preview, activity.dp(if (host.layout.compact) 60 else 96), activity.dp(68))
                }
                val title = ui.label(file.name, 14f).apply {
                    setPaddingRelative(activity.dp(10), 0, 0, 0)
                    maxLines = 2
                    ellipsize = TextUtils.TruncateAt.MIDDLE
                }
                row.addView(title, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                row.tool(tr("modules.ai.composer.removeAttachment") + file.name, "Cancel") {
                    removeAttachment(file)
                }
                item(row)
            }
            if (draft.hasImage && profiles.active != null) {
                val columns = if (host.layout.width < 360 || activity.resources.configuration.fontScale > 1.3f) 2 else 4
                for (line in AssistantMode.entries.chunked(columns)) {
                    val modes = ui.row()
                    for (mode in line) {
                        modes.addView(ui.action(tr(mode.label), "", selected = draft.mode == mode, enabled = !busy) {
                            draft.mode = mode
                            rebuild()
                        }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                    }
                    item(modes)
                }
            }
        }
        return ScrollView(activity).apply {
            addView(area)
            clipToPadding = false
            setPadding(activity.dp(6), activity.dp(6), activity.dp(6), 0)
        }
    }

    private fun compose(): LinearLayout = ui.row().apply {
        background = ui.round(ui.card, 14, ui.border)
        tool(tr("controls.assistantLibrary.attachments"), "Add", !busy && draft.files.size < 4) { addFile() }
        val field = EditText(activity).apply {
            setText(draft.input)
            setSelection(text.length)
            hint = tr("modules.ai.window.inputPlaceholder")
            setHintTextColor(ui.secondary)
            setTextColor(ui.text)
            setTextSize(16f)
            background = null
            minimumHeight = unit
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE
            filters = arrayOf(InputFilter.LengthFilter(12000))
            minLines = 1
            maxLines = if (host.layout.height < 450) 2 else 5
            imeOptions = EditorInfo.IME_FLAG_NO_EXTRACT_UI
            isEnabled = !busy
            isSaveEnabled = false
            setPadding(activity.dp(3), activity.dp(8), activity.dp(3), activity.dp(8))
        }
        editor = field
        addView(field, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        if (pending != null) tool(tr("controls.assistant.stop"), "Cancel", true, true, ::stop)
        else tool(tr("controls.assistant.send"), "ChevronRight", selected = true, click = ::send)
    }

    private fun header() = ui.row().apply {
        tool(tr("dialogs.common.close"), "Cancel", true, click = ::close)
        addView(ui.action(modelTitle, "Contact", enabled = !busy) { connections() },
            LinearLayout.LayoutParams(0, unit, 1f))
        if (!sidebar) {
            tool(tr("modules.ai.agent.newConversation"), "Add", click = ::newConversation)
            tool(tr("controls.assistantLibrary.sessionArchive"), "History") { history() }
        }
        tool(tr("modules.ai.module.connectionsTitle"), "Settings") { connections() }
    }

    private fun sidePanel() = ScrollView(activity).apply {
        val area = ui.row(true).apply {
            background = ui.round(ui.card, 12)
            gravity = Gravity.TOP or Gravity.START
            val pad = activity.dp(12)
            setPadding(pad, pad, pad, pad)
        }
        area.addView(ui.label(tr("controls.assistant.title"), 20f, bold = true), MATCH_PARENT, unit)
        area.addView(ui.action(tr("modules.ai.agent.newConversation"), "Add", enabled = !busy,
            selected = true, action = ::newConversation), MATCH_PARENT, WRAP_CONTENT)
        area.addView(ui.action(tr("modules.ai.module.connectionsTitle"), "Settings", enabled = !busy) {
            connections()
        }, MATCH_PARENT, WRAP_CONTENT)
        area.addView(ui.action(tr("controls.assistantLibrary.sessionArchive"), "History", enabled = !busy) {
            history()
        }, MATCH_PARENT, WRAP_CONTENT)
        for (record in archive.entries(profiles.active)) {
            area.addView(ui.action(record.title, "Memo", selected = draft.id == record.id, enabled = !busy) {
                openRecord(record)
            }, MATCH_PARENT, WRAP_CONTENT)
        }
        addView(area)
        isFillViewport = true
    }

    fun rebuild() {
        if (closed) return
        remember()
        reply = null
        renderedUi = ui
        renderedSidebar = sidebar
        window.fit()
        val root = window.panel
        root.removeAllViews()
        val body = ui.row()
        if (sidebar) body.addView(sidePanel(), activity.dp(232), MATCH_PARENT)
        val chat = ui.row(true)
        if (sidebar) chat.setPaddingRelative(activity.dp(12), 0, 0, 0)
        chat.addView(header(), MATCH_PARENT, unit)
        val transcript = transcript()
        scroll = transcript
        chat.addView(transcript, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        profiles.active?.let { profile ->
            val destination = java.net.URI(profile.endpoint).rawAuthority
            chat.addView(ui.label(tr("app.assistant.sendNotice", destination), 12f, ui.secondary).apply {
                maxLines = 3
                ellipsize = TextUtils.TruncateAt.END
                setPadding(activity.dp(6), activity.dp(4), activity.dp(6), activity.dp(6))
            }, MATCH_PARENT, WRAP_CONTENT)
        }
        chat.addView(compose(), MATCH_PARENT, WRAP_CONTENT)
        body.addView(chat, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f))
        root.addView(body, MATCH_PARENT, MATCH_PARENT)
        if (draft.messages.isNotEmpty() || busy || draft.files.isNotEmpty() || error.isNotBlank()) bottom()
    }
}
