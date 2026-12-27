package hehs.inkcanvas.qiqi.board

import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File
import kotlin.random.Random

class FormulaLayoutTest {
    private val metric = FormulaMeasure { text, size, _ ->
        FormulaMetrics(text.length * size * .6f, size * .8f, size * .2f)
    }
    private fun parse(source: String) = FormulaLayout.create(source, 24f, metric)

    @Test fun commonMobileFormulaCases() {
        val contract = JSONObject(File("../../shared/formula/cases.json").readText())
        assertEquals(1, contract.getInt("version"))
        val limits = contract.getJSONObject("limits")
        assertEquals(FormulaSymbols.MAX_LENGTH, limits.getInt("length"))
        assertEquals(FormulaSymbols.MAX_DEPTH, limits.getInt("depth"))
        assertEquals(FormulaSymbols.MAX_NODES, limits.getInt("nodes"))
        assertEquals(FormulaSource.MAX_EDITABLE, limits.getInt("editable"))
        val cases = contract.getJSONArray("cases")
        assertTrue(cases.length() > 0)
        for (index in 0 until cases.length()) {
            val item = cases.getJSONObject(index)
            val id = item.getString("id")
            val raw = item.getString("latex")
            val result = parse(raw)
            assertEquals(id, raw, result.source)
            assertEquals(id, item.getString("mode"), result.mode.name.lowercase())
            val rendered = result.box?.marks?.filterIsInstance<FormulaMark.Glyph>()
                ?.joinToString("") { it.text } ?: result.source
            val glyphs = item.getJSONArray("glyphs")
            for (i in 0 until glyphs.length()) assertTrue("$id $rendered", glyphs.getString(i) in rendered)
            val features = item.getJSONArray("features")
            for (i in 0 until features.length()) assertTrue(id, features.getString(i) in result.features)
            if (result.box != null) checkBounds(result.box)
        }
    }

    @Test fun barsAndScriptsArePlacedRelativeToTheBaseline() {
        val fraction = checkNotNull(parse("\\frac{A}{b}").box)
        val (a, b) = fraction.marks.filterIsInstance<FormulaMark.Glyph>()
        val rule = fraction.marks.filterIsInstance<FormulaMark.Line>().single()
        assertTrue(a.baseline < rule.y && rule.y < b.baseline)
        assertEquals(0f, rule.x)
        assertEquals(fraction.width, rule.endX)
        val scripts = checkNotNull(parse("x_i^2").box).marks.filterIsInstance<FormulaMark.Glyph>()
        val axis = scripts.single { it.text == "x" }.baseline
        assertTrue(scripts.single { it.text == "i" }.baseline > axis)
        assertTrue(scripts.single { it.text == "2" }.baseline < axis)
        val grid = checkNotNull(parse("\\begin{bmatrix}1&2\\\\3&4\\end{bmatrix}").box)
        val cells = grid.marks.filterIsInstance<FormulaMark.Glyph>().filter { it.text.first().isDigit() }
        assertEquals(cells[0].x, cells[2].x)
        assertEquals(cells[0].baseline, cells[1].baseline)
        assertTrue(cells[0].x < cells[1].x && cells[0].baseline < cells[2].baseline)
        for (input in listOf("\\dot{x}", "\\vec{a}", "\\hat{t}", "\\overline{T}",
            "\\binom{n}{k}", "\\left|x\\right|", "\\sqrt[3]{\\frac{x}{y}}", "\\(x^2\\)",
            "x^{\\frac{a}{\\frac{b}{\\frac{c}{d}}}}", "\\sqrt{\\quad}")) {
            checkBounds(checkNotNull(parse(input).box) { input })
        }
        for (unknown in listOf("x\\limitsabc", "x\\nolimits1\\unknown{b}", "\\left(x\\rightarrow y\\right)\\xyz")) {
            assertEquals(FormulaLayout.Mode.LITERAL, parse(unknown).mode)
        }
    }

    @Test fun limitsAreCheckedBeforeMeasuringAndNeverDropSource() {
        val depth = FormulaSymbols.MAX_DEPTH
        val limit = FormulaSymbols.MAX_LENGTH
        assertNotNull(parse("{".repeat(depth) + "x" + "}".repeat(depth)).box)
        assertNotNull(parse(" ".repeat(limit - 1) + "x").box)
        for (raw in listOf("x".repeat(FormulaSymbols.MAX_NODES + 1), " ".repeat(limit) + "x",
            "{".repeat(depth + 1) + "x" + "}".repeat(depth + 1),
            "\\sqrt{".repeat(100) + "x" + "}".repeat(100),
            "\\sqrt".repeat(80) + "x", "\\frac".repeat(80) + "x", "z".repeat(20_000),
            "x^^2", "x_1_2", "\\left(x", "\\sqrt[]x", "\\frac{1}", "\\text{bad", "\\begin{pmatrix}a\\end{matrix}")) {
            val result = FormulaLayout.create(raw, 32f) { _, _, _ -> error("Invalid input reached the measurer") }
            assertEquals(FormulaLayout.Mode.FALLBACK, result.mode)
            assertEquals(raw, result.source)
            assertNull(result.box)
        }
    }

    @Test fun windowsRelationsAndMatrixEnvironments() {
        val expression = parse("\\left\\| f'(x) \\right\\|<=x!=0>=y")
        val glyphs = expression.box!!.marks.filterIsInstance<FormulaMark.Glyph>().joinToString("") { it.text }
        assertEquals("‖f′(x)‖≤x≠0≥y", glyphs)
        for (key in listOf("mbox", "mathcal", "mathbb", "boldsymbol")) {
            assertNotNull(parse("\\$key{A}").box)
        }
        for (environment in listOf("aligned", "align", "gathered", "cases", "array")) {
            val spec = if (environment == "array") "{lr}" else ""
            val input = "\\begin{$environment}${spec}a&x\\\\&y\\end{$environment}"
            val result = parse(input)
            assertTrue(input, "matrix" in result.features)
            checkBounds(checkNotNull(result.box))
        }
        val huge = "\\begin{matrix}" + "&".repeat(600) + "\\end{matrix}"
        assertEquals(FormulaLayout.Mode.FALLBACK, parse(huge).mode)
    }

    @Test fun everyGeneratedCommandDrawsItsWindowsGlyph() {
        for ((name, symbol) in FormulaSymbols.glyphs) {
            val result = parse("\\$name")
            val mark = checkNotNull(result.box) { name }.marks.single() as FormulaMark.Glyph
            assertEquals(name, symbol, mark.text)
        }
    }

    @Test fun incrementalInputAndUntrustedTokensRemainBounded() {
        val random = Random(332)
        val parts = listOf("x", "y", "i", "2", "\\sqrt", "\\frac", "{", "}", "^", "_",
            "\\left(", "\\right)", "😀", "∑", "\\input", "\\text", "&", "\\", " ", "[", "]")
        repeat(1500) {
            val source = buildString { repeat(random.nextInt(1, 36)) { append(parts.random(random)) } }
            val result = parse(source)
            assertEquals(source, result.source)
            result.box?.let(::checkBounds)
        }
    }

    @Test fun previewNeverSplitsAnAstralCharacter() {
        val value = "A😀B"
        assertEquals("A…", FormulaSource.preview(value, 1))
        assertEquals("A…", FormulaSource.preview(value, 2))
        assertEquals("A😀…", FormulaSource.preview(value, 3))
        assertEquals(value, FormulaSource.preview(value, 4))
        assertEquals("x".repeat(20_000), parse("x".repeat(20_000)).source)
    }

    @Test fun missingFormulaStyleUsesPortableDimensionsAndVisibleInkOnEachPaper() {
        for (paper in listOf("Green", "Black", "White", "Cream")) {
            val page = JSONObject().put("Strokes", org.json.JSONArray()).put("Background", paper)
                .put("FormulaObjects", org.json.JSONArray().put(JSONObject().put("Latex", "x^2")))
            val item = BoardCodec.readManifest(page).page.elements.single() as BoardObject
            assertEquals(200f, item.rect.width)
            assertEquals(80f, item.rect.height)
            assertEquals(30f, item.textSize)
            assertEquals(if (paper == "Black" || paper == "Green") -1 else 0xff101828.toInt(), item.color)
        }
    }

    private fun checkBounds(box: FormulaBox) {
        assertTrue(box.width.isFinite() && box.width > 0 && box.height.isFinite() && box.height > 0)
        for (mark in box.marks) {
            fun inside(x: Float, y: Float) {
                check(x in -.01f..box.width + .01f && y in -.01f..box.height + .01f) { mark }
            }
            when (mark) {
                is FormulaMark.Glyph -> inside(mark.x, mark.baseline)
                is FormulaMark.Line -> { inside(mark.x, mark.y); inside(mark.endX, mark.endY) }
            }
        }
    }
}
