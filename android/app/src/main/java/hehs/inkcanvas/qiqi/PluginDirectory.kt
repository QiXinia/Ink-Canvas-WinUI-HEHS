package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.plugins.MobilePlugins

internal fun BoardMenus.pluginDirectory(back: (() -> Unit)? = null) {
    val runtime = host.features.nativePlugins
    host.sheet(tr("settings.nav.modules")) {
        anchor = SheetAnchor.SETTINGS
        parent(back)
        val modules = runtime.states()
        for ((index, state) in modules.withIndex()) {
            if (index > 0) divider()
            val plugin = state.plugin
            val name = tr(plugin.nameKey)
            toggle(name, state.enabled) { enabled ->
                if (runtime.setEnabled(plugin.id, enabled)) {
                    dismiss()
                    pluginDirectory(back)
                }
            }
            val status = when {
                !state.enabled -> "settings.extensions.state.disabled"
                state.ready -> "settings.extensions.dependency.ready"
                state.dependencies.any { !it.optional && it.state != "Ready" } -> "settings.extensions.state.blocked"
                else -> "settings.extensions.dependency.unavailable"
            }
            text("${plugin.version} · ${tr(status)}")
            for (dependency in state.dependencies) {
                val required = tr(if (dependency.optional) "settings.extensions.dependency.optional" else "settings.extensions.dependency.required")
                val provider = MobilePlugins.get(dependency.id)?.let { tr(it.nameKey) } ?: dependency.id
                val key = when (dependency.state) {
                    "Ready" -> "ready"
                    "Missing" -> "missing"
                    "Disabled" -> "disabled"
                    "IncompatibleVersion" -> "versionMismatch"
                    "CapabilityMissing" -> "capabilityMissing"
                    "Cycle" -> "cycle"
                    else -> "unavailable"
                }
                text("$provider · $required · ${tr("settings.extensions.dependency.$key")}")
            }
        }
    }
}
