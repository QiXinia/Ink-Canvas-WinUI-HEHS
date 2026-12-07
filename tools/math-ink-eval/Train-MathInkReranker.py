"""Train a small candidate scorer from labeled beam-search candidates."""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import random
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


def file_sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as source:
        for chunk in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def candidate_features(candidate: dict, rank: int, candidate_count: int,
                       candidate_parseable: bool,
                       feature_names: list[str] = LEGACY_FEATURES) -> list[float]:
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
        "candidate_parseable": float(candidate_parseable),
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


def read_json_lines(path: Path) -> dict[str, dict]:
    rows = {}
    for line in path.read_text(encoding="utf-8").splitlines():
        if not line.strip():
            continue
        row = json.loads(line)
        if row["SampleId"] in rows:
            raise ValueError(f"Duplicate sample {row['SampleId']} in {path}")
        rows[row["SampleId"]] = row
    return rows


def fit_logistic(features: np.ndarray, labels: np.ndarray, epochs: int,
                 batch_size: int, learning_rate: float, regularization: float,
                 seed: int) -> tuple[np.ndarray, float, list[float]]:
    mean = features.mean(axis=0)
    scale = features.std(axis=0)
    scale[scale < 1e-8] = 1.0
    standardized = (features - mean) / scale
    weights = np.zeros(standardized.shape[1], dtype=np.float64)
    positive_rate = float(labels.mean())
    intercept = math.log(positive_rate / max(1e-8, 1.0 - positive_rate))
    first_moment_weights = np.zeros_like(weights)
    second_moment_weights = np.zeros_like(weights)
    first_moment_intercept = 0.0
    second_moment_intercept = 0.0
    beta_one, beta_two = 0.9, 0.999
    epsilon = 1e-8
    generator = random.Random(seed)
    indices = list(range(len(labels)))
    step = 0
    epoch_losses = []

    for _ in range(epochs):
        generator.shuffle(indices)
        for start in range(0, len(indices), batch_size):
            batch_indices = indices[start:start + batch_size]
            batch_features = standardized[batch_indices]
            batch_labels = labels[batch_indices]
            logits = np.clip(batch_features @ weights + intercept, -35.0, 35.0)
            probabilities = 1.0 / (1.0 + np.exp(-logits))
            error = probabilities - batch_labels
            gradient_weights = batch_features.T @ error / len(batch_indices) + regularization * weights
            gradient_intercept = float(error.mean())

            step += 1
            first_moment_weights = beta_one * first_moment_weights + (1.0 - beta_one) * gradient_weights
            second_moment_weights = beta_two * second_moment_weights + (1.0 - beta_two) * gradient_weights**2
            first_moment_intercept = beta_one * first_moment_intercept + (1.0 - beta_one) * gradient_intercept
            second_moment_intercept = beta_two * second_moment_intercept + (1.0 - beta_two) * gradient_intercept**2
            corrected_weights = first_moment_weights / (1.0 - beta_one**step)
            corrected_square_weights = second_moment_weights / (1.0 - beta_two**step)
            corrected_intercept = first_moment_intercept / (1.0 - beta_one**step)
            corrected_square_intercept = second_moment_intercept / (1.0 - beta_two**step)
            weights -= learning_rate * corrected_weights / (np.sqrt(corrected_square_weights) + epsilon)
            intercept -= learning_rate * corrected_intercept / (math.sqrt(corrected_square_intercept) + epsilon)

        logits = np.clip(standardized @ weights + intercept, -35.0, 35.0)
        probabilities = np.clip(1.0 / (1.0 + np.exp(-logits)), 1e-8, 1.0 - 1e-8)
        loss = -np.mean(labels * np.log(probabilities) + (1.0 - labels) * np.log(1.0 - probabilities))
        loss += 0.5 * regularization * float(weights @ weights)
        epoch_losses.append(float(loss))

    return weights, intercept, epoch_losses


def fit_boosted_trees(features: np.ndarray, labels: np.ndarray, seed: int,
                      estimators: int, learning_rate: float, max_depth: int,
                      minimum_samples_per_leaf: int, subsample: float):
    from sklearn.ensemble import GradientBoostingClassifier

    classifier = GradientBoostingClassifier(
        loss="log_loss",
        n_estimators=estimators,
        learning_rate=learning_rate,
        max_depth=max_depth,
        min_samples_leaf=minimum_samples_per_leaf,
        subsample=subsample,
        random_state=seed,
    )
    classifier.fit(features, labels)
    trees = []
    for estimator_row in classifier.estimators_:
        tree = estimator_row[0].tree_
        trees.append({
            "childrenLeft": tree.children_left.tolist(),
            "childrenRight": tree.children_right.tolist(),
            "feature": tree.feature.tolist(),
            "threshold": tree.threshold.tolist(),
            "value": tree.value[:, 0, 0].tolist(),
        })
    positive_rate = float(labels.mean())
    base_logit = math.log(positive_rate / max(1e-8, 1.0 - positive_rate))
    return base_logit, trees, classifier.train_score_.astype(float).tolist()


def fit_listwise_linear(features: np.ndarray, groups: list[tuple[np.ndarray, np.ndarray]],
                        max_iterations: int, regularization: float
                        ) -> tuple[np.ndarray, np.ndarray, np.ndarray, list[float]]:
    from scipy.optimize import minimize
    from scipy.special import logsumexp

    means = features.mean(axis=0)
    scales = features.std(axis=0)
    scales[scales < 1e-8] = 1.0
    standardized_groups = [((group - means) / scales, positive) for group, positive in groups]
    def objective(weights: np.ndarray) -> tuple[float, np.ndarray]:
        loss = 0.0
        gradient = np.zeros_like(weights)
        for group, positive in standardized_groups:
            scores = group @ weights
            positive_scores = scores[positive]
            loss += float(logsumexp(scores) - logsumexp(positive_scores))
            all_probabilities = np.exp(scores - logsumexp(scores))
            positive_probabilities = np.exp(positive_scores - logsumexp(positive_scores))
            gradient += group.T @ all_probabilities - group[positive].T @ positive_probabilities

        group_count = len(standardized_groups)
        loss = loss / group_count + 0.5 * regularization * float(weights @ weights)
        gradient = gradient / group_count + regularization * weights
        return loss, gradient

    loss_history = [objective(np.zeros(features.shape[1], dtype=np.float64))[0]]
    result = minimize(
        objective,
        np.zeros(features.shape[1], dtype=np.float64),
        method="L-BFGS-B",
        jac=True,
        callback=lambda weights: loss_history.append(objective(weights)[0]),
        options={"maxiter": max_iterations, "ftol": 1e-9},
    )
    if not result.success and result.status not in (1,):
        raise RuntimeError(f"Listwise optimizer failed: {result.message}")
    if not math.isclose(loss_history[-1], float(result.fun)):
        loss_history.append(float(result.fun))
    return means, scales, result.x, loss_history


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--predictions", required=True, nargs="+", type=Path)
    parser.add_argument("--labels", required=True, nargs="+", type=Path,
                        help="paired score-manifest training reports with per-candidate exact labels")
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--epochs", type=int, default=80)
    parser.add_argument("--algorithm", choices=("logistic", "gradient-boosted-trees", "listwise-linear"), default="logistic")
    parser.add_argument("--target", choices=("latex", "mathml"), default="latex",
                        help="train exact LaTeX token recognition or parser-canonical MathML matching")
    parser.add_argument("--feature-set", choices=("legacy", "multiview"), default="legacy")
    parser.add_argument("--batch-size", type=int, default=512)
    parser.add_argument("--learning-rate", type=float, default=0.03)
    parser.add_argument("--regularization", type=float, default=0.02)
    parser.add_argument("--seed", type=int, default=20261201)
    parser.add_argument("--tree-count", type=int, default=64)
    parser.add_argument("--tree-learning-rate", type=float, default=0.05)
    parser.add_argument("--tree-max-depth", type=int, default=2)
    parser.add_argument("--tree-minimum-samples-per-leaf", type=int, default=40)
    parser.add_argument("--tree-subsample", type=float, default=0.8)
    args = parser.parse_args()
    feature_names = MULTIVIEW_FEATURES if args.feature_set == "multiview" else LEGACY_FEATURES
    if args.epochs < 1 or args.batch_size < 1:
        raise ValueError("Epochs and batch size must be positive.")
    if not math.isfinite(args.learning_rate) or args.learning_rate <= 0:
        raise ValueError("Learning rate must be finite and positive.")
    if not math.isfinite(args.regularization) or args.regularization < 0:
        raise ValueError("Regularization must be finite and nonnegative.")
    if args.tree_count < 1 or args.tree_max_depth < 1 or args.tree_minimum_samples_per_leaf < 1:
        raise ValueError("Tree count, depth, and minimum samples per leaf must be positive.")
    if not math.isfinite(args.tree_learning_rate) or args.tree_learning_rate <= 0:
        raise ValueError("Tree learning rate must be finite and positive.")
    if not math.isfinite(args.tree_subsample) or not 0 < args.tree_subsample <= 1:
        raise ValueError("Tree subsample must be in (0, 1].")

    if len(args.predictions) != len(args.labels):
        raise ValueError("Pair each prediction file with one training label report.")

    feature_rows = []
    labels = []
    listwise_groups = []
    formula_count = 0
    seen_samples = set()
    evaluations = []
    for prediction_path, label_path in zip(args.predictions, args.labels):
        predictions = read_json_lines(prediction_path)
        evaluation = json.loads(label_path.read_text(encoding="utf-8"))
        if evaluation.get("evaluationSplit") != "training":
            raise ValueError(f"Candidate labels must come from training split: {label_path}")
        evaluation_rows = {row["SampleId"]: row for row in evaluation["results"]}
        if set(predictions) != set(evaluation_rows):
            raise ValueError("Prediction and candidate-label sample IDs do not match.")
        if seen_samples.intersection(predictions):
            raise ValueError("Training prediction partitions must not overlap.")
        seen_samples.update(predictions)
        evaluations.append(evaluation)

        for sample_id, prediction in predictions.items():
            evaluation_row = evaluation_rows[sample_id]
            if args.target == "mathml" and not evaluation_row["GroundTruthParsed"]:
                continue
            candidates = prediction.get("Candidates") or [{
                "Prediction": prediction["Prediction"],
                "Tokens": prediction.get("Tokens") or [],
                "Score": 0.0,
            }]
            exact_matches = evaluation_row[
                "CandidateLatexTokenExactMatches" if args.target == "latex" else "CandidateExactMatches"
            ]
            labeled_candidates = evaluation_row["Candidates"]
            if len(candidates) != len(exact_matches) or len(candidates) != len(labeled_candidates):
                raise ValueError(f"Candidate-label count differs for sample {sample_id}.")
            formula_count += 1
            group_features = []
            group_targets = []
            for rank, (candidate, exact) in enumerate(zip(candidates, exact_matches)):
                features_for_candidate = candidate_features(
                    candidate,
                    rank,
                    len(candidates),
                    bool(labeled_candidates[rank]["IsParseable"]),
                    feature_names,
                )
                feature_rows.append(features_for_candidate)
                labels.append(float(exact))
                group_features.append(features_for_candidate)
                group_targets.append(bool(exact))
            if any(group_targets):
                listwise_groups.append((
                    np.asarray(group_features, dtype=np.float64),
                    np.asarray(group_targets, dtype=bool),
                ))

    source_models = {item["modelSha256"] for item in evaluations}
    source_licenses = {item["model"]["sourceLicense"] for item in evaluations}
    if len(source_models) != 1 or len(source_licenses) != 1:
        raise ValueError("Training candidate-label reports must use the same source model and license.")
    if not feature_rows or not any(labels):
        raise ValueError("No training formulas with positive exact-match beam candidates were found.")

    features = np.asarray(feature_rows, dtype=np.float64)
    targets = np.asarray(labels, dtype=np.float64)
    if args.algorithm == "listwise-linear":
        feature_means, feature_scales, weights, epoch_losses = fit_listwise_linear(
            features, listwise_groups, args.epochs, args.regularization,
        )
        model = {
            "model": "mathink-candidate-listwise-linear-v1",
            "featureMeans": feature_means.tolist(),
            "featureScales": feature_scales.tolist(),
            "weights": weights.tolist(),
            "trainingParameters": {
                "maxIterations": args.epochs,
                "regularization": args.regularization,
            },
        }
    elif args.algorithm == "logistic":
        weights, intercept, epoch_losses = fit_logistic(
            features, targets, args.epochs, args.batch_size, args.learning_rate,
            args.regularization, args.seed,
        )
        model = {
            "model": "mathink-candidate-logistic-v1",
            "featureMeans": features.mean(axis=0).tolist(),
            "featureScales": np.where(features.std(axis=0) < 1e-8, 1.0, features.std(axis=0)).tolist(),
            "weights": weights.tolist(),
            "intercept": intercept,
            "trainingParameters": {
                "epochs": args.epochs,
                "batchSize": args.batch_size,
                "learningRate": args.learning_rate,
                "regularization": args.regularization,
                "seed": args.seed,
            },
        }
    else:
        base_logit, trees, epoch_losses = fit_boosted_trees(
            features,
            targets,
            args.seed,
            args.tree_count,
            args.tree_learning_rate,
            args.tree_max_depth,
            args.tree_minimum_samples_per_leaf,
            args.tree_subsample,
        )
        model = {
            "model": "mathink-candidate-boosted-trees-v1",
            "baseLogit": base_logit,
            "learningRate": 0.05,
            "trees": trees,
            "trainingParameters": {
                "estimators": args.tree_count,
                "learningRate": args.tree_learning_rate,
                "maxDepth": args.tree_max_depth,
                "minimumSamplesPerLeaf": args.tree_minimum_samples_per_leaf,
                "subsample": args.tree_subsample,
                "seed": args.seed,
            },
        }
    model.update({
        "trainingTarget": args.target,
        "featureNames": feature_names,
        "algorithm": args.algorithm,
        "trainingFormulas": formula_count,
        "trainingCandidates": len(labels),
        "positiveCandidateRate": float(targets.mean()),
        "trainingPredictionSha256": [file_sha256(path) for path in args.predictions],
        "trainingLabelReportSha256": [file_sha256(path) for path in args.labels],
        "trainingManifestSha256": [item["evaluationManifestSha256"] for item in evaluations],
        "sourceModelSha256": evaluations[0]["modelSha256"],
        "sourceModelLicense": evaluations[0]["model"]["sourceLicense"],
        "epochLosses": epoch_losses,
    })
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(model, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({
        "model": model["model"],
        "algorithm": model["algorithm"],
        "trainingTarget": model["trainingTarget"],
        "trainingFormulas": formula_count,
        "trainingCandidates": len(labels),
        "positiveCandidateRate": model["positiveCandidateRate"],
        "initialLoss": epoch_losses[0] if epoch_losses else None,
        "finalLoss": epoch_losses[-1] if epoch_losses else None,
        "output": str(args.output.resolve()),
        "modelBytes": args.output.stat().st_size,
        "modelSha256": file_sha256(args.output),
    }, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
