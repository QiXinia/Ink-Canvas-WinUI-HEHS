package hehs.inkcanvas.qiqi

import android.text.format.Formatter
import java.io.File
import java.text.DateFormat
import java.util.Date
import java.util.Locale

internal fun BoardMenus.archiveStatus(back: () -> Unit) {
    host.task("settings.storage.inspectFailed", {
        ArchiveStatusStore(host.filesDir).read() to AutomaticBoardStore(host.filesDir).list().firstOrNull()
    }) { (status, automatic) ->
        val dateTime = archiveDateFormat()
        host.sheet(tr("settings.archive.state.title")) {
            parent(back)
            if (status.success == null && status.failure == null) text(tr("settings.archive.state.noArchive"))
            status.success?.let { saved ->
                text(tr("settings.archive.state.savedAt", dateTime.format(Date(saved.at)), saved.pages,
                    Formatter.formatShortFileSize(host, saved.bytes), saved.title))
            }
            status.failure?.let { failed ->
                val time = dateTime.format(Date(failed.at))
                text(tr("settings.archive.state.saveFailed", time).trimStart())
                if (failed.nameInUse) text(tr("modules.library.store.nameConflict"))
            }
            if (automatic != null) text(tr("settings.archive.state.lastAuto", dateTime.format(Date(automatic.modified)),
                Formatter.formatShortFileSize(host, automatic.bytes), automatic.name).trimStart())
            val next = host.boardArchive.nextCheck
            if (next != null) text(tr("settings.archive.state.nextCheck", dateTime.format(Date(next))).trimStart())
            else if (!AutomaticArchivePolicy.read(host.preferences).periodic)
                text(tr("settings.archive.state.autoOff").trimStart())
        }
    }
}

internal fun BoardMenus.storageUsage(back: () -> Unit, result: ShareCleanup? = null) {
    val copies = ExchangeCopies(host.cacheDir)
    fun size(bytes: Long) = Formatter.formatShortFileSize(host, bytes)
    host.task("settings.storage.inspectFailed", {
        localStorageUsage(host.filesDir, host.noBackupFilesDir, host.cacheDir, File(host.applicationInfo.dataDir, "shared_prefs"))
    }) { usage ->
        host.sheet(tr("settings.storage.section.application")) {
            parent(back)
            if (result != null) text(tr("settings.storage.clean.done", size(result.bytes), result.removed, result.kept))
            section(tr("settings.storage.section.userData"))
            text(tr("settings.storage.library.title", usage.books.size, usage.checkpoints.size))
            command(option("controls.boardLibrary.localBoards", "Library") { files.library.open() },
                size(usage.books.sumOf(LocalBoard::bytes)), opensMenu = true)
            command(option("controls.boardLibrary.historySnapshots", "History") { files.library.open(true) },
                size(usage.checkpoints.sumOf(LocalBoard::bytes)), opensMenu = true)
            command(InkChoice(tr("settings.storage.autoSaved.title", usage.automatic.size), "History") {
                automaticArchiveList { storageUsage(back) }
            }, size(usage.automatic.sumOf(AutomaticBoard::bytes)), opensMenu = true)
            text(tr("settings.storage.mobileRecovery.title") + " · " + size(usage.recoveryBytes))
            text(tr("settings.storage.config.title") + " · " + size(usage.settingsBytes))
            section(tr("settings.storage.section.cache"))
            text(tr("settings.storage.mobileShareCopies.title") + " · " + size(usage.shares.bytes))
            val expired = usage.shares.expired
            command(InkChoice(tr("settings.storage.clean.action"), "Delete", enabled = expired.isNotEmpty()) {
                confirmShareCleanup(back, copies, expired)
            }, size(expired.sumOf(ShareCopy::bytes)), opensMenu = true)
            command(option("settings.storage.refresh.action", "Folder") { storageUsage(back) })
        }
    }
}

internal fun BoardMenus.automaticArchiveRetention(back: () -> Unit) {
    val prefs = host.preferences
    val prior = AutomaticArchivePolicy.read(prefs).keep
    retentionOptions(back, prior != null, AutomaticArchivePolicy.keepCount(prefs)) { enabled, count ->
        fun apply() {
            prefs.edit().putBoolean(AutomaticArchivePolicy.RETENTION, enabled)
                .putInt(AutomaticArchivePolicy.KEEP, count).apply()
            back()
        }
        if (!enabled || (prior != null && count >= prior)) apply()
        else host.sheet(tr("settings.archive.mobileRetention.title")) {
            val edit = { automaticArchiveRetention(back) }
            parent(edit)
            text(tr("settings.archive.mobileRetention.confirm", count))
            choices(
                InkChoice(tr("board.common.cancel")) { dismiss(); edit() },
                InkChoice(tr("board.common.confirm"), "CheckMark", color = host.ui.danger) { dismiss(); apply() },
            )
        }
    }
}

private fun BoardMenus.retentionOptions(back: () -> Unit, enabled: Boolean, initial: Int, apply: (Boolean, Int) -> Unit) {
    host.sheet(tr("settings.archive.section.cleanup")) {
        parent(back)
        var keep = initial
        val switch = toggle(tr("settings.archive.mobileRetention.title"), enabled) {}
        slider(tr("settings.archive.keepCount.title"), initial, AutomaticArchivePolicy.KEEP_RANGE) { keep = it }
        primary(InkChoice(tr("board.common.confirm"), "CheckMark") { dismiss(); apply(switch.isChecked, keep) })
    }
}

internal fun BoardMenus.automaticArchiveList(back: () -> Unit) {
    val store = AutomaticBoardStore(host.filesDir, host::loadBoardWithPdf)
    host.task("app.notice.openLibraryFailed.title", store::list) { copies ->
        automaticArchivePage(store, copies, 0, back)
    }
}

private fun BoardMenus.automaticArchivePage(store: AutomaticBoardStore, copies: List<AutomaticBoard>, start: Int,
                                            back: () -> Unit) {
    val dateTime = archiveDateFormat()
    val pageSize = 24
    host.sheet(tr("settings.archive.mobileList.title")) {
        parent(back)
        if (copies.isEmpty()) {
            emptyState("History", tr("settings.archive.state.noAuto").trimStart())
            return@sheet
        }
        for (copy in copies.drop(start).take(pageSize)) {
            val title = dateTime.format(Date(copy.modified))
            command(InkChoice(title, "History") {
                host.sheet(title) {
                    parent { automaticArchivePage(store, copies, start, back) }
                    primary(InkChoice(tr("dialogs.common.restore"), "OpenFile") { dismiss(); restoreArchive(store, copy) })
                }
            }, Formatter.formatShortFileSize(host, copy.bytes), opensMenu = true)
        }
        if (copies.size > pageSize) choices(
            InkChoice(tr("board.toolbar.previousPage"), "ChevronLeft", enabled = start > 0) {
                automaticArchivePage(store, copies, start - pageSize, back)
            },
            InkChoice(tr("board.toolbar.nextPage"), "ChevronRight", enabled = start + pageSize < copies.size) {
                automaticArchivePage(store, copies, start + pageSize, back)
            },
        )
    }
}

private fun BoardMenus.restoreArchive(store: AutomaticBoardStore, copy: AutomaticBoard) {
    host.task("app.board.restoreSnapshotFailed", { store.read(copy) }) { snapshot ->
        host.replaceDocument {
            fun restore() {
                board.load(snapshot)
                host.savedOrReplaced()
            }
            if (!host.hasUnsavedBoard) restore()
            else {
                val current = board.snapshot()
                host.task("app.board.snapshotFailed", { LocalBoardStore(host.filesDir).checkpoint(current) }) {
                    if (board.revision == current.revision) restore()
                    else host.message(tr("board.exit.stillChanging"))
                }
            }
        }
    }
}

private fun BoardMenus.archiveDateFormat() = DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.MEDIUM,
    Locale.forLanguageTag(host.ui.strings.tag))

private fun BoardMenus.confirmShareCleanup(back: () -> Unit, copies: ExchangeCopies, approved: List<ShareCopy>) {
    val refresh = { storageUsage(back) }
    host.sheet(tr("settings.storage.mobileShareCopies.title")) {
        parent(refresh)
        text(tr("settings.storage.mobileShareCleanup.confirm", approved.size,
            Formatter.formatShortFileSize(host, approved.sumOf(ShareCopy::bytes))))
        choices(
            InkChoice(tr("board.common.cancel")) { dismiss(); refresh() },
            InkChoice(tr("settings.storage.clean.action"), "Delete", color = host.ui.danger) {
                dismiss()
                host.task("settings.storage.clean.failed", { copies.clean(approved) }) { storageUsage(back, it) }
            },
        )
    }
}
