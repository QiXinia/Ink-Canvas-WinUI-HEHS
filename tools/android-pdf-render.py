"""Compare Android's organized PDF with the source annotation appearance using PyMuPDF.
Run after tools/android-build.ps1 -Evidence, without starting any browser or device.
"""
from pathlib import Path

import pymupdf

ROOT = Path(__file__).resolve().parents[1] / "artifacts" / "android-ui"


def ink_pixels(page):
    """Isolate visible ink from the text and the rest of the unchanged source page."""
    full = page.get_pixmap(annots=True)
    clean = page.get_pixmap(annots=False)
    rgb, base = full.samples, clean.samples
    ink = set()
    for index in range(len(rgb)):
        if abs(rgb[index] - base[index]) > 32:
            y, x = divmod(index // full.n, full.width)
            ink.add((x, y))
    return full.width, full.height, ink


def main():
    with (pymupdf.open(ROOT / "android-reader-copy.pdf") as original,
          pymupdf.open(ROOT / "android-reader-organized.pdf") as organized):
        if (original.page_count != 2 or organized.page_count != 2 or
                original.is_repaired or organized.is_repaired):
            raise ValueError("Unexpected page count or damaged PDF")
        if organized.get_toc() != [[1, "Chapter 2", 1]]:
            raise ValueError("The bookmark no longer opens the page that moved to the front")
        for output in (0, 1):
            source = 1 - output
            w, h, ink = ink_pixels(original[source])
            width, height, actual = ink_pixels(organized[output])
            if (width, height) != (h, w):
                raise ValueError("Expected a quarter-turn")
            if f"Searchable source page {source + 1}" not in organized[output].get_text():
                raise ValueError("Text extraction or page order changed")
            expected = {(h - 1 - y, x) if output == 0 else (y, w - 1 - x) for x, y in ink}
            overlap = len(actual & expected) / max(1, len(actual | expected))
            if len(actual) < 900 or overlap < .90:
                raise ValueError(f"Page {output + 1} has {len(actual)} ink pixels with {overlap:.1%} overlap")
            print(f"PASS Android PDF page {source + 1} -> {output + 1}, {len(actual)} ink pixels, {overlap:.1%} overlap")


if __name__ == "__main__":
    main()
