"""Offline inventory of one admitted, static legacy slide via the same POI version as intake."""
import argparse
import hashlib
import json
import os
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.dont_write_bytecode = True
sys.path.insert(0, str(HERE.parent / "office-paired"))
import screen

def source_bytes(args):
    source = next((s for s in ("paired", "blind") if any(
        r["name"] == args.name and r["status"] == "selected"
        for r in json.loads((HERE.parent / ("office-" + s) / "files.json").read_text(encoding="utf-8"))["files"])), None)
    if not source or not args.name.endswith(".ppt"):
        raise ValueError("Expected an admitted PPT document")
    lock = HERE.parent / ("office-" + source) / "files.json"
    entry, = [r for r in json.loads(lock.read_text(encoding="utf-8"))["files"] if r["name"] == args.name]
    if entry.get("tier", "static") != "static" or "hyperlinks" in entry or not 1 <= args.page <= entry["count"]:
        raise ValueError("Invalid slide")
    screen.OUT = ROOT / "artifacts" / ("current-office-" + source)
    data = screen.local(entry["name"]).read_bytes()
    if hashlib.sha256(data).hexdigest() != entry["office"]["sha256"]:
        raise ValueError("Changed document bytes")
    return data


parser = argparse.ArgumentParser()
parser.add_argument("name", help="An admitted legacy document, or generate to create the group fixture")
parser.add_argument("page", type=int, nargs="?", default=1)
args = parser.parse_args()
create = args.name == "generate"
data = b"" if create else source_bytes(args)
entrypoint = "GroupFixture" if create else "SlideParts"
output = ROOT / "artifacts/current-pptx-paired/review-poi"
if output != output.resolve():
    raise ValueError("Unexpected output path")
output.mkdir(parents=True, exist_ok=True)
home = screen.CACHE / "jdk-17.0.21.1+2/bin"
modules = screen.CACHE / "gradle-home/caches/modules-2/files-2.1"
cp = [str(output)]
for group, name, version in screen.JARS:
    jar, = (modules / group / name / version).glob("*/" + name + "-" + version + ".jar")
    cp.append(str(jar))
policy = (HERE.parent / "office-blind/offline.policy").as_uri()
subprocess.run([home / "javac", "-encoding", "UTF-8", "-proc:none", "-cp", os.pathsep.join(cp),
                "-d", output, HERE / (entrypoint + ".java")], timeout=45, check=True)
process = subprocess.run([
    home / "java", "-Xmx256m", "-Djava.awt.headless=true", "-Djava.security.manager",
    "-Dlog4j.provider=org.apache.logging.log4j.simple.internal.SimpleProvider",
    "-Djava.security.policy==" + policy, "-Dblind.out=" + str(output),
    "-Dblind.cache=" + str(screen.CACHE), "-cp", os.pathsep.join(cp), entrypoint, str(args.page)
], check=True, input=data, timeout=45, stdout=subprocess.PIPE if create else None)
if create:
    file = output / "groups.ppt"
    if file.resolve() != file or file.exists() and file.stat().st_nlink > 1:
        raise ValueError("Unexpected fixture path")
    if not process.stdout.startswith(bytes.fromhex("d0cf11e0a1b11ae1")) or len(process.stdout) > 100_000:
        raise ValueError("Unexpected fixture payload")
    file.write_bytes(process.stdout)
    print("Created synthetic", file.name, len(process.stdout))
