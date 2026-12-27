"""Prepare only reviewed Android synthetic Office cases and inspect each resulting PDF."""
import argparse
import hashlib
import json
from pathlib import Path
import runpy
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

import pymupdf
from PIL import Image, ImageChops

ROOT = Path(__file__).resolve().parents[2]
OUTPUT = ROOT / "artifacts/current-android-office-bridge"
cases = runpy.run_path(str(ROOT / "tools/android-office-cases.py"))
require = cases["require"]
verify_page = runpy.run_path(str(ROOT / "tools/office-bridge/pdf_page.py"))["verify_page"]


def prepare(folder, samples, files):
    with ZipFile(folder / "inputs.zip", "w") as archive:
        for name, data in files.items():
            archive.writestr(ZipInfo(name), data, ZIP_DEFLATED)
    print(f"Prepared {len(samples)} reviewed synthetic Office documents, {cases['digest'](files)}")


def check_pdf(folder, name, pages):
    with (pymupdf.open(folder / f"{name}.pdf") as pdf,
          pymupdf.open(folder / f"{name}.clean.pdf") as clean):
        require(not pdf.is_repaired and not clean.is_repaired and
                pdf.page_count == clean.page_count == len(pages), f"Damaged output {name}")
        for i, page in enumerate(pdf):
            label = f"{name} page {i + 1}"
            bare, _, _ = verify_page(page, pages[i]["jpegSha256"])
            require(not list(clean[i].annots()) and page.rect == clean[i].rect and
                    bare == clean[i].get_pixmap().samples,
                    f"Stamp removal changed the background on {label}")


def check_saved_copy(path, source, ink_index):
    name = source["name"]
    with pymupdf.open(path / "annotated.pdf") as pdf:
        require(not pdf.is_repaired and pdf.page_count == len(source["pages"]), f"Reader PDF {name}")
        for i, page in enumerate(pdf):
            images = page.get_images()
            require(len(images) == 1 and page.get_image_rects(images[0]) == [page.rect], name)
            data = pdf.extract_image(images[0][0])["image"]
            require(hashlib.sha256(data).hexdigest() == source["pages"][i]["jpegSha256"], name)
            require([a.type[1] for a in page.annots()] == ([] if i != ink_index else ["Stamp"]), name)
        # The pen gesture crosses the middle of the selected page.
        def render(marked):
            pix = pdf[ink_index].get_pixmap(annots=marked)
            return Image.frombytes("RGB", (pix.width, pix.height), pix.samples)
        change = ImageChops.difference(render(False), render(True))
        bounds = change.getbbox()
        require(bounds and bounds[0] < change.width * .45 and bounds[2] > change.width * .55 and
                bounds[1] <= change.height / 2 <= bounds[3], f"Missing reader ink {name}")


def check_launch(folder, host, rows):
    results = []
    for profile, size, initial, replacement, actions in (
            ("phone", (280, 620), "slides-multipage.ppt", "word-breaks.docx", ("VIEW", "SEND")),
            ("tablet", (840, 1280), "word-breaks.doc", "slides-multipage.pptx", ("SEND", "VIEW"))):
        source = next(row for row in rows if row["name"] == initial)
        path = folder / "launch" / profile
        meta = json.loads((path / "host.json").read_text(encoding="utf8"))
        require(all(meta[key] == host[key] for key in ("adapter", "digest", "browser", "assets")) and
                (meta["initial"], meta["replacement"], meta["inkPage"]) == (initial, replacement, 2) and
                (meta["cold"], meta["hot"]) == tuple("android.intent.action." + action for action in actions),
                f"MainActivity entry {profile}")
        calls = meta["calls"]
        require(calls["open"] == 3 and calls["commit"] == 2 and calls["discard"] == 1 and
                calls["page"] >= 3 + len(source["pages"]), f"Session replacement {profile}")
        for stage in ("portrait", "landscape", "restored", "replacement"):
            with Image.open(path / (stage + ".png")) as image:
                expected = size[::-1] if stage == "landscape" else size
                require(all(0 <= s - v <= 40 for s, v in zip(expected, image.size)) and image.getbbox(),
                        f"MainActivity {profile} {stage}")
        check_saved_copy(path, source, 1)
        results.append(dict(profile=profile, size=size, initial=initial, replacement=replacement,
                            cold=actions[0], hot=actions[1], inkPage=2, pages=len(source["pages"])))
    return results


def check_reader(folder, host, rows):
    results = []
    for profile, size, formats in (("phone", (390, 844), ("doc", "pptx", "pps")),
                                   ("tablet", (1280, 800), ("docx", "ppt", "ppsx"))):
        for kind in formats:
            if folder.name == "smoke" and kind.startswith("pps"):
                continue
            name = ("word-breaks." if kind.startswith("doc") else "slides-multipage.") + kind
            source = next(row for row in rows if row["name"] == name)
            path = folder / profile / name
            meta = json.loads((path / "host.json").read_text(encoding="utf8"))
            require(meta["name"] == name and (meta["width"], meta["height"]) == size and
                    all(meta[key] == host[key] for key in ("adapter", "digest", "browser", "assets")),
                    f"UI metadata {name}")
            require(all(meta["calls"][key] > 0 for key in ("open", "commit", "page", "findText")), name)
            require(meta["boardImages"] == [page["jpegSha256"] for page in source["pages"]],
                    f"Board import reordered or changed {name}")
            with Image.open(path / "open.png") as view, Image.open(path / "ink.png") as ink:
                require(view.size == ink.size and all(0 <= s - v <= 40 for s, v in zip(size, view.size)) and
                        view.tobytes() != ink.tobytes(), f"Empty or undersized reader {name}")
            check_saved_copy(path, source, 0)
            results.append(dict(profile=profile, size=size, name=name, pages=len(source["pages"]),
                                boardPages=len(meta["boardImages"])))
    return results


def verify(folder, samples, files):
    with ZipFile(folder / "inputs.zip") as archive:
        require(archive.namelist() == list(files) and all(archive.read(n) == b for n, b in files.items()),
                "Staged synthetic samples changed")
    host = json.loads((folder / "host.json").read_text(encoding="utf8"))
    rows = [json.loads(line) for line in (folder / "cases.jsonl").read_text(encoding="utf8").splitlines()]
    require([r["name"] for r in rows] == [s["name"] for s in samples], "Unexpected sequence of cases")
    calls = host["calls"]
    require(host["ready"] and "Edg/" in host["browser"] and calls["ready"] == calls["close"] == 1,
            "Incomplete Edge host run")
    require(calls["pdfInk"] == calls["stripPdfInk"] == len(rows), "Incomplete PDF round trip")
    formats = {}
    failures = []
    for row, source in zip(rows, samples):
        name = row["name"]
        pages = row["pages"]
        require(row["complete"] and row["stage"] == "complete" and row["searchHits"] > 0 and
                row["inkPages"] == len(pages) == len(source["pages"]), name)
        require(not name.startswith(("word-mixed.", "slides-multipage.")) or row["recovered"], name)
        require(not name.startswith("word-mixed.") or row["edited"], name)
        check_pdf(folder, name, pages)
        accepted = all(p["passed"] and p["printed"] > 0 and 0 < p["thumbnailEdge"] <= 256 and
                       .9 <= p["textRecall"] <= 1 and .65 <= p["layout"] <= 1.000001 and
                       0 <= p["aspectError"] <= .05 and .2 <= p["colorOverlap"] <= 1.000001 for p in pages)
        group = formats.setdefault(name.rsplit(".", 1)[1], dict(documents=0, passed=0, pages=0))
        group["documents"] += 1
        group["passed"] += int(accepted)
        group["pages"] += len(pages)
        if not accepted:
            failures.append(name)
    pages = [page for row in rows for page in row["pages"]]
    reader = check_reader(folder, host, rows)
    launch = check_launch(folder, host, rows)
    report = dict(host, platform="android", suite=folder.name, complete=True, reader=reader,
                  launch=launch, engine="Robolectric API 35 + desktop Edge + PyMuPDF", fixtureDigest=cases["digest"](files),
                  documents=len(rows), passed=len(rows) - len(failures), pages=len(pages), formats=formats,
                  animatedPages=sum(p["steps"] > 0 for p in pages),
                  annotatedPages=sum(r["inkPages"] for r in rows), recovered=sum("recovered" in r for r in rows),
                  edited=sum("edited" in r for r in rows), failures=failures,
                  min={key: min(p[key] for p in pages) for key in ("layout", "textRecall", "colorOverlap")})
    (folder / "report.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")
    print(f"Android Kotlin + desktop Edge {report['passed']}/{len(rows)} documents, {len(pages)} pages")
    print(folder / "report.json")
    require(not failures, f"Below device scoring thresholds: {failures}")

    # Discard only the generated input bundle and PDF copies for the verified sample names.
    temporary = [folder / "inputs.zip"]
    for row in rows:
        temporary.extend(folder / (row["name"] + suffix) for suffix in (".pdf", ".clean.pdf"))
    temporary.extend(folder / r["profile"] / r["name"] / "annotated.pdf" for r in reader)
    temporary.extend(folder / "launch" / r["profile"] / "annotated.pdf" for r in launch)
    require(all(path.resolve() == path and path.is_relative_to(folder) for path in temporary),
            "Unexpected temporary output path")
    for path in temporary:
        path.unlink()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("operation", choices=("prepare", "verify"))
    parser.add_argument("suite", choices=("smoke", "full"))
    args = parser.parse_args()
    directory = OUTPUT / args.suite
    require(directory.resolve() == directory, "Unexpected output directory")
    if args.operation == "prepare":
        directory.mkdir(exist_ok=True, parents=True)
        # Invalidate an older result even when validating a fixture or launching Edge fails.
        (directory / "report.json").write_text('{"complete":false}\n', encoding="utf8")
    operation = prepare if args.operation == "prepare" else verify
    operation(directory, *cases["synthetic"](args.suite))
