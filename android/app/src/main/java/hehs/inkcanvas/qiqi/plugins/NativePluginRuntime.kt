package hehs.inkcanvas.qiqi.plugins

import android.content.SharedPreferences

internal data class NativePluginState(
    val plugin: MobilePlugin, val enabled: Boolean, val ready: Boolean, val dependencies: List<MobileDependency>,
)

/** User preferences never grant hardware access or start a session. Resolve against the live host. */
internal class NativePluginRuntime(
    private val preferences: SharedPreferences,
    private val unavailable: (String) -> Boolean,
    private val stop: (Set<String>) -> Unit,
) {
    private fun query() = MobilePlugins.Resolution(::isEnabled, unavailable)

    private fun PluginCatalog.Resolution.state(plugin: MobilePlugin) =
        NativePluginState(plugin, enabled(plugin.id), ready(plugin.id), inspect(plugin.id))

    fun state(id: String): NativePluginState? = MobilePlugins.get(id)?.let { query().state(it) }

    fun states(): List<NativePluginState> {
        val current = query()
        return MobilePlugins.all().map { current.state(it) }
    }

    fun ready(id: String): Boolean = query().ready(id)

    fun available(id: String, capability: String): Boolean = query().available(id, capability)

    fun canUse(consumerId: String, providerId: String, capability: String): Boolean =
        query().canUse(consumerId, providerId, capability)

    private fun readyIds(): Set<String> {
        val current = query()
        return MobilePlugins.all().filter { current.ready(it.id) }.mapTo(HashSet()) { it.id }
    }

    fun setEnabled(id: String, enabled: Boolean): Boolean {
        val plugin = MobilePlugins.get(id) ?: return false
        if (isEnabled(id, plugin.defaultEnabled) == enabled) return false
        val before = readyIds()
        preferences.edit().putBoolean(key(id), enabled).apply()
        val after = readyIds()
        val stopped = (before - after) + if (enabled) emptySet() else setOf(id)
        if (stopped.isNotEmpty()) stop(stopped)
        return true
    }

    private fun isEnabled(id: String, default: Boolean) = preferences.getBoolean(key(id), default)

    companion object {
        private fun key(id: String) = "native-plugin-enabled:$id"

        fun isEnabled(context: android.content.Context, id: String): Boolean {
            val declared = MobilePlugins.get(id) ?: return false
            return context.getSharedPreferences("native-plugins", 0).getBoolean(key(id), declared.defaultEnabled)
        }

        const val INKCAST = "inkcanvas.inkcast"
        const val EASYTIER = "inkcanvas.easytier"
        const val CLOUD = "inkcanvas.cloud-sync"
        const val GEOMETRY = "inkcanvas.analytic-geometry"
        const val VISUALIZER = "inkcanvas.visualizer"
        const val PHYSICS = "inkcanvas.physics-lab"
        const val SHAPE_EXPANSION = "inkcanvas.shape-expansion"
        const val SELECTION_TRANSFORMS = "selection.transforms.v1"
    }
}
