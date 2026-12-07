"""Evaluate a local CrispEmbed math OCR GGUF on vector-stroke MathWriting InkML."""

from __future__ import annotations

import argparse
import ctypes
import hashlib
import json
import math
import os
import re
import statistics
import time
import xml.etree.ElementTree as ET
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw


INK_NAMESPACE = "{http://www.w3.org/2003/InkML}"
TOKEN_PATTERN = re.compile(r"\\[a-zA-Z]+|\\.|\S")
EXPECTED_VALIDATION_SHA256 = "8d34efe0ea5837d8a8cbb211facd882a0ad65be3fef7b7b05d4c3339fa1c6db0"


def unwrap_display_math(prediction: str) -> str:
    expression = prediction.strip()
    if expression.startswith(r"\[") and expression.endswith(r"\]"):
        return expression[2:-2].strip()
    return expression


def read_sample(dataset_root: Path, row: dict) -> tuple[list[np.ndarray], str]:
    ink_path = dataset_root / row["Source"] / f"{row['SampleId']}.inkml"
    root = ET.parse(ink_path).getroot()
    trace_format = root.find(f"{INK_NAMESPACE}traceFormat")
    if trace_format is None:
        raise ValueError(f"InkML is missing traceFormat: {ink_path}")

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

    label = next(
        ((annotation.text or "").strip()
         for annotation in root.findall(f"{INK_NAMESPACE}annotation")
         if annotation.attrib.get("type") == "normalizedLabel"),
        None,
    )
    if not strokes or label is None:
        raise ValueError(f"InkML is missing strokes or normalizedLabel: {ink_path}")
    return strokes, label


def render_strokes(strokes: list[np.ndarray], polarity: str) -> tuple[np.ndarray, int, int]:
    all_points = np.concatenate(strokes)
    low = all_points.min(axis=0)
    extent = np.maximum(all_points.max(axis=0) - low, 1e-6)
    stroke_sizes = [float(np.ptp(stroke, axis=0).max())
                    for stroke in strokes if len(stroke) > 1]
    median_symbol_size = float(np.median(stroke_sizes)) if stroke_sizes else 1.0
    scale = min(28.0 / max(median_symbol_size, 1e-6),
                1268.0 / extent[0], 244.0 / extent[1])
    width = math.ceil(extent[0] * scale) + 12
    height = max(math.ceil(extent[1] * scale) + 12, 32)
    offset = np.array([6.0, (height - extent[1] * scale) / 2], dtype=np.float64)

    supersample = 3
    background, ink = ((255, 0) if polarity == "black-on-white" else (0, 255))
    image = Image.new("L", (width * supersample, height * supersample), background)
    draw = ImageDraw.Draw(image)
    line_width = max(1, round(2.4 * supersample))
    for stroke in strokes:
        points = (stroke - low) * scale + offset
        points *= supersample
        path = [tuple(point) for point in points]
        if len(path) == 1:
            x, y = path[0]
            radius = line_width / 2
            draw.ellipse((x - radius, y - radius, x + radius, y + radius), fill=ink)
        else:
            draw.line(path, fill=ink, width=line_width, joint="curve")

    image = image.resize((width, height), Image.Resampling.LANCZOS)
    return np.array(image, dtype=np.uint8, order="C", copy=True), width, height


def levenshtein(left: list[str], right: list[str]) -> int:
    previous = list(range(len(right) + 1))
    for left_index, left_token in enumerate(left, start=1):
        current = [left_index]
        for right_index, right_token in enumerate(right, start=1):
            current.append(min(
                current[-1] + 1,
                previous[right_index] + 1,
                previous[right_index - 1] + (left_token != right_token),
            ))
        previous = current
    return previous[-1]


def load_recognizer(library_path: Path, model_path: Path, threads: int):
    os.add_dll_directory(str(library_path.parent))
    library = ctypes.WinDLL(str(library_path))
    library.crispembed_ocr_model_init.argtypes = [ctypes.c_char_p, ctypes.c_int]
    library.crispembed_ocr_model_init.restype = ctypes.c_void_p
    library.crispembed_ocr_model_free.argtypes = [ctypes.c_void_p]
    library.crispembed_ocr_model_free.restype = None
    library.crispembed_ocr_model_recognize.argtypes = [
        ctypes.c_void_p,
        ctypes.POINTER(ctypes.c_uint8),
        ctypes.c_int,
        ctypes.c_int,
        ctypes.c_int,
        ctypes.POINTER(ctypes.c_int),
    ]
    library.crispembed_ocr_model_recognize.restype = ctypes.c_void_p
    library.crispembed_ocr_model_last_error.argtypes = [ctypes.c_void_p]
    library.crispembed_ocr_model_last_error.restype = ctypes.c_char_p

    context = library.crispembed_ocr_model_init(os.fsencode(model_path), threads)
    if not context:
        raise RuntimeError(f"CrispEmbed could not load OCR model: {model_path}")

    def recognize(pixels: np.ndarray, width: int, height: int) -> tuple[str, float]:
        pixel_buffer = (ctypes.c_uint8 * pixels.size).from_buffer(pixels)
        output_length = ctypes.c_int()
        started = time.perf_counter()
        output_pointer = library.crispembed_ocr_model_recognize(
            context, pixel_buffer, width, height, 1, ctypes.byref(output_length)
        )
        elapsed_ms = (time.perf_counter() - started) * 1000
        if not output_pointer:
            error_pointer = library.crispembed_ocr_model_last_error(context)
            detail = error_pointer.decode("utf-8", errors="replace") if error_pointer else ""
            raise RuntimeError(f"CrispEmbed OCR inference failed: {detail}")
        prediction = ctypes.string_at(output_pointer, output_length.value).decode(
            "utf-8", errors="replace"
        )
        return prediction, elapsed_ms

    return library, context, recognize


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--dataset-root", required=True, type=Path)
    parser.add_argument("--manifest", required=True, type=Path)
    parser.add_argument("--library", required=True, type=Path,
                        help="CrispEmbed DLL path, used to keep model initialization outside per-sample timing")
    parser.add_argument("--model", required=True, type=Path)
    parser.add_argument("--model-family", choices=("posformer", "texteller3"), default="posformer")
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--threads", type=int, default=1)
    parser.add_argument("--polarity", choices=("black-on-white", "white-on-black"),
                        default="black-on-white")
    parser.add_argument("--limit", type=int,
                        help="evaluate the first N manifest rows for a smoke run")
    parser.add_argument("--expected-manifest-sha256", default=EXPECTED_VALIDATION_SHA256)
    args = parser.parse_args()

    manifest_bytes = args.manifest.read_bytes()
    manifest_hash = hashlib.sha256(manifest_bytes).hexdigest()
    if manifest_hash != args.expected_manifest_sha256:
        raise ValueError(f"Fixed validation manifest SHA-256 mismatch: {manifest_hash}")
    rows = [json.loads(line) for line in manifest_bytes.decode("utf-8").splitlines() if line.strip()]
    if args.limit is not None:
        rows = rows[:args.limit]

    library, context, recognize = load_recognizer(args.library, args.model, args.threads)
    results = []
    try:
        for index, row in enumerate(rows, start=1):
            strokes, expected = read_sample(args.dataset_root, row)
            started = time.perf_counter()
            pixels, width, height = render_strokes(strokes, args.polarity)
            prediction, inference_ms = recognize(pixels, width, height)
            if args.model_family == "texteller3":
                prediction = unwrap_display_math(prediction)
            total_ms = (time.perf_counter() - started) * 1000
            expected_tokens = TOKEN_PATTERN.findall(expected)
            predicted_tokens = TOKEN_PATTERN.findall(prediction)
            distance = levenshtein(expected_tokens, predicted_tokens)
            results.append({
                "SampleId": row["SampleId"],
                "GroundTruth": expected,
                "Prediction": prediction,
                "LatexTokenExact": expected_tokens == predicted_tokens,
                "TokenEditDistance": distance,
                "GroundTruthTokens": len(expected_tokens),
                "StrokeCount": len(strokes),
                "InferenceMilliseconds": inference_ms,
                "EndToEndMilliseconds": total_ms,
                "RenderWidth": width,
                "RenderHeight": height,
            })
            if index % 25 == 0:
                print(f"{index}/{len(rows)} formulas", flush=True)
    finally:
        library.crispembed_ocr_model_free(context)

    args.output.parent.mkdir(parents=True, exist_ok=True)
    payload = "".join(json.dumps(row, ensure_ascii=False) + "\n" for row in results).encode("utf-8")
    args.output.write_bytes(payload)
    correct = sum(row["LatexTokenExact"] for row in results)
    report = {
        "run": f"mathwriting-{args.model_family}-vector-validation",
        "modelFamily": args.model_family,
        "evaluationSplit": "validation",
        "evaluationManifestSha256": manifest_hash,
        "sampleCount": len(results),
        "completeFixedValidation": len(results) == 500,
        "polarity": args.polarity,
        "modelPath": str(args.model.resolve()),
        "modelBytes": args.model.stat().st_size,
        "modelSha256": hashlib.sha256(args.model.read_bytes()).hexdigest(),
        "runtimeDllBytes": args.library.stat().st_size,
        "runtimeDllSha256": hashlib.sha256(args.library.read_bytes()).hexdigest(),
        "latexTokenExactMatch": correct / max(1, len(results)),
        "latexTokenCorrect": correct,
        "latexTokenExactMatchTarget": 0.95,
        "targetReached": len(results) == 500 and correct / 500 >= 0.95,
        "tokenErrorRate": sum(row["TokenEditDistance"] for row in results)
        / max(1, sum(row["GroundTruthTokens"] for row in results)),
        "meanInferenceMilliseconds": statistics.mean(row["InferenceMilliseconds"] for row in results),
        "p95InferenceMilliseconds": float(np.percentile(
            [row["InferenceMilliseconds"] for row in results], 95
        )),
        "meanEndToEndMilliseconds": statistics.mean(row["EndToEndMilliseconds"] for row in results),
        "p95EndToEndMilliseconds": float(np.percentile(
            [row["EndToEndMilliseconds"] for row in results], 95
        )),
        "predictionFile": str(args.output.resolve()),
        "predictionFileSha256": hashlib.sha256(payload).hexdigest(),
    }
    report_path = args.output.with_suffix(args.output.suffix + ".evaluation.json")
    report_path.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
