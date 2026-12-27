"""Exercise reference extraction on original in-memory shapes. No Office files or browser involved."""
import sys
from contextlib import closing
from pathlib import Path

import pymupdf

HERE = Path(__file__).resolve().parent
sys.path[:0] = [str(HERE.parent / "office-paired"), str(HERE.parent / "office-blind")]
import offline
import handout
from reference import Skip


def fixture(rows, angle, defect=None):
    width, height = ((680, 510) if rows == 2 else (612, 792))
    w = width * (.4 if rows == 2 else .36)
    h = w * .75
    size = 2 * rows + 1
    with pymupdf.open() as doc:
        for index in range(size):
            slot = index % (2*rows)
            if slot == 0:
                a, b = (width, height) if angle in (0, 180) else (height, width)
                page = doc.new_page(width=a+84, height=b+162)
                page.set_cropbox(pymupdf.Rect(42, 81, a+42, b+81))
                page.set_rotation(angle)
            if index == 1 and defect == "missing":
                continue
            x = width * (.25 + .5 * (slot % 2))
            y = height * (.5 + slot // 2) / rows
            if index == size-1 and defect == "drift":
                x += 5
            if defect == "overlap" and slot == 1:
                x -= width * .09
            if defect == "overlap" and slot == 0:
                x += width * .09
            rect = pymupdf.Rect(x-w/2, y-h/2, x+w/2, y+h/2)
            color = (1, 0, 0) if index % 2 == 0 else (0, 0, 1)
            inverse = page.derotation_matrix
            page.set_rotation(0)
            page.draw_rect(rect * inverse, fill=color)
            center = pymupdf.Point(x, y) * inverse
            page.insert_text(center, "Card" + str(index), fontsize=10)
            page.set_rotation(angle)
        return doc.tobytes(), size


def verify(rows, angle):
    data, count = fixture(rows, angle)
    frames = handout.handout(data, count)
    assert len(frames) == count
    with closing(handout.PdfDocument(data)) as pdf:
        for index, (number, box) in enumerate(frames):
            assert number == 1 + index // (2*rows)
            with closing(pdf[number-1]) as page, closing(page.get_textpage()) as text:
                assert text.get_text_bounded(*box).strip() == "Card" + str(index)
                w, h = page.get_size()
                a, b, c, d = box
                with closing(page.render(scale=1, crop=(a, b, w-c, h-d), may_draw_forms=False)) as bitmap:
                    image = bitmap.to_pil()
                    assert abs(image.width / image.height - 4/3) < .02
                    expected = (255, 0, 0) if index % 2 == 0 else (0, 0, 255)
                    assert image.getpixel((8, 8)) == expected


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("These checks require Python assertions")
    sys.addaudithook(offline.deny_network)
    for rows in (2, 3):
        for angle in (0, 90, 180, 270):
            verify(rows, angle)
        for defect in ("missing", "drift", "overlap"):
            try:
                handout.handout(*fixture(rows, 90, defect))
            except Skip:
                continue
            raise AssertionError("Accepted " + defect)
    print("Verified 8 page layouts and rejected 6 invalid handouts")
