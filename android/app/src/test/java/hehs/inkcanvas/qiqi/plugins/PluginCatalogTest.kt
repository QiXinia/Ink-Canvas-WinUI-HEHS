package hehs.inkcanvas.qiqi.plugins

import org.json.JSONArray
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

class PluginCatalogTest {
    private val cast = "inkcanvas.inkcast"
    private val tunnel = "inkcanvas.easytier"
    private val lab = "inkcanvas.physics-lab"

    @Test
    fun sameCasesAsDesktopAndHarmony() {
        val name = "shared/plugins/dependency-cases.json"
        val cases = JSONArray(listOf(File(name), File("../../$name"), File("../$name")).first { it.isFile }.readText())
        assertTrue(cases.length() > 0)
        repeat(cases.length()) { i ->
            val v = cases.getJSONObject(i)
            val label = v.getString("name")
            val rule = MobileRequirement(
                cast, v.getString("minimum"), v.getString("maximum"), v.getString("capability"), v.getBoolean("optional"),
            )
            val provider = MobilePlugin(
                cast, "app.test", v.getString("version"), true,
                listOf(v.getString("provided")).filter { it.isNotEmpty() }, emptyList(),
            )
            val consumer = MobilePlugin(tunnel, "app.test", "1.0.0", false, emptyList(), listOf(rule))
            val state = v.getString("providerState")
            val catalog = PluginCatalog(if (state == "NotInstalled") listOf(consumer) else listOf(provider, consumer))
            val disabled = if (state == "Disabled") listOf(cast) else emptyList()
            val unavailable = if (state == "Running") emptyList() else listOf(cast)
            val result = catalog.inspect(tunnel, disabled, unavailable).single()
            assertEquals(label, v.getString("expected"), result.state)
            assertEquals(label, rule.optional || result.state == "Ready", catalog.ready(tunnel, disabled, unavailable))
        }
    }

    @Test
    fun remotePairingIsOptInAndNeverRequiredForLocalExperiments() {
        val disabled = MobilePlugins.all().filterNot { it.defaultEnabled }.map { it.id }
        assertEquals(listOf(tunnel), disabled)
        assertFalse(MobilePlugins.ready(tunnel, disabled, emptyList()))
        assertTrue(MobilePlugins.ready(tunnel, emptyList(), emptyList()))
        assertFalse(MobilePlugins.ready(tunnel, listOf(cast), emptyList()))
        assertFalse(MobilePlugins.ready(tunnel, emptyList(), listOf(cast)))
        assertFalse(MobilePlugins.available(tunnel, "inkcast.pairing.v2", emptyList(), emptyList()))
        assertTrue(MobilePlugins.available(tunnel, "inkcast.easytier.v1", emptyList(), emptyList()))
        assertTrue(MobilePlugins.ready(lab, listOf(cast), listOf("inkcanvas.cloud-sync")))
        assertEquals(listOf("Disabled", "Unavailable"),
            MobilePlugins.inspect(lab, listOf(cast), listOf("inkcanvas.cloud-sync")).map { it.state })
        assertFalse(MobilePlugins.ready("untrusted.unknown", emptyList(), emptyList()))
    }

    @Test
    fun cycleAndTransitivelyUnavailableProviders() {
        fun linked(id: String, to: String, optional: Boolean = false) =
            MobilePlugin(id, "app.test", "1.0", true, emptyList(), listOf(MobileRequirement(to, "", "", "", optional)))
        val hard = listOf(linked("a", "b"), linked("b", "c"))
        val cyclic = PluginCatalog(hard + linked("c", "a"))
        assertEquals("Cycle", cyclic.inspect("a", emptyList(), emptyList()).single().state)
        assertFalse(cyclic.ready("b", emptyList(), emptyList()))
        val optional = PluginCatalog(hard + linked("c", "a", true))
        assertTrue(optional.ready("a", emptyList(), emptyList()))
        assertFalse(optional.ready("a", emptyList(), listOf("c")))
        assertTrue(optional.ready("c", listOf("a"), emptyList()))
    }
}
