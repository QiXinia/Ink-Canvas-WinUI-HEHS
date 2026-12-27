package hehs.inkcanvas.qiqi.features

import android.net.Uri
import android.provider.OpenableColumns
import hehs.inkcanvas.qiqi.FeatureHost
import java.io.File
import java.io.OutputStream

internal fun FeatureHost.fileName(uri: Uri): String {
    val fallback = uri.lastPathSegment?.substringAfterLast('/').orEmpty()
    return runCatching {
        val column = OpenableColumns.DISPLAY_NAME
        activity.contentResolver.query(uri, arrayOf(column), null, null, null)?.use { cursor ->
            if (cursor.moveToFirst()) cursor.getString(cursor.getColumnIndexOrThrow(column)) else null
        }
    }.getOrNull().orEmpty().ifBlank { fallback }.substringAfterLast('/').substringAfterLast('\\')
        .replace(Regex("[\\x00-\\x1f\\u202a-\\u202e\\u2066-\\u2069]"), " ").takeLast(256)
}

internal fun FeatureHost.writeCopy(uri: Uri, bytes: ByteArray) {
    require(bytes.isNotEmpty())
    writeCopy(uri) { it.write(bytes) }
}

internal fun FeatureHost.writeCopy(uri: Uri, file: File) {
    require(file.length() > 0)
    writeCopy(uri) { out -> file.inputStream().use { it.copyTo(out, 64 * 1024) } }
}

private fun FeatureHost.writeCopy(uri: Uri, write: (OutputStream) -> Unit) {
    val resolver = activity.contentResolver
    val stream = try {
        resolver.openOutputStream(uri, "wt")
    } catch (_: java.io.FileNotFoundException) {
        resolver.openOutputStream(uri, "w")
    }
    checkNotNull(stream).use { out ->
        write(out)
        out.flush()
    }
}

internal fun FeatureHost.target() = Triple(board.revision, board.isSideBoard, board.pageIndex)
