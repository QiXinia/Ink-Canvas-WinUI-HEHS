"""Prepare audited train and fixed-validation manifests without reading test data."""

from __future__ import annotations

import argparse
import hashlib
import json
import re
from pathlib import Path

try:
    from lxml import etree as ET
except ImportError:
    import xml.etree.ElementTree as ET


INKML_NAMESPACE = "{http://www.w3.org/2003/InkML}"
SAMPLE_ID_PATTERN = re.compile(r"^[0-9a-f]{16}$")
EXPECTED_VALIDATION_SHA256 = "8d34efe0ea5837d8a8cbb211facd882a0ad65be3fef7b7b05d4c3339fa1c6db0"
ARCHIVE_SHA256 = "f1977f120b0efa8abf715ac544b0596b213b099133da99b5e64f946730929269"


def normalized_label(path: Path) -> str:
    root = ET.parse(path).getroot()
    for annotation in root.findall(f"{INKML_NAMESPACE}annotation"):
        if annotation.attrib.get("type") == "normalizedLabel":
            return (annotation.text or "").strip()
    raise ValueError(f"InkML sample has no normalizedLabel annotation: {path}")


def manifest_entry(path: Path, source: str, label: str) -> dict[str, str]:
    sample_id = path.stem
    if not SAMPLE_ID_PATTERN.fullmatch(sample_id):
        raise ValueError(f"Unexpected MathWriting sample ID: {path.name}")
    label_hash = hashlib.sha256(f"{label}\n{sample_id}".encode("utf-8")).hexdigest()
    return {"SampleId": sample_id, "Source": source, "LabelHash": label_hash}


def write_manifest(entries: list[dict[str, str]], path: Path) -> str:
    entries.sort(key=lambda entry: entry["SampleId"])
    serialized = "\r\n".join(
        json.dumps(entry, ensure_ascii=False, separators=(",", ":"))
        for entry in entries
    ) + "\r\n"
    payload = serialized.encode("utf-8")
    path.write_bytes(payload)
    return hashlib.sha256(payload).hexdigest()


def entries_for_split(dataset_root: Path, source: str,
                      labels_cache_output=None) -> list[dict[str, str]]:
    split_root = dataset_root / source
    if not split_root.is_dir():
        raise FileNotFoundError(f"MathWriting split not found: {split_root}")
    paths = sorted(split_root.glob("*.inkml"), key=lambda path: path.name)
    if not paths:
        raise ValueError(f"MathWriting split contains no InkML files: {split_root}")

    entries: list[dict[str, str]] = []
    for index, path in enumerate(paths, start=1):
        label = normalized_label(path)
        entries.append(manifest_entry(path, source, label))
        if labels_cache_output is not None:
            labels_cache_output.write(json.dumps({
                "SampleId": path.stem,
                "Source": source,
                "Label": label,
            }, ensure_ascii=False, separators=(",", ":")) + "\n")
        if index % 10_000 == 0:
            print(f"{source}: read {index}/{len(paths)} InkML labels", flush=True)
    return entries


def main() -> None:
    parser = argparse.ArgumentParser(
        description="Create train and fixed-validation manifests. The test split is not opened."
    )
    parser.add_argument("--dataset-root", required=True, type=Path)
    parser.add_argument("--fixed-validation-manifest", required=True, type=Path)
    parser.add_argument("--output-directory", required=True, type=Path)
    parser.add_argument("--exclude-synthetic", action="store_true",
                        help="train from the official train split only")
    parser.add_argument("--expected-validation-sha256", default=EXPECTED_VALIDATION_SHA256)
    parser.add_argument("--archive-sha256", default=ARCHIVE_SHA256)
    args = parser.parse_args()

    dataset_root = args.dataset_root.resolve()
    fixed_validation_path = args.fixed_validation_manifest.resolve()
    output_directory = args.output_directory.resolve()
    if not fixed_validation_path.is_file():
        raise FileNotFoundError(f"Fixed validation manifest not found: {fixed_validation_path}")
    fixed_validation_sha256 = hashlib.sha256(fixed_validation_path.read_bytes()).hexdigest()
    if fixed_validation_sha256 != args.expected_validation_sha256:
        raise ValueError(
            "The supplied fixed-validation manifest does not match the expected hash: "
            f"{fixed_validation_sha256}"
        )
    output_directory.mkdir(parents=True, exist_ok=True)

    labels_cache_path = output_directory / "normalized-training-labels.jsonl"
    with labels_cache_path.open("w", encoding="utf-8", newline="\n") as labels_cache_output:
        training_entries = entries_for_split(dataset_root, "train", labels_cache_output)
        if not args.exclude_synthetic:
            training_entries.extend(entries_for_split(dataset_root, "synthetic", labels_cache_output))
    training_manifest_path = output_directory / "expressions-train.jsonl"
    training_manifest_sha256 = write_manifest(training_entries, training_manifest_path)

    validation_entries = entries_for_split(dataset_root, "valid")
    validation_manifest_path = output_directory / "expressions-validation.jsonl"
    validation_manifest_sha256 = write_manifest(validation_entries, validation_manifest_path)
    if validation_manifest_sha256 != fixed_validation_sha256:
        raise ValueError(
            "Extracted valid InkML does not reproduce the fixed validation manifest: "
            f"{validation_manifest_sha256}"
        )

    training_sources = ["train"] if args.exclude_synthetic else ["train", "synthetic"]
    source_counts = {
        source: sum(entry["Source"] == source for entry in training_entries)
        for source in training_sources
    }
    audit = {
        "dataset": "Google MathWriting 2024",
        "license": "CC BY-NC-SA 4.0",
        "archiveSha256": args.archive_sha256.lower(),
        "trainingSamples": len(training_entries),
        "trainingSourceCounts": source_counts,
        "syntheticExcluded": args.exclude_synthetic,
        "trainingManifestSha256": training_manifest_sha256,
        "trainingManifestBytes": training_manifest_path.stat().st_size,
        "trainingLabelsCacheSha256": hashlib.sha256(labels_cache_path.read_bytes()).hexdigest(),
        "trainingLabelsCacheBytes": labels_cache_path.stat().st_size,
        "validationSamples": len(validation_entries),
        "validationManifestSha256": validation_manifest_sha256,
        "validationManifestBytes": validation_manifest_path.stat().st_size,
        "fixedValidationManifestSha256": fixed_validation_sha256,
        "testSplitRead": False,
    }
    audit_path = output_directory / "dataset-audit.json"
    audit_path.write_text(json.dumps(audit, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(audit, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
