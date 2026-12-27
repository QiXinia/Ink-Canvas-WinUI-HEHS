"""Use the existing offline POI/PDF pairing checks in a separate process and output directory."""
import argparse
import hashlib
import itertools
import json
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
OUT = HERE.parents[1] / "artifacts/current-office-blind"
PAIR = HERE.parent / "office-paired"
PAGE_WRITES = itertools.count()
sys.dont_write_bytecode = True
sys.path.insert(0, str(PAIR))
import screen
import reference
import offline


def check_size():
    size = 0
    for path in OUT.rglob("*"):
        if path.is_symlink() or path.resolve() != path:
            raise ValueError("Unexpected link in blind directory")
        if path.is_file():
            size += path.stat().st_size
    # Leave room for the manifest, tables and one 520-pixel PNG.
    if size > 960 * 1024 * 1024:
        raise ValueError("Blind references exceed the local storage budget")
    return size


def checked_path(name):
    path = screen.local(name)
    if path.parent != OUT:
        raise ValueError("Wrong blind output path")
    # The 64 MiB reserve bounds the next batch of at most sixteen 520 x 520 PNGs plus the manifest.
    if name.endswith(".png") and next(PAGE_WRITES) % 16 == 0:
        check_size()
    return path


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--survey", action="store_true")
    parser.add_argument("--pin", action="store_true")
    args = parser.parse_args()
    lock_file = HERE / "files.json"
    if args.pin and (lock_file.exists() or not args.survey):
        raise ValueError("Only an unpinned full survey can be frozen")
    if screen.HERE != PAIR or OUT.resolve() != OUT or not OUT.is_dir():
        raise ValueError("Run the blind intake first")
    # The imported modules share no state with other test processes. Leave their Java source root intact.
    screen.OUT = OUT
    reference.local = checked_path
    manifest = json.loads((HERE / "sources.json").read_text(encoding="utf-8"))
    fingerprint = hashlib.sha256(json.dumps(manifest, ensure_ascii=False, separators=(",", ":")).encode()).hexdigest()
    intake = json.loads(checked_path("intake.json").read_text(encoding="utf-8"))
    listings = json.loads(checked_path("listings.json").read_text(encoding="utf-8"))
    if fingerprint != intake["source"] or fingerprint != listings["source"]:
        raise ValueError("Stale blind intake or publisher listings")
    verified = {(record["id"], name) for record in listings["evidence"]
                if manifest["catalogs"][record["id"]] == record["url"] for name in record["files"]}
    if args.survey:
        expected = [c["name"] for c in manifest["candidates"]]
    else:
        lock = json.loads(lock_file.read_text(encoding="utf-8"))
        expected = [r["name"] for r in lock["files"] if r["status"] == "selected"]
    if [r["name"] for r in intake["intake"]] != expected or any(
        (c["catalog"], c["name"]) not in verified for c in manifest["candidates"] if c["name"] in expected
    ):
        raise ValueError("Incomplete blind intake or links")
    check_size()
    rows = intake["intake"]
    origins = {c["name"]: c["catalog"] for c in manifest["candidates"]}
    passive = set(manifest["passive"])
    if not passive <= set(origins) or len(origins) != len(manifest["candidates"]):
        raise ValueError("Invalid source catalog")
    for row in rows:
        row["catalog"] = origins[row["name"]]
        row["tier"] = "passive" if row["name"] in passive else "static"
    texts = offline.screen_inputs(rows, passive)
    results = []
    for row in rows:
        if row["status"] == "selected":
            try:
                results.append(reference.reference(row, texts[row["name"]]))
            except reference.Skip as error:
                row["status"] = str(error)
        print(row["name"], row["status"], row.get("count"), row.get("overlap"), row.get("slideMin"))
    if not results:
        raise ValueError("No verified references")
    prior = json.loads((PAIR / "files.json").read_text(encoding="utf-8"))["files"]
    for key in ("text", "poi", "reference"):
        known = {r[key] for r in prior if r["status"] == "selected"}
        fingerprints = [r[key] for r in rows if r["status"] == "selected"]
        if len(fingerprints) != len(set(fingerprints)) or known.intersection(fingerprints):
            raise ValueError("Duplicate text or edition detected")
    summary = {"source": fingerprint, "files": rows}
    encoded = json.dumps(summary, indent=2) + "\n"
    checked_path("survey.json").write_text(encoded, encoding="utf-8")
    if args.pin:
        with lock_file.open("x", encoding="utf-8", newline="\n") as locked:
            locked.write(encoded)
    if lock_file.exists():
        locked = json.loads(lock_file.read_text(encoding="utf-8"))
        if not args.survey:
            locked["files"] = [r for r in locked["files"] if r["status"] == "selected"]
        if locked != summary:
            raise ValueError("Selection drift. Check the source files and reference versions")
    checked_path("manifest.json").write_text(json.dumps(results, ensure_ascii=False), encoding="utf-8")
    print(len(results), "pairs,", sum(len(r["pages"]) for r in results), "published pages")
    print(check_size(), "local bytes")


if __name__ == "__main__":
    main()
