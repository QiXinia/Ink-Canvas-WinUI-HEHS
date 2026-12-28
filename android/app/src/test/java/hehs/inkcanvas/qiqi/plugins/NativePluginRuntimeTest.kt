package hehs.inkcanvas.qiqi.plugins

import android.app.Activity
import android.content.Context
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class NativePluginRuntimeTest {
    @Test fun explicitTogglesPersistAndCloseOnlyRequiredDependents() {
        val activity = Robolectric.buildActivity(Activity::class.java).setup()
        try {
            val preferences = activity.get().getSharedPreferences("plugins-test", Context.MODE_PRIVATE)
            val stopped = mutableListOf<Set<String>>()
            var unavailable = emptyList<String>()
            val runtime = NativePluginRuntime(preferences, { unavailable }, { stopped += it })
            assertTrue(runtime.ready(NativePluginRuntime.INKCAST))
            assertFalse(runtime.ready(NativePluginRuntime.EASYTIER))
            assertTrue(runtime.setEnabled(NativePluginRuntime.EASYTIER, true))
            assertTrue(runtime.ready(NativePluginRuntime.EASYTIER))
            assertTrue(runtime.setEnabled(NativePluginRuntime.INKCAST, false))
            assertEquals(setOf(NativePluginRuntime.INKCAST, NativePluginRuntime.EASYTIER), stopped.single())
            assertTrue(runtime.ready(NativePluginRuntime.PHYSICS))
            assertFalse(runtime.ready(NativePluginRuntime.EASYTIER))
            assertFalse(runtime.setEnabled(NativePluginRuntime.INKCAST, false))
            val reopened = NativePluginRuntime(preferences, { unavailable }, {})
            assertFalse(reopened.ready(NativePluginRuntime.INKCAST))
            assertTrue(reopened.states().first { it.plugin.id == NativePluginRuntime.EASYTIER }.enabled)
            unavailable = listOf(NativePluginRuntime.PHYSICS)
            assertFalse(reopened.ready(NativePluginRuntime.PHYSICS))
            assertTrue(reopened.states().first { it.plugin.id == NativePluginRuntime.PHYSICS }.enabled)
        } finally { activity.pause().stop().destroy() }
    }
}
