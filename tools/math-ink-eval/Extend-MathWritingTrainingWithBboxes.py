"""Add a stable synthetic formula-label sample from MathWriting bbox metadata."""

from __future__ import annotations

import argparse
import hashlib
import heapq
import json
import gzip
from pathlib import Path


DEFAULT_ARCHIVE_SHA256 = "f1977f120b0efa8abf715ac544b0596b213b099133da99b5e64f946730929269"
DEFAULT_SAMPLE_SEED = "mathwriting-synthetic-bboxes-v1"


def read_bytes(path: Path) -> bytes:
    if path.suffix.lower() == ".gz":
        with gzip.open(path, "rb") as source:
            return source.read()
    return path.read_bytes()


def sha256_file(path: Path) -> str:
    return hashlib.sha256(read_bytes(path)).hexdigest()


def select_synthetic_labels(path: Path, archive_sha256: str,
                            sample_count: int) -> tuple[int, list[dict[str, str]]]:
    selected: list[tuple[int, int, str, str]] = []
    row_count = 0
    with path.open(encoding="utf-8") as source:
        for row_index, line in enumerate(source):
            if not line.strip():
                continue
            row_count += 1
            label = (json.loads(line).get("normalizedLabel") or "").strip()
            if not label:
                continue
            key_material = f"{DEFAULT_SAMPLE_SEED}\n{archive_sha256}\n{row_index}\n{label}"
            selection_key = hashlib.sha256(key_material.encode("utf-8")).hexdigest()
            sample_id = hashlib.sha256(
                f"{DEFAULT_SAMPLE_SEED}-id\n{selection_key}\n{label}".encode("utf-8")
            ).hexdigest()[:16]
            key_value = int(selection_key, 16)
            candidate = (-key_value, row_index, sample_id, label)
            if len(selected) < sample_count:
                heapq.heappush(selected, candidate)
            elif key_value < -selected[0][0]:
                heapq.heapreplace(selected, candidate)

    if len(selected) < sample_count:
        raise ValueError(
            f"Synthetic bbox file has {len(selected)} labeled formulas, fewer than "
            f"the requested {sample_count}."
        )
    selected.sort(key=lambda item: item[2])
    return row_count, [
        {"SampleId": sample_id, "Source": "synthetic-bboxes", "Label": label}
        for _, _, sample_id, label in selected
    ]


def main() -> None:
    parser = argparse.ArgumentParser(
        description="Extend a train-only manifest with a fixed synthetic bbox-label sample."
    )
    parser.add_argument("--base-manifest", required=True, type=Path)
    parser.add_argument("--base-labels-cache", required=True, type=Path)
    parser.add_argument("--synthetic-bboxes", required=True, type=Path)
    parser.add_argument("--output-directory", required=True, type=Path)
    parser.add_argument("--archive-sha256", default=DEFAULT_ARCHIVE_SHA256)
    parser.add_argument("--sample-count", type=int, default=5000)
    args = parser.parse_args()
    if args.sample_count < 1:
        raise ValueError("Sample count must be positive.")
    for path in (args.base_manifest, args.base_labels_cache, args.synthetic_bboxes):
        if not path.is_file():
            raise FileNotFoundError(path)

    archive_sha256 = args.archive_sha256.lower()
    bbox_sha256 = sha256_file(args.synthetic_bboxes)
    bbox_row_count, synthetic_rows = select_synthetic_labels(
        args.synthetic_bboxes,
        archive_sha256,
        args.sample_count,
    )

    base_manifest_bytes = read_bytes(args.base_manifest)
    base_label_cache_bytes = read_bytes(args.base_labels_cache)
    base_manifest_rows = [
        json.loads(line)
        for line in base_manifest_bytes.decode("utf-8").splitlines()
        if line.strip()
    ]
    base_ids = {row["SampleId"] for row in base_manifest_rows}
    if len(base_ids) != len(base_manifest_rows):
        raise ValueError("Base training manifest contains duplicate sample IDs.")
    selected_ids = {row["SampleId"] for row in synthetic_rows}
    if base_ids.intersection(selected_ids):
        raise ValueError("Synthetic bbox sample IDs collide with the base training manifest.")

    manifest_extension = "".join(
        json.dumps({
            "SampleId": row["SampleId"],
            "Source": row["Source"],
            "LabelHash": hashlib.sha256(
                f"{row['Label']}\n{row['SampleId']}".encode("utf-8")
            ).hexdigest(),
        }, separators=(",", ":")) + "\r\n"
        for row in synthetic_rows
    ).encode("utf-8")
    labels_extension = "".join(
        json.dumps(row, ensure_ascii=False, separators=(",", ":")) + "\n"
        for row in synthetic_rows
    ).encode("utf-8")

    if base_manifest_bytes and not base_manifest_bytes.endswith(b"\n"):
        base_manifest_bytes += b"\r\n"
    if base_label_cache_bytes and not base_label_cache_bytes.endswith(b"\n"):
        base_label_cache_bytes += b"\n"
    combined_manifest = base_manifest_bytes + manifest_extension
    combined_label_cache = base_label_cache_bytes + labels_extension

    output_directory = args.output_directory.resolve()
    output_directory.mkdir(parents=True, exist_ok=True)
    manifest_path = output_directory / "expressions-train.jsonl"
    labels_cache_path = output_directory / "normalized-training-labels.jsonl"
    manifest_path.write_bytes(combined_manifest)
    labels_cache_path.write_bytes(combined_label_cache)

    audit = {
        "dataset": "Google MathWriting 2024",
        "license": "CC BY-NC-SA 4.0",
        "archiveSha256": archive_sha256,
        "baseTrainingSamples": len(base_manifest_rows),
        "baseTrainingManifestSha256": hashlib.sha256(base_manifest_bytes).hexdigest(),
        "baseLabelsCacheSha256": hashlib.sha256(base_label_cache_bytes).hexdigest(),
        "syntheticBboxSourceSha256": bbox_sha256,
        "syntheticBboxRowsScanned": bbox_row_count,
        "syntheticBboxSamplingSeed": DEFAULT_SAMPLE_SEED,
        "syntheticBboxSamplesSelected": len(synthetic_rows),
        "trainingSamples": len(base_manifest_rows) + len(synthetic_rows),
        "trainingSourceCounts": {
            "train": len(base_manifest_rows),
            "synthetic-bboxes": len(synthetic_rows),
        },
        "trainingManifestSha256": hashlib.sha256(combined_manifest).hexdigest(),
        "trainingLabelsCacheSha256": hashlib.sha256(combined_label_cache).hexdigest(),
        "trainingManifestBytes": len(combined_manifest),
        "trainingLabelsCacheBytes": len(combined_label_cache),
        "testSplitRead": False,
    }
    (output_directory / "dataset-audit.json").write_text(
        json.dumps(audit, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )
    print(json.dumps(audit, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
