"""Independently inspect the synthetic ICINK, PNG and PDF written by FormulaUiTest."""
import json
from pathlib import Path
from zipfile import ZipFile

import pymupdf
from PIL import Image, ImageChops


ROOT = Path(__file__).resolve().parents[1]
PAGE = ROOT / "artifacts" / "android-ui" / "formula-page"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def mask(image):
    return image.convert("L").point(lambda value: 255 if value < 185 else 0)


def main():
    cases = json.loads((ROOT / "shared/formula/cases.json").read_text(encoding="utf-8"))["cases"]
    expected = next(item["latex"] for item in cases if item["id"] == "quadratic")
    with ZipFile(PAGE.with_suffix(".icink")) as archive:
        require(archive.getinfo("board.json").file_size <= 1024 * 1024, "Oversized test fixture")
        board = json.loads(archive.read("board.json"))
    page, = board["Pages"]
    formula, = page["FormulaObjects"]
    require(formula["Source"] == "manual" and formula["FontSize"] == 68, "Formula metadata changed")
    require(formula["Latex"] == expected and not page["Strokes"], "Missing editable quadratic formula")

    with pymupdf.open(PAGE.with_suffix(".pdf")) as document:
        require(len(document) == 1 and not list(document[0].annots()), "Unexpected annotation on the formula page")
        require(max(document[0].rect) <= 1024, "Unexpected PDF dimensions")
        pixels = document[0].get_pixmap(annots=False)
        pdf = mask(Image.frombytes("RGB", (pixels.width, pixels.height), pixels.samples))
    with Image.open(PAGE.with_suffix(".png")) as image:
        require(max(image.size) <= 4096, "Unexpected PNG dimensions")
        png = mask(image.convert("RGB").resize(pdf.size, Image.Resampling.LANCZOS))
    a, b = pdf.getbbox(), png.getbbox()
    require(a and b and all(abs(x - y) <= 1 for x, y in zip(a, b)), "PNG and PDF ink bounds differ")
    overlap = ImageChops.multiply(pdf, png).histogram()[255] / max(pdf.histogram()[255], png.histogram()[255])
    require(overlap >= .87, "PNG and PDF formulas do not align")
    # A string of raw TeX can match in two bad renders. Require a real fraction bar with ink on both sides.
    x0, y0, x1, y1 = a
    bar = bytes([255]) * max(40, int(.6 * (x1 - x0)))
    rows = [pdf.crop((x0, y, x1, y + 1)).tobytes() for y in range(y0, y1)]
    require(any(bar in row and i >= 12 and len(rows) - i >= 12 for i, row in enumerate(rows)),
            "No full fraction bar between numerator and denominator")
    print(f"PASS Android formula ICINK, PNG and bare PDF. Mask overlap {overlap:.2%}, bounds {a}")


if __name__ == "__main__":
    main()
