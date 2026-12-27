"""Create a local paired-format Office benchmark. No existing documents are opened.

Run from the checkout with Windows desktop Word and PowerPoint installed and closed:
  python tools/office-corpus.py generate
  node tools/check-courseware-browser.mjs --office
  python tools/office-corpus.py verify
Requires pywin32, Pillow and pypdfium2. Test files stay under artifacts/current-office.
"""
import argparse
import json

from office_fixture import ROOT, logo, powerpoint, references, word

OUTPUT = ROOT / "artifacts" / "current-office"
WORD_CASES = ("basic", "mixed", "styles", "breaks", "table", "image", "columns", "list", "header", "landscape",
              "drawing", "footnote", "tabstops", "multilingual", "flow", "section", "hyperlink", "merged", "math", "textbox")
SLIDE_CASES = ("basic", "mixed", "styles", "multipage", "table", "image", "group", "rotated", "connectors", "portrait",
               "wide", "notes", "shapes", "titlelayout", "background", "animation", "transparency", "master", "list", "shadow")


def rgb(r, g, b):
    return r + (g << 8) + (b << 16)


def end(doc):
    return doc.Range(doc.Content.End - 1, doc.Content.End - 1)


def text(doc, line, size=13):
    position = doc.Content.End - 1
    end(doc).InsertAfter(line + "\r")
    part = doc.Range(position, doc.Content.End - 1)
    part.Font.Name = "Arial"
    part.Font.NameFarEast = "Microsoft YaHei"
    part.Font.Size = size
    part.Font.Bold = 0
    part.Font.Italic = 0
    part.Font.Color = rgb(29, 47, 73)
    part.ParagraphFormat.SpaceAfter = 8
    return part


def make_word(doc, case, token, image):
    title = text(doc, token + "    Local document", 22)
    title.Font.Bold = -1
    title.Font.Color = rgb(0, 87, 130)
    text(doc, "Lesson plan   /   Class 4     •     Sample 2026", 11)
    if case == "basic":
        text(doc, "Read the question, annotate your reasoning and compare solutions.")
    elif case == "mixed":
        text(doc, "课堂讨论 · 第三周   Measurement & units", 18)
        text(doc, "将 25 cm 换算为米，标注计算依据。   25 cm = 0.25 m")
    elif case == "styles":
        for index, caption in enumerate(["Emphasis", "Italic text", "Underlined text", "Highlighted phrase"]):
            group = text(doc, caption, 14 + 2 * index)
            if index == 0:
                group.Bold = -1
            if index == 1:
                group.Italic = -1
            if index == 2:
                group.Underline = 1
            if index == 3:
                group.HighlightColorIndex = 7
    elif case == "breaks":
        for number in [2, 3]:
            end(doc).InsertBreak(7)
            text(doc, "Part " + str(number), 24)
            text(doc, "Independent practice and reflection " + str(number))
    elif case in ("table", "merged"):
        rows = 42 if case == "table" else 5
        table = doc.Tables.Add(end(doc), rows, 3)
        table.Borders.Enable = True
        for row in range(1, rows + 1):
            for col in range(1, 4):
                cell = table.Cell(row, col)
                cell.Range.Text = ["Name", "Mass", "Unit"][col - 1] if row == 1 else f"R{row} / {col}"
                if row == 1:
                    cell.Shading.BackgroundPatternColor = rgb(183, 218, 235)
        if case == "merged":
            table.Cell(2, 1).Merge(table.Cell(2, 2))
            table.Cell(3, 1).Merge(table.Cell(4, 1))
    elif case == "image":
        item = doc.InlineShapes.AddPicture(image, False, True, end(doc))
        item.Width = 280
        item.Height = 157.5
        text(doc, "Figure 1   Three color bands")
    elif case == "columns":
        doc.PageSetup.TextColumns.SetCount(2)
        for number in range(12):
            text(doc, f"Observation {number + 1}. Compare the three measurements and record any differences.", 11)
    elif case == "list":
        group = text(doc, "Measure the length\rRecord the values\rExplain the result")
        group.ListFormat.ApplyNumberDefault()
    elif case == "header":
        doc.Sections(1).Headers(1).Range.Text = "Ink Canvas    |    Weekly practice"
        doc.Sections(1).Footers(1).Range.Text = "Student copy    |    Worksheet 8"
        text(doc, "Summarize your observations in a single paragraph.")
    elif case == "landscape":
        doc.PageSetup.Orientation = 1
        text(doc, "Compare both timelines from left to right.", 22)
    elif case == "drawing":
        for index in range(3):
            obj = doc.Shapes.AddShape([1, 9, 5][index], 30 + index * 110, 160, 92, 64)
            obj.Fill.ForeColor.RGB = [rgb(38, 107, 153), rgb(7, 126, 121), rgb(216, 126, 0)][index]
    elif case == "footnote":
        text(doc, "Water boils at a temperature of 100 degrees Celsius.")
        doc.Footnotes.Add(end(doc), Text="At standard atmospheric pressure.")
    elif case == "tabstops":
        for index in range(1, 5):
            row = text(doc, f"Term {index}\tSample {index}\t{index * 12}")
            row.ParagraphFormat.TabStops.Add(126)
            row.ParagraphFormat.TabStops.Add(282)
    elif case == "multilingual":
        for line in ["几何 · 三角形", "実験を記録しましょう", "Energía y movimiento", "الكتابة على السبورة", "Проверка гипотез"]:
            text(doc, line, 16)
    elif case == "flow":
        for line in range(1, 61):
            text(doc, f"{line:02}. Explain why the two sides are equal. Record the proof.", 11)
    elif case == "section":
        end(doc).InsertBreak(2)
        doc.Sections(2).PageSetup.Orientation = 1
        text(doc, "Wide section for diagrams", 24)
    elif case == "hyperlink":
        target = text(doc, "Jump to summary")
        target.MoveEnd(1, -1)
        summary = text(doc, "Summary of the experiment", 18)
        doc.Bookmarks.Add("summary", summary)
        doc.Hyperlinks.Add(target, "", "summary")
    elif case == "math":
        formula = text(doc, "x^2+y^2=25", 21)
        formula.MoveEnd(1, -1)
        doc.OMaths.Add(formula)
        doc.OMaths(1).BuildUp()
        text(doc, "Radius of the circle: 5")
    elif case == "textbox":
        box = doc.Shapes.AddTextbox(1, 20, 150, 285, 75)
        box.TextFrame.TextRange.Text = "Check the units before submitting."
        box.Fill.ForeColor.RGB = rgb(230, 240, 253)
    else:
        raise ValueError(case)


def word_cases(app, cases, image):
    for index, case in enumerate(WORD_CASES, 1):
        if case not in cases:
            continue
        doc = app.Documents.Add(Visible=False)
        try:
            token = f"W{index:02}TEST"
            make_word(doc, case, token, image)
            for extension, code in [("docx", 12), ("doc", 0)]:
                name = "word-" + case + "." + extension
                path = OUTPUT / name
                doc.SaveAs2(FileName=str(path), FileFormat=code, AddToRecentFiles=False)
                doc.Repaginate()
                pdf = OUTPUT / (name + ".pdf")
                doc.ExportAsFixedFormat(str(pdf), 17, False)
                pages = references(OUTPUT, pdf, name)
                print(name, len(pages), flush=True)
                yield dict(name=name, token=token, pages=pages, feature=case)
        finally:
            doc.Close(0)


def label(slide, caption, x, y, w, h, size, color=rgb(27, 46, 71)):
    box = slide.Shapes.AddTextbox(1, x, y, w, h)
    txt = box.TextFrame.TextRange
    txt.Text = caption
    txt.Font.Name = "Arial"
    txt.Font.NameFarEast = "Microsoft YaHei"
    txt.Font.Size = size
    txt.Font.Color.RGB = color
    return box


def make_deck(deck, case, token, image):
    width, height = (540, 720) if case == "portrait" else ((960, 540) if case == "wide" else (720, 540))
    deck.PageSetup.SlideWidth = width
    deck.PageSetup.SlideHeight = height
    total = 4 if case == "multipage" else (2 if case in ("master", "notes", "animation") else 1)
    for index in range(1, total + 1):
        slide = deck.Slides.Add(index, 1 if case == "titlelayout" else 12)
        if case == "titlelayout":
            slide.Shapes.Title.TextFrame.TextRange.Text = token + "  /  Lesson"
            slide.Shapes.Placeholders(2).TextFrame.TextRange.Text = "A standard layout"
            continue
        caption = token + "  /  Lesson " + str(index)
        label(slide, caption, 35, 40, width - 70, 54, 29, rgb(0, 74, 122)).TextFrame.TextRange.Font.Bold = -1
        if case in ("basic", "portrait", "wide", "multipage"):
            label(slide, "Make a prediction and share your reasoning.", 35, 144, width - 80, 145, 25)
            bar = slide.Shapes.AddShape(1, 40, 300, (width - 100) / index, 49)
            bar.Fill.ForeColor.RGB = rgb(13, 145, 143)
        elif case == "mixed":
            label(slide, "第一章   磁场与电流\r第 2 课   Electricity and magnetism", 35, 150, 635, 214, 26)
        elif case == "styles":
            box = label(slide, "A sentence with varied styles.", 35, 150, 630, 128, 28)
            box.TextFrame.TextRange.Characters(3, 8).Font.Italic = -1
            box.TextFrame.TextRange.Characters(17, 6).Font.Bold = -1
            box.TextFrame.TextRange.Characters(17, 6).Font.Color.RGB = rgb(178, 66, 13)
        elif case == "table":
            table = slide.Shapes.AddTable(4, 3, 50, 125, 605, 255).Table
            for row in range(1, 5):
                for col in range(1, 4):
                    table.Cell(row, col).Shape.TextFrame.TextRange.Text = f"Round {row} - {col}"
        elif case == "image":
            slide.Shapes.AddPicture(image, False, True, 80, 120, 512, 288)
        elif case == "group":
            a = slide.Shapes.AddShape(1, 42, 140, 215, 140)
            b = slide.Shapes.AddShape(9, 345, 185, 180, 123)
            a.Name, b.Name = "left", "right"
            import pythoncom
            from win32com.client import VARIANT
            slide.Shapes.Range(VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_VARIANT, ["left", "right"])).Group()
        elif case == "rotated":
            label(slide, "Slope = change in y / change in x", 85, 250, 510, 84, 22).Rotation = -20
        elif case == "connectors":
            for j in range(3):
                segment = slide.Shapes.AddConnector(1, 55, 150 + 40 * j, 570, 265 + 55 * j)
                segment.Line.Weight = 4
                segment.Line.EndArrowheadStyle = 3
        elif case == "notes":
            label(slide, "Questions for discussion", 40, 165, 612, 98, 28)
            slide.NotesPage.Shapes.Placeholders(2).TextFrame.TextRange.Text = f"Presenter notes {index}"
        elif case == "shapes":
            for j, kind in enumerate([1, 5, 7, 9, 33]):
                slide.Shapes.AddShape(kind, 38 + j * 132, 165, 112, 94)
        elif case == "background":
            slide.FollowMasterBackground = False
            slide.Background.Fill.Solid()
            slide.Background.Fill.ForeColor.RGB = rgb(189, 221, 235)
            label(slide, "Colored slide background", 52, 182, 590, 92, 28)
        elif case == "animation":
            box = label(slide, f"Revealed object {index}", 42, 183, 560, 102, 24)
            slide.TimeLine.MainSequence.AddEffect(box, 10, 0, 1)
        elif case == "transparency":
            for j in range(2):
                circle = slide.Shapes.AddShape(9, 122 + j * 164, 152, 235, 235)
                circle.Fill.ForeColor.RGB = [rgb(5, 91, 166), rgb(218, 95, 31)][j]
                circle.Fill.Transparency = 0.35
        elif case == "master":
            if index == 1:
                label(deck.SlideMaster, "Learning Lab  /  Spring", 37, 456, 530, 48, 17)
            label(slide, "Master and foreground", 40, 185, 525, 98, 28)
        elif case == "list":
            box = label(slide, "Observe the sample\rChange one thing\rCompare the results", 52, 152, 570, 219, 23)
            box.TextFrame.TextRange.ParagraphFormat.Bullet.Visible = -1
        elif case == "shadow":
            shape = slide.Shapes.AddShape(5, 72, 142, 305, 152)
            shape.Shadow.Visible = -1
            shape.Shadow.OffsetX = 12
            shape.Shadow.OffsetY = 12
        else:
            raise ValueError(case)


def slide_cases(app, cases, image):
    for index, case in enumerate(SLIDE_CASES, 1):
        if case not in cases:
            continue
        deck = app.Presentations.Add(WithWindow=0)
        try:
            token = f"P{index:02}TEST"
            make_deck(deck, case, token, image)
            types = [("pptx", 24), ("ppt", 1)]
            if case == "multipage":
                types.extend([("ppsx", 28), ("pps", 7)])
            for extension, code in types:
                name = "slides-" + case + "." + extension
                path = OUTPUT / name
                deck.SaveCopyAs(str(path), code)
                pdf = OUTPUT / (name + ".pdf")
                deck.SaveCopyAs(str(pdf), 32)
                pages = references(OUTPUT, pdf, name)
                print(name, len(pages), flush=True)
                yield dict(name=name, token=token, pages=pages, feature=case)
        finally:
            deck.Saved = -1
            deck.Close()


def verify_word(app):
    path = OUTPUT / "rewritten.docx"
    doc = app.Documents.Open(str(path), ConfirmConversions=False, ReadOnly=True, AddToRecentFiles=False, Visible=False)
    try:
        if "Ink Canvas revised" not in doc.Content.Text:
            raise RuntimeError("Edited paragraph missing in Word")
        print("Word reopened rewritten.docx", flush=True)
    finally:
        doc.Close(0)


def verify_slides(app):
    path = OUTPUT / "assistant.pptx"
    deck = app.Presentations.Open(str(path), ReadOnly=-1, Untitled=0, WithWindow=0)
    try:
        if deck.Slides.Count != 2:
            raise RuntimeError("Wrong slide count in generated deck")
        for i in [1, 2]:
            text_content = [obj.TextFrame.TextRange.Text for obj in deck.Slides(i).Shapes if obj.HasTextFrame]
            if not any(f"Unit {i}" in s for s in text_content):
                raise RuntimeError("Missing heading in PowerPoint")
        print("PowerPoint reopened assistant.pptx", flush=True)
    finally:
        deck.Close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=["generate", "verify"])
    parser.add_argument("--only", choices=["word", "slides", "both"], default="both")
    parser.add_argument("--cases", nargs="+", choices=sorted(set(WORD_CASES + SLIDE_CASES)))
    args = parser.parse_args()
    if OUTPUT.resolve() != OUTPUT or not OUTPUT.is_relative_to(ROOT / "artifacts"):
        raise RuntimeError("Expected ordinary project artifacts directory")
    OUTPUT.mkdir(parents=True, exist_ok=True)
    manifest = OUTPUT / "manifest.json"
    result = []
    image = logo(OUTPUT) if args.action == "generate" else None
    if args.only != "slides":
        with word() as app:
            if args.action == "verify":
                verify_word(app)
            else:
                result.extend(word_cases(app, args.cases or WORD_CASES, image))
    if args.only != "word":
        with powerpoint() as app:
            if args.action == "verify":
                verify_slides(app)
            else:
                result.extend(slide_cases(app, args.cases or SLIDE_CASES, image))
    if args.action == "generate":
        if args.only != "both" or args.cases:
            names = {item["name"] for item in result}
            if manifest.exists():
                result.extend(item for item in json.loads(manifest.read_text(encoding="utf8")) if item["name"] not in names)
        result.sort(key=lambda entry: entry["name"])
        manifest.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf8")
        print(f"{len(result)} files in manifest", flush=True)


if __name__ == "__main__":
    main()
