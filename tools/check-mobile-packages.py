"""Verify the shared document and physics engines and pinned presenter package.

Run after building both clients. Pass explicit .apk or .hap paths for single-package checks.
Use --office-only for the standalone Office device harness.
"""
import argparse
import hashlib
import json
from pathlib import Path
import sys
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parent.parent
ENGINE = ROOT / "harmony/entry/src/main/resources/rawfile/courseware"
PDF_ENGINE = ENGINE.parent / "pdf-fallback"
LAB_ENGINE = ENGINE.parent / "physics"
LAB_FILES = ("index.html", "lab.css", "lab.js", "signals.js", "analysis.js", "plots.js", "format.js", "experiment.js")
CONTRACT = json.loads((ROOT / "shared/courseware/contract.json").read_text(encoding="utf-8"))
LOCALES = json.loads((ROOT / "parity/i18n/locales.json").read_text(encoding="utf-8"))["locales"]


def verify(path, include_pdf=True):
    android = path.suffix == ".apk"
    if not android and path.suffix != ".hap":
        raise ValueError(f"Expected APK or HAP: {path}")
    base = "assets/" if android else "resources/rawfile/courseware/"
    assets = {name for files in CONTRACT["resources"].values() for name in files}
    notices = {p.name for p in ENGINE.iterdir() if p.name.endswith((".LICENSE", ".ATTRIBUTION", ".SOURCE.txt"))}
    pdf_assets = sorted(file for file in PDF_ENGINE.rglob("*") if file.is_file()) if include_pdf else []
    issues = []
    with ZipFile(path) as package:
        entries = package.namelist()

        def compare(name, reference, structured=False):
            if entries.count(name) != 1:
                issues.append(f"{name} occurs {entries.count(name)} times")
                return
            expected = reference.read_bytes()
            member = package.getinfo(name)
            if member.file_size > len(expected) * 2 + 1024:
                issues.append(f"{name} exceeds its expected size")
                return
            actual = package.read(member)
            if structured:
                if json.loads(actual) != json.loads(expected):
                    issues.append(f"{name} JSON does not match the source")
            elif hashlib.sha256(actual).digest() != hashlib.sha256(expected).digest():
                issues.append(f"{name} is different from {reference.name}")

        for name in sorted(assets | notices):
            packaged = "x2t.wasm.gzip" if android and name == "x2t.wasm.gz" else name
            compare(base + packaged, ENGINE / name)
        if base + "x2t.wasm" in entries:
            issues.append("Android unpacked the converter. The bridge requires the original gzip bytes.")
        pdf_base = "assets/pdf-fallback/" if android else "resources/rawfile/pdf-fallback/"
        for file in pdf_assets:
            compare(pdf_base + file.relative_to(PDF_ENGINE).as_posix(), file)
        if include_pdf:  # The Office-only test harness does not host the lab or presenter.
            plugins = json.loads((ROOT / "shared/plugins/catalog.json").read_text(encoding="utf-8"))["Plugins"]
            version = next(p["Version"] for p in plugins if p["Id"] == "inkcanvas.visualizer")
            filename = f"visualizer-{version}.icplugin"
            directory = "assets/plugins/" if android else "resources/rawfile/plugins/"
            compare(directory + filename, ENGINE.parent / "plugins" / filename)
            for name in entries:
                if name.startswith(directory + "visualizer-") and name != directory + filename:
                    issues.append(f"Unexpected presenter package {name}")
            lab_base = "assets/physics/" if android else "resources/rawfile/physics/"
            for name in LAB_FILES:
                compare(lab_base + name, LAB_ENGINE / name)
            for entry in entries:
                if entry.startswith(lab_base) and not entry.endswith("/") and entry[len(lab_base):] not in LAB_FILES:
                    issues.append(f"Unexpected lab resource {entry}")
        for font in ("FluentSystemIcons.ttf", "FluentSystemIcons-Regular.ttf"):
            entry = "assets/" + font if android else "resources/rawfile/fonts/" + font
            compare(entry, ROOT / "src/InkCanvas.App/Assets" / font)
        if android:
            compare("assets/icon-map.json", ROOT / "parity/icon-map.json", True)
            compare("assets/glyphs.json", ROOT / "parity/glyphs.json", True)
            compare("assets/mobile-strings.json", ROOT / "android/app/src/main/assets/mobile-strings.json", True)
            compare("assets/locales.json", ROOT / "parity/i18n/locales.json", True)
            compare("assets/TimerDownNotice.wav", ENGINE.parent / "TimerDownNotice.wav")
        language_count = 0
        for language in LOCALES:
            if android:
                if not language["packId"]:
                    for file in (ROOT / "parity/i18n/catalog" / language["tag"]).glob("*.json"):
                        compare("assets/en-US/" + file.name, file, True)
                    language_count += 1
                    continue
                entry = "assets/" + language["packId"] + "/strings.json"
            elif language["builtIn"]["harmony"]:
                continue  # Those tables are compiled into modules.abc rather than packaged as JSON.
            else:
                entry = "resources/rawfile/i18n/" + language["tag"] + ".json"
            compare(entry, ROOT / "language-packs" / language["packId"] / "strings.json", True)
            language_count += 1
    if issues:
        print(f"FAIL {path.name}", *issues, sep="\n  ")
        return False
    pdf_summary = f", {len(pdf_assets)} PDF assets, {len(LAB_FILES)} lab assets, 1 presenter package" if include_pdf else ""
    print(f"PASS {path.name} - {len(assets)} renderer assets{pdf_summary}, {len(notices)} notices, both icon fonts, {language_count} JSON locales")
    return True


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--office-only", action="store_true")
    parser.add_argument("paths", type=Path, nargs="*")
    options = parser.parse_args()
    paths = options.paths or [
        ROOT / "android/app/build/outputs/apk/debug/app-debug.apk",
        ROOT / "harmony/entry/build/default/outputs/default/entry-default-unsigned.hap",
    ]
    sys.exit(0 if all([verify(file, include_pdf=not options.office_only) for file in paths]) else 1)
