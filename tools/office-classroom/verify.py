"""Lock a new holdout without loading browser code or running the application under test."""
import argparse
import collections
import unicodedata
import hashlib
import itertools
import json
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
OUT = HERE.parents[1] / "artifacts/current-office-classroom"
PAIR = HERE.parent / "office-paired"
BLIND = HERE.parent / "office-blind"
VALIDATION = HERE.parent / "office-validation"
PAGE_WRITES = itertools.count()
sys.dont_write_bytecode = True
sys.path.insert(0, str(PAIR))
sys.path.insert(1, str(BLIND))
import screen
import reference
import offline
import passive
sys.path.insert(2, str(VALIDATION))
import handout


BaseJava = offline.OfflineJava


class Screening(BaseJava):
    """The same security policy and hash checks apply to the optional Word document properties."""
    page_counts = {}

    @staticmethod
    def run(args, **kwargs):
        if args[0].name == "javac":
            args = [*args, VALIDATION / "WordPageCount.java"]
        result = BaseJava.run(args, **kwargs)
        if args[0].name == "java" and args[-2] == "ExternalReference":
            counts = BaseJava.run([*args[:-2], "WordPageCount", args[-1]],
                                  stdout=offline.subprocess.PIPE, **kwargs)
            for line in counts.stdout.decode("ascii").splitlines():
                name, sha, value = line.split("\t")
                if name in Screening.page_counts:
                    raise ValueError("Repeated Word metadata")
                Screening.page_counts[name] = sha, int(value)
        return result


def screen_batches(rows, group):
    """Respect the existing 100-input POI process limit without weakening its checks."""
    todo = [r for r in rows if r["status"] == "screen"]
    expected = [r["name"] + "\t" + r["office"]["sha256"] + "\tscreen" for r in todo]
    path = checked_path("verified.tsv")
    all_names = path.read_text(encoding="utf-8")
    if not expected or all_names.splitlines() != expected:
        raise ValueError("Stale verification input")
    texts = {}
    try:
        for index in range(0, len(todo), 100):
            batch = todo[index:index+100]
            path.write_text("\n".join(expected[index:index+100]) + "\n", encoding="utf-8")
            texts.update(offline.screen_inputs(batch, group))
    finally:
        path.write_text(all_names, encoding="utf-8")
    return texts


def fingerprints():
    prior = {key: set() for key in ("text", "poi", "reference")}
    for folder in (PAIR, BLIND, VALIDATION):
        records = json.loads((folder / "files.json").read_text(encoding="utf-8"))["files"]
        for key, known in prior.items():
            known.update(r[key] for r in records if key in r)
    return prior


def profile(printed, numeric=False):
    """Use Unicode letters and numbers, and optionally fold each run of decimal digits."""
    letters = []
    digits = False
    for ch in unicodedata.normalize("NFKC", printed).lower():
        if not ch.isalnum():
            continue
        if numeric and ch.isdecimal():
            if not digits:
                letters.append("0")
            digits = True
        else:
            letters.append(ch)
            digits = False
    value = "".join(letters)
    return collections.Counter(value[i:i + 5] for i in range(max(0, len(value) - 4)))


def measure(left, right):
    size = max(left.total(), right.total(), 1)
    shared = sum((left & right).values()) if min(left.total(), right.total()) * 10 >= size * 9 else 0
    return shared, size


def duplicate(name, published, retained):
    printed = "\n".join(page["text"] for page in published["pages"])
    profiles = [profile(printed, fold) for fold in (False, True)]
    for earlier, tests in retained:
        for label, view, test in zip(("literal", "numbers"), profiles, tests, strict=True):
            shared, size = measure(view, test)
            if shared * 10 >= 9 * size:
                return {"name": earlier, "mode": label, "common": shared, "total": size}
    retained.append((name, profiles))
    return None


def check_size():
    size = 0
    for path in OUT.rglob("*"):
        if path.is_symlink() or path.resolve() != path:
            raise ValueError("Unexpected link in classroom directory")
        if path.is_file():
            size += path.stat().st_size
    # Reserve space for the manifest, tables and the next 16 small PNGs.
    if size > 960 * 1024 * 1024:
        raise ValueError("Classroom references exceed the local storage budget")
    return size


def checked_path(name):
    path = screen.local(name)
    if path.parent != OUT:
        raise ValueError("Wrong classroom output path")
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
        raise ValueError("Run the classroom intake first")
    # The imported modules share no state with other test processes. Leave their Java source root intact.
    offline.OUT = screen.OUT = OUT
    offline.OfflineJava = Screening
    reference.local = checked_path
    reference.handout = handout.handout
    reference.pdfium = handout
    manifest = json.loads((HERE / "sources.json").read_text(encoding="utf-8"))
    fingerprint = hashlib.sha256(json.dumps(manifest, ensure_ascii=False, separators=(",", ":")).encode()).hexdigest()
    intake = json.loads(checked_path("intake.json").read_text(encoding="utf-8"))
    listings = json.loads(checked_path("listings.json").read_text(encoding="utf-8"))
    if fingerprint != intake["source"] or fingerprint != listings["source"]:
        raise ValueError("Stale classroom intake or publisher listings")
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
        raise ValueError("Incomplete classroom intake or links")
    check_size()
    rows = intake["intake"]
    origins = {c["name"]: c["catalog"] for c in manifest["candidates"]}
    group = set(manifest["passive"])
    passive.ALLOWED = {key: set(urls) for key, urls in manifest.get("hosts", {}).items()}
    if not group <= set(origins) or len(origins) != len(manifest["candidates"]):
        raise ValueError("Invalid source catalog")
    langs = {c["name"]: c.get("lang", manifest["languages"][c["catalog"]]) for c in manifest["candidates"]}
    for row in rows:
        row["lang"] = langs[row["name"]]
        row["catalog"] = origins[row["name"]]
        restricted = manifest["restricted"].get(row["catalog"])
        if restricted and (row["status"] != restricted or "office" in row or "pdf" in row):
            raise ValueError("Restricted source cannot enter reference preparation")
        row["tier"] = "passive" if row["name"] in group else "static"
    texts = screen_batches(rows, group)
    prior = fingerprints()
    results = []
    retained = []
    for row in rows:
        if row["status"] == "selected":
            try:
                name = row["name"]
                published = reference.reference(row, texts[name])
                if "sheets" in row:
                    row["frameCount"] = len(published["pages"])
                    row["maxPerSheet"] = max(sum(p["sheet"] == i for p in published["pages"])
                                             for i in range(1, row["sheets"] + 1))
                if name.endswith((".doc", ".docx")):
                    sha, pages = Screening.page_counts[name]
                    if sha != row.get("hyperlinks", {}).get("projection", row["office"]["sha256"]):
                        raise ValueError("Page property input mismatch")
                    row["documentPages"] = pages if pages > 0 else None
                    if pages > 0 and pages != row["count"]:
                        raise reference.Skip("edition-cached-pages")
                if any(row[key] in known for key, known in prior.items()):
                    raise reference.Skip("duplicate-edition")
                match = duplicate(name, published, retained)
                if match:
                    row["template"] = match
                    raise reference.Skip("template-duplicate")
                for key, known in prior.items():
                    known.add(row[key])
                results.append(published)
            except reference.Skip as error:
                row["status"] = str(error)
        print(row["name"], row["status"], row.get("count"), row.get("overlap"), row.get("slideMin"))
    if not results:
        raise ValueError("No verified references")
    summary = {"source": fingerprint, "files": rows}
    encoded = json.dumps(summary, indent=2) + "\n"
    if args.pin and json.loads(checked_path("survey.json").read_text(encoding="utf-8")) != summary:
        raise ValueError("Repeat the full survey first. Selection or inputs have changed")
    if args.survey:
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
