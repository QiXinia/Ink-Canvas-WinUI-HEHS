"""Build a separate, inert MIT OCW teaching set. Never execute the source or fetch a link."""
from hashlib import sha256
from io import BytesIO
import json
from pathlib import Path, PurePosixPath
import re
import sys
from urllib.parse import urlsplit
from xml.dom import minidom
from zipfile import ZipFile, ZipInfo, ZIP_STORED

HERE = Path(__file__).resolve().parent
ARTIFACTS = HERE.parents[1] / "artifacts"
SOURCE = ARTIFACTS / "current-office-external"
TARGET = ARTIFACTS / "current-office-teaching"
REL = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
A = "http://schemas.openxmlformats.org/drawingml/2006/main"


class Exclude(Exception):
    pass


def verify(ok, reason):
    if not ok:
        raise Exclude(reason)


def local(folder, name):
    path = folder / name
    if not re.fullmatch(r"[\w-]+\.[a-z]+", name, re.ASCII) or path.resolve() != path:
        raise ValueError("Invalid local file")
    return path


def parse(data):
    flat = data.lower().replace(b"\0", b"")
    verify(b"<!doctype" not in flat and b"<!entity" not in flat, "unsupported-xml")
    return minidom.parseString(data)


def visible(dom):
    return [e.toxml() for ns in (W, A) for e in dom.getElementsByTagNameNS(ns, "t")]


def clean_xml(data, ids):
    dom = parse(data)
    before = visible(dom)
    for node in list(dom.getElementsByTagName("*")):
        if node.getAttributeNS(REL, "id") not in ids:
            continue
        tag = (node.namespaceURI, node.localName)
        if tag == (W, "hyperlink"):
            while node.firstChild:
                node.parentNode.insertBefore(node.firstChild, node)
        elif tag == (A, "hlinkClick"):
            verify(not node.childNodes and not node.hasAttribute("action"), "active-click")
        else:
            raise Exclude("other-link")
        node.parentNode.removeChild(node)
    result = dom.toxml(encoding="utf-8")
    after = parse(result)
    if visible(after) != before or any(node.getAttributeNS(REL, "id") in ids for node in after.getElementsByTagName("*")):
        raise ValueError("Text changed or link survived")
    return result


def derive(data):
    with ZipFile(BytesIO(data)) as source:
        entries = source.infolist()
        verify(len(entries) <= 2000 and sum(e.file_size for e in entries) <= 24_000_000, "zip-limit")
        verify(len(set(e.filename.lower() for e in entries)) == len(entries), "duplicate-path")
        for entry in entries:
            path = entry.filename.lower()
            verify(not (entry.flag_bits & 1) and not path.startswith("/") and ".." not in path and "\\" not in path, "zip-structure")
            verify(not re.search(r"activex|/embeddings/|oleobject|vbaproject|macros?|/audio|/video|\.(?:wav|mp[34]|mov|wma|aac|ogg|webm|avi|exe|js|vbs)$", path), "embedded-or-media")
        parts = {e.filename: source.read(e) for e in entries}

    removed = 0
    for path, original in parts.items():
        if not path.endswith(".rels"):
            continue
        rels = parse(original)
        ids = set()
        for node in list(rels.getElementsByTagNameNS("*", "Relationship")):
            if node.getAttribute("TargetMode") != "External":
                continue
            verify(node.getAttribute("Type") == REL + "/hyperlink", "other-relationship")
            uri = urlsplit(node.getAttribute("Target"))
            verify(uri.scheme in {"http", "https"} and uri.hostname and not uri.username, "non-web-link")
            identity = node.getAttribute("Id")
            verify(identity and identity not in ids, "relationship-id")
            ids.add(identity)
            node.parentNode.removeChild(node)
        if ids:
            name = PurePosixPath(path)
            verify(name.parent.name == "_rels", "unexpected-rels")
            owner = str(name.parent.parent / name.stem)
            verify(owner in parts and owner.endswith(".xml"), "unknown-part")
            parts[owner] = clean_xml(parts[owner], ids)
            parts[path] = rels.toxml(encoding="utf-8")
            removed += len(ids)
    verify(removed > 0, "no-links")
    result = BytesIO()
    # Sorted entries, fixed timestamps and uncompressed storage avoid compressor-version drift.
    with ZipFile(result, "w", compression=ZIP_STORED) as output:
        for name, body in sorted(parts.items()):
            entry = ZipInfo(name)
            entry.create_system = 0
            entry.external_attr = 0x20
            output.writestr(entry, body)
    verify(result.tell() <= 2_000_000, "derived-size")
    return result.getvalue(), removed


def read(path):
    return json.loads(path.read_text(encoding="utf-8"))


def prepare():
    TARGET.mkdir(parents=True, exist_ok=True)
    plan = read(HERE / "candidates.json")
    decisions = {r["name"]: r for r in read(HERE / "files.json")["decisions"]}
    report, verified = [], []
    for doc in plan["documents"]:
        origin = plan["sources"][doc["source"]]
        name = doc["name"]
        record = decisions[name]
        if "course" not in origin or not name.endswith("x") or record["status"] != "active-or-linked":
            continue
        path = local(SOURCE, name)
        if path.stat().st_size != doc["size"] or doc["size"] > 2_000_000:
            raise ValueError("Source length changed")
        data = path.read_bytes()
        if sha256(data).hexdigest() != record["sha256"]:
            raise ValueError("Source content changed")
        row = {"source": doc["source"], "input": name, "inputHash": record["sha256"]}
        report.append(row)
        try:
            content, links = derive(data)
        except Exclude as e:
            row["status"] = str(e)
            continue
        dest = local(TARGET, "teaching-" + name)
        if not dest.exists():
            with dest.open("xb") as stream:
                stream.write(content)
        if dest.read_bytes() != content:
            raise ValueError("Derived file drift")
        row.update(name=dest.name, size=len(content), links=links, sha256=sha256(content).hexdigest(), status="screen")
        verified.append("\t".join([dest.name, row["sha256"], "screen"]))
    local(TARGET, "intake.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    local(TARGET, "verified.tsv").write_text("\n".join(verified) + "\n", encoding="utf-8")
    print("Course inputs", len(report), "derived for screening", len(verified))


def lock():
    rows = read(local(TARGET, "intake.json"))
    screened = iter(local(TARGET, "screening.tsv").read_text(encoding="utf-8").splitlines())
    for row in rows:
        if row["status"] != "screen":
            continue
        name, checksum, status = next(screened).split("\t")
        if name != row["name"] or checksum != row["sha256"]:
            raise ValueError("Mismatched reference or screening order")
        row["status"] = status
    if next(screened, None) is not None:
        raise ValueError("Unmatched screening records")
    path = HERE / "teaching.json"
    manifest = {"files": rows}
    if not path.exists():
        with path.open("x", encoding="utf-8", newline="\n") as fp:
            fp.write(json.dumps(manifest, indent=2) + "\n")
    if read(path) != manifest:
        raise ValueError("Teaching catalog drift")
    print("Frozen", sum(r["status"] == "selected" for r in rows), "of", len(rows))


if __name__ == "__main__":
    lock() if "--lock" in sys.argv else prepare()
