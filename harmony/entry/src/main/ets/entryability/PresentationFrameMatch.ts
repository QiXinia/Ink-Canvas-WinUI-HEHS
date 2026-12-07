import { FOLLOW_HEIGHT, FOLLOW_WIDTH } from './WindowFrameMatch';

const SIGNATURE_WIDTH = 32;
const SIGNATURE_HEIGHT = 24;

export interface PresentationMatch {
  index: number;
  left: number;
  top: number;
  width: number;
  height: number;
}

function sampleFrame(frame: Uint8Array, match: PresentationMatch): Float32Array {
  const result = new Float32Array(SIGNATURE_WIDTH * SIGNATURE_HEIGHT);
  for (let y = 0; y < SIGNATURE_HEIGHT; y++) {
    const top = Math.round(match.top + y * match.height / SIGNATURE_HEIGHT);
    const bottom = Math.max(top + 1, Math.round(match.top + (y + 1) * match.height / SIGNATURE_HEIGHT));
    for (let x = 0; x < SIGNATURE_WIDTH; x++) {
      const left = Math.round(match.left + x * match.width / SIGNATURE_WIDTH);
      const right = Math.max(left + 1, Math.round(match.left + (x + 1) * match.width / SIGNATURE_WIDTH));
      let sum = 0;
      for (let yy = top; yy < bottom; yy++) {
        for (let xx = left; xx < right; xx++) sum += frame[yy * FOLLOW_WIDTH + xx];
      }
      result[y * SIGNATURE_WIDTH + x] = sum / ((bottom - top) * (right - left));
    }
  }
  return result;
}

function signatureScore(current: Float32Array, reference: Uint8Array): number {
  let sumA = 0;
  let sumB = 0;
  let squaredA = 0;
  let squaredB = 0;
  let dot = 0;
  let error = 0;
  for (let i = 0; i < current.length; i++) {
    const a = current[i];
    const b = reference[i];
    sumA += a;
    sumB += b;
    squaredA += a * a;
    squaredB += b * b;
    dot += a * b;
    error += Math.abs(a - b);
  }
  const count = current.length;
  const energyA = squaredA - sumA * sumA / count;
  const energyB = squaredB - sumB * sumB / count;
  if (Math.min(energyA, energyB) < count * 15) return Infinity;
  return 1 - (dot - sumA * sumB / count) / Math.sqrt(energyA * energyB) + error / (count * 255) * 0.45;
}

export function matchPresentation(frame: Uint8Array, slides: Uint8Array[], shape: number): PresentationMatch | null {
  const candidates: PresentationMatch[] = [];
  // Fit the slide inside the player. In windowed mode, account for the title bar above the slide.
  for (const header of [0, 3, 6]) {
    const usableHeight = FOLLOW_HEIGHT - header;
    const width = Math.min(FOLLOW_WIDTH, usableHeight * shape);
    const height = width / shape;
    candidates.push({ index: -1, left: (FOLLOW_WIDTH - width) / 2, top: header + (usableHeight - height) / 2, width, height });
  }
  let best: PresentationMatch | null = null;
  let bestScore = Infinity;
  let secondScore = Infinity;
  const scores = new Float32Array(slides.length).fill(Infinity);
  for (const candidate of candidates) {
    const observed = sampleFrame(frame, candidate);
    for (let i = 0; i < slides.length; i++) {
      const score = signatureScore(observed, slides[i]);
      scores[i] = Math.min(scores[i], score);
      if (score < bestScore) {
        bestScore = score;
        best = { index: i, left: candidate.left, top: candidate.top, width: candidate.width, height: candidate.height };
      }
    }
  }
  if (best === null || bestScore > 0.38) return null;
  for (let i = 0; i < scores.length; i++) if (i !== best.index) secondScore = Math.min(secondScore, scores[i]);
  return secondScore - bestScore >= 0.055 ? best : null;
}
