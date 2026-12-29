package hehs.inkcanvas.qiqi.plugins

import android.content.SharedPreferences

internal data class NativePluginState(
    val plugin: MobilePlugin, val enabled: Boolean, val ready: Boolean, val dependencies: List<MobileDependency>,
)

/** User preferences never grant hardware access or start a session. Resolve against the live host. */
internal class NativePluginRuntime(
    private val preferences: SharedPreferences,
    private val unavailable: () -> List<String>,
    private val stop: (Set<String>) -> Unit,
) {
    fun states(): List<NativePluginState> {
        val disabled = disabled()
        val unavailable = unavailable()
        return MobilePlugins.all().map { plugin ->
            NativePluginState(plugin, plugin.id !in disabled, MobilePlugins.ready(plugin.id, disabled, unavailable),
                MobilePlugins.inspect(plugin.id, disabled, unavailable))
        }
    }

    fun ready(id: String): Boolean = MobilePlugins.ready(id, disabled(), unavailable())

    fun available(id: String, capability: String): Boolean = MobilePlugins.available(id, capability, disabled(), unavailable())

    fun canUse(consumerId: String, providerId: String, capability: String): Boolean =
        MobilePlugins.canUse(consumerId, providerId, capability, disabled(), unavailable())

    fun setEnabled(id: String, enabled: Boolean): Boolean {
        val plugin = MobilePlugins.get(id) ?: return false
        if (isEnabled(plugin) == enabled) return false
        val before = states().filter(NativePluginState::ready).mapTo(HashSet()) { it.plugin.id }
        preferences.edit().putBoolean(key(id), enabled).apply()
        val after = states().filter(NativePluginState::ready).mapTo(HashSet()) { it.plugin.id }
        val stopped = (before - after) + if (enabled) emptySet() else setOf(id)
        if (stopped.isNotEmpty()) stop(stopped)
        return true
    }

    private fun isEnabled(plugin: MobilePlugin) = preferences.getBoolean(key(plugin.id), plugin.defaultEnabled)

    private fun disabled() = MobilePlugins.all().filterNot(::isEnabled).map(MobilePlugin::id)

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
    }
}
