"""Prepare only reviewed project Office examples. No network, COM or arbitrary document path."""
from __future__ import annotations

import argparse
import hashlib
import io
import json
from pathlib import Path
import re
import struct
import zipfile
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[1]
SHARED = ROOT / "shared/courseware/fixtures"
BUILD = ROOT / "android/app/build"
# Each digest covers canonical manifest content, every document and every reference PNG, in order.
# Do not auto-update when a different, unreviewed set of files appears in artifacts.
SOURCES = {
    "current-office": (82, 112, "859dbfeb53c6c2bf193fd158be06f3d00268f315404e78ab5db58063de4cec10"),
    "current-office-holdout": (64, 82, "51a22a8ab9505669cfd5f18c7e3c7a4227d8a5ae5c0be5f7ffb94d07770b74b4"),
}
SMOKE = (8, 18, "f465def40afbaa297007035bf1c1a959c5fe6e6e31e22a1a2d1cf60a1e0cd7d2")
NAMES = [stem + "." + ext for stem, formats in (
    ("word-mixed", ("doc", "docx")), ("word-breaks", ("doc", "docx")),
    ("slides-mixed", ("ppt", "pptx")), ("slides-multipage", ("ppt", "pptx"))
) for ext in formats]
SIGNATURE = bytes.fromhex("d0cf11e0a1b11ae1")


def require(condition, problem):
    if not condition:
        raise ValueError(problem)


def canonical(rows):
    return json.dumps(rows, ensure_ascii=False, sort_keys=True, separators=(",", ":")).encode()


def digest(files):
    value = hashlib.sha256()
    for name, data in files.items():
        value.update(name.encode() + b"\0" + hashlib.sha256(data).digest())
    return value.hexdigest()


def read_fixture(folder, name):
    path = folder / name
    require(path.is_file() and path.resolve() == path and 0 < path.stat().st_size <= 4 * 1024 * 1024,
            f"Missing or unsafe project fixture {folder.name}/{name}")
    return path.read_bytes()


def inputs(folder, expected):
    rows = json.loads(read_fixture(folder, "manifest.json"))
    require(len(rows) == expected[0] and sum(len(r["pages"]) for r in rows) == expected[1],
            f"Unexpected number of {folder.name} documents or pages")
    files = {"manifest.json": canonical(rows)}
    for row in rows:
        name = row["name"]
        require(re.fullmatch(r"(?:word-[a-z]+\.docx?|slides-[a-z]+\.(?:ppt|pps)x?)", name)
                and name not in files and len(row["pages"]) in range(1, 9), "Unexpected sample name or page count")
        files[name] = read_fixture(folder, name)
        for i, page in enumerate(row["pages"]):
            png = f"{name}-{i}.png"
            require(page["image"] == png, "Unexpected reference file")
            image = read_fixture(folder, png)
            width, height = struct.unpack(">II", image[16:24])
            require(image.startswith(b"\x89PNG\r\n\x1a\n") and 1 <= width <= 4096 and 1 <= height <= 4096,
                    f"Invalid reference {png}")
            files[png] = image
    require(digest(files) == expected[2], f"{folder.name} has changed. Only reviewed synthetic examples are allowed.")
    return rows, files


def inspect_part(data):
    # Word 2003 includes an explicit negative macro indicator on its embedded equation markup.
    scanned = data.lower().replace(b'w:macrospresent="no"', b"")
    for term in ("Administrator", "Steve Canny", "\\Users\\", "file://", "VBAProject", "Macros", "ActiveX"):
        for encoding in ("utf-8", "utf-16le"):
            require(term.lower().encode(encoding) not in scanned, "Unexpected metadata or active content")


def clean_office(name, data):
    """Strip author fields without shifting binary Compound File stream offsets."""
    if not name.endswith("x"):
        require(data.startswith(SIGNATURE), "Legacy case is not an Office compound file")
        for encoding in ("utf-8", "utf-16le"):
            data = data.replace("Administrator".encode(encoding), "Ink Canvas QA".encode(encoding))
        inspect_part(data)
        return data
    cleaned = io.BytesIO()
    with zipfile.ZipFile(io.BytesIO(data)) as source, zipfile.ZipFile(cleaned, "w") as target:
        for entry in source.infolist():
            path = entry.filename
            require(entry.file_size < 8 * 1024 * 1024 and
                    not re.search(r"vba|macro|activex|externalLinks|oleObject", path, re.I),
                    "Disallowed Office content")
            part = source.read(entry)
            if path == "docProps/core.xml":
                part = b'<cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties"/>'
            if path.endswith(".rels"):
                for link in ElementTree.fromstring(part):
                    require(link.get("TargetMode", "Internal") == "Internal" and
                            not re.match(r"(?:[a-z]+:|//)", link.get("Target", ""), re.I), "External Office link")
            inspect_part(part)
            target.writestr(zipfile.ZipInfo(path), part, zipfile.ZIP_DEFLATED)
    return cleaned.getvalue()


def synthetic(suite):
    if suite == "smoke":
        rows, files = inputs(SHARED, SMOKE)
        require([r["name"] for r in rows] == NAMES, "Unexpected smoke set")
    else:
        rows, files = [], {}
        for folder, expected in SOURCES.items():
            subset, source = inputs(ROOT / "artifacts" / folder, expected)
            rows.extend(subset)
            for row in subset:
                name = row["name"]
                require(name not in files, "Overlapping documents in benchmark")
                files[name] = clean_office(name, source[name])
                for page in row["pages"]:
                    files[page["image"]] = source[page["image"]]
        files = {"manifest.json": canonical(rows), **files}
    return rows, files


def stage(suite):
    rows, files = synthetic(suite)
    out = BUILD / "officeDevice" / suite / "inputs.zip"
    out.parent.mkdir(exist_ok=True, parents=True)
    with zipfile.ZipFile(out, "w") as archive:
        for name, payload in files.items():
            archive.writestr(zipfile.ZipInfo(name), payload, zipfile.ZIP_DEFLATED)
    print(f"Prepared {len(rows)} synthetic files, {sum(len(row['pages']) for row in rows)} pages, {digest(files)}")


def apks():
    root = BUILD / 'outputs/apk'
    return root / 'officeProbe/app-officeProbe.apk', root / 'androidTest/officeProbe/app-officeProbe-androidTest.apk'


def audit(suite):
    rows, files = synthetic(suite)
    target, tests = apks()
    with zipfile.ZipFile(tests) as package:
        prefix = 'assets/office-device/'
        names = [path for path in package.namelist() if path.startswith(prefix)]
        require(sorted(names) == sorted(prefix + name for name in files), "Unexpected test fixtures in APK")
        for name, expected in files.items():
            actual = package.read(prefix + name)
            require(actual == expected, f"Mismatch in packaged test fixture {name}")
        require("classes.dex" in package.namelist(), "Missing instrumentation")
    debug = BUILD / 'outputs/apk/debug/app-debug.apk'
    for apk in [target] + ([debug] if debug.exists() else []):
        with zipfile.ZipFile(apk) as package:
            unexpected = [name for name in package.namelist() if name.startswith('assets/office-device/')
                          or name.startswith('assets/') and name.split('/')[-1].lower().endswith(
                              ('.doc', '.docx', '.ppt', '.pptx', '.pps', '.ppsx'))]
            require(not unexpected, f"Office samples leaked into {apk.name}")
    print(f"Verified {len(rows)} documents and {len(files) - len(rows) - 1} reference PNGs in test APK only")
    return rows


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("suite", choices=("smoke", "full"))
    parser.add_argument("--audit", action="store_true")
    options = parser.parse_args()
    if options.audit:
        audit(options.suite)
    else:
        stage(options.suite)
