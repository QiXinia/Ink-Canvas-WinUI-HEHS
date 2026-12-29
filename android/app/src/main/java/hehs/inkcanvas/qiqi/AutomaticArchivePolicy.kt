package hehs.inkcanvas.qiqi

import android.content.SharedPreferences
import hehs.inkcanvas.qiqi.board.BoardSnapshot

internal data class AutomaticArchivePolicy(
    val periodic: Boolean = false,
    val onExit: Boolean = false,
    val onlyChanged: Boolean = true,
    val skipEmpty: Boolean = true,
    val minutes: Int = DEFAULT_MINUTES,
    val keep: Int? = null,
) {
    val intervalMs: Long get() = minutes * 60_000L

    fun eligible(snapshot: BoardSnapshot, dirty: Boolean, savedRevision: Long): Boolean {
        if (onlyChanged && (!dirty || snapshot.revision == savedRevision)) return false
        if (!skipEmpty) return true
        val document = snapshot.document
        return document.main.pages.any { it.elements.isNotEmpty() } ||
            document.side?.pages?.any { it.elements.isNotEmpty() } == true
    }

    companion object {
        const val PERIODIC = "boardAutoArchive"
        const val ON_EXIT = "boardAutoArchiveOnExit"
        const val ONLY_CHANGED = "boardAutoArchiveChanged"
        const val SKIP_EMPTY = "boardAutoArchiveSkipEmpty"
        const val MINUTES = "boardAutoArchiveMinutes"
        const val RETENTION = "boardAutoArchiveRetention"
        const val KEEP = "boardAutoArchiveKeep"
        const val DEFAULT_MINUTES = 5
        const val DEFAULT_KEEP = 20
        val MINUTES_RANGE = 1..120
        val KEEP_RANGE = 1..100
        val keys = setOf(PERIODIC, ON_EXIT, ONLY_CHANGED, SKIP_EMPTY, MINUTES, RETENTION, KEEP)

        fun read(prefs: SharedPreferences) = AutomaticArchivePolicy(
            prefs.getBoolean(PERIODIC, false),
            prefs.getBoolean(ON_EXIT, false),
            prefs.getBoolean(ONLY_CHANGED, true),
            prefs.getBoolean(SKIP_EMPTY, true),
            prefs.getInt(MINUTES, DEFAULT_MINUTES).coerceIn(MINUTES_RANGE),
            keepCount(prefs).takeIf { prefs.getBoolean(RETENTION, false) },
        )

        fun keepCount(prefs: SharedPreferences) = prefs.getInt(KEEP, DEFAULT_KEEP).coerceIn(KEEP_RANGE)
    }
}
