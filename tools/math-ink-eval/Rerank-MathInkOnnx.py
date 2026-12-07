"""Rescore m6 ONNX beam candidates with a small MathWriting training-set token model."""

from __future__ import annotations

import argparse
import json
import math
import re
import copy
import gzip
import hashlib
import io
import time
from collections import Counter
from pathlib import Path

try:
    from lxml import etree as ET
except ImportError:
    import xml.etree.ElementTree as ET


TOKEN_PATTERN = re.compile(r"\\[a-zA-Z]+|\\.|\S")
INK_NAMESPACE = "{http://www.w3.org/2003/InkML}"
START = "<s>"
END = "</s>"


def read_text(path: Path) -> str:
    if path.suffix.lower() == ".gz":
        with gzip.open(path, "rt", encoding="utf-8") as source:
            return source.read()
    return path.read_text(encoding="utf-8")


def tokenize(latex: str) -> list[str]:
    return TOKEN_PATTERN.findall(latex or "")


def normalized_label(path: Path) -> str:
    root = ET.parse(path).getroot()
    for annotation in root.findall(f"{INK_NAMESPACE}annotation"):
        if annotation.attrib.get("type") == "normalizedLabel":
            return (annotation.text or "").strip()
    return ""


def train_language_model(dataset_root: Path, manifest_path: Path, order: int,
                         minimum_ngram_count: int,
                         labels_cache_path: Path | None = None):
    ngrams = [Counter() for _ in range(order + 1)]
    contexts = [Counter() for _ in range(order + 1)]
    training_count = 0
    training_labels = {}
    if labels_cache_path:
        for line in read_text(labels_cache_path).splitlines():
            if not line.strip():
                continue
            row = json.loads(line)
            key = (row["Source"], row["SampleId"])
            if key in training_labels:
                raise ValueError(f"Duplicate training label cache row: {key[1]}")
            training_labels[key] = row["Label"]
    labels_used = 0

    for line in manifest_path.read_text(encoding="utf-8").splitlines():
        if not line.strip():
            continue
        sample = json.loads(line)
        key = (sample["Source"], sample["SampleId"])
        if labels_cache_path:
            if key not in training_labels:
                raise ValueError(f"Training label cache is missing sample: {key[1]}")
            normalized = training_labels[key]
            labels_used += 1
        else:
            path = dataset_root / sample["Source"] / f"{sample['SampleId']}.inkml"
            normalized = normalized_label(path)
        label_tokens = tokenize(normalized)
        sequence = [START] * (order - 1) + label_tokens + [END]
        if len(sequence) <= order - 1:
            continue
        training_count += 1
        for index in range(order - 1, len(sequence)):
            token = sequence[index]
            for n in range(1, order + 1):
                context = tuple(sequence[index - n + 1:index])
                ngrams[n][(context, token)] += 1
                if n > 1:
                    contexts[n][context] += 1

    if labels_cache_path and labels_used != len(training_labels):
        raise ValueError(
            f"Training label cache has {len(training_labels) - labels_used} unused rows."
        )

    if minimum_ngram_count > 1:
        for n in range(2, order + 1):
            ngrams[n] = Counter({
                key: count for key, count in ngrams[n].items()
                if count >= minimum_ngram_count
            })
            contexts[n] = Counter()
            for (context, _), count in ngrams[n].items():
                contexts[n][context] += count

    vocabulary_size = len(ngrams[1]) + 1
    unigram_total = sum(ngrams[1].values())
    context_types = [Counter() for _ in range(order + 1)]
    for n in range(2, order + 1):
        context_types[n] = Counter(context for context, _ in ngrams[n])
    return ngrams, contexts, context_types, vocabulary_size, unigram_total, training_count, order


def export_language_model(model, output_path: Path, training_manifest_path: Path,
                          minimum_ngram_count: int, smoothing: float,
                          smoothing_method: str,
                          training_labels_cache_sha256: str | None) -> dict:
    ngrams, _, _, _, _, training_count, order = model
    output_path.parent.mkdir(parents=True, exist_ok=True)
    training_manifest_sha256 = hashlib.sha256(training_manifest_path.read_bytes()).hexdigest()
    with output_path.open("wb") as raw_output:
        with gzip.GzipFile(fileobj=raw_output, mode="wb", compresslevel=9, mtime=0) as compressed:
            with io.TextIOWrapper(compressed, encoding="utf-8") as text_output:
                metadata = {
                    "format": "mathwriting-ngram-v1",
                    "order": order,
                    "minimumNgramCount": minimum_ngram_count,
                    "smoothing": smoothing,
                    "smoothingMethod": smoothing_method,
                    "trainingSamples": training_count,
                    "trainingManifestSha256": training_manifest_sha256,
                    "trainingLabelsCacheSha256": training_labels_cache_sha256,
                }
                metadata_json = json.dumps(metadata, ensure_ascii=False, separators=(",", ":"))
                text_output.write(metadata_json[:-1] + ',"ngrams":[')
                first_entry = True
                for n in range(1, order + 1):
                    for (context, token), count in sorted(ngrams[n].items()):
                        if not first_entry:
                            text_output.write(",")
                        text_output.write(json.dumps(
                            [n, context, token, count],
                            ensure_ascii=False,
                            separators=(",", ":"),
                        ))
                        first_entry = False
                text_output.write("]}\n")

    return {
        "path": str(output_path.resolve()),
        "bytes": output_path.stat().st_size,
        "sha256": hashlib.sha256(output_path.read_bytes()).hexdigest(),
        "uniqueNgramsByOrder": [len(ngrams[n]) for n in range(1, order + 1)],
    }


def load_language_model(model_path: Path, training_manifest_path: Path | None,
                       labels_cache_path: Path | None, minimum_ngram_count: int,
                       smoothing: float, smoothing_method: str):
    with gzip.open(model_path, "rt", encoding="utf-8") as source:
        artifact = json.load(source)
    if artifact.get("format") != "mathwriting-ngram-v1":
        raise ValueError(f"Unsupported language-model artifact format: {model_path}")
    if int(artifact["minimumNgramCount"]) != minimum_ngram_count:
        raise ValueError("Requested n-gram pruning threshold differs from the model artifact.")
    if float(artifact["smoothing"]) != smoothing:
        raise ValueError("Requested smoothing value differs from the model artifact.")
    if artifact.get("smoothingMethod", "interpolated") != smoothing_method:
        raise ValueError("Requested smoothing method differs from the model artifact.")
    if training_manifest_path:
        expected_manifest_hash = hashlib.sha256(training_manifest_path.read_bytes()).hexdigest()
        if artifact.get("trainingManifestSha256") != expected_manifest_hash:
            raise ValueError("Training manifest hash differs from the language-model artifact.")
    if labels_cache_path:
        expected_cache_hash = hashlib.sha256(labels_cache_path.read_bytes()).hexdigest()
        if artifact.get("trainingLabelsCacheSha256") != expected_cache_hash:
            raise ValueError("Training label-cache hash differs from the language-model artifact.")

    order = int(artifact["order"])
    ngrams = [Counter() for _ in range(order + 1)]
    contexts = [Counter() for _ in range(order + 1)]
    for ngram_order, context, token, count in artifact["ngrams"]:
        context_tuple = tuple(context)
        count_value = int(count)
        ngrams[int(ngram_order)][(context_tuple, token)] = count_value
        if int(ngram_order) > 1:
            contexts[int(ngram_order)][context_tuple] += count_value

    context_types = [Counter() for _ in range(order + 1)]
    for ngram_order in range(2, order + 1):
        context_types[ngram_order] = Counter(context for context, _ in ngrams[ngram_order])
    vocabulary_size = len(ngrams[1]) + 1
    unigram_total = sum(ngrams[1].values())
    return ngrams, contexts, context_types, vocabulary_size, unigram_total, int(artifact["trainingSamples"]), order


def language_log_probability(tokens: list[str], model, smoothing: float,
                             smoothing_method: str) -> float:
    ngrams, contexts, context_types, vocabulary_size, unigram_total, _, order = model
    sequence = [START] * (order - 1) + tokens + [END]
    total = 0.0
    count = 0
    for index in range(order - 1, len(sequence)):
        token = sequence[index]
        probability = (ngrams[1][((), token)] + 1) / (unigram_total + vocabulary_size)
        for n in range(2, order + 1):
            context = tuple(sequence[index - n + 1:index])
            observed_count = contexts[n][context]
            if smoothing_method == "witten-bell":
                type_count = context_types[n][context]
                if observed_count:
                    probability = (
                        ngrams[n][(context, token)] + type_count * probability
                    ) / (observed_count + type_count)
            else:
                probability = (ngrams[n][(context, token)] + smoothing * probability) / (
                    observed_count + smoothing
                )
        total += math.log(max(probability, 1e-12))
        count += 1
    return total / max(count, 1)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--dataset-root", required=True, type=Path)
    parser.add_argument("--training-manifest", type=Path)
    parser.add_argument("--labels-cache", type=Path,
                        help="normalized-label cache emitted by Prepare-MathWritingIteration.py")
    parser.add_argument("--model-input", type=Path,
                        help="load a compatible audited gzip n-gram model instead of retraining it")
    parser.add_argument("--predictions", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--weight", type=float)
    parser.add_argument("--weights", help="comma-separated candidate weights, evaluated against the same fixed predictions")
    parser.add_argument("--order", type=int, default=3)
    parser.add_argument("--smoothing", type=float, default=10.0)
    parser.add_argument("--smoothing-method", choices=("interpolated", "witten-bell"),
                        default="interpolated")
    parser.add_argument("--minimum-ngram-count", type=int, default=1,
                        help="prune high-order n-grams below this count while preserving unigram fallback")
    parser.add_argument("--parseability-report", type=Path,
                        help="score-manifest evaluation JSON that marks candidate LaTeX parseability")
    parser.add_argument("--parseability-weights",
                        help="comma-separated bonus applied to parseable candidates")
    parser.add_argument("--length-weight", type=float, default=0.0,
                        help="add this weight times log1p(candidate token count) to each candidate score")
    parser.add_argument("--length-weights",
                        help="comma-separated length-bias grid evaluated with one trained language model")
    parser.add_argument("--model-output", type=Path,
                        help="optional gzip-compressed n-gram model artifact for storage measurement")
    args = parser.parse_args()
    if args.model_input:
        if not args.model_input.is_file():
            raise FileNotFoundError(f"Language-model artifact not found: {args.model_input}")
        if args.training_manifest and not args.training_manifest.is_file():
            raise FileNotFoundError(f"Training manifest not found: {args.training_manifest}")
    elif not args.training_manifest:
        raise ValueError("Specify --training-manifest when training a model.")
    if args.weights:
        weights = [float(value) for value in args.weights.split(",")]
    elif args.weight is not None:
        weights = [args.weight]
    else:
        raise ValueError("Specify --weight or --weights.")
    if any(weight < 0 or not math.isfinite(weight) for weight in weights):
        raise ValueError("Weights must be finite and nonnegative.")
    if args.smoothing <= 0 or not math.isfinite(args.smoothing):
        raise ValueError("Smoothing must be finite and positive.")
    if args.order < 1 or args.order > 10:
        raise ValueError("N-gram order must be between 1 and 10.")
    if args.minimum_ngram_count < 1:
        raise ValueError("Minimum n-gram count must be at least 1.")
    length_weights = (
        [float(value) for value in args.length_weights.split(",")]
        if args.length_weights else [args.length_weight]
    )
    if not length_weights or any(not math.isfinite(value) for value in length_weights):
        raise ValueError("Length weight must be finite.")
    parseability_weights = (
        [float(value) for value in args.parseability_weights.split(",")]
        if args.parseability_weights else [0.0]
    )
    if not parseability_weights or any(not math.isfinite(value) for value in parseability_weights):
        raise ValueError("Parseability weight must be finite.")
    parseability_by_sample: dict[str, dict[tuple[str, ...], bool]] = {}
    parseability_candidate_count = 0
    if args.parseability_report:
        report = json.loads(read_text(args.parseability_report))
        for sample in report.get("results", []):
            sample_id = sample["SampleId"]
            candidates = sample.get("Candidates") or []
            parseability_by_sample[sample_id] = {
                tuple(candidate.get("Tokens") or tokenize(candidate.get("Prediction", ""))): bool(candidate["IsParseable"])
                for candidate in candidates
                if "IsParseable" in candidate
            }
            parseability_candidate_count += len(parseability_by_sample[sample_id])
    if args.model_output and args.model_output.resolve() == args.output.resolve():
        raise ValueError("The model artifact and prediction output must use different paths.")
    if args.labels_cache and not args.labels_cache.is_file():
        raise FileNotFoundError(f"Training label cache not found: {args.labels_cache}")
    labels_cache_sha256 = (
        hashlib.sha256(args.labels_cache.read_bytes()).hexdigest() if args.labels_cache else None
    )

    training_started = time.perf_counter()
    if args.model_input:
        model = load_language_model(
            args.model_input,
            args.training_manifest,
            args.labels_cache,
            args.minimum_ngram_count,
            args.smoothing,
            args.smoothing_method,
        )
    else:
        model = train_language_model(
            args.dataset_root,
            args.training_manifest,
            args.order,
            args.minimum_ngram_count,
            args.labels_cache,
        )
    training_seconds = time.perf_counter() - training_started
    model_artifact = None
    if args.model_output:
        model_artifact = export_language_model(
            model,
            args.model_output,
            args.training_manifest,
            args.minimum_ngram_count,
            args.smoothing,
            args.smoothing_method,
            labels_cache_sha256,
        )
    source_rows = [json.loads(line) for line in read_text(args.predictions).splitlines() if line.strip()]
    args.output.parent.mkdir(parents=True, exist_ok=True)
    outputs = []
    timing_reports = []
    for length_weight in length_weights:
        for parseability_weight in parseability_weights:
            for weight in weights:
                if len(weights) == 1 and len(length_weights) == 1 and len(parseability_weights) == 1:
                    output_path = args.output
                else:
                    weight_tag = str(weight).replace(".", "p").replace("-", "m")
                    length_tag = str(length_weight).replace(".", "p").replace("-", "m")
                    parseability_tag = str(parseability_weight).replace(".", "p").replace("-", "m")
                    suffix_parts = []
                    if len(weights) > 1:
                        suffix_parts.append(f"w{weight_tag}")
                    if len(length_weights) > 1:
                        suffix_parts.append(f"lw{length_tag}")
                    if len(parseability_weights) > 1:
                        suffix_parts.append(f"pw{parseability_tag}")
                    output_path = args.output.with_name(
                        f"{args.output.stem}-{'-'.join(suffix_parts)}{args.output.suffix}"
                    )
                with output_path.open("w", encoding="utf-8") as destination:
                    rerank_milliseconds = []
                    for source_row in source_rows:
                        rerank_started = time.perf_counter()
                        row = copy.deepcopy(source_row)
                        candidates = row.get("Candidates") or [{
                            "Prediction": row["Prediction"],
                            "Tokens": row.get("Tokens") or tokenize(row["Prediction"]),
                            "Score": 0.0,
                        }]
                        sample_parseability = parseability_by_sample.get(row.get("SampleId"), {})
                        for candidate in candidates:
                            tokens = candidate.get("Tokens") or tokenize(candidate["Prediction"])
                            candidate["LanguageModelScore"] = language_log_probability(
                                tokens, model, args.smoothing, args.smoothing_method
                            )
                            candidate["LengthScore"] = math.log1p(len(tokens))
                            is_parseable = candidate.get(
                                "IsParseable",
                                sample_parseability.get(tuple(tokens)),
                            )
                            if is_parseable is not None:
                                candidate["IsParseable"] = bool(is_parseable)
                            parseability_bonus = (
                                parseability_weight if is_parseable is True else 0.0
                            )
                            candidate["ParseabilityScore"] = parseability_bonus
                            candidate["CombinedScore"] = (
                                candidate["Score"]
                                + weight * candidate["LanguageModelScore"]
                                + length_weight * candidate["LengthScore"]
                                + parseability_bonus
                            )
                        candidates.sort(key=lambda item: item["CombinedScore"], reverse=True)
                        best = candidates[0]
                        row["Prediction"] = best["Prediction"]
                        row["Tokens"] = best.get("Tokens") or tokenize(best["Prediction"])
                        row["Candidates"] = candidates
                        row["Reranker"] = "mathwriting-ngram-v1"
                        row["RerankerTrainingSamples"] = model[-2]
                        row["RerankerOrder"] = args.order
                        row["RerankerWeight"] = weight
                        row["RerankerLengthWeight"] = length_weight
                        row["RerankerParseabilityWeight"] = parseability_weight
                        row["RerankerSmoothing"] = args.smoothing
                        elapsed_ms = (time.perf_counter() - rerank_started) * 1000
                        row["RerankerMilliseconds"] = elapsed_ms
                        row["Milliseconds"] = float(row.get("Milliseconds", 0.0)) + elapsed_ms
                        rerank_milliseconds.append(elapsed_ms)
                        destination.write(json.dumps(row, ensure_ascii=False) + "\n")
                outputs.append(str(output_path.resolve()))
                ordered_timings = sorted(rerank_milliseconds)
                p95_index = min(len(ordered_timings) - 1, math.ceil(len(ordered_timings) * 0.95) - 1)
                timing_reports.append({
                    "weight": weight,
                    "lengthWeight": length_weight,
                    "parseabilityWeight": parseability_weight,
                    "meanMilliseconds": sum(ordered_timings) / max(len(ordered_timings), 1),
                    "p95Milliseconds": ordered_timings[p95_index] if ordered_timings else 0.0,
                })

    print(json.dumps({
        "reranker": "mathwriting-ngram-v1",
        "trainingSamples": model[-2],
        "trainingSeconds": training_seconds,
        "order": args.order,
        "minimumNgramCount": args.minimum_ngram_count,
        "trainingManifest": str(args.training_manifest.resolve()) if args.training_manifest else None,
        "modelInput": str(args.model_input.resolve()) if args.model_input else None,
        "trainingLabelsCache": str(args.labels_cache.resolve()) if args.labels_cache else None,
        "trainingLabelsCacheSha256": labels_cache_sha256,
        "weights": weights,
        "lengthWeights": length_weights,
        "parseabilityWeights": parseability_weights,
        "parseabilityReport": str(args.parseability_report.resolve()) if args.parseability_report else None,
        "parseabilitySamples": len(parseability_by_sample),
        "parseabilityCandidates": parseability_candidate_count,
        "smoothing": args.smoothing,
        "smoothingMethod": args.smoothing_method,
        "outputs": outputs,
        "modelArtifact": model_artifact,
        "perFormulaRerankingMilliseconds": timing_reports,
    }, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
