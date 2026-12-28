package hehs.inkcanvas.qiqi

import android.content.res.AssetManager
import android.text.TextUtils
import android.view.View
import org.json.JSONObject
import java.text.NumberFormat
import java.util.Locale

data class InkLanguage(val tag: String, val name: String, val pack: String?)

internal fun matchLanguage(locale: Locale, available: List<String>): String {
    val language = if (locale.language == "in") "id" else locale.language
    val candidates = available.filter { it.substringBefore('-') == language }
    if (candidates.isEmpty()) return "en-US"
    val regional = when (language) {
        "zh" -> when {
            locale.script == "Hans" -> "zh-Hans"
            locale.country in listOf("HK", "MO") -> "zh-Hant-HK"
            locale.script == "Hant" || locale.country == "TW" -> "zh-Hant-TW"
            else -> "zh-Hans"
        }
        "es" -> if (locale.country.isNotEmpty() && locale.country != "ES") "es-419" else "es-ES"
        else -> locale.toLanguageTag()
    }
    return candidates.firstOrNull { it.equals(regional, ignoreCase = true) } ?: candidates.first()
}

/** Android shares the Windows/HarmonyOS key space, loading only the selected pack and its fallback. */
internal class InkStrings(private val assets: AssetManager, requested: String?, system: Locale) {
    private fun json(name: String): JSONObject = assets.open(name).bufferedReader().use {
        JSONObject(it.readText())
    }

    val languages = json("locales.json").getJSONArray("locales").run {
        List(length()) { index ->
            val entry = getJSONObject(index)
            InkLanguage(entry.getString("tag"), entry.getString("nativeName"),
                if (entry.isNull("packId")) null else entry.getString("packId"))
        }
    }
    private val tags = languages.map { it.tag }
    val tag = requested?.takeIf { it in tags } ?: matchLanguage(system, tags)
    val direction = if (TextUtils.getLayoutDirectionFromLocale(Locale.forLanguageTag(tag)) ==
        View.LAYOUT_DIRECTION_RTL) View.LAYOUT_DIRECTION_RTL else View.LAYOUT_DIRECTION_LTR

    private val integers = NumberFormat.getIntegerInstance(Locale.forLanguageTag(tag)).apply {
        isGroupingUsed = false
    }

    fun number(value: Int): String = synchronized(integers) { integers.format(value) }

    fun pageSpan(first: Int, last: Int, total: Int): String {
        val range = if (first == last) number(first) else "${number(first)}–${number(last)}"
        return "$range / ${number(total)}"
    }

    private val mobile = json("mobile-strings.json").getJSONObject(tag)
    private val chosen = languages.first { it.tag == tag }.pack?.let { json("$it/strings.json") }
    private val english by lazy {
        val map = HashMap<String, String>()
        assets.list("en-US").orEmpty().filter { it.endsWith(".json") }.forEach { name ->
            val values = json("en-US/$name")
            values.keys().forEach { key -> map[key] = values.getString(key) }
        }
        map
    }

    fun text(key: String, vararg args: Any): String {
        val raw = when {
            mobile.has(key) -> mobile.getString(key)
            chosen?.has(key) == true -> chosen.getString(key)
            else -> english[key] ?: key
        }
        if (args.isEmpty()) return raw
        // Substitution in one pass keeps braces inside user-provided titles literal.
        return placeholder.replace(raw) { item ->
            when (val value = args.getOrNull(item.groupValues[1].toInt())) {
                null -> item.value
                is Int -> number(value)
                else -> value.toString()
            }
        }
    }

    companion object {
        private val placeholder = Regex("""\{([0-9]{1,3})\}""")
    }
}
