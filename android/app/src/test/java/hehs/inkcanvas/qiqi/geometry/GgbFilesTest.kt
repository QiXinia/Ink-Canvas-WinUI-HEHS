package hehs.inkcanvas.qiqi.geometry

import hehs.inkcanvas.qiqi.features.OfficeContract
import hehs.inkcanvas.qiqi.features.OfficeTransport
import java.io.ByteArrayOutputStream
import java.util.Base64
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class GgbFilesTest {
    private class Renderer(var response: Any) : OfficeTransport {
        var method = ""
        var requestBody = ""
        override fun call(method: String, vararg args: Any) = error("Unexpected bridge call")
        override fun request(method: String, vararg args: Any, maxChars: Int): Any {
            assertTrue(method in OfficeContract.methods)
            assertTrue(response.toString().length <= maxChars)
            this.method = method
            requestBody = args.firstOrNull()?.toString().orEmpty()
            return response
        }
    }

    @Test fun ggbUsesTheSharedArchiveContractAndRejectsUnresolvedReferences() {
        val source = Construction.triangle()
        val bridge = Renderer(JSONObject(source.json()))
        val model = GgbFiles.read(bridge)
        assertEquals("readGgb", bridge.method)
        assertEquals(Point(0.0, -1.0), model.scene.points["M"])
        val zip = ByteArrayOutputStream()
        ZipOutputStream(zip).use {
            it.putNextEntry(ZipEntry("geogebra.xml"))
            it.write("<geogebra><construction/></geogebra>".toByteArray())
            it.closeEntry()
        }
        bridge.response = Base64.getEncoder().encodeToString(zip.toByteArray())
        val changed = model.move("A", Point(1.0, -1.0))
        assertArrayEquals(zip.toByteArray(), GgbFiles.write(bridge, changed))
        assertEquals("writeGgb", bridge.method)
        assertEquals(Point(1.5, -1.0), Construction.parse(bridge.requestBody).scene.points["M"])
        bridge.response = "AA=="
        assertThrows(IllegalArgumentException::class.java) { GgbFiles.write(bridge, model) }
        assertThrows(IllegalArgumentException::class.java) {
            GgbFiles.write(bridge, model.copy(nodes = model.nodes.filterNot { it.label == "A" }))
        }
    }

    @Test fun valueTablesRespectPlotModeBoundsAndUndefinedValues() {
        val explicit = PlotValues(PlotDefinition(formula = "y=1/x"))
        val values = explicit.table(-1.0, 1.0, .5, 0.0)
        assertEquals(5, values.size)
        assertFalse(values[2].second.y.isFinite())
        assertThrows(IllegalArgumentException::class.java) { explicit.table(-10.0, 10.0, .00001, 0.0) }
        assertThrows(IllegalArgumentException::class.java) { explicit.table(0.0, 1.0, 0.0, 0.0) }
        val implicit = PlotValues(PlotDefinition(formula = "x²+y²=25"))
        assertEquals(0.0, implicit.sample(3.0, 4.0).y, EPS)
        val ellipse = PlotValues(PlotDefinition.examples[5])
        assertEquals(Point(7.0, 0.0), ellipse.sample(0.0))
        val rose = PlotValues(PlotDefinition.examples.last())
        assertEquals(Point(6.0, 0.0), rose.sample(0.0))
    }
}
