"""Extract a fixed synthetic MathWriting vector-stroke subset without opening holdout splits."""

from __future__ import annotations

import argparse
import hashlib
import heapq
import json
import re
import subprocess
from pathlib import Path


ARCHIVE_SHA256 = "f1977f120b0efa8abf715ac544b0596b213b099133da99b5e64f946730929269"
SAMPLE_SEED = "mathwriting-2024-glyph-synthetic-v1"
SYNTHETIC_PATTERN = re.compile(r"^(?P<prefix>(?:[^/]+/)*)synthetic/(?P<sample>[0-9a-f]{16})\.inkml$")


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as source:
        for chunk in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--archive", required=True, type=Path)
    parser.add_argument("--output-root", required=True, type=Path)
    parser.add_argument("--sample-count", type=int, default=20000)
    args = parser.parse_args()
    if args.sample_count < 1:
        raise ValueError("--sample-count must be positive")
    archive = args.archive.resolve()
    archive_sha256 = sha256_file(archive)
    if archive_sha256 != ARCHIVE_SHA256:
        raise ValueError(f"Unexpected MathWriting archive hash: {archive_sha256}")

    command = subprocess.Popen(
        ["tar.exe", "-tzf", str(archive)],
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        text=True,
        encoding="utf-8",
        errors="replace",
    )
    selected: list[tuple[int, str, str]] = []
    prefix_values: set[str] = set()
    archive_synthetic_files = 0
    if command.stdout is None:
        raise RuntimeError("tar.exe did not provide a file-list stream")
    for raw_line in command.stdout:
        entry = raw_line.strip()
        match = SYNTHETIC_PATTERN.fullmatch(entry)
        if match is None:
            continue
        archive_synthetic_files += 1
        prefix = match.group("prefix")
        sample_id = match.group("sample")
        prefix_values.add(prefix)
        key_material = f"{SAMPLE_SEED}\n{sample_id}"
        key = int.from_bytes(hashlib.sha256(key_material.encode("utf-8")).digest(), "big")
        heap_entry = (-key, sample_id, entry)
        if len(selected) < args.sample_count:
            heapq.heappush(selected, heap_entry)
        elif key < -selected[0][0]:
            heapq.heapreplace(selected, heap_entry)

    return_code = command.wait()
    stderr = command.stderr.read() if command.stderr is not None else ""
    if return_code != 0:
        raise RuntimeError(f"tar.exe listing failed with exit code {return_code}: {stderr}")
    if len(prefix_values) != 1 or len(selected) < args.sample_count:
        raise ValueError(
            f"Expected one safe dataset root and {args.sample_count} samples, "
            f"found prefixes={len(prefix_values)} selected={len(selected)}"
        )
    prefix = next(iter(prefix_values))
    if ".." in Path(prefix).parts or prefix.startswith("/"):
        raise ValueError("Unsafe archive dataset prefix")

    output_root = args.output_root.resolve()
    dataset_root = output_root / prefix.rstrip("/")
    synthetic_directory = dataset_root / "synthetic"
    synthetic_directory.mkdir(parents=True, exist_ok=True)
    selected.sort(key=lambda item: item[1])
    selected_paths = [entry for _, _, entry in selected]
    manifest_path = output_root / "synthetic-inkml-manifest.jsonl"
    manifest_payload = "".join(
        json.dumps({"SampleId": sample_id, "Source": "synthetic"}, separators=(",", ":")) + "\n"
        for _, sample_id, _ in selected
    ).encode("utf-8")
    manifest_path.write_bytes(manifest_payload)

    extraction_list = output_root / ".synthetic-inkml-extraction-list.txt"
    try:
        extraction_list.write_text("\n".join(selected_paths) + "\n", encoding="utf-8")
        extraction = subprocess.run(
            ["tar.exe", "-xzf", str(archive), "-C", str(output_root), "-T", str(extraction_list)],
            check=False,
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
        )
    finally:
        extraction_list.unlink(missing_ok=True)
    if extraction.returncode != 0:
        raise RuntimeError(
            f"tar.exe extraction failed with exit code {extraction.returncode}: {extraction.stderr}"
        )

    extracted_count = sum(1 for _ in synthetic_directory.glob("*.inkml"))
    if extracted_count != args.sample_count:
        raise RuntimeError(f"Expected {args.sample_count} extracted InkML files, found {extracted_count}")

    audit = {
        "dataset": "Google MathWriting 2024",
        "license": "CC BY-NC-SA 4.0",
        "archiveSha256": archive_sha256,
        "selectionSeed": SAMPLE_SEED,
        "archiveSyntheticInkMlFiles": archive_synthetic_files,
        "syntheticInkMlFilesSelected": len(selected_paths),
        "syntheticInkMlFilesExtracted": extracted_count,
        "syntheticManifestSha256": hashlib.sha256(manifest_payload).hexdigest(),
        "sourceDirectory": prefix.rstrip("/") + "/synthetic",
        "validationSplitRead": False,
        "testSplitRead": False,
    }
    (output_root / "synthetic-extraction-audit.json").write_text(
        json.dumps(audit, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )
    print(json.dumps(audit, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
