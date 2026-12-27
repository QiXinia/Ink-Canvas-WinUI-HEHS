"""Validate a saved HiLog capture. This tool never opens a device or stores the raw log."""
from __future__ import annotations

import argparse
from base64 import b64decode, b64encode
from hashlib import sha256
import json
import math
from pathlib import Path
import re
import zipfile

from build import (HAP, OUT, PRODUCTION, RECEIPT, audit, canonical, helper, isolated_output,
                   read, require, setup_project)

ANDROID = helper("report")
CASES = helper("cases")
PACKET = re.compile(r"ICQ1:(\d{13}):(\d{1,2}):(\d{1,2}):(\d{1,2}):([A-Za-z0-9+/=]{1,640})(?![A-Za-z0-9+/=])")
INVALID = "Missing, conflicting or invalid Office probe events"


def valid(value):
    require(value, INVALID)


def capture(raw, run=None):
    valid(0 < len(raw) <= 16 * 1024 * 1024)
    text = raw.decode("utf-16" if raw.startswith((b"\xff\xfe", b"\xfe\xff")) else "utf-8-sig", errors="replace")
    records = {}
    selected = run
    for stamp, sequence, part, count, payload in PACKET.findall(text):
        if run and run != stamp:
            continue
        if selected is None:
            selected = stamp
        require(stamp == selected, "Multiple runs found. Choose a run with --run.")
        sequence, part, count = int(sequence), int(part), int(count)
        valid(0 <= sequence <= 9 and 0 <= part < count <= 32)
        valid(part == count - 1 or len(payload) == 640)
        chunks = records.setdefault(sequence, [None] * count)
        valid(len(chunks) == count and chunks[part] in (None, payload))
        chunks[part] = payload
    valid(selected and records.get(0))
    complete = {}
    for idx, chunks in records.items():
        if None not in chunks:
            packet = b64decode("".join(chunks), validate=True)
            event = json.loads(packet)
            valid(isinstance(event, dict))
            complete[idx] = event
    return selected, complete


def result(raw, manifest, identity, run=None):
    stamp, events = capture(raw, run)
    header = events[0]
    valid(header["type"] == "start" and header["suite"] == "smoke" and header["count"] == len(manifest) == 8)
    valid(header["first"] == 0 and header["webView"] == "ArkWeb" and type(header["sdk"]) is int and header["sdk"] >= 24)
    valid(header["bundleMode"] == ("empty-cloud" if identity["bundle"] == PRODUCTION else "isolated"))
    valid(header["suiteId"] == identity["suiteId"])
    version = header["version"]
    valid(isinstance(version, str) and re.fullmatch(r"(?:[0-9.]{1,64}|unknown)", version))
    rows = []
    for i, expected in enumerate(manifest):
        if i + 1 not in events:
            rows.append(dict(index=i, name=expected["name"], passed=False, stage="missing-record"))
            continue
        event = events[i + 1]
        row = ANDROID.validate_case(event, expected, i)
        valid(0 <= row["elapsedMs"] <= 3_600_000)
        row["arkWeb"] = event["arkWeb"] is True
        row["returned"] = event["returned"] is True
        row["passed"] = row["passed"] and row["arkWeb"] and row["returned"]
        if "error" in event:
            # Keep partial progress for diagnostics without ever promoting a failed case.
            for key in ("received", "pdfBytes", "pdfPages", "inkPages"):
                valid(type(event[key]) is int and event[key] >= 0)
                row[key] = event[key]
            for key in ("legacy", "token", "search", "thumbnail"):
                valid(type(event[key]) is bool)
                row[key] = event[key]
            row["pages"] = [ANDROID.validate_page(page)[1] for page in event["pages"]]
        valid(len(row["pages"]) <= len(expected["pages"]))
        for page, ref in zip(row["pages"], expected["pages"]):
            valid(page["printed"] <= 36 * 36 and 0 < page["width"] <= 8192 and 0 < page["height"] <= 8192)
            aspect = abs(1 - page["width"] / page["height"] / ref["aspect"])
            valid(math.isclose(aspect, page["aspectError"], abs_tol=0.000001))
        rows.append(row)
    count = sum(r["passed"] for r in rows)
    end = events.get(9)
    complete = len(events) == len(manifest) + 2 and end is not None
    if end:
        valid(end["type"] == "end" and end["count"] == len(manifest) and type(end["passed"]) is int
              and 0 <= end["passed"] <= len(manifest))
        valid(type(end["elapsedMs"]) is int and 0 <= end["elapsedMs"] <= 3_600_000)
    success = complete and count == end["passed"] == len(manifest)
    return dict(run=stamp, suite="smoke", suiteId=header["suiteId"], bundle=identity["bundle"],
                sdk=header["sdk"], provider="ArkWeb", version=version, complete=complete, passed=success,
                elapsedMs=end["elapsedMs"] if end else None, devicePassed=end["passed"] if end else None,
                documentsPassed=count, documents=len(manifest), results=rows)


def self_test():
    # Synthetic records never leave memory and carry a deliberately invalid build identifier.
    rows, _ = CASES.synthetic("smoke")
    identity = dict(bundle="isolated", suiteId="unsupported-self-test")
    start = dict(type="start", suite="smoke", first=0, count=8, sdk=26, webView="ArkWeb", version="1.0",
                 bundleMode="isolated", suiteId=identity["suiteId"])
    events = [start]
    for i, item in enumerate(rows):
        pages = []
        for reference in item["pages"]:
            width = round(1000 * reference["aspect"])
            pages.append(dict(width=width, height=1000, printed=20, colors=200, referenceColors=300,
                              layout=.80, pdfLayout=.81, aspectError=abs(1 - width/1000/reference["aspect"]),
                              colorOverlap=.50, textRecall=.92))
        count = len(pages)
        events.append(dict(type="case", index=i, name=item["name"], stage="complete", passed=True,
                           expected=count, received=count, elapsedMs=500, legacy=item["name"].endswith((".doc", ".ppt")),
                           arkWeb=True, token=True, search=True, thumbnail=True, returned=True, pdfBytes=2000,
                           pdfPages=count, inkPages=count, pages=pages))
    events.append(dict(type="end", passed=8, count=8, elapsedMs=7000))

    def packets():
        lines = []
        for i, event in enumerate(events):
            body = b64encode(canonical(event))
            count = (len(body) + 639) // 640
            for part in range(count):
                lines.append(f"OfficeProbe: ICQ1:1700000000000:{i}:{part}:{count}:".encode() + body[part * 640:(part + 1) * 640])
        return b"\n".join(lines)

    original = packets()
    valid(result(original, rows, identity)["passed"])
    valid(result(original.decode().encode("utf-16"), rows, identity)["passed"])
    valid(result(original + b"\n" + original, rows, identity)["passed"])
    two_runs = original + b"\n" + original.replace(b"1700000000000", b"1700000000001")
    valid(result(two_runs, rows, identity, "1700000000001")["passed"])
    valid(not result(original.rsplit(b"\n", 1)[0], rows, identity)["complete"])
    valid(not result(b"\n".join(original.splitlines()[:2] + original.splitlines()[3:]), rows, identity)["passed"])
    for key in ("token", "search", "thumbnail", "arkWeb", "returned", "pdfBytes", "pdfPages", "inkPages"):
        previous = events[2][key]
        events[2][key] = False if isinstance(previous, bool) else 0
        valid(not result(packets(), rows, identity)["passed"])
        events[2][key] = previous
    page = events[1]["pages"][0]
    for key, value in (("textRecall", .89), ("layout", .64), ("colorOverlap", .19), ("pdfLayout", .59),
                       ("printed", 0), ("colors", 0)):
        previous = page[key]
        page[key] = value
        valid(not result(packets(), rows, identity)["passed"])
        page[key] = previous
    events[1]["error"] = "cleanup"
    failed = result(packets(), rows, identity)
    valid(not failed["passed"] and failed["results"][0]["inkPages"] == 1)
    del events[1]["error"]
    events[0]["suiteId"] = "mismatch"
    wrong_identity = packets()
    events[0]["suiteId"] = identity["suiteId"]
    page["aspectError"] = 0.04
    for invalid in (packets(), packets() + b"\n" + original, two_runs, wrong_identity):
        try:
            result(invalid, rows, identity)
        except ValueError:
            continue
        raise AssertionError("Accepted conflicting evidence")
    print("PASS Harmony Office log parser unit tests. No device results were written.")


def main():
    parser = argparse.ArgumentParser()
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--self-test", action="store_true")
    mode.add_argument("--audit", action="store_true", help="Check the retained unsigned build without a device")
    mode.add_argument("--log", type=Path, help="Local HiLog capture exported from Cloud Debugging")
    parser.add_argument("--run", help="13-digit run number shown on the test screen")
    options = parser.parse_args()
    if options.run and (not options.log or not re.fullmatch(r"[0-9]{13}", options.run)):
        parser.error("--run requires a log and a 13-digit number")
    if options.self_test:
        self_test()
        return
    isolated_output()
    receipt = json.loads(read(RECEIPT))
    files, identity = setup_project(receipt["bundle"] == PRODUCTION)
    require(all(receipt[key] == value for key, value in identity.items()), "This HAP no longer matches current sources")
    require(receipt["unsignedHap"] == sha256(read(HAP)).hexdigest(), "Wrong HAP for this build")
    with zipfile.ZipFile(HAP) as package:
        audit(package, files, identity)
    if options.audit:
        print(f"Verified unsigned HAP {identity['bundle']}, {identity['cases']} documents, "
              f"{identity['pages']} pages, suite {identity['suiteId']}. No device checks performed.")
        return
    rows, _ = CASES.synthetic("smoke")
    valid(options.log.stat().st_size <= 16 * 1024 * 1024)
    report = result(options.log.read_bytes(), rows, identity, options.run)
    report["unsignedHap"] = receipt["unsignedHap"]
    target = OUT / ("device-" + report["run"] + ".json")
    require(target.resolve() == target, "Invalid destination")
    target.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(f"{report['documentsPassed']}/8 documents passed, complete={report['complete']}", target)
    if not report["passed"]:
        raise SystemExit("Incomplete or failed device checks")


if __name__ == "__main__":
    main()
