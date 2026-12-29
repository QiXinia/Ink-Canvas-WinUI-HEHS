package hehs.inkcanvas.qiqi.plugins

import android.app.Activity
import android.content.Context
import android.view.View
import android.view.ViewGroup
import hehs.inkcanvas.qiqi.MainActivity
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class NativePluginRuntimeTest {
    @Test fun explicitTogglesPersistAndCloseOnlyRequiredDependents() {
        val activity = Robolectric.buildActivity(Activity::class.java).setup()
        try {
            val preferences = activity.get().getSharedPreferences("plugins-test", Context.MODE_PRIVATE)
            val stopped = mutableListOf<Set<String>>()
            var unavailable = emptyList<String>()
            val runtime = NativePluginRuntime(preferences, { it in unavailable }, { stopped += it })
            assertTrue(runtime.ready(NativePluginRuntime.INKCAST))
            assertFalse(runtime.ready(NativePluginRuntime.EASYTIER))
            assertTrue(runtime.setEnabled(NativePluginRuntime.EASYTIER, true))
            assertTrue(runtime.ready(NativePluginRuntime.EASYTIER))
            assertTrue(runtime.setEnabled(NativePluginRuntime.INKCAST, false))
            assertEquals(setOf(NativePluginRuntime.INKCAST, NativePluginRuntime.EASYTIER), stopped.single())
            assertTrue(runtime.ready(NativePluginRuntime.PHYSICS))
            assertFalse(runtime.ready(NativePluginRuntime.EASYTIER))
            assertFalse(runtime.setEnabled(NativePluginRuntime.INKCAST, false))
            val reopened = NativePluginRuntime(preferences, { it in unavailable }, {})
            assertFalse(reopened.ready(NativePluginRuntime.INKCAST))
            assertTrue(reopened.states().first { it.plugin.id == NativePluginRuntime.EASYTIER }.enabled)
            unavailable = listOf(NativePluginRuntime.PHYSICS)
            assertFalse(reopened.ready(NativePluginRuntime.PHYSICS))
            assertTrue(reopened.states().first { it.plugin.id == NativePluginRuntime.PHYSICS }.enabled)
        } finally { activity.pause().stop().destroy() }
    }

    @Test fun optionalPresentationProvidersOnlySuspendTheirOwnSharingRoute() {
        val activity = Robolectric.buildActivity(Activity::class.java).setup()
        try {
            val preferences = activity.get().getSharedPreferences("presentation-plugins-test", Context.MODE_PRIVATE)
            val stopped = mutableListOf<Set<String>>()
            var unavailable = emptyList<String>()
            val runtime = NativePluginRuntime(preferences, { it in unavailable }, { stopped += it })
            val lab = NativePluginRuntime.PHYSICS
            val cast = NativePluginRuntime.INKCAST
            val cloud = NativePluginRuntime.CLOUD
            fun lanLab() = runtime.canUse(lab, cast, "inkcast.transport.v1")
            fun cloudLab() = runtime.canUse(lab, cloud, "presentation.cloud.v1")
            fun watchCloud() = runtime.canUse(cast, cloud, "presentation.cloud.v1")
            assertTrue(lanLab() && cloudLab() && watchCloud())
            assertTrue(runtime.setEnabled(cloud, false))
            assertEquals(setOf(cloud), stopped.single())
            assertTrue(runtime.ready(lab) && runtime.ready(cast) && lanLab())
            assertFalse(cloudLab() || watchCloud())
            assertTrue(runtime.setEnabled(cloud, true))
            assertTrue(runtime.setEnabled(cast, false))
            assertTrue(runtime.ready(lab) && cloudLab())
            assertFalse(lanLab() || watchCloud())
            unavailable = listOf(cloud)
            assertTrue(runtime.ready(lab))
            assertFalse(cloudLab())
        } finally { activity.pause().stop().destroy() }
    }

    @Test fun frameRoutingOnlyProbesRequestedCapabilitiesAndRechecksTheirStateNextTime() {
        val activity = Robolectric.buildActivity(Activity::class.java).setup()
        try {
            val prefs = activity.get().getSharedPreferences("routing-plugins-test", Context.MODE_PRIVATE)
            val calls = mutableListOf<String>()
            val lab = NativePluginRuntime.PHYSICS
            val cast = NativePluginRuntime.INKCAST
            val camera = NativePluginRuntime.VISUALIZER
            val cloud = NativePluginRuntime.CLOUD
            var missing: String? = null
            val runtime = NativePluginRuntime(prefs, { id -> calls += id; id == missing }, {})
            assertFalse(runtime.canUse(lab, cast, "undeclared"))
            assertFalse(runtime.available(cast, "undeclared"))
            assertFalse(runtime.ready("unknown"))
            assertTrue(calls.isEmpty())
            repeat(20) {
                assertTrue(runtime.canUse(lab, cast, "inkcast.transport.v1"))
                assertTrue(runtime.canUse(lab, cloud, "presentation.cloud.v1"))
            }
            assertEquals(mapOf(lab to 40, cast to 20, cloud to 20), calls.groupingBy { it }.eachCount())
            calls.clear()
            assertTrue(runtime.ready(camera))
            missing = camera
            assertFalse(runtime.ready(camera))
            assertEquals(listOf(camera, camera), calls)
            calls.clear()
            missing = cast
            val snapshot = runtime.states()
            assertTrue(snapshot.single { it.plugin.id == lab }.ready)
            assertFalse(snapshot.single { it.plugin.id == cast }.ready)
            assertEquals(calls.distinct(), calls)
            assertFalse(NativePluginRuntime.EASYTIER in calls)
            assertEquals(snapshot.single { it.plugin.id == lab }, runtime.state(lab))
            missing = null
            assertTrue(runtime.canUse(lab, cast, "inkcast.transport.v1"))
        } finally { activity.pause().stop().destroy() }
    }

    @Test fun inkCastKeepsItsLanActionsWhenTheOptionalCloudRouteIsWithdrawn() {
        val activity = Robolectric.buildActivity(MainActivity::class.java).setup()
        val host = activity.get()
        try {
            val runtime = host.features.nativePlugins
            fun inspect(): Map<String, View> = buildMap {
                fun visit(view: View) {
                    if (view.isClickable) view.contentDescription?.toString()?.let { put(it, view) }
                    if (view is ViewGroup) for (i in 0 until view.childCount) visit(view.getChildAt(i))
                }
                visit(requireNotNull(ShadowDialog.getLatestDialog().window).decorView)
            }
            val select = host.features.actions.single { it.id == "inkcast" }
            val cloud = host.str("app.presentation.cloud")
            val windows = host.str("app.presentation.viewWindows")
            select.run()
            val original = inspect()
            assertTrue(windows in original && cloud in original)
            assertTrue(original.getValue(cloud).performClick())
            val login = ShadowDialog.getLatestDialog()
            assertTrue(login.isShowing)
            assertTrue(host.str("controls.boardCloud.signIn") in inspect())
            assertTrue(runtime.setEnabled(NativePluginRuntime.INKCAST, false))
            assertFalse(login.isShowing)
            assertTrue(runtime.setEnabled(NativePluginRuntime.INKCAST, true))
            assertTrue(runtime.setEnabled(NativePluginRuntime.CLOUD, false))
            select.run()
            val lanOnly = inspect()
            assertTrue(windows in lanOnly)
            assertFalse(cloud in lanOnly)
        } finally { activity.pause().stop().destroy() }
    }
}
