package hehs.inkcanvas.qiqi

import android.content.Context
import android.content.Intent
import android.content.pm.ShortcutInfo
import android.content.pm.ShortcutManager
import android.net.Uri
import android.os.Build
import android.provider.DocumentsContract
import hehs.inkcanvas.qiqi.board.MAX_PAGES
import hehs.inkcanvas.qiqi.features.OfficeRoute

internal enum class LaunchAction(val key: String, val glyph: String) {
    NOTE("mobile.quickNote", "PenPalette"),
    CAMERA("modules.other.visualizer.toolbar.capture", "Camera"),
    LIBRARY("app.module.library", "Library");

    val id = "ink-" + name.lowercase()
    private val action = "hehs.inkcanvas.qiqi.quick.$name"

    fun shortcut(context: Context, ui: InkUi): ShortcutInfo = ShortcutInfo.Builder(context, id)
        .setShortLabel(ui.tr(key))
        .setIcon(ui.launcherIcon(glyph))
        .setRank(ordinal)
        .setIntent(Intent(context, MainActivity::class.java).setAction(action)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP))
        .build()

    fun open(host: MainActivity) {
        when (this) {
            NOTE -> host.files.newBoard()
            CAMERA -> host.capture()
            LIBRARY -> host.files.library.open()
        }
    }

    companion object {
        fun from(intent: Intent) = entries.firstOrNull { intent.action == it.action }

        /** Update labels after a language change, without re-publishing shortcuts on every rotation. */
        fun publish(context: Context, ui: InkUi) {
            val service = context.getSystemService(ShortcutManager::class.java) ?: return
            try {
                if (service.isRateLimitingActive) return
                val current = service.dynamicShortcuts.associateBy { it.id }
                val configured = entries.take(service.maxShortcutCountPerActivity.coerceAtLeast(0))
                if (configured.all { current[it.id]?.shortLabel?.toString() == ui.tr(it.key) }) return
                service.addDynamicShortcuts(configured.map { it.shortcut(context, ui) })
            } catch (_: RuntimeException) {
                // Some launchers restrict dynamic shortcuts. The toolbar still exposes all actions.
            }
        }
    }
}

internal fun Context.acceptsDocument(uri: Uri): Boolean {
    val authority = uri.authority?.substringAfterLast('@') ?: return false
    return uri.scheme == "content" && authority.isNotBlank() && !authority.equals("$packageName.exchange", true)
}

/** Keep only the granted content address and an optional, known Office MIME hint. */
internal data class IncomingDocument(val uri: Uri, val officeHint: String?)

@Suppress("DEPRECATION")
internal fun Context.incomingDocument(source: Intent): IncomingDocument? {
    if (source.flags and Intent.FLAG_GRANT_READ_URI_PERMISSION == 0) return null
    return try {
        val uri = when (source.action) {
            Intent.ACTION_VIEW -> source.data
            Intent.ACTION_SEND -> {
                val clip = source.clipData
                if (clip != null && clip.itemCount != 1) return null
                val clipped = clip?.getItemAt(0)?.uri
                val stream = if (Build.VERSION.SDK_INT >= 33)
                    source.getParcelableExtra(Intent.EXTRA_STREAM, Uri::class.java)
                else source.getParcelableExtra<Uri>(Intent.EXTRA_STREAM)
                if (source.hasExtra(Intent.EXTRA_STREAM) && stream == null) return null
                if (clip != null && (clipped == null || (stream != null && stream != clipped))) return null
                stream ?: clipped
            }
            else -> null
        } ?: return null
        if (!acceptsDocument(uri)) return null
        IncomingDocument(uri, source.type?.substringBefore(';')?.trim()?.takeIf { OfficeRoute.format("", it) != null })
    } catch (_: RuntimeException) {
        null // A malformed parcel from an external sender must not abort activity creation.
    }
}

/** SAF may address the same document through a tree URI, a user-prefixed authority or a display hint. */
internal fun Uri.pointsToSameDocument(other: Uri?): Boolean {
    if (other == null) return false
    if (this == other) return true
    if (scheme != "content" || other.scheme != "content") return false
    val provider = authority?.substringAfterLast('@') ?: return false
    if (!provider.equals(other.authority?.substringAfterLast('@'), ignoreCase = true)) return false
    if (pathSegments == other.pathSegments) return true
    return try {
        DocumentsContract.getDocumentId(this) == DocumentsContract.getDocumentId(other)
    } catch (_: IllegalArgumentException) {
        false
    }
}

/** Android pickers use ClipData for multiple items. A sender may instead use EXTRA_STREAM. */
@Suppress("DEPRECATION")
internal fun Context.photoUris(intent: Intent): List<Uri> {
    val clipped = intent.clipData
    val sources = when {
        clipped != null && clipped.itemCount > 0 -> {
            if (clipped.itemCount > MAX_PAGES) throw PageLimitException()
            List(clipped.itemCount) { index -> requireNotNull(clipped.getItemAt(index).uri) }
        }
        intent.action == Intent.ACTION_SEND_MULTIPLE -> {
            if (Build.VERSION.SDK_INT >= 33)
                intent.getParcelableArrayListExtra(Intent.EXTRA_STREAM, Uri::class.java).orEmpty()
            else intent.getParcelableArrayListExtra<Uri>(Intent.EXTRA_STREAM).orEmpty()
        }
        else -> listOfNotNull(intent.data)
    }
    if (sources.size > MAX_PAGES) throw PageLimitException()
    require(sources.isNotEmpty() && sources.all { acceptsDocument(it) })
    return sources
}
