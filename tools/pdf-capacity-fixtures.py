"""Generate synthetic capacity and permission fixtures, or verify an annotated copy.

Requires PyMuPDF. By default all generated test PDFs live in artifacts/current-pdf-capacity.
The passwords below are only for these synthetic fixtures.
"""

import argparse
import json
from pathlib import Path

import pymupdf


DIRECTORY = Path(__file__).resolve().parents[1] / "artifacts" / "current-pdf-capacity"
CAPACITY_BYTES = 200 * 1024 * 1024
CAPACITY_PAGES = 2000
USER_PASSWORD = "InkCanvas-PDF-fixture-user"
OWNER_PASSWORD = "InkCanvas-PDF-fixture-owner"
BASE_PERMISSIONS = pymupdf.PDF_PERM_PRINT | pymupdf.PDF_PERM_ACCESSIBILITY


def require(condition, message):
    if not condition:
        raise ValueError(message)


def text_stream(label):
    # Only fixed, synthetic ASCII labels are interpolated into these PDF operators.
    content = f"BT /F1 24 Tf 50 700 Td ({label}) Tj ET".encode("ascii")
    return f"<< /Length {len(content)} >>\nstream\n".encode("ascii") + content + b"\nendstream"


def large_pdf_parts(payload_size):
    objects = [
        b"<< /Type /Catalog /Pages 2 0 R /Names << /EmbeddedFiles << /Names [(payload.bin) 8 0 R] >> >> >>",
        b"<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 /MediaBox [0 0 612 792] "
        b"/Resources << /Font << /F1 5 0 R >> >> >>",
        b"<< /Type /Page /Parent 2 0 R /Contents 6 0 R >>",
        b"<< /Type /Page /Parent 2 0 R /Contents 9 0 R >>",
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        text_stream("Ink Canvas 200 MiB - page 1"),
        None,
        b"<< /Type /Filespec /F (payload.bin) /EF << /F 7 0 R >> >>",
        text_stream("Ink Canvas 200 MiB - page 2"),
    ]
    parts = [b"%PDF-1.7\n%\xE2\xE3\xCF\xD3\n"]
    position = len(parts[0])
    offsets = ["0000000000 65535 f \n"]
    for number, body in enumerate(objects, 1):
        offsets.append(f"{position:010d} 00000 n \n")
        prefix = f"{number} 0 obj\n".encode("ascii")
        if body is None:
            embedded = prefix + f"<< /Type /EmbeddedFile /Length {payload_size} >>\nstream\n".encode("ascii")
            closing = b"\nendstream\nendobj\n"
            parts.extend((embedded, payload_size, closing))
            position += len(embedded) + payload_size + len(closing)
        else:
            entry = prefix + body + b"\nendobj\n"
            parts.append(entry)
            position += len(entry)
    tail = (f"xref\n0 {len(offsets)}\n" + "".join(offsets) +
            f"trailer\n<< /Root 1 0 R /Size {len(offsets)} >>\nstartxref\n{position}\n%%EOF\n").encode("ascii")
    return [*parts, tail], position + len(tail)


def write_large_pdf(path):
    # A valid embedded binary stream takes most of the file. Opening and rendering the
    # first and last pages does not need to decode the attachment. The last page sits
    # after the stream so a reader must follow a cross-reference near the file boundary.
    payload_size = CAPACITY_BYTES - 4096
    parts, size = large_pdf_parts(payload_size)
    while size != CAPACITY_BYTES:
        payload_size += CAPACITY_BYTES - size
        parts, size = large_pdf_parts(payload_size)
    with path.open("wb") as file:
        for part in parts:
            if isinstance(part, int):
                file.seek(part, 1)
            else:
                file.write(part)


def write_pages(path, count, label, permissions=None):
    with pymupdf.open() as document:
        for index in range(count):
            page = document.new_page()
            page.insert_text((50, 85), f"{label} - page {index + 1}", fontsize=21)
        if permissions is None:
            document.save(path, deflate=True)
        else:
            document.save(
                path,
                encryption=pymupdf.PDF_ENCRYPT_AES_256,
                owner_pw=OWNER_PASSWORD,
                user_pw=USER_PASSWORD,
                permissions=permissions,
            )


def verify_pages(path, page_count, label):
    with pymupdf.open(path) as document:
        require(document.page_count == page_count, f"Wrong page count in {path.name}")
        for index in (0, page_count - 1):
            page = document[index]
            require(f"{label} - page {index + 1}" in page.get_text(), f"Wrong page text in {path.name}")
            pixels = page.get_pixmap(matrix=pymupdf.Matrix(.25, .25), alpha=False).samples
            require(min(pixels) < 100, f"Page {index + 1} rendered blank in {path.name}")


def encrypted_report(path):
    with pymupdf.open(path) as document:
        require(document.needs_pass and document.is_encrypted, f"{path.name} no longer requires a password")
        require(document.authenticate(USER_PASSWORD) == 2, f"User password changed in {path.name}")
        pages = []
        for page in document:
            ink = sum(annotation.type[1] == "Ink" and bool(annotation.vertices)
                      for annotation in (page.annots() or ()))
            visible = False
            if ink:
                scale = pymupdf.Matrix(.5, .5)
                visible = (page.get_pixmap(matrix=scale, annots=True).samples !=
                           page.get_pixmap(matrix=scale, annots=False).samples)
            pages.append({"text": page.get_text(), "ink": ink, "visibleInk": visible})
        result = {
            "encryption": document.metadata["encryption"],
            "permissions": document.permissions,
            "copy": bool(document.permissions & pymupdf.PDF_PERM_COPY),
            "annotate": bool(document.permissions & pymupdf.PDF_PERM_ANNOTATE),
            "pages": pages,
        }
    with pymupdf.open(path) as document:
        require(document.authenticate(OWNER_PASSWORD) == 4, f"Owner password changed in {path.name}")
    require(result["encryption"], f"Missing encryption metadata in {path.name}")
    return result


def verify_encrypted(original, annotated):
    before = encrypted_report(original)
    after = encrypted_report(annotated)
    require(before["annotate"], "The input fixture does not allow annotation")
    require(after["encryption"] == before["encryption"], "The original encryption method changed")
    require(after["permissions"] == before["permissions"], "The original permission flags changed")
    require([page["text"] for page in after["pages"]] == [page["text"] for page in before["pages"]],
            "Page text or count changed")
    require(len(before["pages"]) == 2 and not any(page["ink"] for page in before["pages"]),
            "Expected a two-page fixture with no original ink")
    require(after["pages"][0]["ink"] > 0 and after["pages"][0]["visibleInk"] and
            after["pages"][1]["ink"] == 0, "Expected visible and editable Ink only on page one")
    return after


def verify_incremental(original, annotated):
    prefix_bytes = original.stat().st_size
    revision_bytes = annotated.stat().st_size - prefix_bytes
    require(0 < revision_bytes < 32768, "Expected a small appended ink revision")
    with original.open("rb") as source, annotated.open("rb") as copy:
        for block in iter(lambda: source.read(1024 * 1024), b""):
            require(copy.read(len(block)) == block, "Original PDF bytes changed")
    with pymupdf.open(original) as before, pymupdf.open(annotated) as after:
        require(before.page_count == after.page_count, "Page count changed")
        for index in (0, before.page_count - 1):
            require(before[index].get_text() == after[index].get_text(), "Page text changed")
        last = after[-1]
        ink = list(last.annots(types=(pymupdf.PDF_ANNOT_INK,)))
        require(len(ink) == 1, "Expected one editable Ink annotation on the last page")
        require(ink[0].get_pixmap().width > 0, "Missing saved ink appearance")
        return {"prefixBytes": prefix_bytes, "revisionBytes": revision_bytes, "pages": after.page_count}


def generate():
    DIRECTORY.mkdir(parents=True, exist_ok=True)
    large, long = DIRECTORY / "size-200-mib.pdf", DIRECTORY / "pages-2000.pdf"
    write_large_pdf(large)
    require(large.stat().st_size == CAPACITY_BYTES, "The byte-boundary fixture size is incorrect")
    verify_pages(large, 2, "Ink Canvas 200 MiB")
    write_pages(long, CAPACITY_PAGES, "Ink Canvas 2000 pages")
    verify_pages(long, CAPACITY_PAGES, "Ink Canvas 2000 pages")
    files = {large.name: {"bytes": CAPACITY_BYTES, "pages": 2},
             long.name: {"bytes": long.stat().st_size, "pages": CAPACITY_PAGES}}
    for name, label, annotate in (
        ("encrypted-annotate.pdf", "Ink Canvas encrypted annotation allowed", True),
        ("encrypted-read-only.pdf", "Ink Canvas encrypted annotation denied", False),
    ):
        path = DIRECTORY / name
        permissions = BASE_PERMISSIONS | (pymupdf.PDF_PERM_ANNOTATE if annotate else 0)
        write_pages(path, 2, label, permissions)
        report = encrypted_report(path)
        require(report["annotate"] == annotate and not report["copy"], f"Incorrect permissions in {name}")
        files[name] = report
    manifest = {
        "syntheticUserPassword": USER_PASSWORD,
        "syntheticOwnerPassword": OWNER_PASSWORD,
        "files": files,
    }
    print(json.dumps(manifest, indent=2))
    (DIRECTORY / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("generate", help="Generate and independently validate the fixtures")
    verify = commands.add_parser("verify-encrypted", help="Verify a saved copy made from encrypted-annotate.pdf")
    verify.add_argument("original", type=Path)
    verify.add_argument("annotated", type=Path)
    incremental = commands.add_parser("verify-incremental", help="Verify a plain capacity fixture with editable Ink on its last page")
    incremental.add_argument("original", type=Path)
    incremental.add_argument("annotated", type=Path)
    options = parser.parse_args()
    if options.command == "generate":
        generate()
    elif options.command == "verify-encrypted":
        print(json.dumps(verify_encrypted(options.original, options.annotated), indent=2))
    else:
        print(json.dumps(verify_incremental(options.original, options.annotated), indent=2))
