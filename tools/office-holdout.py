"""Additional Office exercises with independent OOXML authors and a native binary round-trip.

python.exe -B tools/office-holdout.py
node tools/check-courseware-browser.mjs --office-holdout

Needs the office-corpus.py dependencies plus python-docx and python-pptx. No network or user input.
Each binary is reopened in the desktop program before its pages are measured.
"""
import json

from docx import Document
from docx.enum.section import WD_ORIENT, WD_SECTION
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.oxml import OxmlElement
from docx.shared import Inches, Pt, RGBColor
from pptx import Presentation
from pptx.chart.data import CategoryChartData
from pptx.dml.color import RGBColor as SlideColor
from pptx.enum.chart import XL_CHART_TYPE
from pptx.enum.shapes import MSO_CONNECTOR, MSO_SHAPE
from pptx.enum.text import MSO_ANCHOR, PP_ALIGN
from pptx.util import Inches as Span, Pt as Size

from office_fixture import ROOT, logo, powerpoint, references, word

OUTPUT = ROOT / "artifacts" / "current-office-holdout"
WORD = ("planner", "cjk", "receipt", "arabic", "science", "merge", "nested", "letterhead",
        "schedule", "separate", "multisection", "booklet", "checklist", "exercises", "gallery", "minutes")
SLIDES = ("welcome", "objectives", "timeline", "metrics", "chart", "slices", "layers", "crop",
          "grid", "arrows", "math", "taxonomy", "dark", "handout", "vertical", "certificate")


def write_word(case, token, image, path):
    doc = Document()
    doc.core_properties.author = "InkCanvas QA"
    first = doc.sections[0]
    doc.add_heading(token + "   Field notes", 1)
    if case == "planner":
        doc.add_paragraph("A week in the garden", style="Subtitle")
        for day, topic in zip(("Monday", "Tuesday", "Wednesday", "Thursday"), ("Soil", "Light", "Water", "Growth")):
            doc.add_heading(day, 2)
            doc.add_paragraph(topic + " measurements and group discussion.", style="List Bullet")
    elif case == "cjk":
        doc.add_heading("研学笔记　山与水", 2)
        for sentence in ("春日的山谷里，大家记录了三种不同的叶片。", "星期五 15:30 交回测量表。",
                         "観察のポイントを確認してください。", "과학 수업 관찰 기록 2026"):
            p = doc.add_paragraph()
            run = p.add_run(sentence)
            run.font.size = Pt(14)
            run.font.color.rgb = RGBColor(22, 103, 118)
    elif case == "receipt":
        first.page_width, first.page_height = Inches(4.5), Inches(7)
        first.left_margin = first.right_margin = Inches(.4)
        first.top_margin = first.bottom_margin = Inches(.35)
        for product, price in (("Paper", 14), ("Pens", 8), ("Ruler", 3), ("Total", 25)):
            p = doc.add_paragraph()
            p.paragraph_format.tab_stops.add_tab_stop(Inches(2.75))
            p.add_run(product + "\t" + str(price) + ".00").bold = product == "Total"
    elif case == "arabic":
        for phrase in ("مساء الخير أيها الطلاب", "الماء والضوء", "الأسبوع الثالث من الدراسة"):
            p = doc.add_paragraph()
            p.alignment = WD_ALIGN_PARAGRAPH.RIGHT
            p.add_run(phrase).font.rtl = True
        doc.add_paragraph("Reading and writing exercise 03")
    elif case == "science":
        for a, b in (("H", "O"), ("CO", ""), ("SO", " + H"), ("NO", " + O")):
            p = doc.add_paragraph()
            p.add_run(a).bold = True
            p.add_run("2").font.subscript = True
            p.add_run(b)
        p = doc.add_paragraph("A square with sides of length 7 has area 49 cm")
        p.add_run("2").font.superscript = True
        p.add_run(".").italic = True
    elif case in ("merge", "nested", "schedule"):
        n = 45 if case == "schedule" else 5
        grid = doc.add_table(rows=n, cols=3)
        grid.style = "Table Grid"
        for ri, row in enumerate(grid.rows):
            for ci, cell in enumerate(row.cells):
                cell.text = ("Station", "Sample", "Comments")[ci] if not ri else f"{chr(65+ci)}-{ri:02} field"
        if case == "merge":
            grid.cell(1, 0).merge(grid.cell(3, 0)).text = "Combined"
            grid.cell(4, 1).merge(grid.cell(4, 2)).text = "Group findings"
        elif case == "nested":
            nested = grid.cell(2, 1).add_table(rows=2, cols=2)
            nested.style = "Table Grid"
            for i, row in enumerate(nested.rows):
                for j, cell in enumerate(row.cells):
                    cell.text = f"Code {i}{j}"
        else:
            grid.rows[0]._tr.get_or_add_trPr().append(OxmlElement("w:tblHeader"))
        doc.add_paragraph("Record all results before leaving.")
    elif case == "letterhead":
        first.header.paragraphs[0].add_run().add_picture(image, width=Inches(1.1))
        first.footer.paragraphs[0].text = "School laboratory | Copy no. 7"
        doc.add_paragraph("Please return the attached instruments at noon.")
        doc.add_paragraph("Signed,")
        doc.add_paragraph("Equipment committee")
    elif case == "separate":
        for name in ("Instructions", "Questions", "Answer key"):
            p = doc.add_heading(name, 3)
            p.paragraph_format.page_break_before = name != "Instructions"
            doc.add_paragraph("Read each item and check the unit of measurement.")
    elif case == "multisection":
        doc.add_paragraph("A portrait introduction comes before the wide-area map.")
        wide = doc.add_section(WD_SECTION.NEW_PAGE)
        wide.orientation = WD_ORIENT.LANDSCAPE
        wide.page_width, wide.page_height = Inches(11), Inches(8.5)
        doc.add_heading("North to south", 2)
        doc.add_picture(image, Inches(5.25))
    elif case == "booklet":
        first.page_width, first.page_height = Inches(6.25), Inches(8.5)
        first.left_margin = first.right_margin = Inches(.6)
        for i in range(10):
            doc.add_paragraph(f"{i+1}. Short field task")
            doc.add_paragraph("Collect one observation and describe the location, temperature and time of day.")
    elif case == "checklist":
        for chapter in ("Preparations", "Experiments", "Review"):
            doc.add_paragraph(chapter, style="List Number")
            for note in ("Check all equipment", "Weigh and record"):
                doc.add_paragraph(note, style="List Bullet 2")
    elif case == "exercises":
        for i in range(4):
            p = doc.add_paragraph(f"Lesson {i + 1}    Units of length")
            p.paragraph_format.keep_with_next = True
            for j in range(4):
                q = doc.add_paragraph(f"{i + 1}.{j + 1}    Distance travelled in {12 + i * 5 + j} minutes")
                q.paragraph_format.line_spacing = 1.5
                q.paragraph_format.left_indent = Inches(.35)
    elif case == "gallery":
        for i, width in enumerate((2.5, 1.25, 2)):
            p = doc.add_paragraph()
            p.alignment = WD_ALIGN_PARAGRAPH.CENTER
            p.add_run().add_picture(image, width=Inches(width))
            p.add_run(f"\nFigure {i + 1}").italic = True
    elif case == "minutes":
        for index in range(12):
            p = doc.add_paragraph()
            p.paragraph_format.first_line_indent = Inches(.2)
            p.paragraph_format.space_after = Pt(8)
            p.add_run(f"Item {index+1}. ").bold = True
            p.add_run("Summarize the team's conclusions and add a drawing below.")
            p.add_run(" Next meeting on Friday.").italic = True
    else:
        raise ValueError(case)
    doc.save(str(path))


def caption(slide, text, x, y, w, h, size=22, color=0x223451):
    box = slide.shapes.add_textbox(Span(x), Span(y), Span(w), Span(h))
    frame = box.text_frame
    frame.auto_size = None
    frame.vertical_anchor = MSO_ANCHOR.MIDDLE
    frame.word_wrap = True
    frame.text = text
    for p in frame.paragraphs:
        p.font.size = Size(size)
        p.font.color.rgb = SlideColor.from_string(f"{color:06X}")
        p.font.name = "Arial"
    return box


def write_deck(case, token, image, path):
    deck = Presentation()
    deck.core_properties.author = "InkCanvas QA"
    if case == "vertical":
        deck.slide_width, deck.slide_height = Span(6), Span(10)
    elif case == "timeline":
        deck.slide_width, deck.slide_height = Span(13.333), Span(7.5)
    if case in ("welcome", "objectives"):
        slide = deck.slides.add_slide(deck.slide_layouts[0])
        slide.shapes.title.text = token + " Field course"
        slide.placeholders[1].text = "Project review\nOctober to December"
        if case == "objectives":
            for week in range(2):
                slide = deck.slides.add_slide(deck.slide_layouts[1])
                slide.shapes.title.text = f"Week {week+1}"
                frame = slide.placeholders[1].text_frame
                frame.text = "Water samples"
                for item in ("Compare turbidity", "Check pH", "Prepare tables", "Discuss results"):
                    paragraph = frame.add_paragraph()
                    paragraph.text = item
                    paragraph.level = 1
        deck.save(str(path))
        return
    slide = deck.slides.add_slide(deck.slide_layouts[6])
    caption(slide, token + "   Workshop", .4, .25, 5.5, .9, 28, 0xFFFFFF if case == "dark" else 0x223451)
    if case == "timeline":
        for i, step in enumerate(("Research", "Design", "Build", "Test")):
            shape = slide.shapes.add_shape(MSO_SHAPE.CHEVRON, Span(.5+3.12*i), Span(2.75), Span(3.0), Span(1.6))
            shape.text = step
            shape.fill.solid()
            shape.fill.fore_color.rgb = SlideColor(18+20*i, 92, 135+20*i)
    elif case == "metrics":
        grid = slide.shapes.add_table(4, 4, Span(.5), Span(1.75), Span(9), Span(3)).table
        grid.cell(0, 0).merge(grid.cell(0, 3))
        grid.cell(0, 0).text = "Analysis by group"
        for row in range(1, 4):
            for col in range(4):
                grid.cell(row, col).text = f"Team {row}" if col == 0 else f"{21 * row + col}%"
    elif case in ("chart", "slices"):
        data = CategoryChartData()
        data.categories = ["Spring", "Summer", "Autumn", "Winter"]
        data.add_series("Water", (16, 32, 21, 14))
        if case == "chart":
            data.add_series("Air", (20, 35, 22, 9))
        kind = XL_CHART_TYPE.COLUMN_CLUSTERED if case == "chart" else XL_CHART_TYPE.PIE
        chart = slide.shapes.add_chart(kind, Span(.75), Span(1.3), Span(8.25), Span(5), data).chart
        chart.has_legend = True
        chart.has_title = True
        chart.chart_title.text_frame.text = "Temperature by season"
    elif case == "layers":
        grp = slide.shapes.add_group_shape()
        for i in range(3):
            circle = grp.shapes.add_shape(MSO_SHAPE.OVAL, Span(1.5 + i*2), Span(2+i*.6), Span(2.5), Span(2.5))
            circle.text = f"Stage {i+1}"
        grp.rotation = 14
    elif case == "crop":
        for x, amount in ((.45, 0), (5.2, .25)):
            picture = slide.shapes.add_picture(image, Span(x), Span(1.8), Span(4.3), Span(3.25))
            picture.crop_left = amount
            picture.crop_right = amount
        caption(slide, "Full view                     Central detail", .6, 5.25, 9, .75)
    elif case == "grid":
        for col in range(2):
            for row in range(2):
                left, top = .7 + 4.6*col, 1.5 + 2.8*row
                slide.shapes.add_picture(image, Span(left), Span(top), Span(3.4), Span(1.9))
                caption(slide, f"Sample {row*2+col+1}", left, top+1.9, 4, .5, 16)
    elif case == "arrows":
        for i in range(3):
            caption(slide, f"Unit {i+1}", 1+i*3, 2.3, 2, .6, 20)
            if i < 2:
                line = slide.shapes.add_connector(MSO_CONNECTOR.ELBOW, Span(2+i*3), Span(3), Span(5+i*3), Span(5))
                line.line.width = Size(4)
        caption(slide, "Path followed by the field team", 1.25, 5.75, 8, .9)
    elif case == "math":
        for i, line in enumerate(("三角形の面積", "平面图形的面积", "A = b × h ÷ 2", "A = 24 cm²", "x₁ = 17,  x₂ = 23")):
            caption(slide, line, 1, 1.4 + i*.87, 8, .8, 26)
    elif case == "taxonomy":
        for i, label in enumerate(("Animal", "Vertebrate", "Mammal", "Primate")):
            node = slide.shapes.add_shape(MSO_SHAPE.ROUNDED_RECTANGLE, Span(1+i*1.4), Span(1.6+i*1.2), Span(3.25), Span(1))
            node.text = label
            node.text_frame.paragraphs[0].alignment = PP_ALIGN.CENTER
    elif case == "dark":
        bg = slide.background.fill
        bg.solid()
        bg.fore_color.rgb = SlideColor(13, 36, 73)
        caption(slide, "Night sky\nObservations", .9, 2.5, 5.5, 2, 40, 0xE9F2FF)
        slide.shapes.add_picture(image, Span(6.5), Span(2.65), Span(2.7))
    elif case == "handout":
        for i in range(3):
            if i:
                slide = deck.slides.add_slide(deck.slide_layouts[6])
            caption(slide, f"Station {i+1}", .9, 2.25, 8, 1.25, 44)
            caption(slide, "Practice before proceeding", 1, 4.5, 8, .75, 25)
            slide.notes_slide.notes_text_frame.text = f"Instructor notes for {i+1}"
    elif case == "vertical":
        slide.shapes.add_picture(image, Span(.75), Span(2.3), Span(4.5))
        caption(slide, "Portrait poster\nField observations", .5, 5.75, 5, 1.5, 24)
    elif case == "certificate":
        border = slide.shapes.add_shape(MSO_SHAPE.RECTANGLE, Span(.25), Span(.2), Span(9.5), Span(7.1))
        border.fill.background()
        border.line.width = Size(3)
        for text, top, size in (("Certificate of completion", 1.7, 35), ("Presented to Class 04", 3.5, 25),
                                ("For outstanding teamwork", 4.3, 21)):
            box = caption(slide, text, .75, top, 8.5, 1, size)
            box.text_frame.paragraphs[0].alignment = PP_ALIGN.CENTER
    else:
        raise ValueError(case)
    deck.save(str(path))


def generate(app, cases, image, is_word):
    for i, case in enumerate(cases, 1):
        base = ("word-" if is_word else "slides-") + case
        token = ("WX" if is_word else "PX") + f"{i:02}LAB"
        ext = "doc" if is_word else "ppt"
        modern, binary = OUTPUT / (base + "." + ext + "x"), OUTPUT / (base + "." + ext)
        (write_word if is_word else write_deck)(case, token, image, modern)
        for path in (modern, binary):
            pdf = OUTPUT / (path.name + ".pdf")
            if is_word:
                doc = app.Documents.Open(str(path), ConfirmConversions=False, ReadOnly=True,
                                         AddToRecentFiles=False, Visible=False)
                try:
                    doc.Repaginate()
                    doc.ExportAsFixedFormat(str(pdf), 17, False)
                    if path == modern:
                        doc.SaveAs2(FileName=str(binary), FileFormat=0, AddToRecentFiles=False)
                finally:
                    doc.Close(0)
            else:
                deck = app.Presentations.Open(str(path), ReadOnly=-1, Untitled=0, WithWindow=0)
                try:
                    deck.SaveCopyAs(str(pdf), 32)
                    if path == modern:
                        deck.SaveCopyAs(str(binary), 1)
                finally:
                    deck.Close()
            pages = references(OUTPUT, pdf, path.name)
            print(path.name, len(pages), flush=True)
            yield dict(name=path.name, token=token, feature=case, pages=pages)


def main():
    if OUTPUT.resolve() != OUTPUT or not OUTPUT.is_relative_to(ROOT / "artifacts"):
        raise RuntimeError("Expected ordinary project artifacts directory")
    OUTPUT.mkdir(parents=True, exist_ok=True)
    if any(child.is_symlink() or child.resolve() != child for child in OUTPUT.iterdir()):
        raise RuntimeError("Unexpected link in Office output")
    image = logo(OUTPUT)
    with word() as app:
        result = list(generate(app, WORD, image, True))
    with powerpoint() as app:
        result.extend(generate(app, SLIDES, image, False))
    result.sort(key=lambda item: item["name"])
    manifest = OUTPUT / "manifest.json"
    manifest.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf8")
    print(f"{len(result)} files and {sum(len(item['pages']) for item in result)} pages")


if __name__ == "__main__":
    main()
