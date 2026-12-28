package hehs.inkcanvas.qiqi.plugins

import android.app.Activity
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.ServiceConnection
import android.media.projection.MediaProjectionManager
import android.os.IBinder

/** The system consent result lives in memory until this activity is foreground again. */
internal class InkCastScreenCapture(
    private val activity: Activity, private val requestConsent: (Intent) -> Unit,
    private val label: (String) -> String,
) {
    private class Session(val ready: () -> Unit, val frame: (ByteArray) -> Unit, val finished: (Boolean) -> Unit)

    private var session: Session? = null
    private var permission: Intent? = null
    private var binding: ServiceConnection? = null
    private var remote: InkCastCaptureService.Client? = null
    private var foreground = false

    fun request(ready: () -> Unit, frame: (ByteArray) -> Unit, finished: (Boolean) -> Unit) {
        if (session != null || !foreground) return finished(false)
        val manager = activity.getSystemService(MediaProjectionManager::class.java) ?: return finished(false)
        session = Session(ready, frame, finished)
        try { requestConsent(manager.createScreenCaptureIntent()) }
        catch (_: RuntimeException) { complete(false) }
    }

    fun result(code: Int, data: Intent?) {
        if (session == null) return
        if (code != Activity.RESULT_OK || data == null) return complete(false)
        permission = data
        startIfForeground()
    }

    fun resume() {
        foreground = true
        startIfForeground()
    }

    fun pause() { foreground = false }

    private fun startIfForeground() {
        val active = session ?: return
        val approved = permission ?: return
        if (!foreground) return
        permission = null
        val service = Intent(activity, InkCastCaptureService::class.java)
        val connection = object : ServiceConnection {
            override fun onServiceConnected(name: ComponentName?, binder: IBinder?) {
                if (session !== active) return
                val control = binder as? InkCastCaptureService.Client ?: return complete(false)
                remote = control
                control.listen(
                    ready = { if (session === active) active.ready() },
                    frame = { if (session === active) active.frame(it) },
                    finished = { if (session === active) complete(it) },
                )
            }

            override fun onServiceDisconnected(name: ComponentName?) { if (session === active) complete(false) }
            override fun onNullBinding(name: ComponentName?) = onServiceDisconnected(name)
            override fun onBindingDied(name: ComponentName?) = onServiceDisconnected(name)
        }
        try {
            activity.startForegroundService(Intent(service).apply {
                putExtra(InkCastCaptureService.PERMISSION, approved)
                putExtra(InkCastCaptureService.TITLE, label("app.presentation.projecting"))
                putExtra(InkCastCaptureService.STOP_TITLE, label("app.presentation.stop"))
            })
            if (!activity.bindService(service, connection, Context.BIND_AUTO_CREATE)) return complete(false)
            binding = connection
        } catch (_: RuntimeException) { complete(false) }
    }

    fun setPaused(value: Boolean) { remote?.setPaused(value) }

    fun stop() {
        if (session == null) return
        session = null
        permission = null
        remote = null
        binding?.let(activity::unbindService)
        binding = null
        activity.stopService(Intent(activity, InkCastCaptureService::class.java))
    }

    private fun complete(success: Boolean) {
        val active = session ?: return
        stop()
        active.finished(success)
    }
}
