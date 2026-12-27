// Read only the luma plane of the analysis stream. No frame is retained or uploaded.
import { validSheet } from './PaperScanModel';

export function trackPaper(data: Uint8Array, width: number, height: number, stride: number, step: number): number[] {
  if (width < 32 || height < 32 || step < 1 || stride < (width - 1) * step + 1 ||
    (height - 1) * stride + (width - 1) * step >= data.length) return [];
  const scale = Math.min(1, 192 / Math.max(width, height));
  const w = Math.max(2, Math.round(width * scale));
  const h = Math.max(2, Math.round(height * scale));
  const light = new Uint8Array(w * h);
  const histogram = new Uint32Array(256);
  let sum = 0;
  for (let y = 0; y < h; y++) {
    const row = Math.round(y * (height - 1) / (h - 1)) * stride;
    for (let x = 0; x < w; x++) {
      const value = data[row + Math.round(x * (width - 1) / (w - 1)) * step];
      light[y * w + x] = value;
      histogram[value]++;
      sum += value;
    }
  }
  let count = 0;
  let partial = 0;
  let threshold = 0;
  let maxVariance = 0;
  let contrast = 0;
  for (let i = 0; i < 255; i++) {
    count += histogram[i];
    partial += i * histogram[i];
    const rest = w * h - count;
    if (!count || !rest) continue;
    const dark = partial / count;
    const bright = (sum - partial) / rest;
    const variance = count * rest * (bright - dark) * (bright - dark);
    if (variance > maxVariance) {
      maxVariance = variance;
      threshold = Math.max(60, (bright + dark) / 2);
      contrast = bright - dark;
    }
  }
  if (contrast < 28) return [];
  let largest = 0;
  let best: number[] = [];
  const queue = new Int32Array(light.length);
  for (let start = 0; start < light.length; start++) {
    if (light[start] < threshold) continue;
    let tail = 0;
    const add = (index: number): void => {
      if (light[index] >= threshold) {
        queue[tail++] = index;
        light[index] = 0;
      }
    };
    const scores: number[] = [-Infinity, -Infinity, -Infinity, -Infinity];
    const corners: number[] = [];
    add(start);
    for (let head = 0; head < tail; head++) {
      const i = queue[head];
      const x = i % w;
      const y = Math.floor(i / w);
      if (x > 0) add(i - 1);
      if (x + 1 < w) add(i + 1);
      if (y > 0) add(i - w);
      if (y + 1 < h) add(i + w);
      for (let c = 0; c < 4; c++) {
        const score = (c === 1 || c === 2 ? x : -x) + (c >= 2 ? y : -y);
        if (score <= scores[c]) continue;
        scores[c] = score;
        corners[2 * c] = x / (w - 1);
        corners[2 * c + 1] = y / (h - 1);
      }
    }
    if (tail <= largest || tail < light.length * 0.12 || tail > light.length * 0.96 || !validSheet(corners)) continue;
    largest = tail;
    best = corners;
  }
  return best;
}

// Smooth small jitter, reset on large changes or when the paper disappears.
export function previewCorners(input: number[], previous: number[], rotation: number, mirrored: boolean): number[] {
  if (!validSheet(input)) return [];
  const next: number[] = [];
  for (let i = 0; i < 4; i++) {
    let x = input[2 * i];
    let y = input[2 * i + 1];
    let index = i;
    for (let angle = 0; angle < rotation; angle += 90) {
      const tmp = x;
      x = 1 - y;
      y = tmp;
      index = (index + 1) % 4;
    }
    if (mirrored) {
      index = (5 - index) % 4;
      x = 1 - x;
    }
    next[2 * index] = x;
    next[2 * index + 1] = y;
  }
  if (!validSheet(previous) || next.some((n: number, i: number) => Math.abs(n - previous[i]) > 0.06)) return next;
  const filtered = next.map((n: number, i: number) => n * 0.45 + previous[i] * 0.55);
  return validSheet(filtered) ? filtered : next;
}
