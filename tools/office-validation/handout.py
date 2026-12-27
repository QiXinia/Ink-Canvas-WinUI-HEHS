"""Map ruled four/six-up print sheets to individual slides, without editing the source PDF."""
from types import SimpleNamespace

import pymupdf
import pypdfium2 as pdfium

from reference import Skip


def native_box(page, box):
    """PDFium crops a display-oriented page but reads text in unrotated PDF user coordinates."""
    x0, y0, x1, y1 = page.get_bbox()
    w, h = page.get_size()
    rotation = page.get_rotation()
    a, b, c, d = box
    if not (0 <= a < c <= w and 0 <= b < d <= h):
        raise Skip("sheet-bounds")
    expected = (y1-y0, x1-x0) if rotation in (90, 270) else (x1-x0, y1-y0)
    if abs(w-expected[0]) > .01 or abs(h-expected[1]) > .01:
        raise Skip("sheet-units")
    if rotation == 0:
        return x0+a, y0+b, x0+c, y0+d
    if rotation == 90:
        return x1-d, y0+a, x1-b, y0+c
    if rotation == 180:
        return x1-c, y1-d, x1-a, y1-b
    if rotation == 270:
        return x0+b, y1-c, x0+d, y1-a
    raise Skip("sheet-orientation")


class PdfDocument(pdfium.PdfDocument):
    """A small adapter for reference.reference. Only bounded text requests need translation."""
    def __getitem__(self, index):
        page = super().__getitem__(index)

        def open_text():
            text = page.get_textpage()

            def read_box(*box):
                return text.get_text_bounded(*native_box(page, box)) if box else text.get_text_bounded()

            return SimpleNamespace(get_text_bounded=read_box, count_chars=text.count_chars, close=text.close)

        return SimpleNamespace(get_textpage=open_text, get_size=page.get_size, render=page.render, close=page.close)


def distance(left, right):
    return max(abs(a-b) for a, b in zip(left, right, strict=True))


def grid(doc, count, rows):
    slots = rows * 2
    if len(doc) != (count + slots - 1) // slots:
        raise Skip("edition-count")
    geometry = {}
    result = []
    rotations = set()
    for index, page in enumerate(doc):
        rotations.add(page.rotation)
        frame = page.rect
        if len(rotations) != 1 or not 72 <= min(frame.width, frame.height) <= max(frame.width, frame.height) <= 2000:
            raise Skip("sheet-orientation")
        boxes = {}
        for drawing in page.get_drawings():
            rect = drawing["rect"] * page.rotation_matrix
            if (not frame.contains(rect) or not .32 < rect.width / frame.width < .48
                    or rect.height <= 100 or abs(rect.width / rect.height - 4 / 3) >= .01):
                continue
            x = (rect.x0 + rect.x1) / (2 * frame.width)
            y = (rect.y0 + rect.y1) / (2 * frame.height)
            column, row = int(2*x), int(rows*y)
            if abs(x - (column+.5)/2) > .10 or abs(y - (row+.5)/rows) > .08:
                raise Skip("sheet-off-grid")
            position = 2*row + column
            # PowerPoint often writes both the outer border and a slightly inset rectangle.
            if position in boxes:
                if distance(rect, boxes[position]) > 3:
                    raise Skip("sheet-ambiguous-frame")
                if rect.get_area() <= boxes[position].get_area():
                    continue
            boxes[position] = rect
        if sorted(boxes) != list(range(min(slots, count - index*slots))):
            raise Skip("sheet-count")
        for position, rect in sorted(boxes.items()):
            if any(rect.intersects(other) for other_pos, other in boxes.items() if other_pos != position):
                raise Skip("overlapping-frames")
            if position in geometry and distance(geometry[position], rect) > 2:
                raise Skip("sheet-inconsistent-frame")
            geometry.setdefault(position, rect)
            # The same visible frame is used for the PNG crop and the inverse-mapped text bounds.
            result.append((index + 1, (rect.x0, frame.height - rect.y1, rect.x1, frame.height - rect.y0)))
    if len(result) != count:
        raise Skip("sheet-count")
    return result


def handout(data, count):
    """Only accept a unique, complete, row-major grid. Never search for a best text/image score."""
    with pymupdf.open(stream=data, filetype="pdf") as doc:
        matches = []
        errors = []
        for rows in (2, 3):
            try:
                matches.append(grid(doc, count, rows))
            except Skip as exc:
                errors.append(str(exc))
        if not matches:
            raise Skip(next((s for s in errors if s != "edition-count"), "edition-count"))
        if len(matches) != 1:
            raise Skip("sheet-ambiguous-grid")
        return matches[0]
