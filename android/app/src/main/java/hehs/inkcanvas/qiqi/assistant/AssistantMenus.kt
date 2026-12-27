package hehs.inkcanvas.qiqi.assistant

import android.text.InputFilter
import android.text.InputType
import android.view.View
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.inputmethod.EditorInfo
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.InkChoice
import hehs.inkcanvas.qiqi.dp
import java.util.UUID

private const val API = "modules.ai.connectionSettings."
private const val LIBRARY = "controls.assistantLibrary."

internal fun AssistantPanel.connections() {
    val title = tr("modules.ai.module.connectionsTitle")
    sheet(title) {
        choices(InkChoice(tr("app.assistant.offline"), "Contact", profiles.active == null) {
            dismiss()
            if (profiles.active != null) replaceContext(title) { profiles.select(null); reset() }
        }, columns = 1)
        for (entry in profiles.all) {
            val row = ui.row()
            row.addView(ui.action(entry.name + " · " + entry.model, "",
                selected = entry == profiles.active) {
                dismiss()
                if (entry != profiles.active) replaceContext(title) { profiles.select(entry.id); reset() }
            }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            row.addView(ui.action(tr("app.courseware.edit"), "Edit", caption = false) {
                dismiss()
                editConnection(entry)
            }, activity.dp(48), activity.dp(48))
            add(row)
        }
        choices(InkChoice(tr(API + "useCustomApi"), "Add", enabled = profiles.all.size < AssistantProfiles.LIMIT) {
            dismiss()
            editConnection(null)
        }, columns = 1)
    }
}

private fun AssistantPanel.editConnection(previous: ModelProfile?) {
    sheet(tr(API + "apiAndAuth")) {
        var protocol = previous?.protocol ?: AssistantProtocol.Chat
        section(tr(API + "apiFormat"))
        val buttons = mutableListOf<Pair<AssistantProtocol, View>>()
        for (pair in AssistantProtocol.entries.chunked(2)) {
            val row = ui.row()
            for (option in pair) {
                val item = ui.action(option.label, "", tinted = true, selected = protocol == option) {
                    protocol = option
                    for ((candidate, button) in buttons) {
                        button.isSelected = candidate == protocol
                        button.background = ui.clickable(if (button.isSelected) ui.highlight else ui.card,
                            stroke = if (button.isSelected) ui.accent else ui.card)
                    }
                }
                buttons.add(option to item)
                row.addView(item, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply {
                    setMargins(activity.dp(2), activity.dp(2), activity.dp(2), activity.dp(2))
                })
            }
            add(row)
        }
        section(tr(API + "connectionName"))
        val title = input(previous?.name.orEmpty(), tr(LIBRARY + "modelName")).apply {
            filters = arrayOf(InputFilter.LengthFilter(96))
        }
        section(tr(API + "apiUrl"))
        val url = input(previous?.endpoint.orEmpty(), "https://").apply {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI
            filters = arrayOf(InputFilter.LengthFilter(2048))
        }
        section(tr(LIBRARY + "modelId"))
        val model = input(previous?.model.orEmpty(), tr(LIBRARY + "modelId")).apply {
            filters = arrayOf(InputFilter.LengthFilter(256))
        }
        val stored = previous != null && profiles.hasKey(previous)
        section(tr("modules.ai.archive.apiKeyLabel"))
        val password = input("", if (stored) "••••••••" else "").apply {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD
            imeOptions = EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING or EditorInfo.IME_FLAG_NO_EXTRACT_UI
            importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
            isSaveEnabled = false
            filters = arrayOf(InputFilter.LengthFilter(4096))
        }
        if (stored) text(tr("app.assistant.keyHint"))
        var forget = false
        if (stored) {
            add(ui.action(tr("app.assistant.forgetKey"), "EraseTool") {
                forget = true
                password.text.clear()
                password.hint = ""
            })
        }
        val status = text("", true).apply { visibility = View.GONE }
        choices(InkChoice(tr(API + "saveAndUse"), "Save", selected = true) {
            val entry = runCatching {
                ModelProfile(previous?.id ?: UUID.randomUUID().toString(), title.text.toString().trim(),
                    url.text.toString().trim(), model.text.toString().trim(), protocol).also { it.target() }
            }.getOrNull()
            val raw = password.text.toString().trim()
            if (entry == null || runCatching { validateKey(raw) }.isFailure) {
                status.text = tr("dialogs.toast.invalidModelConfig")
                status.visibility = View.VISIBLE
            } else if (stored && previous?.scope != entry.scope && raw.isEmpty() && !forget) {
                status.text = tr("app.assistant.keyHint")
                status.visibility = View.VISIBLE
            } else {
                val replacement = if (forget || raw.isNotEmpty()) raw else null
                val changed = profiles.active.conversationScope != entry.conversationScope
                password.text.clear()
                dismiss()
                val save: () -> Unit = {
                    work("dialogs.toast.modelSaveFailed", { profiles.upsert(entry, replacement) }) {
                        if (changed) reset()
                        host.message(tr(API + "savedNextMessage"))
                    }
                }
                if (changed) replaceContext(tr(API + "saveAndUse"), save) else save()
            }
        }, columns = 1)
        if (previous != null) {
            choices(InkChoice(tr(API + "deleteConnection"), "Delete", color = ui.danger) {
                password.text.clear()
                dismiss()
                confirm(tr(API + "deleteAiConnection"), tr(API + "deleteConfirm")) {
                    val selected = profiles.active == previous
                    profiles.delete(previous.id)
                    if (selected) reset() else rebuild()
                }
            }, columns = 1)
        }
    }
}

internal fun AssistantPanel.openRecord(record: Conversation) {
    if (record.id == draft.id && record.turns == draft.messages && draft.files.isEmpty()) return
    if (draft.hasContext) confirm(record.title, tr("dialogs.common.discardChanges")) { restore(record) }
    else restore(record)
}

internal fun AssistantPanel.history() {
    sheet(tr(LIBRARY + "sessionArchive")) {
        text(tr("app.assistant.archiveHint"))
        choices(InkChoice(tr("dialogs.common.save"), "Save", enabled = draft.messages.isNotEmpty()) {
            dismiss()
            runCatching { archive.save(draft.archive(profiles.active)) }
                .onSuccess { rebuild(); history() }
                .onFailure { host.message(tr("dialogs.toast.archiveSaveFailed")) }
        }, columns = 1)
        val records = archive.entries(profiles.active)
        val other = archive.others(profiles.active)
        if (records.isEmpty() && other.isEmpty()) text(tr("modules.ai.workspace.empty"))
        for (record in records + other) {
            val external = record.scope != profiles.active.conversationScope
            val row = ui.row()
            row.addView(ui.action(record.title, if (external) "Lock" else "Memo", selected = draft.id == record.id) {
                dismiss()
                if (!external) openRecord(record)
                else sheet(record.title) {
                    record.turns.forEach { turn ->
                        text(turn.text).apply { setTextIsSelectable(true) }
                    }
                }
            }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            row.addView(ui.action(tr("dialogs.common.delete"), "Delete", caption = false) {
                dismiss()
                confirm(tr("dialogs.common.delete"), record.title) {
                    archive.remove(record.id)
                    rebuild()
                    history()
                }
            }, activity.dp(48), activity.dp(48))
            add(row)
        }
    }
}
