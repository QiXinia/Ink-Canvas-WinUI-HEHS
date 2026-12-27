package hehs.inkcanvas.qiqi

import android.app.Activity
import android.app.Instrumentation
import android.content.ComponentName
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.os.SystemClock
import android.webkit.WebView
import hehs.inkcanvas.qiqi.features.OfficeBridge
import org.json.JSONArray
import org.json.JSONObject
import java.util.Base64
import java.util.concurrent.FutureTask

/** Runs inside the isolated target process. ADB receives per-document measurements only. */
class OfficeDeviceRunner : Instrumentation() {
    private var arguments = Bundle()

    override fun onCreate(arguments: Bundle?) {
        super.onCreate(arguments)
        if (arguments != null) this.arguments = arguments
        start()
    }

    private fun <T> ui(action: () -> T): T {
        val task = FutureTask { action() }
        runOnMainSync(task)
        return task.get()
    }

    private fun event(data: JSONObject) {
        val encoded = Base64.getEncoder().encodeToString(data.toString().toByteArray(Charsets.UTF_8))
        sendStatus(1, Bundle().apply { putString("office", encoded) })
    }

    override fun onStart() {
        var passed = false
        var stage = "target"
        val status = Bundle()
        try {
            val hostPackage = "hehs.inkcanvas.qiqi.officeprobe"
            check(targetContext.packageName == hostPackage && context.packageName == "$hostPackage.test")
            check(targetContext.assets.list("office-device").isNullOrEmpty())
            stage = "manifest"
            val cases = context.assets.open("office-device/manifest.json").bufferedReader().use {
                JSONArray(it.readText())
            }
            val suite = arguments.getString("suite", "smoke")
            check((suite == "smoke" && cases.length() == 8) || (suite == "full" && cases.length() == 146))
            val first = arguments.getString("first", "0").toInt()
            val count = arguments.getString("count", cases.length().toString()).toInt()
            require(first in 0 until cases.length() && count in 1..cases.length() - first)
            stage = "activity"
            val activity = startActivitySync(Intent().apply {
                component = ComponentName(hostPackage, "hehs.inkcanvas.qiqi.OfficeProbeActivity")
                addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            })
            try {
                waitForIdleSync()
                stage = "webview"
                var bridge = ui { OfficeBridge(activity) }
                try {
                    val provider = ui { checkNotNull(WebView.getCurrentWebViewPackage()) }
                    event(JSONObject().put("type", "start").put("suite", suite).put("first", first)
                        .put("count", count).put("sdk", Build.VERSION.SDK_INT)
                        .put("webView", provider.packageName).put("version", provider.versionName))
                    var succeeded = 0
                    stage = "document"
                    for (index in first until first + count) {
                        val source = cases.getJSONObject(index)
                        val report = JSONObject().put("type", "case").put("index", index)
                            .put("name", source.getString("name")).put("expected", source.getJSONArray("pages").length())
                        val start = SystemClock.elapsedRealtime()
                        try {
                            val probe = OfficeDeviceCase(context.assets, activity.cacheDir, bridge, report)
                            val accepted = probe.verify(source)
                            bridge.call("close")
                            report.put("passed", accepted)
                            if (accepted) succeeded++
                        } catch (problem: Exception) {
                            // Keep source text, paths and JavaScript errors out of ADB output.
                            report.put("passed", false).put("error", problem.javaClass.simpleName)
                            // Recreate the WebView after any failed transfer or render. This bounds failures
                            // to the individual document even if the WebView renderer process died.
                            if (index + 1 < first + count) bridge = ui {
                                bridge.close()
                                OfficeBridge(activity)
                            }
                        }
                        event(report.put("elapsedMs", SystemClock.elapsedRealtime() - start))
                    }
                    passed = succeeded == count
                    event(JSONObject().put("type", "end").put("count", count).put("passed", succeeded))
                } finally { ui { bridge.close() } }
            } finally { ui { activity.finishAndRemoveTask() } }
        } catch (problem: Exception) {
            passed = false
            event(JSONObject().put("type", "failure").put("stage", stage).put("error", problem.javaClass.simpleName))
        } finally {
            status.putString("officeResult", if (passed) "PASS" else "FAIL")
            finish(if (passed) Activity.RESULT_OK else Activity.RESULT_CANCELED, status)
        }
    }
}
