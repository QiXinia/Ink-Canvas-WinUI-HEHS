"""Offline reference generation shared by the native Office corpus and independent authors."""
from contextlib import closing, contextmanager
import gc
from pathlib import Path
import struct
import zlib

import pypdfium2 as pdfium
from win32com.client import DispatchEx

ROOT = Path(__file__).resolve().parent.parent

def logo(output):
    # Synthetic raster with three distinct bands to exercise image relationships in both formats.
    def chunk(kind, content):
        payload = kind + content
        return struct.pack(">I", len(content)) + payload + struct.pack(">I", zlib.crc32(payload))

    path = output / "bands.png"
    pixels = b"".join(b"\x00" + (b"\x0F\x76\x86" * 46 + b"\xEA\x9B\x40" * 50 + b"\x3B\x59\x98" * 32)
                      for _ in range(72))
    path.write_bytes(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">2I5B", 128, 72, 8, 2, 0, 0, 0))
                     + chunk(b"IDAT", zlib.compress(pixels)) + chunk(b"IEND", b""))
    return str(path)


def references(output, pdf, name):
    pages = []
    with closing(pdfium.PdfDocument(str(pdf))) as reference:
        for index in range(len(reference)):
            page = reference[index]
            w, h = page.get_size()
            bitmap = page.render(scale=520 / max(w, h))
            filename = f"{name}-{index}.png"
            bitmap.to_pil().save(output / filename)
            bitmap.close()
            with closing(page.get_textpage()) as text_page:
                content = text_page.get_text_bounded()
            pages.append(dict(image=filename, aspect=w / h, text=content))
            page.close()
    return pages


@contextmanager
def word():
    app = DispatchEx("Word.Application")
    if app.Documents.Count != 0:
        raise RuntimeError("Word has open documents")
    try:
        app.Visible = False
        app.DisplayAlerts = 0
        app.AutomationSecurity = 3
        yield app
    finally:
        if app.Documents.Count == 0:
            app.Quit(SaveChanges=0)
        del app
        gc.collect()


@contextmanager
def powerpoint():
    app = DispatchEx("PowerPoint.Application")
    if app.Presentations.Count or app.SlideShowWindows.Count or app.Windows.Count:
        raise RuntimeError("PowerPoint is already in use")
    # PowerPoint may reuse an existing automation server. Only close our own hidden presentations.
    try:
        yield app
    finally:
        del app
        gc.collect()
