package hehs.inkcanvas.qiqi.plugins.livescan

import android.app.Activity
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Binder
import android.os.Bundle
import android.os.IBinder
import android.os.Parcel
import android.os.ResultReceiver

/** A separate LiveScan activity sends bounded numeric readings. This route grants no URI access. */
internal object LabCameraContract {
    private const val HOST = LiveScanContract.HOST
    private const val PLUGIN = LiveScanContract.PLUGIN
    private const val ACTION = "$PLUGIN.LAB_CAMERA_V1"
    private val camera = ComponentName(PLUGIN, "$PLUGIN.LabCameraActivity")
    private val host = ComponentName(HOST, "$HOST.MainActivity")
    private const val GRANTS = Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION or
        Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION or Intent.FLAG_GRANT_PREFIX_URI_PERMISSION
    private const val RUN = "run"
    private const val TIME = "t"
    private const val VALUES = "values"
    private const val ISO = "iso"
    private const val APERTURE = "aperture"
    private const val SHUTTER = "shutterSpeed"
    private const val RECEIVER = "receiver"
    private const val LIFETIME = "lifetime"
    private const val SOURCE = "source"
    private const val RATE = "rate"
    private const val LABELS = "labels"
    const val READING = 1

    enum class Source(val key: String, val maxRate: Int, val title: String, val hint: String) {
        LIGHT("camera", 10, "app.presentation.labCameraTitle", "app.presentation.labCameraHint"),
        SPECTRUM("spectroscopy", 5, "app.presentation.labSpectrumTitle", "app.presentation.labSpectrumHint");

        companion object { fun fromKey(key: String?) = entries.firstOrNull { it.key == key } }
    }

    data class Labels(val title: String, val hint: String, val start: String, val stop: String)
    data class Request(val run: Int, val source: Source, val rate: Int)
    data class Pending(val request: Request, val labels: Labels, val receiver: ResultReceiver, val lifetime: IBinder)
    data class Exposure(val iso: Double? = null, val aperture: Double? = null, val shutterSpeed: Double? = null)
    data class Reading(val time: Double, val values: DoubleArray, val exposure: Exposure)

    @Suppress("DEPRECATION")
    fun available(context: Context): Boolean = runCatching {
        val pm = context.packageManager
        if (context.packageName != HOST || !pm.hasSystemFeature(PackageManager.FEATURE_CAMERA_ANY) || !sameSigner(pm)) return false
        val info = pm.getActivityInfo(camera, 0)
        info.enabled && info.applicationInfo.enabled && info.exported
    }.getOrDefault(false)

    fun intent(request: Request, labels: Labels, receiver: ResultReceiver, lifetime: IBinder = Binder()): Intent =
        Intent(ACTION).setComponent(camera).apply {
            putExtra(RUN, request.run)
            putExtra(SOURCE, request.source.key)
            putExtra(RATE, request.rate)
            putExtra(RECEIVER, receiver.forRemoteProcess())
            putExtra(LIFETIME, Bundle().apply { putBinder(LIFETIME, lifetime) })
            putStringArrayListExtra(LABELS, arrayListOf(labels.title, labels.hint, labels.start, labels.stop))
        }

    fun receive(activity: Activity): Pending? {
        if (activity.packageName != PLUGIN || activity.callingActivity != host || !sameSigner(activity.packageManager)) return null
        return validate(activity.intent)
    }

    @Suppress("DEPRECATION")
    internal fun validate(intent: Intent): Pending? = runCatching {
        if (intent.action != ACTION || intent.component != camera || intent.data != null || intent.clipData != null ||
            intent.flags and GRANTS != 0) return null
        val run = intent.getIntExtra(RUN, 0).takeIf { it > 0 } ?: return null
        val source = Source.fromKey(intent.getStringExtra(SOURCE)) ?: return null
        val rate = intent.getIntExtra(RATE, 0).takeIf { it in 1..source.maxRate } ?: return null
        val labels = intent.getStringArrayListExtra(LABELS)?.takeIf { list ->
            list.size == 4 && list.all { it.isNotBlank() && it.length <= 500 }
        } ?: return null
        val receiver = intent.getParcelableExtra<ResultReceiver>(RECEIVER) ?: return null
        val lifetime = intent.getBundleExtra(LIFETIME)?.getBinder(LIFETIME)?.takeIf { it.isBinderAlive } ?: return null
        Pending(Request(run, source, rate), Labels(labels[0], labels[1], labels[2], labels[3]), receiver, lifetime)
    }.getOrNull()

    fun message(run: Int, reading: Reading): Bundle = Bundle().apply {
        putInt(RUN, run)
        putDouble(TIME, reading.time)
        putDoubleArray(VALUES, reading.values)
        reading.exposure.iso?.let { putDouble(ISO, it) }
        reading.exposure.aperture?.let { putDouble(APERTURE, it) }
        reading.exposure.shutterSpeed?.let { putDouble(SHUTTER, it) }
    }

    fun reading(request: Request, message: Bundle?): Reading? = runCatching {
        if (message == null || message.getInt(RUN, 0) != request.run || message.keySet().any {
                it !in setOf(RUN, TIME, VALUES, ISO, APERTURE, SHUTTER)
            }) return null
        val time = message.getDouble(TIME, Double.NaN).takeIf { it.isFinite() && it >= 0.0 } ?: return null
        val values = message.getDoubleArray(VALUES) ?: return null
        if (!valid(request.source, values)) return null
        fun optional(key: String): Double? = message.getDouble(key, Double.NaN).takeIf { it.isFinite() && it > 0.0 }
        Reading(time, values, Exposure(optional(ISO), optional(APERTURE), optional(SHUTTER)))
    }.getOrNull()

    private fun valid(source: Source, values: DoubleArray): Boolean = when (source) {
        Source.LIGHT -> values.size == 10 && values.indices.all { index ->
            if (index == 4) values[index] >= 0.0 && values[index] < 360.0 else values[index] in 0.0..1.0
        }
        Source.SPECTRUM -> {
            val count = values.size / 4
            values.size % 4 == 0 && count in 2..256 && (0 until count).all { index ->
                values[index] in 0.0..<4096.0 && (index == 0 || values[index] > values[index - 1]) &&
                    values[index + count] in 0.0..1.0 && values[index + 2 * count] in 0.0..1.0 &&
                    values[index + 3 * count] in 0.0..1.0
            }
        }
    }

    private fun sameSigner(pm: PackageManager) = pm.checkSignatures(HOST, PLUGIN) == PackageManager.SIGNATURE_MATCH
}

/** Parcel the Binder as the framework class, so a companion never needs the host callback subclass. */
internal fun ResultReceiver.forRemoteProcess(): ResultReceiver {
    val parcel = Parcel.obtain()
    return try {
        writeToParcel(parcel, 0)
        parcel.setDataPosition(0)
        ResultReceiver.CREATOR.createFromParcel(parcel)
    } finally { parcel.recycle() }
}
