"""Build an unsigned, one-screen Office probe in a disposable local project."""
from __future__ import annotations

import argparse
from contextlib import contextmanager
from hashlib import sha256
import importlib.util
import json
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import zipfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
HARMONY = ROOT / "harmony"
OUT = ROOT / "artifacts/current-harmony-office-device"
HAP = OUT / "OfficeProbe-unsigned.hap"
RECEIPT = OUT / "build.json"
PRODUCTION = "hehs.inkcanvas.qiqi"
ISOLATED = PRODUCTION + ".officeprobe"
LIBRARIES = ("core", "ink", "platform", "features")
PAGES = ("OfficePageSource.ets", "OfficeContract.ts", "OfficeOutput.ets", "OfficePdf.ts",
         "PdfEditableInk.ts", "PdfPlanOutput.ts", "OfficeSearch.ts", "OfficeTextReader.ets", "OfficeXml.ets",
         "NativePresentation.ets", "PaperScanModel.ts")
TEST_PAGES = ("OfficeProbe.ets", "ProbeCase.ets", "ProbeMetrics.ts")
PROBE = "OfficeProbeAbility"
RAW = "entry/src/main/resources/rawfile/"
SOURCE = "entry/src/main/ets/pages/"
FIXTURES = "office-device/"
ASSETS = "courseware/"


def require(value, reason):
    if not value:
        raise ValueError(reason)


def helper(name):
    spec = importlib.util.spec_from_file_location("office_" + name, ROOT / f"tools/android-office-{name}.py")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def canonical(value):
    return json.dumps(value, sort_keys=True, ensure_ascii=False, separators=(",", ":")).encode()


def hash_files(files):
    return sha256(canonical({k: sha256(v).hexdigest() for k, v in files.items()})).hexdigest()


def read(path):
    require(path.resolve() == path and path.is_file(), "Expected a regular project source file")
    return path.read_bytes()


def original(relative):
    return read(HARMONY / relative)


def setup_project(same_bundle):
    shared = helper("cases")
    rows, samples = shared.synthetic("smoke")
    require(len(rows) == 8 and sum(len(row["pages"]) for row in rows) == 18, "Fixture count mismatch")
    bundle = PRODUCTION if same_bundle else ISOLATED
    product = json.loads(original("build-profile.json5"))["app"]["products"][0]
    target = {k: product[k] for k in ("name", "compatibleSdkVersion", "targetSdkVersion", "runtimeOS")}
    require(target["name"] == "default", "Unknown build target")
    modules = [{"name": m, "srcPath": "./" + m, "targets": [{"name": "default", "applyToProducts": ["default"]}]}
               for m in ("entry", *LIBRARIES)]
    config = json.loads(original("hvigor/hvigor-config.json5"))
    require(config["dependencies"] == {}, "Only the installed SDK is supported")
    app = {"bundleName": bundle, "vendor": "inkcanvas", "versionCode": 1, "versionName": "0.0.1",
           "icon": "$media:qa", "label": "$string:app_name"}
    ability = {"name": PROBE, "srcEntry": "./ets/entryability/OfficeProbeAbility.ets", "exported": True,
               "icon": "$media:qa", "label": "$string:app_name", "startWindowIcon": "$media:qa",
               "startWindowBackground": "$color:qa_background",
               "skills": [{"entities": ["entity.system.home"], "actions": ["ohos.want.action.home"]}]}
    module = {"name": "entry", "type": "entry", "mainElement": PROBE, "deviceTypes": ["phone", "tablet", "2in1"],
              "deliveryWithInstall": True, "installationFree": False, "pages": "$profile:main_pages",
              "abilities": [ability]}
    config_files = {
        "build-profile.json5": {
            "app": {"signingConfigs": [], "products": [target], "buildModeSet": [{"name": "debug"}]},
            "modules": modules},
        "oh-package.json5": {"modelVersion": config["modelVersion"], "dependencies": {}, "devDependencies": {}},
        "hvigor/hvigor-config.json5": config,
        "AppScope/app.json5": {"app": app},
        "AppScope/resources/base/element/string.json": {
            "string": [{"name": "app_name", "value": "Office QA 仅测试"}]},
        "entry/oh-package.json5": {"name": "entry", "version": "0.0.1", "main": "", "license": "GPL-3.0",
                                   "dependencies": {f"@inkcanvas/{m}": f"file:../{m}" for m in LIBRARIES}},
        "entry/src/main/module.json5": {"module": module},
        "entry/src/main/resources/base/profile/main_pages.json": {"src": ["pages/OfficeProbe"]},
        "entry/src/main/resources/base/element/color.json": {
            "color": [{"name": "qa_background", "value": "#101E33"}]},
    }
    files = {name: canonical(data) for name, data in config_files.items()}
    files["AppScope/resources/base/media/qa.svg"] = read(HERE / "probe/qa.svg")
    files["hvigorfile.ts"] = original("hvigorfile.ts")
    files["entry/build-profile.json5"] = original("entry/build-profile.json5")
    files["entry/hvigorfile.ts"] = (b"import { hapTasks } from '@ohos/hvigor-ohos-plugin';\n"
                                   b"export default {system: hapTasks, plugins: []};\n")
    files["entry/src/main/ets/entryability/OfficeProbeAbility.ets"] = read(HERE / "probe/OfficeProbeAbility.ets")
    for module_id in LIBRARIES:
        base = HARMONY / module_id
        package = json.loads(read(base / "oh-package.json5"))
        require(package["name"] == "@inkcanvas/" + module_id and package["main"] in ("Index.ets", "Index.ts"),
                "Unexpected local module")
        for name in ("build-profile.json5", "oh-package.json5", "hvigorfile.ts", package["main"]):
            files[module_id + "/" + name] = read(base / name)
        for item in (base / "src/main").rglob("*"):
            if item.is_file() and (item.suffix in (".ts", ".ets") or item.name == "module.json5"):
                files[item.relative_to(HARMONY).as_posix()] = read(item)
    for name in PAGES:
        files[SOURCE + name] = original(SOURCE + name)
    for name in TEST_PAGES:
        files[SOURCE + name] = read(HERE / "probe" / name)

    contract = json.loads(read(ROOT / "shared/courseware/contract.json"))
    renderer = {name for group in contract["resources"].values() for name in group}
    for name in renderer:
        require(re.fullmatch(r"[\w.-]+", name) and ".." not in name, "Invalid asset name")
    for item in (HARMONY / (RAW + ASSETS)).iterdir():
        if item.name not in renderer:
            require(item.name.endswith((".LICENSE", ".ATTRIBUTION", ".SOURCE.txt")), "Unlisted renderer asset")
        files[RAW + ASSETS + item.name] = read(item)
    require(all(RAW + ASSETS + name in files for name in renderer), "Missing packaged renderer")
    for name, data in samples.items():
        files[RAW + FIXTURES + name] = data
    suite_id = hash_files(files)
    files[SOURCE + "ProbeIdentity.ts"] = (
        "export const SUITE_ID = '" + suite_id + "';\n" +
        "export const EMPTY_CLOUD = " + str(same_bundle).lower() + ";\n" +
        "export const NAMES: string[] = " + json.dumps(shared.NAMES) + ";\n").encode()
    metadata = {"suiteId": suite_id, "bundle": bundle, "fixtureHash": shared.digest(samples),
                "cases": len(rows), "pages": sum(len(row["pages"]) for row in rows),
                "rendererHash": hash_files({k: v for k, v in files.items() if k.startswith(RAW + ASSETS)})}
    return files, metadata


def isolated_output():
    require(OUT.resolve() == OUT, "Output directory must be inside this workspace")
    OUT.mkdir(parents=True, exist_ok=True)
    require(all(path.resolve() == path for path in (HAP, RECEIPT, OUT / "build.log")), "Unexpected output link")


@contextmanager
def temporary_project(files):
    isolated_output()
    work = Path(tempfile.mkdtemp(prefix="work-", dir=OUT))
    require(work.resolve() == work and work.parent == OUT, "Unexpected temporary project location")
    try:
        for name, content in files.items():
            destination = work / name
            require(destination.resolve().is_relative_to(work), "Invalid relative source path")
            destination.parent.mkdir(exist_ok=True, parents=True)
            destination.write_bytes(content)
        subprocess.run(["node", str(HERE / "local-modules.mjs")], check=True, cwd=work, timeout=30)
        yield work
    finally:
        require(work.resolve() == work and work.parent == OUT and work.name.startswith("work-"), "Unsafe work path")
        # Python 3.12+ removes junctions without traversing their contents.
        shutil.rmtree(work)


def audit(archive, files, metadata):
    names = archive.namelist()
    require(len(names) == len(set(names)), "Duplicate package members")
    meta = json.loads(archive.read("module.json"))
    app, module = meta["app"], meta["module"]
    require(app["bundleName"] == metadata["bundle"] and app["debug"] and app["versionCode"] == 1,
            "Unexpected app identifier, version or build mode")
    require(module["name"] == "entry" and module["mainElement"] == PROBE and not module.get("requestPermissions")
            and not module.get("extensionAbilities"), "Unexpected permissions or ability")
    abilities = module["abilities"]
    require(len(abilities) == 1 and abilities[0]["name"] == PROBE and
            abilities[0]["srcEntry"] == "./ets/entryability/OfficeProbeAbility.ets", "Unexpected entry ability")
    require(json.loads(archive.read("resources/base/profile/main_pages.json")) == {"src": ["pages/OfficeProbe"]},
            "The probe must contain only the test page")
    # Debug builds keep the exported identifiers used by the probe in the ABC string table.
    code = archive.read("ets/modules.abc")
    for marker in (metadata["suiteId"], PROBE, "OfficePageSource", "CoursewareSession",
                   "PdfPageSource", "OfficePdfWriter", "InkStroke"):
        require(marker.encode("ascii") in code, "Missing compiled test identity or module " + marker)
    packaged = {n for n in names if n.startswith("resources/rawfile/") and not n.endswith("/")}
    targets = {name.removeprefix("entry/src/main/"): data for name, data in files.items() if name.startswith(RAW)}
    require(packaged == set(targets), "Missing or unexpected raw files")
    for name, content in targets.items():
        require(archive.read(name) == content, "Unexpected renderer asset or Office fixture " + name)


def build(same_bundle, hvigor):
    files, metadata = setup_project(same_bundle)
    with temporary_project(files) as work:
        require(hvigor.is_file() and hvigor.name.lower() == "hvigorw.bat", "Expected the installed Harmony SDK")
        with (OUT / "build.log").open("wb") as log:
            result = subprocess.run([str(hvigor), "assembleHap", "--mode", "module", "-p", "product=default",
                                     "-p", "module=entry@default", "-p", "buildMode=debug", "--no-daemon"],
                                    stdout=log, stderr=subprocess.STDOUT, cwd=work, timeout=360,
                                    creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        require(result.returncode == 0, "Build failed. Check artifacts/current-harmony-office-device/build.log")
        outputs = list((work / "entry/build/default/outputs/default").glob("*.hap"))
        require(len(outputs) == 1 and outputs[0].name == "entry-default-unsigned.hap",
                "Only one unsigned HAP is permitted")
        with zipfile.ZipFile(outputs[0]) as archive:
            audit(archive, files, metadata)
        require(setup_project(same_bundle)[1] == metadata, "Sources changed while building")
        metadata["unsignedHap"] = sha256(outputs[0].read_bytes()).hexdigest()
        metadata["deviceTest"] = "not-run"
        outputs[0].replace(HAP)
        RECEIPT.write_bytes(canonical(metadata) + b"\n")
    print("Unsigned test-only HAP", HAP, metadata["bundle"], metadata["suiteId"])
    print("No device test has been run.")


def self_test():
    first, identity = setup_project(False)
    second, alternate = setup_project(True)
    require(identity["bundle"] == ISOLATED and alternate["bundle"] == PRODUCTION and
            alternate["suiteId"] != identity["suiteId"], "Build identity must separate the two modes")
    for items in (first, second):
        require(not json.loads(items["build-profile.json5"])["app"]["signingConfigs"], "Signing is disabled")
        entry = json.loads(items["entry/src/main/module.json5"])["module"]
        require(entry["mainElement"] == PROBE and not entry.get("requestPermissions") and
                SOURCE + "Index.ets" not in items, "Not an isolated test project")
        require(len([n for n in items if n.startswith(RAW + FIXTURES)]) == 27, "Unexpected input count")
        for name in PAGES:
            require(items[SOURCE + name] == original(SOURCE + name), "Changed production Office code")
    with temporary_project(first) as work:
        require((work / "entry/oh_modules/@inkcanvas/core").resolve() == work / "core", "Unexpected module link")
    require(not work.exists(), "Temporary project was not removed")
    print("PASS isolated project and cleanup. No build, signing or device involved.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    action = parser.add_mutually_exclusive_group(required=True)
    action.add_argument("--self-test", action="store_true")
    action.add_argument("--build", type=Path, metavar="HVIGORW")
    parser.add_argument("--empty-cloud-same-bundle", action="store_true")
    options = parser.parse_args()
    if options.self_test:
        self_test()
    else:
        build(options.empty_cloud_same_bundle, options.build)
