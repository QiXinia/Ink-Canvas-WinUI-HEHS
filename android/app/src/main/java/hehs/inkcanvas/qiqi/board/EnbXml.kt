package hehs.inkcanvas.qiqi.board

import android.util.Xml
import org.xmlpull.v1.XmlPullParser
import org.xmlpull.v1.XmlSerializer
import java.io.OutputStream

private val enbFields = setOf(
    "Id", "Slides", "Width", "Height", "BackgroundType", "BackgroundValue", "Res_BackgroundImage",
    "Thickness", "ForegroundColor", "Points", "InkType", "Res_SourcePath", "Transform",
    "BitmapWidth", "BitmapHeight", "StartPoint", "EndPoint", "IsClosed",
)

internal fun readEnbPackage(
    bytes: ByteArray,
    type: String,
    data: (Map<String, String>) -> Unit,
    element: (String, Map<String, String>) -> Unit = { _, _ -> },
) {
    val reader = Xml.newPullParser()
    reader.setFeature(XmlPullParser.FEATURE_PROCESS_DOCDECL, false)
    reader.setInput(bytes.inputStream(), null)
    var event = reader.enbToken()
    while (event != XmlPullParser.START_TAG) {
        require(event != XmlPullParser.END_DOCUMENT) { "Missing ENB XML package" }
        event = reader.enbToken()
    }
    val declared = reader.getAttributeValue(null, "Type")
    require(reader.name == "Package" && (declared == null || declared == type)) {
        "Unexpected ENB package type"
    }
    var dataSeen = false
    var childrenSeen = false
    reader.children {
        when (reader.name) {
            "Data" -> {
                require(!dataSeen) { "Duplicate ENB package data" }
                dataSeen = true
                data(reader.fields())
            }
            "Packages" -> {
                require(!childrenSeen && dataSeen) { "Invalid ENB package order" }
                childrenSeen = true
                reader.children {
                    if (reader.name != "Package") reader.skipElement()
                    else {
                        val kind = reader.getAttributeValue(null, "Type").orEmpty()
                        var values: Map<String, String>? = null
                        reader.children {
                            if (reader.name == "Data") {
                                require(values == null) { "Duplicate ENB element data" }
                                values = reader.fields()
                            } else reader.skipElement()
                        }
                        element(kind, values.orEmpty())
                    }
                }
            }
            else -> reader.skipElement()
        }
    }
    require(dataSeen) { "Missing ENB package data" }
    while (reader.enbToken() != XmlPullParser.END_DOCUMENT) {
        require(reader.eventType != XmlPullParser.START_TAG) { "Unexpected second ENB package" }
    }
}

private fun XmlPullParser.enbToken(): Int = nextToken().also { token ->
    require(token != XmlPullParser.DOCDECL && depth <= 32) { "Invalid ENB XML declaration or depth" }
}

private inline fun XmlPullParser.children(child: () -> Unit) {
    while (true) when (enbToken()) {
        XmlPullParser.START_TAG -> child()
        XmlPullParser.END_TAG -> return
        XmlPullParser.END_DOCUMENT -> error("Incomplete ENB package")
    }
}

private fun XmlPullParser.fields(): Map<String, String> = buildMap {
    children {
        val key = name
        if (key in enbFields) {
            require(key !in this) { "Duplicate ENB field" }
            put(key, fieldText())
        } else skipElement()
    }
}

private fun XmlPullParser.fieldText(): String {
    var single: String? = null
    var combined: StringBuilder? = null
    while (true) {
        val token = enbToken()
        when (token) {
            XmlPullParser.END_TAG -> return combined?.toString() ?: single.orEmpty()
            XmlPullParser.START_TAG, XmlPullParser.END_DOCUMENT -> error("Invalid ENB field")
            XmlPullParser.TEXT, XmlPullParser.CDSECT, XmlPullParser.IGNORABLE_WHITESPACE, XmlPullParser.ENTITY_REF -> {
                if (token == XmlPullParser.ENTITY_REF) {
                    val entity = name.orEmpty()
                    require(entity in setOf("amp", "lt", "gt", "apos", "quot") || entity.startsWith('#')) {
                        "Invalid ENB XML entity"
                    }
                }
                val segment = text.orEmpty()
                if (single == null) single = segment
                else {
                    val builder = combined ?: StringBuilder(single).also { combined = it }
                    builder.append(segment)
                }
            }
        }
    }
}

private fun XmlPullParser.skipElement() {
    val level = depth
    while (true) when (enbToken()) {
        XmlPullParser.END_TAG -> if (depth == level) return
        XmlPullParser.END_DOCUMENT -> error("Incomplete ENB package")
    }
}

internal fun writeEnbXml(output: OutputStream, content: XmlSerializer.() -> Unit) {
    val serializer = Xml.newSerializer()
    serializer.setOutput(output, "UTF-8")
    serializer.startDocument("UTF-8", false)
    serializer.content()
    serializer.endDocument()
}

internal inline fun XmlSerializer.enbTag(name: String, content: () -> Unit) {
    startTag(null, name)
    content()
    endTag(null, name)
}

internal inline fun XmlSerializer.enbPackage(type: String?, data: () -> Unit, children: () -> Unit = {}) {
    enbTag("Package") {
        type?.let { attribute(null, "Type", it) }
        enbTag("Data", data)
        children()
    }
}

internal fun XmlSerializer.enbField(tag: String, value: String) = enbTag(tag) { text(value) }
