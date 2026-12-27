"""Run both Office screenings with the same existing intake policy and no network permission."""
import base64
import os
import subprocess
import sys
from pathlib import Path
from tempfile import TemporaryDirectory

import screen
import reference
from passive import check_pdf, projected_package

HERE = Path(__file__).resolve().parent
OUT = HERE.parents[1] / "artifacts/current-office-blind"


def deny_network(event, _args):
    if event.startswith(("socket.", "urllib.", "http.client.")):
        raise PermissionError("Network access is disabled during reference checks")


class OfflineJava:
    """Apply a private security policy to Java 17 without modifying the shared runner."""
    @staticmethod
    def run(args, **kwargs):
        executable = args[0]
        if executable.name == "java":
            args = [executable, "-Djava.security.manager", "-Dblind.out=" + str(screen.OUT),
                    "-Dblind.cache=" + str(screen.CACHE),
                    "-Djava.security.policy==" + (HERE / "offline.policy").as_uri(), *args[1:]]
        elif executable.name == "javac":
            args = [*args, HERE / "OfflineProbe.java"]
        else:
            raise ValueError("Unexpected verifier process")
        env = {k: v for k, v in os.environ.items()
               if k.upper() not in {"JDK_JAVA_OPTIONS", "JAVA_TOOL_OPTIONS", "_JAVA_OPTIONS", "CLASSPATH"}}
        if executable.name == "java" and args[-2] == "ExternalReference":
            subprocess.run([*args[:-2], "OfflineProbe"], env=env, **kwargs)
        return subprocess.run(args, env=env, **kwargs)


def tsv(file):
    return [line.split("\t") for line in screen.local(file).read_text(encoding="utf-8").splitlines()]


def decode(parts):
    return [base64.b64decode(p, validate=True).decode("utf-8") for p in parts]


def extract(expected):
    rows = tsv("verified.tsv")
    if rows != [[key, digest, "screen"] for key, digest in expected.items()]:
        raise ValueError("Incomplete or stale Office intake")
    screen.screen()
    results = tsv("screening.tsv")
    if [(name, digest) for name, digest, _ in results] != list(expected.items()):
        raise ValueError("Screened document identities changed")
    statuses = {name: status for name, _, status in results}
    texts = {}
    for name, digest, *columns in tsv("reference.tsv"):
        if statuses[name] != "selected" or expected[name] != digest or name in texts:
            raise ValueError("Unexpected POI result")
        texts[name] = decode(columns)
    if list(texts) != [name for name, status in statuses.items() if status == "selected"]:
        raise ValueError("Incomplete POI text")
    for name, *columns in tsv("masters.tsv"):
        labels = decode(columns)
        texts[name] = [body + "\n" + label for body, label in zip(texts[name], labels, strict=True)]
    return statuses, texts


def screen_inputs(rows, passive):
    sys.addaudithook(deny_network)
    try:
        sys.audit("socket.connect", None, ("127.0.0.1", 443))
    except PermissionError:
        pass
    else:
        raise PermissionError("Missing Python network guard")
    screen.subprocess = OfflineJava
    todo = {r["name"]: r for r in rows if r["status"] == "screen"}
    if not todo or len(todo) > 100:
        raise ValueError("Unexpected screening count")
    raw = {name: reference.checked_bytes(name, row["office"], 2_000_000) for name, row in todo.items()}
    statuses, texts = extract({name: row["office"]["sha256"] for name, row in todo.items()})
    prepared = {}
    checked = {}
    for name, row in todo.items():
        row["status"] = statuses[name]
        if name not in passive:
            continue
        # No alternate admission for binaries, active content, excessive size or mismatched editions.
        if statuses[name] != "active-or-linked" or not name.endswith((".docx", ".pptx")):
            raise ValueError("Passive hyperlink group changed unexpectedly")
        try:
            projection, info = projected_package(raw[name], row["catalog"])
            data = reference.checked_bytes(name + ".pdf", row["pdf"], 5_000_000)
            checked[row["pdf"]["sha256"]] = check_pdf(data, info)
            prepared[name] = projection
            row["hyperlinks"] = info
        except reference.Skip as error:
            row["status"] = str(error)

    # Only approved passive links reach this stage. The ordinary Java scanner must still pass on the
    # text-preserving projection. Keep real and projected SHA-256 values separate, including in audit files.
    if prepared:
        with TemporaryDirectory(dir=OUT, prefix="poi-passive-") as stage:
            try:
                screen.OUT = Path(stage)
                for name, data in prepared.items():
                    screen.local(name).write_bytes(data)
                expected = {name: todo[name]["hyperlinks"]["projection"] for name in prepared}
                screen.local("verified.tsv").write_text(
                    "".join(f"{name}\t{hash_}\tscreen\n" for name, hash_ in expected.items()), encoding="utf-8")
                decisions, extra = extract(expected)
                for name, status in decisions.items():
                    todo[name]["status"] = status
                texts.update(extra)
            finally:
                screen.OUT = OUT

    # Cache only the PDF page count of the already-audited immutable bytes. The publisher PDF itself
    # goes to PDFium just like the static set. All other PDFs use the original shared safety checks.
    strict = reference.static_pdf

    def static_pdf(data):
        key = reference.sha(data)
        return checked[key] if key in checked else strict(data)

    reference.static_pdf = static_pdf
    return texts
