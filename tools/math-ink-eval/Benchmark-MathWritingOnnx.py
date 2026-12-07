"""Benchmark a local ONNX stroke-to-LaTeX model on a fixed MathWriting manifest.

Dependencies are installed in the user's Python environment. This script runs only when explicitly invoked.
The MathWriting m6 archive used in the current comparison is distributed under CC BY-NC-SA 4.0.
"""

from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import json
import math
import random
import re
import statistics
import time
import xml.etree.ElementTree as ET
from pathlib import Path

import numpy as np
import onnxruntime as ort
from numba import njit


SYMBOL_PX = 28.0
MAX_H = 256
MAX_W = 1280
MARGIN = 6
PEN = 2.4
MODEL_SHA256 = "634359fd937b491678f0dd78f6589c4a6ff5bc388c86bcbb8c911fcd67e92b41"
MODEL_LICENSE = "CC BY-NC-SA 4.0"
INK_NAMESPACE = "{http://www.w3.org/2003/InkML}"
CONTROL_WORD = re.compile(r"\\[a-zA-Z]+")


@njit
def draw_stroke(image: np.ndarray, points: np.ndarray, radius: float) -> None:
    height, width = image.shape
    point_count = points.shape[0]
    for index in range(max(point_count - 1, 1)):
        ax, ay = points[index, 0], points[index, 1]
        if point_count > 1:
            bx, by = points[index + 1, 0], points[index + 1, 1]
        else:
            bx, by = ax, ay
        dx, dy = bx - ax, by - ay
        segment_length_squared = dx * dx + dy * dy
        x_start = max(int(math.floor(min(ax, bx) - radius - 1)), 0)
        x_end = min(int(math.ceil(max(ax, bx) + radius + 1)), width - 1)
        y_start = max(int(math.floor(min(ay, by) - radius - 1)), 0)
        y_end = min(int(math.ceil(max(ay, by) + radius + 1)), height - 1)

        for y in range(y_start, y_end + 1):
            py = y + 0.5
            for x in range(x_start, x_end + 1):
                px = x + 0.5
                projection = 0.0
                if segment_length_squared > 0:
                    projection = min(max(
                        ((px - ax) * dx + (py - ay) * dy) / segment_length_squared, 0.0), 1.0)
                error_x = px - (ax + projection * dx)
                error_y = py - (ay + projection * dy)
                coverage = min(radius + 0.5 - math.sqrt(error_x * error_x + error_y * error_y), 1.0)
                if coverage > image[y, x]:
                    image[y, x] = coverage


def symbol_size(strokes: list[np.ndarray]) -> float:
    sizes = [float(np.ptp(stroke, axis=0).max()) for stroke in strokes if len(stroke) > 1]
    return float(np.median(sizes)) if sizes else 1.0


def render_strokes(strokes: list[np.ndarray], symbol_px: float = SYMBOL_PX,
                   pen: float = PEN) -> np.ndarray:
    all_points = np.concatenate(strokes)
    low = all_points.min(axis=0)
    extent = np.maximum(all_points.max(axis=0) - low, 1e-6)
    scale = symbol_px / max(symbol_size(strokes), 1e-6)
    scale = min(scale, (MAX_W - 2 * MARGIN) / extent[0], (MAX_H - 2 * MARGIN) / extent[1])
    width = int(math.ceil(extent[0] * scale)) + 2 * MARGIN
    height = max(int(math.ceil(extent[1] * scale)) + 2 * MARGIN, 32)
    offset = np.array([MARGIN, (height - extent[1] * scale) / 2], dtype=np.float64)
    image = np.zeros((height, width), dtype=np.float64)
    for stroke in strokes:
        points = np.ascontiguousarray((stroke - low) * scale + offset)
        draw_stroke(image, points, pen / 2)
    return image.astype(np.float32)[None, None, :, :]


def read_ink(path: Path) -> list[np.ndarray]:
    root = ET.parse(path).getroot()
    channels = [channel.attrib.get("name", "") for channel in root.find(f"{INK_NAMESPACE}traceFormat")]
    x_index = next(index for index, name in enumerate(channels) if name.upper() == "X")
    y_index = next(index for index, name in enumerate(channels) if name.upper() == "Y")
    strokes = []
    for trace in root.findall(f"{INK_NAMESPACE}trace"):
        points = []
        for tuple_text in (trace.text or "").split(","):
            fields = tuple_text.split()
            if len(fields) <= max(x_index, y_index):
                continue
            points.append((float(fields[x_index]), float(fields[y_index])))
        if points:
            strokes.append(np.asarray(points, dtype=np.float64))
    if not strokes:
        raise ValueError(f"InkML has no vector points: {path}")
    return strokes


def serialize_tokens(tokens: list[str]) -> str:
    parts = []
    previous_is_control_word = False
    for token in tokens:
        first = token[:1]
        if previous_is_control_word and first.isascii() and first.isalpha():
            parts.append(" ")
        parts.append(token)
        previous_is_control_word = CONTROL_WORD.fullmatch(token) is not None
    return "".join(parts)


def decode_tokens(token_ids: list[int], vocabulary: list[str]) -> tuple[str, list[str]]:
    tokens = [vocabulary[token_id] for token_id in token_ids if token_id not in (0, 1, 2)]
    return serialize_tokens(tokens), tokens


def read_formula(encoder: ort.InferenceSession, decoder: ort.InferenceSession,
                 vocabulary: list[str], strokes: list[np.ndarray], beam_size: int,
                 symbol_px: float = SYMBOL_PX, pen: float = PEN,
                 diversity_penalty: float = 0.0,
                 ) -> list[tuple[str, list[str], float]]:
    pixels = render_strokes(strokes, symbol_px=symbol_px, pen=pen)
    cross = encoder.run(["cross"], {"pixels": pixels})[0]
    layers, _, _, heads, _, head_size = cross.shape
    past = np.zeros((layers, 2, 1, heads, 0, head_size), dtype=np.float32)
    alive = [([1], 0.0)]
    completed: list[tuple[list[int], float]] = []

    for position in range(200):
        token_input = np.asarray([[sequence[-1]] for sequence, _ in alive], dtype=np.int64)
        position_input = np.asarray(position, dtype=np.int64)
        log_probabilities, expanded_past = decoder.run(
            ["logp", "past_out"],
            {"tokens": token_input, "position": position_input, "cross": cross, "past": past},
        )

        candidates = []
        for beam_index, ((sequence, score), row) in enumerate(zip(alive, log_probabilities)):
            top_indices = np.argpartition(row, -beam_size)[-beam_size:]
            top_indices = top_indices[np.argsort(row[top_indices])[::-1]]
            candidates.extend((sequence + [int(token)], score + float(row[token]), beam_index)
                              for token in top_indices)
        next_alive = []
        parents = []
        selected_token_counts: Counter[int] = Counter()
        while candidates and len(next_alive) < beam_size:
            if diversity_penalty > 0:
                candidate_index = max(
                    range(len(candidates)),
                    key=lambda index: (
                        candidates[index][1]
                        - diversity_penalty * selected_token_counts[candidates[index][0][-1]],
                        candidates[index][1],
                    ),
                )
                sequence, score, parent = candidates.pop(candidate_index)
            else:
                candidates.sort(key=lambda candidate: candidate[1], reverse=True)
                sequence, score, parent = candidates.pop(0)

            selected_token_counts[sequence[-1]] += 1
            if sequence[-1] == 2:
                completed.append((sequence[1:-1], score / (len(sequence) - 1)))
            else:
                next_alive.append((sequence, score))
                parents.append(parent)

        alive = next_alive
        if not alive or (len(completed) >= beam_size
                         and max(score for _, score in completed)
                         > max(score for _, score in alive) / len(max(alive, key=lambda item: item[1])[0])):
            break
        past = np.take(expanded_past, parents, axis=2)

    completed.extend((sequence[1:], score / len(sequence)) for sequence, score in alive)
    completed.sort(key=lambda result: result[1], reverse=True)
    candidates = []
    seen = set()
    for sequence, score in completed:
        key = tuple(sequence)
        if key in seen:
            continue
        seen.add(key)
        latex, tokens = decode_tokens(sequence, vocabulary)
        candidates.append((latex, tokens, score))
        if len(candidates) == beam_size:
            break
    return candidates


def sample_formula(encoder: ort.InferenceSession, decoder: ort.InferenceSession,
                   vocabulary: list[str], strokes: list[np.ndarray], sample_count: int,
                   temperature: float, top_k: int, seed: int,
                   symbol_px: float = SYMBOL_PX, pen: float = PEN
                   ) -> list[tuple[str, list[str], float]]:
    """Generate diverse decoder candidates with batched independent top-k samples."""
    pixels = render_strokes(strokes, symbol_px=symbol_px, pen=pen)
    cross = encoder.run(["cross"], {"pixels": pixels})[0]
    layers, _, _, heads, _, head_size = cross.shape
    past = np.zeros(
        (layers, 2, sample_count, heads, 0, head_size), dtype=np.float32
    )
    last_tokens = np.ones(sample_count, dtype=np.int64)
    sequences: list[list[int]] = [[] for _ in range(sample_count)]
    scores = np.zeros(sample_count, dtype=np.float64)
    finished = np.zeros(sample_count, dtype=np.bool_)
    generator = random.Random(seed)
    vocabulary_size = len(vocabulary)
    candidate_limit = min(top_k, vocabulary_size)

    for position in range(200):
        log_probabilities, past = decoder.run(
            ["logp", "past_out"],
            {
                "tokens": last_tokens[:, None],
                "position": np.asarray(position, dtype=np.int64),
                "cross": cross,
                "past": past,
            },
        )

        for sample_index, row in enumerate(log_probabilities):
            if finished[sample_index]:
                last_tokens[sample_index] = 2
                continue

            top_indices = np.argpartition(row, -candidate_limit)[-candidate_limit:]
            scaled_scores = row[top_indices].astype(np.float64) / temperature
            scaled_scores -= scaled_scores.max()
            probabilities = np.exp(scaled_scores)
            probabilities /= probabilities.sum()
            token = int(generator.choices(top_indices.tolist(), weights=probabilities.tolist(), k=1)[0])
            scores[sample_index] += float(row[token])
            last_tokens[sample_index] = token
            if token == 2:
                finished[sample_index] = True
            else:
                sequences[sample_index].append(token)

        if bool(np.all(finished)):
            break

    candidates: dict[tuple[int, ...], tuple[str, list[str], float]] = {}
    for sample_index, sequence in enumerate(sequences):
        key = tuple(sequence)
        if not key:
            continue
        token_count = len(sequence) + int(finished[sample_index])
        score = float(scores[sample_index]) / max(1, token_count)
        latex, tokens = decode_tokens(sequence, vocabulary)
        previous = candidates.get(key)
        if previous is None or score > previous[2]:
            candidates[key] = (latex, tokens, score)

    return sorted(candidates.values(), key=lambda candidate: candidate[2], reverse=True)


def load_validation_manifest(path: Path) -> list[dict]:
    return [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines() if line.strip()]


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--dataset-root", required=True, type=Path)
    parser.add_argument("--manifest", required=True, type=Path)
    parser.add_argument("--model-dir", required=True, type=Path)
    parser.add_argument("--model-archive", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--beam", type=int, default=5)
    parser.add_argument("--strategy", choices=("beam", "sampling", "diverse-beam"), default="beam")
    parser.add_argument("--sample-count", type=int, default=32)
    parser.add_argument("--sample-temperature", type=float, default=0.7)
    parser.add_argument("--sample-top-k", type=int, default=10)
    parser.add_argument("--diversity-penalty", type=float, default=0.5)
    parser.add_argument("--seed", type=int, default=20261201)
    parser.add_argument("--limit", type=int,
                        help="evaluate the first N manifest rows for a runtime smoke run")
    parser.add_argument("--threads", type=int, default=1)
    parser.add_argument("--symbol-px", type=float, default=SYMBOL_PX,
                        help="median symbol size used by the stroke renderer")
    parser.add_argument("--pen", type=float, default=PEN,
                        help="rendered stroke width in pixels")
    args = parser.parse_args()

    if not math.isfinite(args.symbol_px) or args.symbol_px <= 0:
        raise ValueError("--symbol-px must be finite and positive")
    if not math.isfinite(args.pen) or args.pen <= 0:
        raise ValueError("--pen must be finite and positive")
    if args.sample_count < 1 or args.sample_top_k < 1:
        raise ValueError("Sample count and top-k must be positive")
    if not math.isfinite(args.sample_temperature) or args.sample_temperature <= 0:
        raise ValueError("Sampling temperature must be finite and positive")
    if args.beam < 1:
        raise ValueError("Beam size must be positive")
    if not math.isfinite(args.diversity_penalty) or args.diversity_penalty < 0:
        raise ValueError("Diversity penalty must be finite and nonnegative")

    model_archive_hash = hashlib.sha256(args.model_archive.read_bytes()).hexdigest()
    if model_archive_hash != MODEL_SHA256:
        raise ValueError(f"Unexpected model archive SHA-256 {model_archive_hash}")

    options = ort.SessionOptions()
    options.intra_op_num_threads = args.threads
    options.inter_op_num_threads = 1
    encoder = ort.InferenceSession(str(args.model_dir / "encoder.onnx"), options, providers=["CPUExecutionProvider"])
    decoder = ort.InferenceSession(str(args.model_dir / "step.onnx"), options, providers=["CPUExecutionProvider"])
    vocabulary = json.loads((args.model_dir / "vocab.json").read_text(encoding="utf-8"))
    manifest = load_validation_manifest(args.manifest)
    if args.limit is not None:
        if args.limit < 1:
            raise ValueError("--limit must be positive")
        manifest = manifest[:args.limit]
    sources = {sample["Source"] for sample in manifest}
    if sources <= {"train", "synthetic"}:
        evaluation_split = "training"
    elif sources == {"valid"}:
        evaluation_split = "validation"
    elif sources == {"test"}:
        evaluation_split = "test"
    else:
        evaluation_split = "mixed"
    model_archive_path = str(args.model_archive.resolve())
    rows = []

    warmup_strokes = read_ink(args.dataset_root / manifest[0]["Source"] / f"{manifest[0]['SampleId']}.inkml")
    if args.strategy in {"beam", "diverse-beam"}:
        for _ in range(2):
            read_formula(encoder, decoder, vocabulary, warmup_strokes, args.beam,
                         args.symbol_px, args.pen,
                         args.diversity_penalty if args.strategy == "diverse-beam" else 0.0)
    else:
        sample_formula(encoder, decoder, vocabulary, warmup_strokes, args.sample_count,
                       args.sample_temperature, args.sample_top_k, args.seed,
                       args.symbol_px, args.pen)

    for index, sample in enumerate(manifest, start=1):
        strokes = read_ink(args.dataset_root / sample["Source"] / f"{sample['SampleId']}.inkml")
        started = time.perf_counter()
        if args.strategy in {"beam", "diverse-beam"}:
            candidates = read_formula(encoder, decoder, vocabulary, strokes, args.beam,
                                      args.symbol_px, args.pen,
                                      args.diversity_penalty if args.strategy == "diverse-beam" else 0.0)
        else:
            seed_material = f"mathwriting-sampled-decoding-v1\n{args.seed}\n{sample['SampleId']}"
            sample_seed = int.from_bytes(hashlib.sha256(seed_material.encode("utf-8")).digest()[:8], "little")
            candidates = sample_formula(
                encoder, decoder, vocabulary, strokes, args.sample_count,
                args.sample_temperature, args.sample_top_k, sample_seed,
                args.symbol_px, args.pen,
            )
        if not candidates:
            raise RuntimeError(f"Decoder produced no candidate for {sample['SampleId']}")
        elapsed_ms = (time.perf_counter() - started) * 1000
        latex, tokens, _ = candidates[0]
        rows.append({
            "SampleId": sample["SampleId"],
            "Prediction": latex,
            "Tokens": tokens,
            "Candidates": [
                {"Prediction": candidate_latex, "Tokens": candidate_tokens, "Score": score}
                for candidate_latex, candidate_tokens, score in candidates
            ],
            "Milliseconds": elapsed_ms,
            "Model": "Professor Euler MathWriting m6 ONNX",
            "ModelArchivePath": model_archive_path,
            "ModelArchiveSha256": model_archive_hash,
            "ModelLicense": MODEL_LICENSE,
            "RenderSymbolPx": args.symbol_px,
            "RenderPen": args.pen,
            "DecoderStrategy": args.strategy,
            "SampleCount": args.sample_count if args.strategy == "sampling" else None,
            "SampleTemperature": args.sample_temperature if args.strategy == "sampling" else None,
            "SampleTopK": args.sample_top_k if args.strategy == "sampling" else None,
            "DiversityPenalty": args.diversity_penalty if args.strategy == "diverse-beam" else None,
        })
        if index % 50 == 0:
            print(f"{index}/{len(manifest)} formulas", flush=True)

    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text("".join(json.dumps(row, ensure_ascii=False) + "\n" for row in rows), encoding="utf-8")
    prediction_hash = hashlib.sha256(args.output.read_bytes()).hexdigest()
    report = {
        "run": "mathwriting-m6-onnx-vector-validation",
        "evaluationSplit": evaluation_split,
        "evaluationManifestSha256": hashlib.sha256(args.manifest.read_bytes()).hexdigest(),
        "sampleCount": len(rows),
        "completeFixedValidation": evaluation_split == "validation" and len(rows) == 500,
        "decoderStrategy": args.strategy,
        "beam": args.beam,
        "sampleCountPerFormula": args.sample_count if args.strategy == "sampling" else None,
        "sampleTemperature": args.sample_temperature if args.strategy == "sampling" else None,
        "sampleTopK": args.sample_top_k if args.strategy == "sampling" else None,
        "diversityPenalty": args.diversity_penalty if args.strategy == "diverse-beam" else None,
        "seed": args.seed if args.strategy == "sampling" else None,
        "predictionFile": str(args.output.resolve()),
        "predictionFileSha256": prediction_hash,
        "modelArchiveSha256": model_archive_hash,
        "meanMillisecondsPerFormula": statistics.mean(row["Milliseconds"] for row in rows),
        "p50MillisecondsPerFormula": statistics.median(row["Milliseconds"] for row in rows),
        "p95MillisecondsPerFormula": float(np.percentile([row["Milliseconds"] for row in rows], 95)),
    }
    report_path = args.output.with_suffix(args.output.suffix + ".run.json")
    report_path.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    evaluation_report = {
        "run": "mathwriting-m6-onnx-vector-validation",
        "samples": len(rows),
        "evaluationSplit": evaluation_split,
        "completeFixedValidation": evaluation_split == "validation" and len(rows) == 500,
        "beam": args.beam,
        "strategy": args.strategy,
        "sampleCount": args.sample_count if args.strategy == "sampling" else None,
        "sampleTemperature": args.sample_temperature if args.strategy == "sampling" else None,
        "sampleTopK": args.sample_top_k if args.strategy == "sampling" else None,
        "diversityPenalty": args.diversity_penalty if args.strategy == "diverse-beam" else None,
        "seed": args.seed if args.strategy == "sampling" else None,
        "threads": args.threads,
        "renderSymbolPx": args.symbol_px,
        "renderPen": args.pen,
        "meanMillisecondsPerFormula": statistics.mean(row["Milliseconds"] for row in rows),
        "p50MillisecondsPerFormula": statistics.median(row["Milliseconds"] for row in rows),
        "p95MillisecondsPerFormula": float(np.percentile([row["Milliseconds"] for row in rows], 95)),
        "predictionFile": str(args.output.resolve()),
        "predictionFileSha256": prediction_hash,
        "runReport": str(report_path.resolve()),
        "modelArchiveSha256": model_archive_hash,
    }
    print(json.dumps(evaluation_report, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
