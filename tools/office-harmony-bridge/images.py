"""Read only digest-pinned test cases. Decode in-memory ImageKit and PDFKit data."""
import base64
import hashlib
import io
import json
from pathlib import Path
import runpy
import sys
import zlib

import PIL
from PIL import Image
import pymupdf as pdf

TOOLS = Path(__file__).resolve().parents[1]
verify_page = runpy.run_path(str(TOOLS / "office-bridge/pdf_page.py"))["verify_page"]


def ensure(condition):
    if not condition:
        raise ValueError("Invalid test data")


def encoded(data):
    return base64.b64encode(data).decode("ascii")


def sample(image, edge):
    ensure(0 < image.width <= 8192 and 0 < image.height <= 8192)
    pixels = image.convert("RGBA").resize((edge, edge), Image.Resampling.BILINEAR).tobytes()
    return dict(width=image.width, height=image.height, rgba=encoded(zlib.compress(pixels, 1)))


def printed_page(page, edge):
    bare, marked, jpeg = verify_page(page)
    annotated = Image.frombytes("RGB", (page.rect.irect.width, page.rect.irect.height), marked)
    return dict(**sample(annotated, edge), box=list(page.rect), jpegSha256=jpeg,
                background=hashlib.sha256(bare).hexdigest())


def clean_page(page):
    ensure(not list(page.annots()))
    pixels = page.get_pixmap(colorspace=pdf.csRGB, alpha=False).samples
    return dict(box=list(page.rect), background=hashlib.sha256(pixels).hexdigest())


def decode(request):
    edge = request["edge"]
    ensure(edge == 288)
    data = base64.b64decode(request["data"], validate=True)
    ensure(0 < len(data) <= 48 * 1024 * 1024)
    if request["kind"] == "image":
        with Image.open(io.BytesIO(data), formats=("JPEG", "PNG")) as image:
            return sample(image, edge)
    ensure(request["kind"] in ("pdf", "clean"))
    with pdf.open(stream=data, filetype="pdf") as document:
        ensure(0 < document.page_count <= 4 and not document.is_repaired)
        if request["kind"] == "clean":
            return [clean_page(page) for page in document]
        return [printed_page(page, edge) for page in document]


def emit(value):
    print(json.dumps(value, separators=(",", ":")), flush=True)


def main():
    ensure(len(sys.argv) == 2 and sys.argv[1] in ("smoke", "full"))
    cases = runpy.run_path(str(TOOLS / "android-office-cases.py"))
    rows, files = cases["synthetic"](sys.argv[1])
    emit(dict(rows=rows, digest=cases["digest"](files), pillow=PIL.__version__, pymupdf=pdf.__version__,
              files={name: encoded(data) for name, data in files.items() if name != "manifest.json"}))
    for line in sys.stdin.buffer:
        try:
            emit(decode(json.loads(line)))
        except Exception:
            # The client logs a stage only, never the source bytes or text.
            emit({"failed": True})


if __name__ == "__main__":
    main()
