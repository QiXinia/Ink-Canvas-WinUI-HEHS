package hehs.inkcanvas.qiqi.cloud

import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.TextView
import hehs.inkcanvas.qiqi.BoardLayout
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.LocalBoardStore
import hehs.inkcanvas.qiqi.MainActivity
import hehs.inkcanvas.qiqi.lab.LabBridgeProtocol
import hehs.inkcanvas.qiqi.lab.LabSeries
import java.io.File
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.TimeUnit.SECONDS
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.shadows.ShadowDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w390dp-h840dp-port-mdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class CloudLabToolsTest {
    private val id = "0123abcd".repeat(4)
    private val sample by lazy {
        val path = "shared/presentation/v1.json"
        JSONObject(listOf(File(path), File("../../$path")).first(File::isFile).readText()).getJSONObject("example")
    }
    private fun frame(seq: Int, running: Boolean = true): LabSeries = requireNotNull(LabBridgeProtocol.frame(
        JSONObject(sample.toString()).put("seq", seq).put("running", running)))

    private data class Event(val path: String, val verb: String, val seq: Int?)

    private fun fixture(width: Int, height: Int, test: (FeatureHost, CloudLabTools, List<Event>) -> Unit) {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        val activity = controller.get()
        activity.preferences.edit().putString("locale", "en-US").commit()
        activity.reloadAppearance()
        val host = object : FeatureHost by activity { override val layout = BoardLayout.forSize(width, height) }
        val events = CopyOnWriteArrayList<Event>()
        val item = JSONObject().put("id", id).put("kind", "lab").put("title", sample.getString("title")).put("revision", 0)
        val tools = CloudLabTools(host) {
            CloudSession(activity.cacheDir, LocalBoardStore(activity.filesDir), CloudHttp { url ->
                CloudReplay(url) { conn ->
                    val path = url.path.removePrefix("/v1/")
                    val seq = if (conn.requestMethod == "POST" && path.endsWith("/frame")) conn.sentJson.getInt("seq") else null
                    events += Event(path, conn.requestMethod, seq)
                    val response = when (path) {
                        "auth/login" -> JSONObject().put("access_token", "qa-fixture")
                        "presentations" -> if (conn.requestMethod == "POST") item else JSONObject().put("items", JSONArray().put(item))
                        "presentations/$id/frame" -> if (seq != null) JSONObject().put("revision", seq) else
                            JSONObject().put("revision", 1).put("data", if (url.query == "after=0") frame(1).json else JSONObject.NULL)
                        "presentations/$id/stop" -> JSONObject().put("stopped", true)
                        else -> error("Unexpected localhost fixture route")
                    }
                    response.toString().toByteArray()
                }
            })
        }
        try { test(host, tools, events) }
        finally {
            tools.close()
            controller.pause().stop().destroy()
            idle()
        }
    }

    private fun idle() = shadowOf(Looper.getMainLooper()).idleFor(50, java.util.concurrent.TimeUnit.MILLISECONDS)

    private fun View.nodes(): Sequence<View> = sequence {
        if (visibility != View.VISIBLE) return@sequence
        yield(this@nodes)
        if (this@nodes is ViewGroup) for (i in 0 until childCount) yieldAll(getChildAt(i).nodes())
    }

    private fun nodes() = ShadowDialog.getLatestDialog().window!!.decorView.nodes()
    private fun text(label: String) = nodes().filterIsInstance<TextView>().any { it.text.toString().contains(label) }
    private fun button(label: String) = nodes().firstOrNull { it.isEnabled && it.isClickable && it.contentDescription == label }

    private fun await(message: String, ready: () -> Boolean) {
        val deadline = System.nanoTime() + SECONDS.toNanos(10)
        do {
            idle()
            if (ready()) return
            Thread.sleep(12)
        } while (System.nanoTime() < deadline)
        fail(message)
    }

    private fun login(host: FeatureHost) {
        val input = nodes().filterIsInstance<EditText>().toList()
        assertEquals(3, input.size)
        assertTrue(input.none { it.isSaveEnabled })
        input[0].setText("https://school.example.invalid")
        input[1].setText("lab@example.invalid")
        input[2].setText("fixture-only-password")
        assertTrue(requireNotNull(button(host.str("controls.boardCloud.signIn"))).performClick())
    }

    private fun capture(name: String) {
        val folder = System.getProperty("ink.evidence")?.let(::File) ?: return
        check(folder.isDirectory || folder.mkdirs())
        val window = requireNotNull(ShadowDialog.getLatestDialog().window)
        val view = window.decorView
        val attrs = window.attributes
        view.measure(View.MeasureSpec.makeMeasureSpec(attrs.width, View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(attrs.height, View.MeasureSpec.EXACTLY))
        view.layout(0, 0, attrs.width, attrs.height)
        val image = Bitmap.createBitmap(view.width, view.height, Bitmap.Config.ARGB_8888)
        try {
            view.draw(Canvas(image))
            File(folder, "cloud-lab-$name.png").outputStream().use { output ->
                check(image.compress(Bitmap.CompressFormat.PNG, 100, output))
            }
        } finally { image.recycle() }
    }

    @Test fun publishingWaitsForSeparateConsentAndStopRevokesTheOwnedPresentation() = fixture(390, 840) { host, tools, events ->
        val states = mutableListOf<Boolean>()
        tools.share(frame(1), states::add)
        login(host)
        val start = host.str("app.presentation.start")
        await("confirmation opens after account login") { button(start) != null }
        assertEquals(listOf(Event("auth/login", "POST", null)), events.toList())
        assertTrue(states.isEmpty())
        assertTrue(requireNotNull(button(start)).performClick())
        await("share is visible only after successful frame publication") { states == listOf(true) }
        tools.offer(frame(2, running = false))
        await("paused frame is published") { events.any { it.seq == 2 } }
        tools.offer(frame(3))
        await("resumed frame is published") { events.any { it.seq == 3 } }
        tools.stopWatching()
        assertEquals(listOf(true), states)
        tools.stop()
        await("publication stops on the server") { events.any { it.path.endsWith("/stop") } }
        assertEquals(listOf(true, false), states)
        assertEquals(listOf(1, 2, 3), events.mapNotNull(Event::seq))
    }

    @Test @Config(qualifiers = "w960dp-h650dp-land-mdpi")
    fun watchingRequiresSelectionAndReturningStopsThePoller() = fixture(960, 650) { host, tools, events ->
        tools.open()
        login(host)
        val title = sample.getString("title")
        await("the same-account session list appears") { button(title) != null }
        assertFalse(events.any { it.path.endsWith("/frame") })
        assertTrue(requireNotNull(button(title)).performClick())
        await("chart receives samples") { text(host.str("app.presentation.labRunning")) }
        tools.stopPublishing()
        assertTrue(text(host.str("app.presentation.labRunning")))
        capture("tablet-chart")
        assertTrue(requireNotNull(button(host.str("app.presentation.viewSamples"))).performClick())
        assertTrue(text("X (m/s²)"))
        assertTrue(text("Y (m/s²)"))
        capture("tablet-data")
        assertTrue(requireNotNull(button(host.str("dialogs.common.back"))).performClick())
        assertTrue(button(host.str("app.presentation.viewSamples")) != null)
        assertTrue(requireNotNull(button(host.str("dialogs.common.back"))).performClick())
        await("return opens the session list") { button(title) != null }
        val requests = events.count { it.path.endsWith("/frame") }
        shadowOf(Looper.getMainLooper()).idleFor(2, SECONDS)
        assertEquals(requests, events.count { it.path.endsWith("/frame") })
        assertFalse(events.any { it.path.endsWith("/stop") })
    }
}
