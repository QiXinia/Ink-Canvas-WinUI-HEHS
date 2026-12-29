package hehs.inkcanvas.qiqi

import android.app.AppOpsManager
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ServiceInfo
import android.hardware.display.DisplayManager
import android.net.Uri
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.view.Display
import android.view.WindowManager
import android.widget.Toast

internal const val SCREEN_INK_PERMISSION = 1181

/** A permission result never starts drawing. The user explicitly opens the pen, even after a grant. */
@Suppress("DEPRECATION")
internal fun MainActivity.screenInk(back: (() -> Unit)? = null) {
    val allowed = Settings.canDrawOverlays(this)
    sheet(str("app.desktopToolbar.inkWindowTitle")) {
        parent(back)
        text(str("app.screenInk.explain"))
        if (ScreenInkService.active) {
            command(InkChoice(str("app.countdown.exitFloating"), "Cancel", color = ui.danger) {
                dismiss()
                stopService(Intent(this@screenInk, ScreenInkService::class.java))
            })
        } else {
            primary(InkChoice(str(if (allowed) "app.desktopToolbar.screenPen" else "app.screenInk.permission"),
                if (allowed) "PenPalette" else "Settings") {
                dismiss()
                try {
                    if (allowed && Settings.canDrawOverlays(this@screenInk)) {
                        startForegroundService(Intent(this@screenInk, ScreenInkService::class.java))
                    } else {
                        val intent = Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:$packageName"))
                        startActivityForResult(intent, SCREEN_INK_PERMISSION)
                    }
                } catch (_: RuntimeException) {
                    message(str("app.screenInk.failed"))
                }
            })
        }
    }
}

/** No projection, accessibility service, screen readback, persistent ink or restart after task removal. */
internal class ScreenInkService : Service() {
    private val main = Handler(Looper.getMainLooper())
    private var overlay: ScreenInkOverlay? = null
    private var registered = false
    private var watching = false
    private var foreground = false
    private val permission = AppOpsManager.OnOpChangedListener { _, _ ->
        main.post { if (!Settings.canDrawOverlays(this)) finishInk() }
    }
    private val lock = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            if (intent.action == Intent.ACTION_SCREEN_OFF) finishInk()
        }
    }

    override fun onBind(intent: Intent?) = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent == null || intent.action == EXIT || !Settings.canDrawOverlays(this)) {
            finishInk()
            return START_NOT_STICKY
        }
        if (overlay != null) return START_NOT_STICKY
        val prefs = getSharedPreferences("workspace", MODE_PRIVATE)
        val strings = InkStrings(assets, prefs.getString("locale", null), resources.configuration.locales[0])
        try {
            val title = strings.text("app.desktopToolbar.inkWindowTitle")
            val close = strings.text("app.countdown.exitFloating")
            val notifications = requireNotNull(getSystemService(NotificationManager::class.java))
            notifications.createNotificationChannel(NotificationChannel(CHANNEL, title, NotificationManager.IMPORTANCE_LOW))
            val stop = PendingIntent.getService(this, 0, Intent(this, ScreenInkService::class.java).setAction(EXIT),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
            val note = Notification.Builder(this, CHANNEL).setSmallIcon(R.drawable.ic_screen_ink_notification)
                .setContentTitle(title).setContentText(close).setContentIntent(stop).setOngoing(true)
                .setVisibility(Notification.VISIBILITY_PRIVATE).setOnlyAlertOnce(true)
                .addAction(Notification.Action.Builder(null, close, stop).build()).build()
            if (Build.VERSION.SDK_INT >= 34) {
                startForeground(NOTIFICATION, note, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
            } else startForeground(NOTIFICATION, note)
            foreground = true
            val filter = IntentFilter(Intent.ACTION_SCREEN_OFF)
            if (Build.VERSION.SDK_INT >= 33) registerReceiver(lock, filter, RECEIVER_NOT_EXPORTED)
            else registerReceiver(lock, filter)
            registered = true
            requireNotNull(getSystemService(AppOpsManager::class.java))
                .startWatchingMode(AppOpsManager.OPSTR_SYSTEM_ALERT_WINDOW, packageName, permission)
            watching = true
            val window = if (Build.VERSION.SDK_INT >= 30) {
                val display = requireNotNull(getSystemService(DisplayManager::class.java)?.getDisplay(Display.DEFAULT_DISPLAY))
                createDisplayContext(display).createWindowContext(WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY, null)
            } else this
            val ui = InkUi(window, strings, prefs.getBoolean("filled", false))
            val panel = ScreenInkOverlay(ui, prefs, ::finishInk)
            overlay = panel
            panel.show()
            active = true
        } catch (_: RuntimeException) {
            Toast.makeText(this, strings.text("app.screenInk.failed"), Toast.LENGTH_LONG).show()
            finishInk()
        }
        return START_NOT_STICKY
    }

    override fun onConfigurationChanged(config: android.content.res.Configuration) {
        super.onConfigurationChanged(config)
        overlay?.resize()
    }

    private fun finishInk() {
        release()
        stopSelf()
    }

    private fun release() {
        active = false
        overlay?.close()
        overlay = null
        if (watching) runCatching { getSystemService(AppOpsManager::class.java)?.stopWatchingMode(permission) }
        if (registered) runCatching { unregisterReceiver(lock) }
        watching = false
        registered = false
        main.removeCallbacksAndMessages(null)
        if (foreground) stopForeground(STOP_FOREGROUND_REMOVE)
        foreground = false
    }

    override fun onDestroy() {
        release()
        super.onDestroy()
    }

    companion object {
        private const val CHANNEL = "screen-ink"
        private const val NOTIFICATION = 19431
        private const val EXIT = "hehs.inkcanvas.qiqi.screenink.EXIT"
        var active = false
            private set
    }
}
