"""Train a compact linear glyph classifier from MathWriting vector strokes."""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import time
import xml.etree.ElementTree as ET
from pathlib import Path

import numpy as np
from sklearn.neural_network import MLPClassifier
from sklearn.ensemble import ExtraTreesClassifier
from sklearn.svm import LinearSVC
from sklearn.utils.class_weight import compute_sample_weight


INK_NAMESPACE = "{http://www.w3.org/2003/InkML}"
POINT_COUNT = 24
GEOMETRY_FEATURES = POINT_COUNT * 4
FEATURE_NAMES = [
    *(f"point_{index}_{channel}" for index in range(POINT_COUNT)
      for channel in ("x", "y", "dx", "dy")),
    "log_aspect_ratio",
    "log_stroke_count",
    "closure_ratio",
]


def read_ink(path: Path) -> list[np.ndarray]:
    root = ET.parse(path).getroot()
    trace_format = root.find(f"{INK_NAMESPACE}traceFormat")
    if trace_format is None:
        raise ValueError(f"InkML has no traceFormat: {path}")
    channels = [channel.attrib.get("name", "") for channel in trace_format]
    x_index = next(index for index, name in enumerate(channels) if name.upper() == "X")
    y_index = next(index for index, name in enumerate(channels) if name.upper() == "Y")
    strokes = []
    for trace in root.findall(f"{INK_NAMESPACE}trace"):
        points = []
        for tuple_text in (trace.text or "").split(","):
            fields = tuple_text.split()
            if len(fields) > max(x_index, y_index):
                points.append((float(fields[x_index]), float(fields[y_index])))
        if points:
            strokes.append(np.asarray(points, dtype=np.float64))
    if not strokes:
        raise ValueError(f"InkML has no vector strokes: {path}")
    return strokes


def normalize_glyph(strokes: list[np.ndarray]) -> list[np.ndarray]:
    points = np.concatenate(strokes)
    low = points.min(axis=0)
    high = points.max(axis=0)
    width, height = high - low
    scale = 48 / height if height > 1 else 40 / width if width > 1 else 1
    return [(stroke - low) * scale for stroke in strokes]


def path_length(points: np.ndarray) -> float:
    if len(points) < 2:
        return 0.0
    return float(np.linalg.norm(np.diff(points, axis=0), axis=1).sum())


def resample(points: np.ndarray, sample_count: int) -> np.ndarray:
    if sample_count <= 1 or len(points) == 1:
        return np.repeat(points[:1], max(1, sample_count), axis=0)
    segment_lengths = np.linalg.norm(np.diff(points, axis=0), axis=1)
    total = float(segment_lengths.sum())
    if total < 1e-6:
        return np.repeat(points[:1], sample_count, axis=0)

    interval = total / (sample_count - 1)
    result = [points[0].copy()]
    accumulated = 0.0
    previous = points[0].copy()
    index = 1
    while index < len(points) and len(result) < sample_count:
        current = points[index]
        distance = float(np.linalg.norm(current - previous))
        if accumulated + distance >= interval:
            ratio = (interval - accumulated) / max(1e-9, distance)
            point = previous + ratio * (current - previous)
            result.append(point)
            previous = point
            accumulated = 0.0
        else:
            accumulated += distance
            previous = current
            index += 1

    while len(result) < sample_count:
        result.append(points[-1].copy())
    return np.asarray(result, dtype=np.float64)


def closure_ratio(stroke: np.ndarray) -> float:
    if len(stroke) == 0:
        return 0.0
    width, height = stroke.max(axis=0) - stroke.min(axis=0)
    diagonal = math.hypot(float(width), float(height))
    if diagonal < 1e-4:
        return 0.0
    return min(1.2, float(np.linalg.norm(stroke[-1] - stroke[0])) / diagonal)


def extract_features(strokes: list[np.ndarray]) -> np.ndarray:
    strokes = normalize_glyph(strokes)
    lengths = [max(1e-3, path_length(stroke)) for stroke in strokes]
    total_length = sum(lengths)
    remaining = POINT_COUNT
    sampled_points = []
    directions = []

    for index, stroke in enumerate(strokes):
        if remaining <= 0:
            break
        if index == len(strokes) - 1:
            count = remaining
        else:
            count = max(2, round(POINT_COUNT * lengths[index] / total_length))
        count = min(count, remaining)
        remaining -= count
        resampled = resample(stroke, count)
        for point_index, point in enumerate(resampled):
            previous = resampled[max(0, point_index - 1)]
            following = resampled[min(len(resampled) - 1, point_index + 1)]
            direction = following - previous
            length = float(np.linalg.norm(direction))
            sampled_points.append(point)
            directions.append(direction / length if length > 1e-6 else np.zeros(2))

    cloud = np.asarray(sampled_points, dtype=np.float64)
    direction_array = np.asarray(directions, dtype=np.float64)
    minimum = cloud.min(axis=0)
    maximum = cloud.max(axis=0)
    scale = max(1e-4, float(np.max(maximum - minimum)))
    center = (minimum + maximum) / 2
    positions = (cloud - center) / scale
    flattened = np.column_stack((positions, direction_array)).reshape(-1)

    bounds = np.concatenate(strokes)
    width, height = bounds.max(axis=0) - bounds.min(axis=0)
    aspect = width / max(1.0, height)
    closure = closure_ratio(strokes[0]) if len(strokes) == 1 else 1.0
    return np.concatenate((flattened, [
        math.log(max(aspect, 1e-6)),
        math.log1p(len(strokes)),
        closure,
    ])).astype(np.float32)


def stroke_order_variants(strokes: list[np.ndarray]) -> list[list[np.ndarray]]:
    if len(strokes) == 1:
        return [strokes, [strokes[0][::-1].copy()]]
    if len(strokes) == 2:
        return [strokes, [strokes[1], strokes[0]]]
    if len(strokes) == 3:
        return [
            strokes,
            [strokes[0], strokes[2], strokes[1]],
            [strokes[1], strokes[0], strokes[2]],
            [strokes[2], strokes[1], strokes[0]],
        ]
    return [strokes]


def stroke_direction_variants(strokes: list[np.ndarray]) -> list[list[np.ndarray]]:
    if len(strokes) < 2:
        return [strokes]
    variants = [strokes]
    variants.append([stroke[::-1].copy() for stroke in strokes])
    variants.append([
        stroke[::-1].copy() if index % 2 == 0 else stroke
        for index, stroke in enumerate(strokes)
    ])
    variants.append([
        stroke[::-1].copy() if index % 2 == 1 else stroke
        for index, stroke in enumerate(strokes)
    ])
    return variants


def read_glyph_rows(dataset_root: Path, manifest_path: Path,
                    augment_stroke_order: bool = False,
                    augment_stroke_direction: bool = False,
                    ) -> tuple[np.ndarray, np.ndarray, list[str]]:
    features = []
    labels = []
    sample_ids = []
    ink_cache: dict[tuple[str, str], list[np.ndarray]] = {}
    for line in manifest_path.read_text(encoding="utf-8").splitlines():
        if not line.strip():
            continue
        row = json.loads(line)
        key = (row["Source"], row["SampleId"])
        if key not in ink_cache:
            ink_cache[key] = read_ink(dataset_root / key[0] / f"{key[1]}.inkml")
        strokes = ink_cache[key]
        if key[0] in {"train", "synthetic"}:
            indices = row["StrokeIndices"]
            strokes = [strokes[index] for index in indices]
        orders = stroke_order_variants(strokes) if augment_stroke_order else [strokes]
        variants = [
            direction_variant
            for order in orders
            for direction_variant in (stroke_direction_variants(order)
                                      if augment_stroke_direction else [order])
        ]
        for variant in variants:
            features.append(extract_features(variant))
            labels.append(row["Label"])
            sample_ids.append(row["SampleId"])
    return np.asarray(features, dtype=np.float32), np.asarray(labels), sample_ids


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--dataset-root", required=True, type=Path)
    parser.add_argument("--manifest-directory", required=True, type=Path)
    parser.add_argument("--output-directory", required=True, type=Path)
    parser.add_argument("--algorithm", choices=("linear-svc", "mlp", "extra-trees"), default="linear-svc")
    parser.add_argument("--c-values", default="0.01,0.1,1,10")
    parser.add_argument("--mlp-hidden-layers", default="256,128")
    parser.add_argument("--mlp-alpha", type=float, default=0.001)
    parser.add_argument("--max-iterations", type=int, default=240)
    parser.add_argument("--stroke-order-augmentation", action="store_true")
    parser.add_argument("--stroke-direction-augmentation", action="store_true")
    parser.add_argument("--tree-count", type=int, default=64)
    parser.add_argument("--tree-max-depth", type=int, default=16)
    parser.add_argument("--tree-min-leaf", type=int, default=2)
    parser.add_argument("--tree-max-features", type=float, default=0.5)
    args = parser.parse_args()

    training_manifest = args.manifest_directory / "glyph-training.jsonl"
    validation_manifest = args.manifest_directory / "glyph-validation.jsonl"
    dataset_audit = json.loads((args.manifest_directory / "dataset-audit.json").read_text(encoding="utf-8"))
    training_features, training_labels, _ = read_glyph_rows(
        args.dataset_root, training_manifest,
        args.stroke_order_augmentation, args.stroke_direction_augmentation
    )
    validation_features, validation_labels, validation_ids = read_glyph_rows(
        args.dataset_root, validation_manifest
    )
    means = training_features.mean(axis=0)
    scales = training_features.std(axis=0)
    scales[scales < 1e-8] = 1.0
    standardized_training = (training_features - means) / scales
    standardized_validation = (validation_features - means) / scales
    c_values = [float(value) for value in args.c_values.split(",")]
    if not c_values or any(not math.isfinite(value) or value <= 0 for value in c_values):
        raise ValueError("All C values must be finite and positive")
    if args.max_iterations < 1 or not math.isfinite(args.mlp_alpha) or args.mlp_alpha < 0:
        raise ValueError("MLP alpha must be finite and nonnegative, and iterations must be positive")
    if args.tree_count < 1 or args.tree_max_depth < 1 or args.tree_min_leaf < 1:
        raise ValueError("Tree count, depth, and minimum leaf size must be positive")
    if not math.isfinite(args.tree_max_features) or not 0 < args.tree_max_features <= 1:
        raise ValueError("Tree max features must be in (0, 1]")
    hidden_layers = tuple(int(value) for value in args.mlp_hidden_layers.split(",") if value)
    if not hidden_layers or any(size < 1 for size in hidden_layers):
        raise ValueError("MLP hidden layers must contain positive layer widths")

    args.output_directory.mkdir(parents=True, exist_ok=True)
    comparisons = []
    for c_value in c_values:
        if args.algorithm == "linear-svc":
            classifier = LinearSVC(
                C=c_value,
                class_weight="balanced",
                dual="auto",
                random_state=20261201,
                max_iter=5000,
            )
        elif args.algorithm == "mlp":
            classifier = MLPClassifier(
                hidden_layer_sizes=hidden_layers,
                activation="relu",
                solver="adam",
                alpha=args.mlp_alpha / c_value,
                batch_size=256,
                learning_rate_init=1e-3,
                max_iter=args.max_iterations,
                shuffle=True,
                random_state=20261201,
                tol=1e-4,
                n_iter_no_change=40,
            )
        else:
            classifier = ExtraTreesClassifier(
                n_estimators=args.tree_count,
                max_depth=args.tree_max_depth,
                min_samples_leaf=args.tree_min_leaf,
                max_features=args.tree_max_features,
                n_jobs=1,
                random_state=20261201,
            )
        started = time.perf_counter()
        if args.algorithm == "linear-svc":
            classifier.fit(standardized_training, training_labels)
        elif args.algorithm == "mlp":
            sample_weights = compute_sample_weight(class_weight="balanced", y=training_labels)
            classifier.fit(standardized_training, training_labels, sample_weight=sample_weights)
        else:
            sample_weights = compute_sample_weight(class_weight="balanced", y=training_labels)
            classifier.fit(standardized_training, training_labels, sample_weight=sample_weights)
        training_seconds = time.perf_counter() - started
        started = time.perf_counter()
        scores = (
            classifier.decision_function(standardized_validation)
            if args.algorithm == "linear-svc"
            else classifier.predict_proba(standardized_validation)
        )
        inference_milliseconds = (time.perf_counter() - started) * 1000
        ordered = np.argsort(scores, axis=1)[:, ::-1]
        class_names = classifier.classes_.tolist()
        top_one = [class_names[index] for index in ordered[:, 0]]
        top_three = [
            validation_labels[index] in {class_names[item] for item in ordered[index, :3]}
            for index in range(len(validation_labels))
        ]
        top_five = [
            validation_labels[index] in {class_names[item] for item in ordered[index, :5]}
            for index in range(len(validation_labels))
        ]
        forest_trees = []
        if args.algorithm == "extra-trees":
            for estimator in classifier.estimators_:
                tree = estimator.tree_
                leaf_offsets = [0]
                leaf_classes = []
                leaf_scores = []
                for node in range(tree.node_count):
                    if tree.children_left[node] < 0:
                        values = tree.value[node, 0].astype(np.float64)
                        total = values.sum()
                        if total > 0:
                            for class_index in np.flatnonzero(values):
                                leaf_classes.append(int(class_index))
                                leaf_scores.append(float(values[class_index] / total))
                    leaf_offsets.append(len(leaf_classes))
                forest_trees.append({
                    "childrenLeft": tree.children_left.astype(np.int32).tolist(),
                    "childrenRight": tree.children_right.astype(np.int32).tolist(),
                    "features": tree.feature.astype(np.int32).tolist(),
                    "thresholds": tree.threshold.astype(np.float32).tolist(),
                    "leafOffsets": leaf_offsets,
                    "leafClasses": leaf_classes,
                    "leafScores": leaf_scores,
                })

        model = {
            "format": "math-ink-neural-symbol-classifier-v1"
            if args.algorithm == "mlp" else "math-ink-tree-symbol-classifier-v1"
            if args.algorithm == "extra-trees" else "math-ink-linear-classifier-v1",
            "sourceDataset": "Google MathWriting 2024",
            "sourceLicense": "CC BY-NC-SA 4.0",
            "sourceArchiveSha256": dataset_audit.get("sourceArchiveSha256"),
            "trainingManifestSha256": hashlib.sha256(training_manifest.read_bytes()).hexdigest(),
            "validationManifestSha256": hashlib.sha256(validation_manifest.read_bytes()).hexdigest(),
            "trainingSamples": len(training_labels),
            "validationSamples": len(validation_labels),
            "featureNames": FEATURE_NAMES,
            "featureMeans": means.tolist(),
            "featureScales": scales.tolist(),
            "classNames": class_names,
            "algorithm": args.algorithm,
            "weights": classifier.coef_.astype(np.float32).tolist()
            if args.algorithm == "linear-svc" else [],
            "intercepts": classifier.intercept_.astype(np.float32).tolist()
            if args.algorithm == "linear-svc" else [],
            "networkWeights": [weight.astype(np.float32).tolist() for weight in classifier.coefs_]
            if args.algorithm == "mlp" else [],
            "networkBiases": [bias.astype(np.float32).tolist() for bias in classifier.intercepts_]
            if args.algorithm == "mlp" else [],
            "forestTrees": forest_trees,
            "c": c_value,
            "hiddenLayers": hidden_layers if args.algorithm == "mlp" else None,
            "alpha": args.mlp_alpha / c_value if args.algorithm == "mlp" else None,
            "strokeOrderAugmentation": args.stroke_order_augmentation,
            "strokeDirectionAugmentation": args.stroke_direction_augmentation,
            "treeCount": args.tree_count if args.algorithm == "extra-trees" else None,
            "treeMaxDepth": args.tree_max_depth if args.algorithm == "extra-trees" else None,
            "treeMinLeaf": args.tree_min_leaf if args.algorithm == "extra-trees" else None,
            "treeMaxFeatures": args.tree_max_features if args.algorithm == "extra-trees" else None,
            "seed": 20261201,
        }
        tag = str(c_value).replace(".", "p")
        model_path = args.output_directory / f"math-ink-{args.algorithm}-c{tag}.json"
        model_path.write_text(json.dumps(model, separators=(",", ":")), encoding="utf-8")
        report = {
            "c": c_value,
            "trainingSamples": len(training_labels),
            "classCount": len(class_names),
            "algorithm": args.algorithm,
            "strokeOrderAugmentation": args.stroke_order_augmentation,
            "strokeDirectionAugmentation": args.stroke_direction_augmentation,
            "validationSamples": len(validation_labels),
            "validationTopOneAccuracy": float(np.mean(top_one == validation_labels)),
            "validationTopThreeAccuracy": float(np.mean(top_three)),
            "validationTopFiveAccuracy": float(np.mean(top_five)),
            "macroValidationTopOneAccuracy": float(np.mean([
                np.mean([top_one[index] == label for index, actual in enumerate(validation_labels) if actual == label])
                for label in sorted(set(validation_labels))
            ])),
            "meanClassifierMillisecondsPerGlyph": inference_milliseconds / max(1, len(validation_labels)),
            "trainingSeconds": training_seconds,
            "modelBytes": model_path.stat().st_size,
            "modelSha256": hashlib.sha256(model_path.read_bytes()).hexdigest(),
            "modelPath": str(model_path.resolve()),
            "topOneErrors": [
                {"SampleId": validation_ids[index], "Expected": validation_labels[index].item(),
                 "Predicted": top_one[index]}
                for index in range(len(validation_labels)) if top_one[index] != validation_labels[index]
            ],
        }
        comparison_path = args.output_directory / f"validation-c{tag}.json"
        comparison_path.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        comparisons.append(report)
        print(json.dumps({key: value for key, value in report.items() if key != "topOneErrors"}, indent=2))

    summary = {
        "run": "math-ink-linear-classifier-grid-v1",
        "trainingManifestSha256": hashlib.sha256(training_manifest.read_bytes()).hexdigest(),
        "validationManifestSha256": hashlib.sha256(validation_manifest.read_bytes()).hexdigest(),
        "candidates": [{key: value for key, value in report.items() if key != "topOneErrors"}
                       for report in comparisons],
    }
    (args.output_directory / "training-grid.json").write_text(
        json.dumps(summary, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )


if __name__ == "__main__":
    main()
