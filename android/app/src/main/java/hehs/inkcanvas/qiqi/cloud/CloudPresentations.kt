package hehs.inkcanvas.qiqi.cloud

import hehs.inkcanvas.qiqi.lab.LabBridgeProtocol
import hehs.inkcanvas.qiqi.lab.LabSeries
import org.json.JSONObject

internal data class CloudPresentation(val id: String, val kind: String, val title: String, val revision: Int)
internal data class CloudLabRevision(val revision: Int, val frame: LabSeries?)

/** The caller owns the authenticated session and serializes all presentation requests. */
internal class CloudPresentations(private val request: (String, JSONObject?) -> JSONObject) {
    fun listLab(): List<CloudPresentation> {
        val result = request(PATH, null)
        val items = result.optJSONArray("items") ?: invalid()
        if (!result.hasOnly("items") || items.length() > 4) invalid()
        val entries = List(items.length()) { index -> parseEntry(items.optJSONObject(index) ?: invalid()) }
        if (entries.distinctBy(CloudPresentation::id).size != entries.size) invalid()
        return entries.filter { it.kind == LAB }
    }

    fun createLab(title: String): CloudPresentation {
        if (!validTitle(title)) invalid()
        return parseEntry(request(PATH, JSONObject().put("kind", LAB).put("title", title))).also {
            if (it.kind != LAB || it.title != title.trim() || it.revision != 0) invalid()
        }
    }

    fun publishLab(entry: CloudPresentation, frame: LabSeries) {
        if (entry.kind != LAB || LabBridgeProtocol.frame(frame.json) == null) invalid()
        val seq = frame.json.int("seq")
        val result = request(path(entry.id) + "/frame", JSONObject().put("seq", seq).put("data", frame.json))
        if (!result.hasOnly("revision") || result.int("revision") != seq) invalid()
    }

    fun watchLab(entry: CloudPresentation, after: Int): CloudLabRevision {
        if (entry.kind != LAB || after < 0) invalid()
        val result = request(path(entry.id) + "/frame?after=$after", null)
        val revision = result.int("revision")
        if (!result.hasOnly("revision", "data") || revision < after) invalid()
        if (revision == after && result.isNull("data")) return CloudLabRevision(after, null)
        val frame = LabBridgeProtocol.frame(result.optJSONObject("data")) ?: invalid()
        if (revision <= after || frame.json.int("seq") != revision) invalid()
        return CloudLabRevision(revision, frame)
    }

    /** Missing or expired shares already satisfy the stop action. */
    fun stop(entry: CloudPresentation) {
        try {
            val result = request(path(entry.id) + "/stop", JSONObject())
            if (!result.hasOnly("stopped") || result.opt("stopped") != true) invalid()
        } catch (failure: CloudFailure) {
            if (failure.status != 404) throw failure
        }
    }

    private fun parseEntry(item: JSONObject): CloudPresentation {
        if (!item.hasOnly("id", "kind", "title", "revision")) invalid()
        val id = (item.opt("id") as? String)?.takeIf(idFormat::matches) ?: invalid()
        val kind = (item.opt("kind") as? String)?.takeIf { it == LAB || it == "screen" } ?: invalid()
        val title = (item.opt("title") as? String)?.takeIf(::validTitle) ?: invalid()
        val revision = item.int("revision").takeIf { it >= 0 } ?: invalid()
        return CloudPresentation(id, kind, title, revision)
    }

    private fun validTitle(title: String) = title.length <= 160 && title.isNotBlank() &&
        title.codePointCount(0, title.length) <= 80 && title.codePoints().noneMatch { code ->
            code in 0..31 || code in 127..159 || code in 0x202a..0x202e || code in 0x2066..0x2069 || code in 0xd800..0xdfff
        }

    private fun path(id: String) = if (idFormat.matches(id)) "$PATH/$id" else invalid()
    private fun JSONObject.hasOnly(vararg fields: String) = keys().asSequence().toSet() == fields.toSet()
    private fun JSONObject.int(field: String) = opt(field) as? Int ?: invalid()
    private fun invalid(): Nothing = throw CloudFailure("app.presentation.invalid")

    private companion object {
        const val PATH = "presentations"
        const val LAB = "lab"
        val idFormat = Regex("[0-9a-f]{32}")
    }
}
