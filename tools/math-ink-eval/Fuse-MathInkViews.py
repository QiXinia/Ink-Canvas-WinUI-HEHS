"""Merge beam candidates from multiple renderings of the same vector ink."""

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


def log_probabilities(candidates: list[dict], temperature: float) -> list[float]:
    scores = [float(candidate.get("Score", 0.0)) for candidate in candidates]
    peak = max(scores)
    scaled = [(score - peak) / temperature for score in scores]
    normalizer = peak / temperature + math.log(sum(math.exp(value) for value in scaled))
    return [score / temperature - normalizer for score in scores]


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--predictions", required=True, nargs="+", type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--temperature", type=float, default=0.05)
    parser.add_argument("--scoring", choices=("probability", "mean-score"), default="probability")
    parser.add_argument("--support-bonus", type=float, default=0.05)
    args = parser.parse_args()
    if not math.isfinite(args.temperature) or args.temperature <= 0:
        raise ValueError("Temperature must be finite and positive.")
    if not math.isfinite(args.support_bonus):
        raise ValueError("Support bonus must be finite.")
    if len(args.predictions) < 2:
        raise ValueError("At least two prediction files are required.")

    view_rows = [read_rows(path) for path in args.predictions]
    sample_ids = set(view_rows[0])
    if any(set(rows) != sample_ids for rows in view_rows[1:]):
        raise ValueError("Prediction views must contain the same sample IDs.")

    archive_hashes = {
        row.get("ModelArchiveSha256")
        for rows in view_rows
        for row in rows.values()
    }
    if len(archive_hashes) != 1:
        raise ValueError("Prediction views must use the same model archive.")

    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("w", encoding="utf-8") as destination:
        for sample_id in sorted(sample_ids):
            candidates_by_tokens: dict[tuple[str, ...], dict] = {}
            latency_ms = 0.0
            render_views = []

            for view_index, rows in enumerate(view_rows):
                row = rows[sample_id]
                latency_ms += float(row.get("Milliseconds", 0.0))
                render_views.append({
                    "symbolPx": row.get("RenderSymbolPx"),
                    "pen": row.get("RenderPen"),
                })
                candidates = row.get("Candidates") or [{
                    "Prediction": row["Prediction"],
                    "Tokens": row.get("Tokens") or [],
                    "Score": 0.0,
                }]
                view_log_probabilities = log_probabilities(candidates, args.temperature)
                for rank, (candidate, log_probability) in enumerate(
                    zip(candidates, view_log_probabilities)
                ):
                    tokens = tuple(candidate.get("Tokens") or [])
                    aggregate = candidates_by_tokens.setdefault(tokens, {
                        "Prediction": candidate["Prediction"],
                        "Tokens": list(tokens),
                        "Scores": [],
                        "LogProbabilities": [],
                        "Ranks": [],
                        "NormalizedRanks": [],
                        "Views": [],
                    })
                    aggregate["Scores"].append(float(candidate.get("Score", 0.0)))
                    aggregate["LogProbabilities"].append(log_probability)
                    aggregate["Ranks"].append(rank)
                    aggregate["NormalizedRanks"].append(rank / max(1, len(candidates) - 1))
                    aggregate["Views"].append(view_index)

            fused = []
            for candidate in candidates_by_tokens.values():
                probability_sum = sum(math.exp(value) for value in candidate["LogProbabilities"])
                support = len(candidate["Views"])
                if args.scoring == "probability":
                    fused_score = math.log(max(probability_sum / len(view_rows), 1e-12))
                else:
                    mean_score = sum(candidate["Scores"]) / len(candidate["Scores"])
                    fused_score = mean_score + args.support_bonus * (support - 1)
                normalized_ranks = candidate["NormalizedRanks"]
                view_log_probabilities = candidate["LogProbabilities"]
                view_scores = candidate["Scores"]
                mean_normalized_rank = sum(normalized_ranks) / support
                rank_spread = math.sqrt(sum(
                    (rank - mean_normalized_rank) ** 2 for rank in normalized_ranks
                ) / support)
                mean_view_log_probability = sum(view_log_probabilities) / support
                view_log_probability_spread = math.sqrt(sum(
                    (value - mean_view_log_probability) ** 2
                    for value in view_log_probabilities
                ) / support)
                mean_view_score = sum(view_scores) / support
                view_score_spread = math.sqrt(sum(
                    (value - mean_view_score) ** 2 for value in view_scores
                ) / support)
                fused.append({
                    "Prediction": candidate["Prediction"],
                    "Tokens": candidate["Tokens"],
                    "Score": fused_score,
                    "ViewSupport": support,
                    "MeanRank": sum(candidate["Ranks"]) / len(candidate["Ranks"]),
                    "MeanNormalizedRank": mean_normalized_rank,
                    "RankSpread": rank_spread,
                    "MeanViewLogProbability": mean_view_log_probability,
                    "ViewLogProbabilitySpread": view_log_probability_spread,
                    "WorstViewLogProbability": min(view_log_probabilities),
                    "MeanViewScore": mean_view_score,
                    "ViewScoreSpread": view_score_spread,
                })
            fused.sort(key=lambda candidate: candidate["Score"], reverse=True)

            first = view_rows[0][sample_id]
            row = dict(first)
            row["Prediction"] = fused[0]["Prediction"]
            row["Tokens"] = fused[0]["Tokens"]
            row["Candidates"] = fused
            row["Milliseconds"] = latency_ms
            row["Model"] = "Professor Euler MathWriting m6 ONNX with multi-view candidate fusion"
            row["RenderViews"] = render_views
            row["ViewFusion"] = args.scoring
            row["ViewFusionTemperature"] = args.temperature
            row["ViewSupportBonus"] = args.support_bonus
            destination.write(json.dumps(row, ensure_ascii=False) + "\n")

    print(json.dumps({
        "views": [str(path.resolve()) for path in args.predictions],
        "temperature": args.temperature,
        "scoring": args.scoring,
        "supportBonus": args.support_bonus,
        "samples": len(sample_ids),
        "predictionSha256": hashlib.sha256(args.output.read_bytes()).hexdigest(),
        "output": str(args.output.resolve()),
    }, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
