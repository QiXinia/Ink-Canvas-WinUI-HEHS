package hehs.inkcanvas.qiqi

import android.text.format.Formatter
import java.io.File
import java.text.DateFormat
import java.util.Date

internal fun BoardMenus.archiveStatus(back: () -> Unit) {
    host.task("settings.storage.inspectFailed", { ArchiveStatusStore(host.filesDir).read() }) { status ->
        val dateTime = DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.SHORT,
            host.resources.configuration.locales[0])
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
