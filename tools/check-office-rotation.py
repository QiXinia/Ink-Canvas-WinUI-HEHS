"""Render the ArkTS rotation fixture with an independent PDF engine.
Set INK_OFFICE_EVIDENCE=1 when running parity/office-pdf.test.mjs before this script.
For --organized also run parity/pdf-page-plan.test.mjs with the same flag.
"""
import argparse
from pathlib import Path

import pymupdf

PDF = Path(__file__).resolve().parents[1] / "artifacts" / "current-office-pdf" / "rotations.pdf"
QUADS = ((0, 90, 190), (20, 175, 120), (250, 165, 70), (225, 238, 55))


def check_color(raster, x, y, expected):
    actual = raster.pixel(round(x * raster.width), round(y * raster.height))
    if max(abs(a - b) for a, b in zip(actual, expected)) > 5:
        raise ValueError(f"At ({x:.2f}, {y:.2f}) expected RGB {expected}, found {actual}")


def check_organized():
    # Compare independent masks in MuPDF. On rotated pages the red line should
    # cross from the new blank margin onto the unchanged blue rectangle.
    import numpy as np

    with pymupdf.open(PDF.parent.parent / "current-harmony-organized.pdf") as document:
        if document.page_count != 6 or document.is_repaired:
            raise ValueError("Invalid organized file")
        for index, src in enumerate((2, 0, 3, 1, 4, 5)):
            page = document[index]
            if page.get_text().strip() != f"Input {src + 1}":
                raise ValueError("Page text or order changed")
            def pixels(annots):
                image = page.get_pixmap(annots=annots)
                return np.frombuffer(image.samples, dtype=np.uint8).reshape(image.height, image.width, 3)
            view, base = pixels(True), pixels(False)
            if src == 5:
                if not np.array_equal(view, base):
                    raise ValueError("Unmarked page changed")
                continue
            # Turn the bitmap back to its source orientation. MuPDF has already
            # applied both the page's rotation and its physical UserUnit.
            view, base = [np.rot90(image, src % 4).astype(np.int16) for image in (view, base)]
            scale, extra = (2, 71) if src == 2 else (1, 37) if src < 4 else (1, 0)
            width, height = (260, 390) if src == 4 else (300 * scale, 450 * scale)
            if view.shape[:2] != (height, width + extra):
                raise ValueError(f"Unexpected page limits on {index + 1}")
            red = (np.abs(view - [225, 20, 30]) < 7).all(axis=2)
            blue = (np.abs(base - [0, 102, 204]) < 7).all(axis=2)
            y, x = np.mgrid[:height, :width + extra]
            expected_blue = ((x >= extra) & (x < extra + (160 if src == 4 else 180 * scale)) &
                             (y >= (45 if src == 4 else 75 * scale)) & (y < (105 if src == 4 else 135 * scale)))
            if not np.array_equal(blue, expected_blue):
                raise ValueError(f"Background shifted on {index + 1}")
            segment = (x > extra - .1 * width) & (x < extra + .5 * width)
            offset = np.abs(y + .5 - width * .35)
            if not red[segment & (offset < width * .009)].all():
                raise ValueError(f"Ink clipped on {index + 1}")
            if red[offset > width * .014].any() or not red[blue].any() or (extra and not red[:, :extra].any()):
                raise ValueError(f"Incorrect margin or ink location on {index + 1}")
    print("PASS organized PDF original text, all rotations, visible margin ink, CropBox and UserUnit")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--organized", action="store_true")
    args = parser.parse_args()
    with pymupdf.open(PDF) as document:
        if document.page_count != 5 or document.is_repaired:
            raise ValueError("Unexpected or damaged page tree")
        for i, page in enumerate(document):
            view = page.get_pixmap()
            base = page.get_pixmap(annots=False)
            if i == 4 and base.samples != view.samples:
                raise ValueError("Unexpected annotation on unmarked page")
            for (x, y), value in zip(((.1, .1), (.9, .1), (.1, .9), (.9, .9)), QUADS):
                for _ in range(i):
                    x, y = 1 - y, x
                check_color(view, x, y, value)
            for x in (.145, .20, .265):
                y = .30
                for _ in range(i):
                    x, y = 1 - y, x
                check_color(base, x, y, QUADS[0])
                check_color(view, x, y, (225, 20, 30) if i != 4 else QUADS[0])
    print("PASS ArkTS PDF rotations at 0/90/180/270 degrees, visible red ink and clean background")
    if args.organized:
        check_organized()


if __name__ == "__main__":
    main()
