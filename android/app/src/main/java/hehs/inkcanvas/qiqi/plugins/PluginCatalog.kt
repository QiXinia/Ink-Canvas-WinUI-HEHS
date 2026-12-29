package hehs.inkcanvas.qiqi.plugins

/** Declarations describe protocols. They never grant Android permissions or an active session. */
internal data class MobileRequirement(
    val id: String,
    val minimumVersion: String,
    val maximumVersionExclusive: String,
    val capability: String,
    val optional: Boolean,
)

internal data class MobilePlugin(
    val id: String,
    val nameKey: String,
    val version: String,
    val defaultEnabled: Boolean,
    val provides: List<String>,
    val requirements: List<MobileRequirement>,
) {
    fun snapshot() = copy(provides = provides.toList(), requirements = requirements.toList())
}

internal data class MobileDependency(
    val id: String,
    val version: String,
    val minimumVersion: String,
    val maximumVersionExclusive: String,
    val capability: String,
    val optional: Boolean,
    val state: String,
)

private val versionPattern = Regex("""(0|[1-9][0-9]{0,9})(\.(0|[1-9][0-9]{0,9})){1,3}""")

private fun parts(version: String): IntArray? {
    if (version.length > 43 || !versionPattern.matches(version)) return null
    val result = IntArray(4)
    version.split('.').forEachIndexed { i, n -> result[i] = n.toIntOrNull() ?: return null }
    return result
}

private fun compare(left: IntArray, right: IntArray): Int {
    for (i in 0..3) if (left[i] != right[i]) return left[i].compareTo(right[i])
    return 0
}

private fun MobileRequirement.accepts(version: String): Boolean {
    val v = parts(version) ?: return false
    if (minimumVersion.isNotEmpty() && compare(v, parts(minimumVersion) ?: return false) < 0) return false
    if (maximumVersionExclusive.isNotEmpty() && compare(v, parts(maximumVersionExclusive) ?: return false) >= 0) return false
    return true
}

/** Only the versioned catalog bundled with the app supplies entries. */
internal open class PluginCatalog(plugins: List<MobilePlugin>) {
    private val entries = plugins.associate { it.id to it.snapshot() }

    init {
        require(entries.size == plugins.size) { "Duplicate plugin" }
    }

    fun all(): List<MobilePlugin> = entries.values.map { it.snapshot() }

    fun get(id: String): MobilePlugin? = entries[id]?.snapshot()

    fun ready(id: String, disabled: List<String>, unavailable: List<String>): Boolean =
        resolve(disabled, unavailable).ready(id)

    fun available(id: String, capability: String, disabled: List<String>, unavailable: List<String>): Boolean =
        resolve(disabled, unavailable).available(id, capability)

    fun canUse(consumerId: String, providerId: String, capability: String, disabled: List<String>,
               unavailable: List<String>): Boolean =
        resolve(disabled, unavailable).canUse(consumerId, providerId, capability)

    fun inspect(id: String, disabled: List<String>, unavailable: List<String>): List<MobileDependency> =
        resolve(disabled, unavailable).inspect(id)

    private fun resolve(disabled: List<String>, unavailable: List<String>): Resolution {
        val disabledIds = disabled.toSet()
        return Resolution({ id, _ -> id !in disabledIds }, unavailable.toSet()::contains)
    }

    /** One query or directory render. Never retain the result between frames or permission changes. */
    inner class Resolution(
        private val isEnabled: (String, Boolean) -> Boolean,
        private val unavailable: (String) -> Boolean,
    ) {
        private val enabledFlags = mutableMapOf<String, Boolean>()
        private val visiting = mutableSetOf<String>()
        private val results = mutableMapOf<String, String>()

        fun enabled(id: String): Boolean {
            val plugin = entries[id] ?: return false
            return enabledFlags.getOrPut(id) { isEnabled(id, plugin.defaultEnabled) }
        }

        fun ready(id: String): Boolean = status(id) == "Ready"

        fun available(id: String, capability: String): Boolean =
            entries[id]?.provides?.contains(capability) == true && ready(id)

        fun canUse(consumerId: String, providerId: String, capability: String): Boolean {
            if (capability.isBlank()) return false
            val requirements = entries[consumerId]?.requirements ?: return false
            return requirements.any { rule ->
                rule.id == providerId && rule.capability == capability && ready(consumerId) && dependency(rule) == "Ready"
            }
        }

        fun inspect(id: String): List<MobileDependency> = entries[id]?.requirements.orEmpty().map { r ->
            MobileDependency(
                r.id, entries[r.id]?.version.orEmpty(), r.minimumVersion, r.maximumVersionExclusive,
                r.capability, r.optional, dependency(r),
            )
        }

        private fun dependency(rule: MobileRequirement): String {
            val p = entries[rule.id] ?: return "Missing"
            if (!enabled(p.id)) return "Disabled"
            if (!rule.accepts(p.version)) return "IncompatibleVersion"
            if (rule.capability.isNotEmpty() && rule.capability !in p.provides) return "CapabilityMissing"
            return status(p.id)
        }

        private fun status(id: String): String {
            val plugin = entries[id] ?: return "Missing"
            results[id]?.let { return it }
            if (!enabled(id)) return "Disabled"
            if (id in visiting) return "Cycle"
            if (visiting.size >= 64) return "Unavailable"
            if (unavailable(id)) {
                results[id] = "Unavailable"
                return "Unavailable"
            }
            visiting.add(id)
            var result = "Ready"
            for (rule in plugin.requirements) {
                if (rule.optional) continue
                val state = dependency(rule)
                if (state != "Ready") {
                    result = if (state == "Cycle") "Cycle" else "Unavailable"
                    break
                }
            }
            visiting.remove(id)
            results[id] = result
            return result
        }
    }
}
