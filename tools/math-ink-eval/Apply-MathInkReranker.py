"""Apply a trained small candidate scorer to a fixed beam-search output."""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import statistics
import time
from pathlib import Path

import numpy as np


LEGACY_FEATURES = [
    "visual_score",
    "language_model_score",
    "token_count_log",
    "command_ratio",
    "structure_ratio",
    "candidate_rank",
    "candidate_parseable",
    "view_support",
]
MULTIVIEW_FEATURES = [
    *LEGACY_FEATURES,
    "mean_normalized_rank",
    "rank_spread",
    "mean_view_log_probability",
    "view_log_probability_spread",
    "worst_view_log_probability",
    "mean_view_score",
    "view_score_spread",
]


def candidate_features(candidate: dict, rank: int, candidate_count: int,
                       feature_names: list[str]) -> list[float]:
    tokens = candidate.get("Tokens") or []
    token_count = max(1, len(tokens))
    command_count = sum(token.startswith("\\") for token in tokens)
    structure_count = sum(token in {"{", "}", "_", "^", "[", "]"} for token in tokens)
    features = {
        "visual_score": float(candidate.get("Score", 0.0)),
        "language_model_score": float(candidate.get("LanguageModelScore", 0.0)),
        "token_count_log": math.log1p(token_count),
        "command_ratio": command_count / token_count,
        "structure_ratio": structure_count / token_count,
        "candidate_rank": rank / max(1, candidate_count - 1),
        "candidate_parseable": float(candidate.get("IsParseable", False)),
        "view_support": float(candidate.get("ViewSupport", 1)),
        "mean_normalized_rank": float(candidate.get(
            "MeanNormalizedRank", rank / max(1, candidate_count - 1)
        )),
        "rank_spread": float(candidate.get("RankSpread", 0.0)),
        "mean_view_log_probability": float(candidate.get(
            "MeanViewLogProbability", candidate.get("LanguageModelScore", 0.0)
        )),
        "view_log_probability_spread": float(candidate.get("ViewLogProbabilitySpread", 0.0)),
        "worst_view_log_probability": float(candidate.get(
            "WorstViewLogProbability", candidate.get("LanguageModelScore", 0.0)
        )),
        "mean_view_score": float(candidate.get("MeanViewScore", candidate.get("Score", 0.0))),
        "view_score_spread": float(candidate.get("ViewScoreSpread", 0.0)),
    }
    return [features[name] for name in feature_names]


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--model", required=True, type=Path)
    parser.add_argument("--predictions", required=True, type=Path)
    parser.add_argument("--parseability-report", type=Path,
                        help="score-manifest report for the same samples and candidate ordering")
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()

    model = json.loads(args.model.read_text(encoding="utf-8"))
    model_type = model.get("model")
    feature_names = model.get("featureNames", [])
    if model_type not in {
        "mathink-candidate-logistic-v1",
        "mathink-candidate-boosted-trees-v1",
        "mathink-candidate-listwise-linear-v1",
    }:
        raise ValueError("Unsupported reranker model.")
    if feature_names not in (LEGACY_FEATURES, MULTIVIEW_FEATURES):
        raise ValueError("Invalid reranker feature dimensions.")
    if model_type in {"mathink-candidate-logistic-v1", "mathink-candidate-listwise-linear-v1"}:
        means = np.asarray(model["featureMeans"], dtype=np.float64)
        scales = np.asarray(model["featureScales"], dtype=np.float64)
        weights = np.asarray(model["weights"], dtype=np.float64)
        if means.shape != scales.shape or means.shape != weights.shape or len(means) != len(feature_names):
            raise ValueError("Invalid logistic reranker feature dimensions.")

    parseability_rows = None
    if args.parseability_report:
        report = json.loads(args.parseability_report.read_text(encoding="utf-8"))
        if report.get("evaluationSplit") not in {"validation", "training-holdout"}:
            raise ValueError("Inference parseability must come from validation or a disjoint training holdout.")
        parseability_rows = {row["SampleId"]: row for row in report["results"]}

    args.output.parent.mkdir(parents=True, exist_ok=True)
    elapsed_ms = []
    with args.predictions.open(encoding="utf-8") as source, args.output.open("w", encoding="utf-8") as destination:
        for line in source:
            if not line.strip():
                continue
            started = time.perf_counter()
            row = json.loads(line)
            candidates = row.get("Candidates") or [{
                "Prediction": row["Prediction"],
                "Tokens": row.get("Tokens") or [],
                "Score": 0.0,
            }]
            if parseability_rows is not None:
                evaluation_row = parseability_rows.get(row["SampleId"])
                if evaluation_row is None or len(evaluation_row["Candidates"]) != len(candidates):
                    raise ValueError(f"Candidate parseability is missing for sample {row['SampleId']}.")
                for candidate, evaluated_candidate in zip(candidates, evaluation_row["Candidates"]):
                    candidate["IsParseable"] = bool(evaluated_candidate["IsParseable"])
            features = np.asarray([
                candidate_features(candidate, rank, len(candidates), feature_names)
                for rank, candidate in enumerate(candidates)
            ], dtype=np.float64)
            if model_type == "mathink-candidate-logistic-v1":
                standardized = (features - means) / scales
                logits = standardized @ weights + float(model["intercept"])
                probabilities = 1.0 / (1.0 + np.exp(-np.clip(logits, -35.0, 35.0)))
            elif model_type == "mathink-candidate-listwise-linear-v1":
                standardized = (features - means) / scales
                logits = standardized @ weights
                probabilities = np.exp(logits - np.max(logits))
                probabilities /= probabilities.sum()
            else:
                logits = np.asarray([
                    score_boosted_trees(feature_row, model)
                    for feature_row in features
                ], dtype=np.float64)
                probabilities = 1.0 / (1.0 + np.exp(-np.clip(logits, -35.0, 35.0)))
            for candidate, probability in zip(candidates, probabilities):
                candidate["RerankerProbability"] = float(probability)
            candidates.sort(key=lambda candidate: candidate["RerankerProbability"], reverse=True)
            best = candidates[0]
            row["Prediction"] = best["Prediction"]
            row["Tokens"] = best.get("Tokens") or []
            row["Candidates"] = candidates
            row["Reranker"] = model["model"]
            row["RerankerModelSha256"] = hashlib.sha256(args.model.read_bytes()).hexdigest()
            elapsed_ms.append((time.perf_counter() - started) * 1000)
            row["RerankerMilliseconds"] = elapsed_ms[-1]
            destination.write(json.dumps(row, ensure_ascii=False) + "\n")

    print(json.dumps({
        "model": model["model"],
        "modelSha256": hashlib.sha256(args.model.read_bytes()).hexdigest(),
        "samples": len(elapsed_ms),
        "meanRerankerMilliseconds": statistics.mean(elapsed_ms) if elapsed_ms else 0.0,
        "p95RerankerMilliseconds": float(np.percentile(elapsed_ms, 95)) if elapsed_ms else 0.0,
        "outputSha256": hashlib.sha256(args.output.read_bytes()).hexdigest(),
        "output": str(args.output.resolve()),
    }, ensure_ascii=False, indent=2))


def score_boosted_trees(features: np.ndarray, model: dict) -> float:
    score = float(model["baseLogit"])
    for tree in model["trees"]:
        node = 0
        while tree["childrenLeft"][node] >= 0:
            feature_index = tree["feature"][node]
            if features[feature_index] <= tree["threshold"][node]:
                node = tree["childrenLeft"][node]
            else:
                node = tree["childrenRight"][node]
        score += float(model["learningRate"]) * tree["value"][node]
    return score


if __name__ == "__main__":
    main()
