"""Rescore a fixed beam with a tunable length penalty."""

from __future__ import annotations

import argparse
import json
import math
from pathlib import Path


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--predictions", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--power", type=float, required=True)
    args = parser.parse_args()
    if not math.isfinite(args.power) or args.power < 0:
        raise ValueError("Length penalty power must be finite and nonnegative.")

    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.predictions.open(encoding="utf-8") as source, args.output.open("w", encoding="utf-8") as destination:
        for line in source:
            if not line.strip():
                continue
            row = json.loads(line)
            candidates = row.get("Candidates") or [{
                "Prediction": row["Prediction"],
                "Tokens": row.get("Tokens") or [],
                "Score": 0.0,
            }]
            for candidate in candidates:
                token_count = len(candidate.get("Tokens") or [])
                candidate["LengthRerankScore"] = candidate["Score"] * max(1, token_count + 1) ** (1 - args.power)
            candidates.sort(key=lambda candidate: candidate["LengthRerankScore"], reverse=True)
            best = candidates[0]
            row["Prediction"] = best["Prediction"]
            row["Tokens"] = best.get("Tokens") or []
            row["Candidates"] = candidates
            row["Reranker"] = "length-penalty-v1"
            row["LengthPenaltyPower"] = args.power
            destination.write(json.dumps(row, ensure_ascii=False) + "\n")

    print(json.dumps({
        "reranker": "length-penalty-v1",
        "power": args.power,
        "output": str(args.output.resolve()),
    }, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
