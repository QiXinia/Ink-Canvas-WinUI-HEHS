package hehs.inkcanvas.qiqi

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Test
import java.io.File

class MobileSizingTest {
    @Test fun sharedWindowBoundaries() {
        val path = "shared/mobile/layout.json"
        val file = listOf(File(path), File("../../$path")).first { it.isFile }
        val cases = JSONObject(file.readText()).getJSONArray("windows")
        for (index in 0 until cases.length()) {
            val row = cases.getJSONArray(index)
            val ui = BoardLayout.forSize(row.getInt(0), row.getInt(1))
            assertEquals(row.toString(), row.getString(2), ui.mode.name)
            assertEquals(row.toString(), row.getInt(3), ui.margin)
            assertEquals(row.toString(), row.getInt(4), ui.button)
            assertEquals(row.toString(), row.getInt(5), ui.barCapacity)
        }
    }
}
