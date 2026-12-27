"""Independently verify publisher pairs and rasterize the PDF references. Never invoke Office."""
import argparse
import base64
import hashlib
import io
import json
import re
import unicodedata
from collections import Counter
from contextlib import closing

import pypdfium2 as pdfium
import pymupdf

from screen import HERE, local, screen

LIMITS = re.compile(
    r"/(?:AA|JS|JavaScript|Launch|RichMedia|EmbeddedFiles?|XFA|GoToR|GoToE|AcroForm|Movie|Sound|Encrypt|"
    r"Filespec|SubmitForm|ImportData|Rendition|Action3D|3D|Screen)\b"
)
LOCK = HERE / "files.json"


class Skip(Exception):
    """An intake decision made before any browser runs."""


def sha(data):
    return hashlib.sha256(data).hexdigest()


def checked_bytes(name, expected, limit):
    path = local(name)
    if path.stat().st_size != expected["size"] or path.stat().st_size > limit:
        raise ValueError(f"Unexpected size for {name}")
    data = path.read_bytes()
    if sha(data) != expected["sha256"]:
        raise ValueError(f"Input changed for {name}")
    return data


def static_pdf(data):
    """Reject active objects, remote links, forms, damaged containers and excessive dimensions."""
    with pymupdf.open(stream=data, filetype="pdf") as doc:
        if doc.needs_pass or doc.is_repaired or not 1 <= len(doc) <= 40 or doc.xref_length() > 12000:
            raise Skip("pdf-structure")
        root = doc.pdf_catalog()
        for i in range(1, doc.xref_length()):
            try:
                item = doc.xref_object(i)
            except RuntimeError as exc:
                # Free xref entries are legal. Other parser failures must abort the check.
                if "cannot find object in xref" in str(exc):
                    continue
                raise
            if LIMITS.search(item):
                raise Skip("pdf-active")
            if re.search(r"/URI\b", item):
                # Some Japanese books declare an empty URL base but do not contain hyperlinks.
                if i != root or doc.xref_get_key(root, "URI/Base") != ("string", ""):
                    raise Skip("pdf-link")
            if "/OpenAction" in item:
                if i != root or doc.xref_get_key(root, "OpenAction/S") != ("name", "/GoTo"):
                    raise Skip("pdf-action")
        if any(page.get_links() for page in doc):
            raise Skip("pdf-link")
        return len(doc)


def characters(text):
    return Counter(c for c in unicodedata.normalize("NFKC", text).lower() if c.isalnum())


def overlap(left, right):
    a, b = characters(left), characters(right)
    return (a & b).total() / max(a.total(), b.total(), 1)


def handout(data, count):
    """Find the horizontal four-up print frames in the publisher's PDF, in reading order."""
    boxes = []
    with pymupdf.open(stream=data, filetype="pdf") as doc:
        if len(doc) != (count + 3) // 4:
            raise Skip("edition-count")
        for index, sheet in enumerate(doc):
            if sheet.rotation != 0:
                raise Skip("sheet-orientation")
            slots = {}
            for drawing in sheet.get_drawings():
                box = drawing["rect"]
                if (not sheet.rect.contains(box) or not .32 < box.width / sheet.rect.width < .48
                        or box.height < 100 or abs(box.width / box.height - 4 / 3) > .01):
                    continue
                pos = 2 * (box.y0 + box.y1 > sheet.rect.height) + (box.x0 + box.x1 > sheet.rect.width)
                if pos not in slots or slots[pos].get_area() < box.get_area():
                    slots[pos] = box
            if sorted(slots) != list(range(min(4, count - index * 4))):
                raise Skip("sheet-count")
            for i, box in sorted(slots.items()):
                if any(box.intersects(other) for j, other in slots.items() if j != i):
                    raise Skip("overlapping-frames")
                # Convert top-left coordinates to PDFium's bottom-left convention.
                boxes.append((index + 1, (box.x0, sheet.rect.height - box.y1,
                                         box.x1, sheet.rect.height - box.y0)))
    return boxes


def reference(row, poi):
    name = row["name"]
    data = checked_bytes(name + ".pdf", row["pdf"], 5_000_000)
    total = static_pdf(data)
    pages = row["pages"] or list(range(1, total + 1))
    if not pages or pages != sorted(set(pages)) or not 1 <= pages[0] <= pages[-1] <= total:
        raise ValueError("Invalid reference page range")
    slides = name.endswith((".ppt", ".pptx"))
    regions = [(number, None) for number in pages]
    if slides and len(pages) != len(poi):
        regions = handout(data, len(poi))
        row["sheets"] = total
    texts = []
    with closing(pdfium.PdfDocument(data)) as pdf:
        if len(pdf) != total:
            raise Skip("pdf-disagreement")
        for number, box in regions:
            with closing(pdf[number - 1]) as page, closing(page.get_textpage()) as text:
                w, h = page.get_size()
                if not (72 <= w <= 2000 and 72 <= h <= 2000) or text.count_chars() > 32000:
                    raise Skip("pdf-page-limit")
                texts.append(text.get_text_bounded(*(box or ())))
        printed, source = "\n".join(texts), "\n".join(poi)
        row["count"] = len(texts)
        row["chars"] = characters(printed).total()
        if row["chars"] < 12 or len(printed) > 200_000:
            raise Skip("pdf-text")
        # Edition alignment uses only independent PDFium and POI, never the mobile renderer.
        # Require high character overlap in both directions despite layout and reading-order differences.
        score = overlap(printed, source)
        row["overlap"] = round(score, 5)
        if score < .80:
            raise Skip("edition-text")
        if slides:
            scores = [overlap(x, y) for x, y in zip(texts, poi, strict=True)
                      if max(characters(x).total(), characters(y).total()) >= 12]
            row["slideMin"] = round(min(scores, default=0), 5)
            if not scores or min(scores) < .70:
                raise Skip("edition-slide")
        token = next((m for m in re.findall(r"[^\W_]{2,8}", printed)
                      if m in source and not m.isdigit()), None)
        if not token:
            raise Skip("edition-marker")
        result = {"name": name, "token": token, "pages": []}
        for i, (number, box) in enumerate(regions):
            with closing(pdf[number - 1]) as page:
                w, h = page.get_size()
                x0, y0, x1, y1 = box or (0, 0, w, h)
                crop = (x0, y0, w - x1, h - y1)
                w, h = x1 - x0, y1 - y0
                with closing(page.render(scale=520 / max(w, h), crop=crop, may_draw_forms=False)) as raster:
                    image = io.BytesIO()
                    raster.to_pil().save(image, format="PNG")
                filename = f"{name}-{i}.png"
                local(filename).write_bytes(image.getvalue())
                result["pages"].append({"image": filename, "aspect": w / h, "text": texts[i],
                                        "sheet": number, "box": box,
                                        "sha256": sha(image.getvalue())})
        row["text"] = sha(printed.encode())
        row["poi"] = sha(source.encode())
        # Only the fingerprints belong in source control, including the visual-reference bitmaps.
        row["reference"] = sha("\n".join([token, *[
            f"{page['aspect']:.6f}:{page['sha256']}:{sha(page['text'].encode())}" for page in result["pages"]
        ]]).encode())
        return result


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--survey", action="store_true", help="Audit all candidates before browser testing")
    parser.add_argument("--pin", action="store_true", help="Create (never replace) the reviewed lock")
    args = parser.parse_args()
    if args.pin and (LOCK.exists() or not args.survey):
        raise ValueError("Only an unpinned full survey can be frozen")
    intake = json.loads(local("intake.json").read_text(encoding="utf-8"))
    names = [row["name"] for row in intake["intake"] if row["status"] == "screen"]
    for row in intake["intake"]:
        if row["status"] == "screen":
            checked_bytes(row["name"], row["office"], 2_000_000)
    screen()
    decisions = [line.split("\t") for line in local("screening.tsv").read_text(encoding="utf-8").splitlines()]
    if [d[0] for d in decisions] != names or len(names) != len(set(names)):
        raise ValueError("Unexpected decisions")
    admitted = {name: (digest, status) for name, digest, status in decisions}
    references = {}
    for line in local("reference.tsv").read_text(encoding="utf-8").splitlines():
        name, digest, *columns = line.split("\t")
        if admitted[name] != (digest, "selected") or name in references:
            raise ValueError("Unexpected POI output")
        references[name] = [base64.b64decode(col, validate=True).decode() for col in columns]
    for line in local("masters.tsv").read_text(encoding="utf-8").splitlines():
        name, *columns = line.split("\t")
        labels = [base64.b64decode(col, validate=True).decode() for col in columns]
        references[name] = [body + "\n" + label for body, label in zip(references[name], labels, strict=True)]
    manifest = []
    for row in intake["intake"]:
        if row["status"] != "screen":
            continue
        name = row["name"]
        digest, row["status"] = admitted[name]
        if digest != row["office"]["sha256"]:
            raise ValueError("Unexpected source digest")
        if row["status"] == "selected":
            try:
                manifest.append(reference(row, references[name]))
            except Skip as skip:
                row["status"] = str(skip)
        print(name, row["status"], row.get("count"), row.get("overlap"), row.get("slideMin"))
    summary = {"source": intake["source"], "files": intake["intake"]}
    encoded = json.dumps(summary, ensure_ascii=True, indent=2) + "\n"
    local("survey.json").write_text(encoded, encoding="utf-8")
    if not manifest:
        raise ValueError("No qualifying reference documents")
    if args.pin:
        with LOCK.open("x", encoding="utf-8", newline="\n") as locked:
            locked.write(encoded)
    if not args.survey or LOCK.exists():
        locked = json.loads(LOCK.read_text(encoding="utf-8"))
        if not args.survey:
            locked["files"] = [r for r in locked["files"] if r["status"] == "selected"]
        if summary != locked:
            raise ValueError("Selection drift. Check source or reference versions")
    local("manifest.json").write_text(json.dumps(manifest, ensure_ascii=False), encoding="utf-8")
    print(len(manifest), "pairs,", sum(len(f["pages"]) for f in manifest), "pages")


if __name__ == "__main__":
    main()
