package hehs.inkcanvas.qiqi.geometry

import hehs.inkcanvas.qiqi.features.OfficeTransport
import java.util.Base64
import org.json.JSONObject

/** The renderer implements both the archive mapping and its XML safety checks for Android and Harmony. */
internal object GgbFiles {
    fun read(bridge: OfficeTransport): Construction {
        val payload = bridge.request("readGgb", maxChars = MAX_DEFINITION) as JSONObject
        return Construction.parse(payload.toString()).also { require(it.scene.points.isNotEmpty()) }
    }

    fun write(bridge: OfficeTransport, model: Construction): ByteArray {
        val text = model.json()
        require(text.length <= MAX_DEFINITION && model.scene.points.isNotEmpty() && model.scene.unresolved == 0)
        val payload = bridge.request("writeGgb", text, maxChars = 2 * 1024 * 1024) as String
        val bytes = Base64.getDecoder().decode(payload)
        require(bytes.size > 22 && bytes[0] == 'P'.code.toByte() && bytes[1] == 'K'.code.toByte())
        return bytes
    }
}
