package hehs.inkcanvas.qiqi.lab

import android.Manifest
import android.annotation.SuppressLint
import android.content.Context
import android.content.pm.PackageManager
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.location.GnssStatus
import android.location.Location
import android.location.LocationListener
import android.location.LocationManager
import android.location.OnNmeaMessageListener
import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioRecord
import android.media.AudioTrack
import android.media.MediaRecorder
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger
import org.json.JSONArray
import org.json.JSONObject
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.sin

internal val labSensorTypes = mapOf(
    "acceleration" to Sensor.TYPE_ACCELEROMETER, "linear" to Sensor.TYPE_LINEAR_ACCELERATION,
    "gravity" to Sensor.TYPE_GRAVITY, "gyro" to Sensor.TYPE_GYROSCOPE, "magnetic" to Sensor.TYPE_MAGNETIC_FIELD,
    "rotation" to Sensor.TYPE_ROTATION_VECTOR, "orientation" to Sensor.TYPE_ROTATION_VECTOR,
    "light" to Sensor.TYPE_LIGHT, "proximity" to Sensor.TYPE_PROXIMITY, "pressure" to Sensor.TYPE_PRESSURE,
    "temperature" to Sensor.TYPE_AMBIENT_TEMPERATURE, "humidity" to Sensor.TYPE_RELATIVE_HUMIDITY,
    "steps" to Sensor.TYPE_STEP_COUNTER,
)

/** Android uses the same rotation vector for both orientation outputs.
 * Register each hardware sensor once, at the fastest requested rate for that sensor. */
internal fun labSensorPeriods(names: Set<String>, rate: Int, sourceRates: Map<String, Int>): Map<Int, Int> {
    val periods = mutableMapOf<Int, Int>()
    for (name in names) {
        val type = labSensorTypes[name] ?: continue
        val period = 1_000_000 / (sourceRates[name] ?: rate).coerceIn(1, 200)
        periods[type] = minOf(periods[type] ?: Int.MAX_VALUE, period)
    }
    return periods
}

/** One explicitly started laboratory run. Ownership of every hardware handle ends when the run stops. */
internal class LabCapture(
    private val context: Context,
    private val send: (JSONObject) -> Unit,
    private val onError: (Int) -> Unit,
) : AutoCloseable, SensorEventListener {
    private val sensors = context.getSystemService(SensorManager::class.java)
    private val locations = context.getSystemService(LocationManager::class.java)
    private val main = Handler(Looper.getMainLooper())
    private val audioWorker = Executors.newSingleThreadExecutor()
    private val pendingAudio = AtomicInteger()
    private var closed = false
    private var active: Run? = null
    @Volatile private var audio: AudioRecord? = null
    private var speaker: AudioTrack? = null
    private var speakerRun: Int? = null
    private var location: LocationListener? = null
    private var nmea: OnNmeaMessageListener? = null
    private var satelliteStatus: GnssStatus.Callback? = null
    private var pendingLocation: Runnable? = null
    private val stopSpeaker = Runnable(::releaseSpeaker)

    private class Run(val id: Int, val names: Set<String>, val origin: Long) {
        val rows = LinkedHashMap<String, LabSampleBatch>()
        val last = HashMap<String, Long>()
        var lastGga: Pair<Long, LabGnssFix>? = null
        var lastSatelliteCount: Pair<Long, Int>? = null
    }

    private val flush = object : Runnable {
        override fun run() {
            val run = active ?: return
            for ((name, batch) in run.rows) send(batch.event(name, run.id))
            run.rows.clear()
            main.postDelayed(this, 50L)
        }
    }

    fun sources(): List<String> = buildList {
        for ((name, type) in labSensorTypes) if (sensors?.getDefaultSensor(type) != null) add(name)
        val pm = context.packageManager
        if (pm.hasSystemFeature(PackageManager.FEATURE_MICROPHONE)) add("audio")
        if (pm.hasSystemFeature(PackageManager.FEATURE_LOCATION)) add("location")
    }

    fun missingPermissions(sources: Set<String>): List<String> = buildList {
        if ("audio" in sources && !granted(Manifest.permission.RECORD_AUDIO)) add(Manifest.permission.RECORD_AUDIO)
        if ("location" in sources && !granted(Manifest.permission.ACCESS_COARSE_LOCATION) &&
            !granted(Manifest.permission.ACCESS_FINE_LOCATION)) {
            add(Manifest.permission.ACCESS_FINE_LOCATION)
            add(Manifest.permission.ACCESS_COARSE_LOCATION)
        }
        if ("steps" in sources && Build.VERSION.SDK_INT >= 29 && !granted(Manifest.permission.ACTIVITY_RECOGNITION))
            add(Manifest.permission.ACTIVITY_RECOGNITION)
    }

    @SuppressLint("MissingPermission")
    fun start(id: Int, names: Set<String>, rate: Int, sourceRates: Map<String, Int> = emptyMap()): Boolean {
        if (closed || names.isEmpty() || !sources().containsAll(names) || missingPermissions(names).isNotEmpty()) return false
        stop()
        val run = Run(id, names, SystemClock.elapsedRealtimeNanos())
        active = run
        val installed = runCatching {
            for ((type, period) in labSensorPeriods(names, rate, sourceRates)) {
                val manager = sensors ?: return@runCatching false
                val sensor = manager.getDefaultSensor(type) ?: return@runCatching false
                if (!manager.registerListener(this, sensor, period, main)) return@runCatching false
            }
            if ("location" in names && !startLocation(run)) return@runCatching false
            if ("audio" in names && !startAudio(run, rate.coerceIn(8_000, 48_000))) return@runCatching false
            true
        }.getOrDefault(false)
        if (!installed) { stop(); return false }
        main.postDelayed(flush, 50L)
        return true
    }

    override fun onAccuracyChanged(sensor: Sensor, accuracy: Int) = Unit

    override fun onSensorChanged(event: SensorEvent) {
        val run = active ?: return
        for (name in run.names) {
            if (labSensorTypes[name] != event.sensor.type) continue
            val values = when (name) {
                "orientation" -> {
                    val matrix = FloatArray(9)
                    SensorManager.getRotationMatrixFromVector(matrix, event.values)
                    SensorManager.getOrientation(matrix, FloatArray(3)).map { Math.toDegrees(it.toDouble()) }
                }
                "rotation" -> {
                    val quaternion = FloatArray(4)
                    SensorManager.getQuaternionFromVector(quaternion, event.values)
                    listOf(quaternion[1], quaternion[2], quaternion[3], quaternion[0]).map(Float::toDouble)
                }
                "light", "proximity", "pressure", "temperature", "humidity", "steps" -> listOf(event.values[0].toDouble())
                else -> event.values.take(3).map(Float::toDouble)
            }
            append(run, name, event.timestamp, values, if (name == "magnetic") LabSensorDetails.magnetic(event.accuracy) else null)
        }
    }

    private fun append(run: Run, name: String, time: Long, values: List<Double>, detail: JSONObject? = null) {
        if (active !== run || time < run.origin || time <= (run.last[name] ?: Long.MIN_VALUE) || values.any { !it.isFinite() }) return
        val batch = run.rows.getOrPut(name, ::LabSampleBatch)
        if (batch.full) return
        run.last[name] = time
        val row = JSONArray().put((time - run.origin) / 1e9)
        values.forEach(row::put)
        batch.add(row, detail)
    }

    @SuppressLint("MissingPermission")
    private fun startLocation(run: Run): Boolean {
        val manager = locations ?: return false
        val candidates = if (granted(Manifest.permission.ACCESS_FINE_LOCATION))
            listOf(LocationManager.GPS_PROVIDER, LocationManager.NETWORK_PROVIDER) else listOf(LocationManager.NETWORK_PROVIDER)
        val provider = candidates.firstOrNull(manager::isProviderEnabled) ?: return false
        val precise = provider == LocationManager.GPS_PROVIDER
        if (precise) observeGnss(manager, run)
        val updates = object : LocationListener {
            override fun onLocationChanged(fix: Location) = receiveLocation(run, fix, precise)
            override fun onProviderEnabled(provider: String) = Unit
            override fun onProviderDisabled(provider: String) { if (active === run) failed(run) }
            @Deprecated("Legacy LocationListener contract")
            override fun onStatusChanged(provider: String?, status: Int, extras: Bundle?) = Unit
        }
        location = updates
        manager.requestLocationUpdates(provider, 250L, 0f, updates, Looper.getMainLooper())
        return true
    }

    @SuppressLint("MissingPermission")
    private fun observeGnss(manager: LocationManager, run: Run) {
        // The user is already in an authorized GPS run. Discard mismatched or stale auxiliary fixes.
        val sentences = OnNmeaMessageListener { message, _ ->
            if (active === run) LabGnssFix.read(message)?.let { run.lastGga = SystemClock.elapsedRealtimeNanos() to it }
        }
        if (runCatching { manager.addNmeaListener(sentences, main) }.getOrDefault(false)) nmea = sentences
        val satellites = object : GnssStatus.Callback() {
            override fun onSatelliteStatusChanged(status: GnssStatus) {
                if (active !== run || status.satelliteCount !in 0..256) return
                val used = (0 until status.satelliteCount).count(status::usedInFix)
                run.lastSatelliteCount = SystemClock.elapsedRealtimeNanos() to used
            }
        }
        if (runCatching { manager.registerGnssStatusCallback(satellites, main) }.getOrDefault(false)) satelliteStatus = satellites
    }

    private fun receiveLocation(run: Run, fix: Location, precise: Boolean) {
        if (active !== run || fix.latitude !in -90.0..90.0 || fix.longitude !in -180.0..180.0 || fix.accuracy < 0f) return
        pendingLocation?.let { previous -> main.removeCallbacks(previous); previous.run() }
        val arrival = SystemClock.elapsedRealtimeNanos()
        val time = fix.elapsedRealtimeNanos
        val stable = Location(fix)
        fun matching() = run.lastGga?.takeIf { (whenReceived, sample) ->
            abs(arrival - whenReceived) <= 1_000_000_000L && sample.matches(stable.time, stable.latitude, stable.longitude)
        }?.second
        val deliver = Runnable {
            pendingLocation = null
            if (active === run) {
                val used = run.lastSatelliteCount?.takeIf { abs(arrival - it.first) <= 1_000_000_000L }?.second
                val detail = LabSensorDetails.location(stable, precise, matching(), used)
                append(run, "location", time, listOf(stable.latitude, stable.longitude, stable.altitude,
                    stable.speed.toDouble(), stable.accuracy.toDouble()), detail)
            }
        }
        if (precise && nmea != null && matching() == null) {
            pendingLocation = deliver
            main.postDelayed(deliver, 240L)
        } else deliver.run()
    }

    @SuppressLint("MissingPermission")
    private fun startAudio(run: Run, rate: Int): Boolean {
        val bytes = AudioRecord.getMinBufferSize(rate, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT)
        if (bytes <= 0) return false
        val record = AudioRecord(MediaRecorder.AudioSource.VOICE_RECOGNITION, rate, AudioFormat.CHANNEL_IN_MONO,
            AudioFormat.ENCODING_PCM_16BIT, maxOf(8192, bytes))
        audio = record
        if (record.state != AudioRecord.STATE_INITIALIZED) return false
        record.startRecording()
        if (record.recordingState != AudioRecord.RECORDSTATE_RECORDING) return false
        audioWorker.execute { readAudio(run, record, rate) }
        return true
    }

    private fun readAudio(run: Run, record: AudioRecord, rate: Int) {
        val chunk = ShortArray(minOf(rate / 20, 4096))
        var elapsed = (SystemClock.elapsedRealtimeNanos() - run.origin) / 1e9
        while (audio === record) {
            val size = runCatching { record.read(chunk, 0, chunk.size, AudioRecord.READ_BLOCKING) }.getOrDefault(-1)
            if (size <= 0) {
                main.post { if (active === run) failed(run) }
                return
            }
            val time = elapsed
            elapsed += size.toDouble() / rate
            if (pendingAudio.get() >= 2) continue
            pendingAudio.incrementAndGet()
            val samples = JSONArray()
            for (i in 0 until size) samples.put(chunk[i] / 32768.0)
            main.post {
                pendingAudio.decrementAndGet()
                if (active === run) send(JSONObject().put("type", "audio").put("run", run.id).put("t", time)
                    .put("rate", rate).put("samples", samples))
            }
        }
    }

    fun tone(request: LabRequest): Boolean {
        if (closed || request.run == null) return false
        val json = request.json
        fun value(key: String, range: ClosedFloatingPointRange<Double>) =
            (json.opt(key) as? Number)?.toDouble()?.takeIf { it.isFinite() && it in range }
        val start = value("frequency", 20.0..6000.0) ?: return false
        val end = if (json.has("endFrequency")) value("endFrequency", 20.0..6000.0) ?: return false else start
        val duration = value("duration", .001..8.0) ?: return false
        val amplitude = value("amplitude", 0.0..0.25) ?: return false
        releaseSpeaker()
        val rate = 24_000
        val samples = ShortArray((duration * rate).toInt()) { index ->
            val t = index.toDouble() / rate
            val phase = 2 * PI * (start * t + (end - start) * t * t / (2 * duration))
            val fade = minOf(1.0, t / .006, (duration - t) / .006).coerceAtLeast(0.0)
            (32767 * amplitude * fade * sin(phase)).toInt().toShort()
        }
        return runCatching {
            val track = AudioTrack.Builder()
                .setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA)
                    .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build())
                .setAudioFormat(AudioFormat.Builder().setChannelMask(AudioFormat.CHANNEL_OUT_MONO)
                    .setEncoding(AudioFormat.ENCODING_PCM_16BIT).setSampleRate(rate).build())
                .setBufferSizeInBytes(samples.size * 2).setTransferMode(AudioTrack.MODE_STATIC).build()
            speaker = track
            speakerRun = request.run
            check(track.write(samples, 0, samples.size) == samples.size)
            track.play()
            main.postDelayed(stopSpeaker, (duration * 1000).toLong() + 50)
            true
        }.getOrElse { releaseSpeaker(); false }
    }

    fun stop(id: Int? = null) {
        if (id != null && active?.id != id) {
            if (speakerRun == id) releaseSpeaker()
            return
        }
        active = null
        main.removeCallbacks(flush)
        sensors?.unregisterListener(this)
        pendingLocation?.let(main::removeCallbacks)
        pendingLocation = null
        nmea?.let { callback -> runCatching { locations?.removeNmeaListener(callback) } }
        nmea = null
        satelliteStatus?.let { callback -> runCatching { locations?.unregisterGnssStatusCallback(callback) } }
        satelliteStatus = null
        location?.let { callback -> runCatching { locations?.removeUpdates(callback) } }
        location = null
        val record = audio
        audio = null
        if (record != null) {
            runCatching { record.stop() }
            record.release()
        }
        releaseSpeaker()
    }

    private fun failed(run: Run) { stop(run.id); onError(run.id) }

    private fun releaseSpeaker() {
        main.removeCallbacks(stopSpeaker)
        speaker?.release()
        speaker = null
        speakerRun = null
    }

    private fun granted(permission: String) = context.checkSelfPermission(permission) == PackageManager.PERMISSION_GRANTED

    override fun close() {
        if (closed) return
        closed = true
        stop()
        audioWorker.shutdownNow()
    }
}
