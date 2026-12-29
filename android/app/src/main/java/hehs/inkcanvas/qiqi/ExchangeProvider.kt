package hehs.inkcanvas.qiqi

import android.content.ContentProvider
import android.content.ContentValues
import android.content.Context
import android.database.Cursor
import android.database.MatrixCursor
import android.net.Uri
import android.os.ParcelFileDescriptor
import android.provider.OpenableColumns
import hehs.inkcanvas.qiqi.board.ENB_MIME
import java.io.File
import java.io.FileNotFoundException
import java.util.UUID

/** Shares a single generated file via a temporary Intent grant. No storage permission is required. */
class ExchangeProvider : ContentProvider() {
    override fun onCreate(): Boolean = true

    override fun getType(uri: Uri): String = when (file(requireNotNull(context), uri).extension) {
        "jpg" -> "image/jpeg"
        "png" -> "image/png"
        "pdf" -> "application/pdf"
        "enb" -> ENB_MIME
        else -> "application/octet-stream"
    }

    override fun query(uri: Uri, projection: Array<out String>?, selection: String?,
                       selectionArgs: Array<out String>?, sortOrder: String?): Cursor {
        val item = file(requireNotNull(context), uri)
        val supported = arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE)
        val names = projection?.filter { it in supported }?.toTypedArray() ?: supported
        return MatrixCursor(names, 1).apply {
            val row = newRow()
            for (name in names) {
                row.add(if (name == OpenableColumns.DISPLAY_NAME) "Ink Canvas.${item.extension}" else item.length())
            }
        }
    }

    override fun openFile(uri: Uri, mode: String): ParcelFileDescriptor {
        val item = file(requireNotNull(context), uri)
        if (!item.isFile) throw FileNotFoundException()
        if (mode == "r") return ParcelFileDescriptor.open(item, ParcelFileDescriptor.MODE_READ_ONLY)
        if (item.extension != "jpg" || mode !in listOf("rw", "w", "wt", "rwt")) {
            throw FileNotFoundException()
        }
        val access = if (mode.startsWith("r")) ParcelFileDescriptor.MODE_READ_WRITE
            else ParcelFileDescriptor.MODE_WRITE_ONLY
        return ParcelFileDescriptor.open(item, access or
            (if (mode == "rw") 0 else ParcelFileDescriptor.MODE_TRUNCATE))
    }

    override fun insert(uri: Uri, values: ContentValues?): Uri? = throw UnsupportedOperationException()
    override fun update(uri: Uri, values: ContentValues?, selection: String?,
                        selectionArgs: Array<out String>?): Int = throw UnsupportedOperationException()
    override fun delete(uri: Uri, selection: String?, selectionArgs: Array<out String>?): Int =
        throw UnsupportedOperationException()

    companion object {
        private val namePattern = Regex("[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}[.](jpg|png|pdf|icink|enb)")
        private const val TTL = 24 * 60 * 60 * 1000L

        private fun root(context: Context) = File(context.cacheDir, "exchange")

        internal fun create(context: Context, extension: String): Uri {
            require(extension in listOf("jpg", "png", "pdf", "icink", "enb"))
            val dir = root(context)
            check(dir.isDirectory || dir.mkdirs())
            val expiry = System.currentTimeMillis() - TTL
            dir.listFiles()?.forEach { old ->
                if (namePattern.matches(old.name) && old.lastModified() < expiry) old.delete()
            }
            val item = File(dir, "${UUID.randomUUID()}.$extension")
            check(item.createNewFile())
            return Uri.Builder().scheme("content").authority(context.packageName + ".exchange")
                .appendPath(item.name).build()
        }

        internal fun file(context: Context, uri: Uri): File {
            val name = uri.pathSegments.singleOrNull()
            if (uri.scheme != "content" || uri.authority != context.packageName + ".exchange" ||
                name == null || !namePattern.matches(name)) throw FileNotFoundException()
            return File(root(context), name)
        }
    }
}
