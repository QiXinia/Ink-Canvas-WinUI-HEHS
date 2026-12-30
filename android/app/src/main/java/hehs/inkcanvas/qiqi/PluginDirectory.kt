package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.plugins.MobilePlugins
import hehs.inkcanvas.qiqi.plugins.NativePluginRuntime
import hehs.inkcanvas.qiqi.plugins.NativePluginState
import hehs.inkcanvas.qiqi.plugins.PackageSource
import hehs.inkcanvas.qiqi.plugins.VisualizerPackages
import hehs.inkcanvas.qiqi.plugins.VisualizerRelease

private fun glyph(id: String) = when (id) {
    NativePluginRuntime.INKCAST -> "Share"
    NativePluginRuntime.EASYTIER -> "PreviewLink"
    NativePluginRuntime.CLOUD -> "SyncFolder"
    NativePluginRuntime.GEOMETRY -> "DialShape3"
    NativePluginRuntime.SHAPE_EXPANSION -> "ShapesWpf"
    NativePluginRuntime.VISUALIZER -> "Video"
    NativePluginRuntime.PHYSICS -> "Diagnostic"
    else -> "Library"
}

private fun NativePluginState.status() = when {
    !enabled -> "settings.extensions.state.disabled"
    ready -> "settings.extensions.dependency.ready"
    dependencies.any { !it.optional && it.state != "Ready" } -> "settings.extensions.state.blocked"
    else -> "settings.extensions.dependency.unavailable"
}

/** Settings search and the standalone directory use identical rows and navigation. */
internal fun BoardMenus.pluginRows(reopen: () -> Unit) = buildList {
    val source = VisualizerPackages.current(host)?.source
    val grouped = host.features.nativePlugins.states().groupBy { state ->
        when {
            state.plugin.id != NativePluginRuntime.VISUALIZER -> "native"
            source == null -> "available"
            source == PackageSource.LOCAL -> "external"
            else -> "native"
        }
    }
    for (group in listOf("native", "external", "available")) {
        grouped[group].orEmpty().forEachIndexed { index, state ->
            val plugin = state.plugin
            val sectionKey = "settings.extensions.section.$group"
            val terms = listOf(plugin.id, tr(sectionKey), tr("settings.extensions.searchKeywords")).joinToString(" ")
            add(SettingsRow(SettingsPage.MODULES, plugin.nameKey, plugin.id, terms) {
                if (index == 0) section(tr(sectionKey))
                val status = if (group == "available") "settings.extensions.install" else state.status()
                command(option(plugin.nameKey, glyph(plugin.id)) {
                    if (plugin.id == NativePluginRuntime.VISUALIZER) host.visualizerPanel(reopen)
                    else pluginDetails(plugin.id, reopen)
                }, tr(status), opensMenu = true)
            })
        }
    }
    add(SettingsRow(SettingsPage.MODULES, "settings.extensions.check", "modules.repository",
        tr("app.extensions.mobileInstallOnline") + " " + tr("app.extensions.mobileInstallLocal")) {
        section(tr("settings.extensions.section.repository"))
        command(option("settings.extensions.check", "Download") {
            host.visualizerPanel(reopen, checkVersion = true)
        }, VisualizerRelease.version, opensMenu = true)
    })
}

internal fun BoardMenus.pluginDirectory(back: (() -> Unit)? = null) {
    host.sheet(tr("settings.nav.modules")) {
        anchor = SheetAnchor.SETTINGS
        parent(back)
        pluginRows { pluginDirectory(back) }.forEach { it.render(this) }
    }
}

private fun BoardMenus.pluginDetails(id: String, back: () -> Unit) {
    val runtime = host.features.nativePlugins
    val state = runtime.state(id) ?: return back()
    fun reopen() = pluginDetails(id, back)
    host.sheet(tr(state.plugin.nameKey)) {
        anchor = SheetAnchor.SETTINGS
        parent(back)
        toggle(tr(state.plugin.nameKey), state.enabled) { enabled ->
            if (runtime.setEnabled(id, enabled)) reopen()
        }
        text("${state.plugin.version} · ${tr(state.status())}")
        val action = when (id) {
            NativePluginRuntime.INKCAST -> "inkcast"
            NativePluginRuntime.CLOUD -> "cloud"
            NativePluginRuntime.GEOMETRY -> "geometry"
            NativePluginRuntime.PHYSICS -> "lab"
            else -> null
        }
        host.features.actions.firstOrNull { it.id == action }?.let { entry ->
            command(option("dialogs.common.open", glyph(id), enabled = state.ready) { entry.run() })
        }
        for (dependency in state.dependencies) {
            val provider = MobilePlugins.get(dependency.id)
            val label = provider?.let { tr(it.nameKey) } ?: dependency.id
            val key = when (dependency.state) {
                "Ready" -> "ready"
                "Missing" -> "missing"
                "Disabled" -> "disabled"
                "IncompatibleVersion" -> "versionMismatch"
                "CapabilityMissing" -> "capabilityMissing"
                "Cycle" -> "cycle"
                else -> "unavailable"
            }
            section(tr(if (dependency.optional) "settings.extensions.dependency.optional" else "settings.extensions.dependency.required"))
            command(InkChoice(label, glyph(dependency.id), enabled = provider != null) {
                dismiss()
                if (dependency.id == NativePluginRuntime.VISUALIZER) host.visualizerPanel(::reopen)
                else pluginDetails(dependency.id, ::reopen)
            }, tr("settings.extensions.dependency.$key"), opensMenu = provider != null)
        }
    }
}
