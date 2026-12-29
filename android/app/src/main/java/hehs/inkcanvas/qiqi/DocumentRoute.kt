package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.ENB_MIME
import hehs.inkcanvas.qiqi.features.OfficeRoute
import java.util.Locale

internal enum class DocumentRoute {
    BOARD, ENB, UINK, PDF, OFFICE, IMAGE, VIDEO;

    companion object {
        fun choose(name: String, mimeType: String?): DocumentRoute {
            val extension = name.substringAfterLast('.', "").lowercase(Locale.ROOT)
            val mime = mimeType?.substringBefore(';')?.trim()?.lowercase(Locale.ROOT).orEmpty()
            return when {
                extension == "icink" -> BOARD
                extension == "enb" -> ENB
                extension == "uink" -> UINK
                extension == "pdf" -> PDF
                OfficeRoute.format(name, null) != null -> OFFICE
                extension in setOf("png", "jpeg", "jpg", "gif", "heic", "heif", "webp", "bmp", "avif") -> IMAGE
                extension in setOf("webm", "mp4", "m4v", "mov", "mkv", "3gp") -> VIDEO
                mime == "application/pdf" -> PDF
                mime == ENB_MIME || mime == "application/x-enb" -> ENB
                mime == "application/vnd.inkcanvas.uink" -> UINK
                mime.startsWith("image/") -> IMAGE
                mime.startsWith("video/") -> VIDEO
                OfficeRoute.format("", mime) != null -> OFFICE
                else -> BOARD
            }
        }
    }
}
