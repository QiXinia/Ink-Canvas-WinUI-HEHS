"""Use a second rendering only for low-margin beam predictions."""

from __future__ import annotations

import argparse
import hashlib
import json
import math
from pathlib import Path


def read_rows(path: Path) -> dict[str, dict]:
    rows = {}
    for line in path.read_text(encoding="utf-8").splitlines():
        if not line.strip():
            continue
        row = json.loads(line)
        sample_id = row["SampleId"]
        if sample_id in rows:
            raise ValueError(f"Duplicate sample {sample_id} in {path}")
        rows[sample_id] = row
    if not rows:
        raise ValueError(f"No predictions found in {path}")
    return rows


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--single-view", required=True, type=Path,
                        help="single-view candidates after language-model reranking")
    parser.add_argument("--multi-view", required=True, type=Path,
                        help="fused multi-view candidates after the same language-model reranking")
    parser.add_argument("--confidence-source", required=True, type=Path,
                        help="unreranked single-view beam used for the visual confidence margin")
    parser.add_argument("--threshold", required=True, type=float)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    if not math.isfinite(args.threshold) or args.threshold < 0:
        raise ValueError("Threshold must be finite and nonnegative.")

    single_rows = read_rows(args.single_view)
    multi_rows = read_rows(args.multi_view)
    confidence_rows = read_rows(args.confidence_source)
    sample_ids = set(single_rows)
    if set(multi_rows) != sample_ids or set(confidence_rows) != sample_ids:
        raise ValueError("All view files must contain the same sample IDs.")

    archive_hashes = {
        row.get("ModelArchiveSha256")
        for rows in (single_rows, multi_rows, confidence_rows)
        for row in rows.values()
    }
    if len(archive_hashes) != 1:
        raise ValueError("All view files must use the same model archive.")

    args.output.parent.mkdir(parents=True, exist_ok=True)
    alternate_count = 0
    with args.output.open("w", encoding="utf-8") as destination:
        for sample_id in sorted(sample_ids):
            confidence_candidates = confidence_rows[sample_id].get("Candidates") or []
            if len(confidence_candidates) < 2:
                margin = 0.0
            else:
                scores = [float(candidate.get("Score", 0.0)) for candidate in confidence_candidates]
                margin = max(scores) - sorted(scores, reverse=True)[1]
            use_alternate = margin <= args.threshold
            selected = multi_rows[sample_id] if use_alternate else single_rows[sample_id]
            output = dict(selected)
            output["Model"] = "Professor Euler MathWriting m6 ONNX with adaptive secondary rendering"
            output["ConfidenceMargin"] = margin
            output["AlternateViewUsed"] = use_alternate
            output["AdaptiveViewThreshold"] = args.threshold
            if use_alternate:
                output["Milliseconds"] = (
                    float(single_rows[sample_id].get("Milliseconds", 0.0))
                    + max(0.0, float(multi_rows[sample_id].get("Milliseconds", 0.0))
                          - float(single_rows[sample_id].get("Milliseconds", 0.0)))
                )
                alternate_count += 1
            destination.write(json.dumps(output, ensure_ascii=False) + "\n")

    print(json.dumps({
        "threshold": args.threshold,
        "samples": len(sample_ids),
        "alternateViewSamples": alternate_count,
        "alternateViewRate": alternate_count / len(sample_ids),
        "outputSha256": hashlib.sha256(args.output.read_bytes()).hexdigest(),
        "output": str(args.output.resolve()),
    }, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
