package hehs.inkcanvas.qiqi

import android.app.Activity
import android.os.Looper
import hehs.inkcanvas.qiqi.features.OfficeBridge
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.annotation.LooperMode
import java.io.File
import java.security.MessageDigest
import java.util.concurrent.FutureTask
import java.util.concurrent.TimeUnit
import java.util.zip.ZipFile
import kotlin.concurrent.thread

internal fun ByteArray.sha256() =
    MessageDigest.getInstance("SHA-256").digest(this).joinToString("") { "%02x".format(it) }

internal fun File.reviewedSamples(): ZipFile {
    val archive = File(this, "inputs.zip")
    check(archive.length() in 1L..(32L * 1024 * 1024))
    check(archive.readBytes().sha256() == System.getProperty("ink.bridgeSamples"))
    return ZipFile(archive)
}

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], shadows = [EdgeWebView::class])
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@LooperMode(LooperMode.Mode.PAUSED)
class OfficeEdgeBridgeTest {
    private val root = File(checkNotNull(System.getProperty("ink.bridgeRoot")))
    private val suite = checkNotNull(System.getProperty("ink.bridgeSuite"))
    private val output = File(root, "artifacts/current-android-office-bridge/$suite")

    @Test fun openSearchAnnotateAndRecover() {
        check(suite in setOf("smoke", "full"))
        val controller = Robolectric.buildActivity(Activity::class.java).setup()
        try {
            EdgeHost(root, output).use { host ->
                EdgeWebView.host = host
                OfficeBridge(controller.get()).use { bridge ->
                    val worker = FutureTask { documents(bridge) }
                    val loop = shadowOf(Looper.getMainLooper())
                    val deadline = System.nanoTime() + TimeUnit.MINUTES.toNanos(45)
                    val job = thread(isDaemon = true, name = "office-edge-session") { worker.run() }
                    try {
                        // Advance the paused Robolectric clock with wall time for OfficeBridge's deadlines.
                        var before = System.nanoTime()
                        while (!worker.isDone) {
                            val now = System.nanoTime()
                            check(now < deadline) { "Office bridge worker timed out" }
                            loop.idleFor(now - before, TimeUnit.NANOSECONDS)
                            before = now
                            Thread.sleep(1)
                        }
                        worker.get()
                    } finally {
                        job.interrupt()
                        File(output, "host.json").writeText(host.metadata.put("calls", JSONObject(host.calls)).toString(2))
                    }
                }
                check(host.browser.parent == null && shadowOf(host.browser).wasDestroyCalled())
            }
        } finally { controller.pause().stop().destroy() }
    }

    private fun documents(bridge: OfficeBridge) {
        output.reviewedSamples().use { inputs ->
            val sources = JSONArray(inputs.getInputStream(inputs.getEntry("manifest.json")).bufferedReader().use { it.readText() })
            val runner = EdgeOfficeCase(inputs, output, bridge)
            File(output, "cases.jsonl").bufferedWriter().use { reports ->
                for (index in 0 until sources.length()) {
                    val source = sources.getJSONObject(index)
                    val name = source.getString("name")
                    val row = JSONObject().put("name", name)
                    try {
                        runner.verify(source, row)
                        row.put("complete", true)
                    } catch (error: Throwable) {
                        throw AssertionError("Failed $name at ${row.optString("stage")}", error)
                    } finally {
                        reports.appendLine(row.toString())
                        reports.flush()
                    }
                    println("Kotlin Office ${index + 1}/${sources.length()} $name")
                }
            }
            bridge.call("close")
        }
    }
}
