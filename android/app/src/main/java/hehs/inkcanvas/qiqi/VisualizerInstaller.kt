package hehs.inkcanvas.qiqi

import android.net.Uri
import android.provider.OpenableColumns
import android.widget.ProgressBar
import hehs.inkcanvas.qiqi.plugins.NativePluginRuntime
import hehs.inkcanvas.qiqi.plugins.PackageSource
import hehs.inkcanvas.qiqi.plugins.VisualizerPackageRequest
import hehs.inkcanvas.qiqi.plugins.VisualizerPackages
import hehs.inkcanvas.qiqi.plugins.VisualizerRelease
import kotlin.concurrent.thread

private const val TITLE = "app.module.visualizer"
private const val ID = NativePluginRuntime.VISUALIZER

/** Installing data never opens a camera, grants permission, or starts a connection to a peer. */
internal fun MainActivity.visualizerPanel(back: (() -> Unit)? = null, checkVersion: Boolean = false,
                                          failure: String? = null) {
    if (isFinishing || isDestroyed) return
    val installed = VisualizerPackages.current(this)
    val runtime = features.nativePlugins
    val state = runtime.states().first { it.plugin.id == ID }
    fun reopen() = visualizerPanel(back)
    sheet(str(TITLE)) {
        anchor = SheetAnchor.SETTINGS
        parent(back)
        failure?.let { text(str(it), accent = true) }
        if (installed != null) {
            toggle(str(TITLE), state.enabled) { enabled ->
                if (runtime.setEnabled(ID, enabled)) reopen()
            }
            text(str("app.extensions.mobilePackageInstalled", VisualizerRelease.version))
            command(InkChoice(str("dialogs.common.open"), "Video", enabled = state.ready) {
                dismiss()
                features.showVisualizer(::reopen)
            })
        } else {
            text(str("app.extensions.mobilePackageHint"))
            command(InkChoice(str("app.extensions.mobileInstallBundled"), "Library") {
                installVisualizer(PackageSource.BUNDLED, back)
            }, VisualizerRelease.version)
            command(InkChoice(str("app.extensions.mobileInstallLocal"), "Folder") {
                dismiss()
                pick(listOf("*/*")) { uri ->
                    if (uri == null) reopen() else installVisualizer(PackageSource.LOCAL, back, uri)
                }
            }, ".icplugin")
        }
        divider()
        section(str("settings.extensions.section.repository"))
        text(str("app.extensions.mobileRepositoryHint"))
        if (checkVersion) {
            // Only the exact manifest bundled with this host is supported for this release.
            val version = str(if (installed == null) "settings.extensions.notInstalled" else "settings.extensions.upToDate")
            text("$version · ${VisualizerRelease.version}")
        }
        val download = if (installed == null) "app.extensions.mobileInstallOnline" else "settings.extensions.redownload"
        command(InkChoice(str(download), "Download") {
            installVisualizer(PackageSource.REPOSITORY, back)
        })
        if (installed != null) {
            divider()
            val remove = str("app.extensions.mobileRemovePackage")
            command(InkChoice(remove, "Delete", color = ui.danger) {
                sheet(remove) {
                    parent(::reopen)
                    text(str("app.extensions.mobilePackageInstalled", VisualizerRelease.version))
                    choices(
                        InkChoice(str("board.common.cancel")) { reopen() },
                        InkChoice(remove, "Delete", color = ui.danger) {
                            stopLivePresentation()
                            val removed = runCatching { VisualizerPackages.remove(this@visualizerPanel) }.isSuccess
                            visualizerPanel(back, failure = if (removed) null else "mobile.unavailable")
                        }
                    )
                }
            })
        }
    }
}

private fun MainActivity.installVisualizer(source: PackageSource, back: (() -> Unit)?, uri: Uri? = null) {
    if (isFinishing || isDestroyed) return
    val request = VisualizerPackageRequest()
    val context = applicationContext
    val loading = sheet(str(TITLE)) {
        anchor = SheetAnchor.SETTINGS
        parent({ visualizerPanel(back) })
        text(str(if (source == PackageSource.REPOSITORY) "app.extensionStatus.downloadingPlugin"
            else "settings.extensions.preparing"))
        add(ProgressBar(this@installVisualizer))
        command(InkChoice(str("board.common.cancel"), "Cancel") { visualizerPanel(back) })
        onClose = request::cancel
    }
    thread(name = "visualizer-resources", isDaemon = true) {
        val data = runCatching {
            if (source == PackageSource.LOCAL) {
                require(uri?.scheme == "content")
                val name = context.contentResolver.query(requireNotNull(uri), arrayOf(OpenableColumns.DISPLAY_NAME),
                    null, null, null)?.use { if (it.moveToFirst()) it.getString(0) else null }
                require(name?.endsWith(".icplugin", ignoreCase = true) == true)
            }
            request.read(context, source, uri)
        }.getOrNull()
        runOnUiThread {
            // Check the actual dialog before committing, including Back before onDismiss is delivered.
            if (!loading.showing || isFinishing || isDestroyed) return@runOnUiThread
            val failure = when {
                data == null && source == PackageSource.REPOSITORY -> "app.extensions.mobileDownloadFailed"
                data == null -> "app.extensions.mobileInvalidPackage"
                runCatching { VisualizerPackages.install(context, source, data) }.isFailure -> "mobile.unavailable"
                else -> null
            }
            visualizerPanel(back, failure = failure)
        }
    }
}
