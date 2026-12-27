"""Run the existing Office screening code against only this intake, offline and without Gradle."""
import os
import subprocess
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
OUT = ROOT / "artifacts/current-office-paired"
CACHE = ROOT / ".android-cache"
# Reuse the same resolved JDK 17 / Apache POI dependencies as tools/office-external.
JARS = [
    ("org.apache.poi", name, "6.0.1")
    for name in ("poi", "poi-ooxml", "poi-ooxml-lite", "poi-scratchpad")
] + [
    ("com.github.virtuald", "curvesapi", "1.08"),
    ("com.zaxxer", "SparseBitSet", "1.3"),
    ("commons-codec", "commons-codec", "1.23.0"),
    ("commons-io", "commons-io", "2.22.0"),
    ("org.apache.commons", "commons-collections4", "4.6.0"),
    ("org.apache.commons", "commons-compress", "1.28.0"),
    ("org.apache.commons", "commons-lang3", "3.18.0"),
    ("org.apache.commons", "commons-math3", "3.6.1"),
    ("org.apache.logging.log4j", "log4j-api", "2.26.1"),
    ("org.apache.xmlbeans", "xmlbeans", "5.4.1"),
]


def local(name):
    path = OUT / name
    if (path.name != name or path.resolve() != path or path.is_symlink()
            or path.exists() and (not path.is_file() or path.stat().st_nlink > 1)):
        raise ValueError(f"Unexpected artifact path {name}")
    return path


def screen():
    home = CACHE / "jdk-17.0.21.1+2/bin"
    modules = CACHE / "gradle-home/caches/modules-2/files-2.1"
    targets = ["verified.tsv", "reference.tsv", "screening.tsv", "masters.tsv"]
    for name in targets:
        local(name)
    classes = OUT / "classes"
    if classes.resolve() != classes:
        raise ValueError("Unexpected classes directory")
    classes.mkdir(exist_ok=True)
    jars = []
    for group, name, version in JARS:
        jar, = (modules / group / name / version).glob("*/" + name + "-" + version + ".jar")
        jars.append(str(jar))
    subprocess.run([
        home / "javac", "-proc:none", "-encoding", "UTF-8", "-d", classes, "-cp", os.pathsep.join(jars),
        HERE.parent / "office-external/src/ExternalReference.java",
        HERE.parent / "office-public/src/PublicOfficeReference.java",
        HERE / "MasterText.java",
    ], check=True, timeout=60)
    for entry in ("ExternalReference", "MasterText"):
        subprocess.run([
            home / "java", "-Xmx384m", "-Djava.awt.headless=true",
            "-Dlog4j.provider=org.apache.logging.log4j.simple.internal.SimpleProvider",
            "-cp", os.pathsep.join([str(classes), *jars]),
            entry, OUT,
        ], check=True, timeout=180)


if __name__ == "__main__":
    screen()
