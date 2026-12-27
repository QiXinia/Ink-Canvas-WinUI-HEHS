package hehs.inkcanvas.qiqi.features

import java.util.Locale

internal data class OfficeInput(val name: String, val kind: String)

internal object OfficeRoute {
    // Surface only the renderer's explicit companion request. Corrupt archives stay generic failures.
    fun requiresUInkImages(status: Any) = status == "error:此 UInk 文稿需要 .extra 图片资源"

    // Android asset packaging strips a trailing .gz and inflates it. Keep the original bytes for DecompressionStream.
    fun packagedName(name: String) = if (name == "x2t.wasm.gz") "x2t.wasm.gzip" else name

    fun asset(url: String, method: String, main: Boolean): String? {
        if (method != "GET" || !url.startsWith(OfficeContract.RENDERER_ORIGIN)) return null
        if (main && url != OfficeContract.OFFICE_RENDERER_URL) return null
        val name = url.removePrefix(OfficeContract.RENDERER_ORIGIN)
        return name.takeIf { it in OfficeContract.assets }
    }

    private val legacyPowerPoint = listOf("application/mspowerpoint", "application/powerpoint")

    fun format(displayName: String, mime: String?): String? {
        val ext = displayName.substringAfterLast('.', "").lowercase(Locale.ROOT)
        if (ext in OfficeContract.types) return ext
        val type = mime?.substringBefore(';')?.trim()?.lowercase(Locale.ROOT)
        if (type in legacyPowerPoint) return "ppt"
        return OfficeContract.types.entries.find { it.value == type }?.key
    }

    val mimeTypes: List<String> = OfficeContract.types.values.distinct() + legacyPowerPoint + "application/octet-stream"
}
