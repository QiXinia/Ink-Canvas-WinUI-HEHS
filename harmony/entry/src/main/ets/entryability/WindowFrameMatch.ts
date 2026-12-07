export const FOLLOW_WIDTH = 96;
export const FOLLOW_HEIGHT = 64;

export interface FrameTransform {
  scale: number;
  x: number;
  y: number;
}

interface FrameMatch {
  x: number;
  y: number;
  nextX: number;
  nextY: number;
}

interface TextureSample {
  x: number;
  y: number;
  value: number;
}

interface ScoredTransform {
  score: number;
  transform: FrameTransform;
}

export interface FrameAnchor {
  x: number;
  y: number;
  width: number;
}

function luminance(pixels: Uint8Array, x: number, y: number): number {
  const ix = Math.floor(x);
  const iy = Math.floor(y);
  const fx = x - ix;
  const fy = y - iy;
  const index = iy * FOLLOW_WIDTH + ix;
  const top = pixels[index] * (1 - fx) + pixels[index + 1] * fx;
  const bottom = pixels[index + FOLLOW_WIDTH] * (1 - fx) + pixels[index + FOLLOW_WIDTH + 1] * fx;
  return top * (1 - fy) + bottom * fy;
}

function scoreAnchor(samples: TextureSample[], frame: Uint8Array, x: number, y: number, scale: number,
  variance: number): number {
  let sum = 0;
  let squares = 0;
  let covariance = 0;
  for (const sample of samples) {
    const px = x + sample.x * scale;
    const py = y + sample.y * scale;
    if (px < 0 || py < 0 || px >= FOLLOW_WIDTH - 1 || py >= FOLLOW_HEIGHT - 1) return Infinity;
    const value = luminance(frame, px, py);
    sum += value;
    squares += value * value;
    covariance += value * sample.value;
  }
  const energy = squares - sum * sum / samples.length;
  return energy >= 10 * samples.length ? 1 - covariance / Math.sqrt(variance * energy) : Infinity;
}

// Reflow may move a title or image independently of browser chrome and adjacent paragraphs.
export function matchWindowAnchor(before: Uint8Array, after: Uint8Array, anchor: FrameAnchor): FrameTransform | null {
  const radius = Math.round(Math.max(11, Math.min(19, anchor.width / 2 + 3)));
  const x = Math.min(FOLLOW_WIDTH - radius - 2, Math.max(radius + 1, anchor.x));
  const y = Math.min(FOLLOW_HEIGHT - 6, Math.max(7, anchor.y));
  const samples: TextureSample[] = [];
  let sum = 0;
  for (let dy = -5; dy <= 3; dy++) {
    for (let dx = -radius; dx <= radius; dx++) {
      const value = luminance(before, x + dx, y + dy);
      samples.push({ x: dx, y: dy, value });
      sum += value;
    }
  }
  const mean = sum / samples.length;
  let variance = 0;
  for (const sample of samples) {
    sample.value -= mean;
    variance += sample.value * sample.value;
  }
  if (variance < samples.length * 16) return null;
  const candidates: ScoredTransform[] = [];
  for (let step = 0; step <= 8; step++) {
    const scale = 0.76 + step * 0.07;
    for (let dx = -20; dx <= 20; dx++) {
      for (let dy = -20; dy <= 20; dy += 0.5) {
        const score = scoreAnchor(samples, after, x + dx, y + dy, scale, variance) +
          0.0025 * Math.hypot(dx, dy) + 0.08 * Math.abs(1 - scale);
        if (score < 0.43) candidates.push({ score, transform: { scale, x: dx, y: dy } });
      }
    }
  }
  candidates.sort((a, b) => a.score - b.score);
  const coarse = candidates[0];
  if (coarse === undefined) return null;
  let best = coarse;
  for (let ds = -3; ds <= 3; ds++) {
    const scale = coarse.transform.scale + ds * 0.0125;
    for (let dx = -4; dx <= 4; dx++) {
      for (let dy = -3; dy <= 3; dy++) {
        const shiftX = coarse.transform.x + dx * 0.25;
        const shiftY = coarse.transform.y + dy * 0.125;
        const score = scoreAnchor(samples, after, x + shiftX, y + shiftY, scale, variance) +
          0.0025 * Math.hypot(shiftX, shiftY) + 0.08 * Math.abs(1 - scale);
        if (score < best.score) best = { score, transform: { scale, x: shiftX, y: shiftY } };
      }
    }
  }
  const match = best.transform;
  if (best.score > 0.35 || candidates.some(candidate => candidate.score < best.score + 0.028 &&
    Math.hypot(candidate.transform.x - match.x, candidate.transform.y - match.y) > 4)) return null;
  return { scale: match.scale, x: x * (1 - match.scale) + match.x, y: y * (1 - match.scale) + match.y };
}

const SCROLL_BAND_WIDTH = 8;
const SCROLL_BANDS = 9;
const SCROLL_BAND_INSET = 16;

function rowDarkness(pixels: Uint8Array): Float32Array {
  const rows = new Float32Array(FOLLOW_HEIGHT * SCROLL_BANDS);
  for (let y = 0; y < FOLLOW_HEIGHT; y++) {
    for (let band = 0; band < SCROLL_BANDS; band++) {
      const start = y * FOLLOW_WIDTH + SCROLL_BAND_INSET + band * SCROLL_BAND_WIDTH;
      let sum = 0;
      for (let x = 0; x < SCROLL_BAND_WIDTH; x++) sum += 255 - pixels[start + x];
      rows[y * SCROLL_BANDS + band] = sum / SCROLL_BAND_WIDTH;
    }
  }
  return rows;
}

function scrollScore(before: Float32Array, after: Float32Array, dy: number): number {
  const shift = Math.floor(dy);
  const fraction = dy - shift;
  let dot = 0;
  let beforeEnergy = 0;
  let afterEnergy = 0;
  let rows = 0;
  for (let y = 9; y < FOLLOW_HEIGHT - 6; y++) {
    const next = y + shift;
    if (next < 5 || next >= FOLLOW_HEIGHT - 5) continue;
    rows++;
    for (let band = 0; band < SCROLL_BANDS; band++) {
      const a = before[y * SCROLL_BANDS + band];
      const position = next * SCROLL_BANDS + band;
      const b = after[position] * (1 - fraction) + after[position + SCROLL_BANDS] * fraction;
      dot += a * b;
      beforeEnergy += a * a;
      afterEnergy += b * b;
    }
  }
  if (Math.min(beforeEnergy, afterEnergy) < rows * SCROLL_BANDS * 18) return Infinity;
  return 1 - dot / Math.sqrt(beforeEnergy * afterEnergy) + (FOLLOW_HEIGHT - 15 - rows) * 0.0015;
}

// Horizontal averages retain thin text lines that are ambiguous as small square features.
function matchVerticalScroll(before: Uint8Array, after: Uint8Array): FrameTransform | null {
  const previousRows = rowDarkness(before);
  const nextRows = rowDarkness(after);
  const stationary = scrollScore(previousRows, nextRows, 0);
  const candidates: ScoredTransform[] = [];
  for (let step = -96; step <= 96; step++) {
    const y = step / 4;
    const score = scrollScore(previousRows, nextRows, y);
    if (score < 0.24 && stationary - score > 0.09) {
      candidates.push({ score, transform: { scale: 1, x: 0, y } });
    }
  }
  candidates.sort((a, b) => a.score - b.score);
  const best = candidates[0];
  if (best === undefined || Math.abs(best.transform.y) < 0.75) return null;
  const ambiguous = candidates.some(candidate => candidate.score < best.score + 0.035 &&
    Math.abs(candidate.transform.y - best.transform.y) > 2);
  return ambiguous ? null : best.transform;
}

function scoreTransform(samples: TextureSample[], pixels: Uint8Array, transform: FrameTransform): number {
  let error = 0;
  let overlap = 0;
  for (const point of samples) {
    const x = point.x * transform.scale + transform.x;
    const y = point.y * transform.scale + transform.y;
    if (x < 0 || x >= FOLLOW_WIDTH - 1 || y < 0 || y >= FOLLOW_HEIGHT - 1) continue;
    const ix = Math.floor(x);
    const iy = Math.floor(y);
    const at = iy * FOLLOW_WIDTH + ix;
    const fx = x - ix;
    const fy = y - iy;
    const top = pixels[at] * (1 - fx) + pixels[at + 1] * fx;
    const bottom = pixels[at + FOLLOW_WIDTH] * (1 - fx) + pixels[at + FOLLOW_WIDTH + 1] * fx;
    error += Math.min(50, Math.abs(point.value - (top * (1 - fy) + bottom * fy)));
    overlap++;
  }
  return overlap < samples.length * 0.45 ? Infinity : error / overlap + 8 * (1 - overlap / samples.length);
}

function searchWindowZoom(before: Uint8Array, after: Uint8Array): FrameTransform | null {
  const samples: TextureSample[] = [];
  for (let y = 9; y < FOLLOW_HEIGHT - 5; y += 4) {
    for (let x = 5; x < FOLLOW_WIDTH - 5; x += 4) {
      const at = y * FOLLOW_WIDTH + x;
      const contrast = Math.abs(before[at - 1] - before[at + 1]) +
        Math.abs(before[at - FOLLOW_WIDTH] - before[at + FOLLOW_WIDTH]);
      if (contrast >= 24) samples.push({ x, y, value: before[at] });
    }
  }
  if (samples.length < 18) return null;
  const candidates: ScoredTransform[] = [];
  for (let index = 0; index <= 10; index++) {
    const scale = 0.65 + index * 0.095;
    const originX = (1 - scale) * FOLLOW_WIDTH / 2;
    const originY = (1 - scale) * FOLLOW_HEIGHT / 2;
    for (let dx = -24; dx <= 24; dx += 4) {
      for (let dy = -28; dy <= 28; dy += 4) {
        const transform: FrameTransform = { scale, x: originX + dx, y: originY + dy };
        const score = scoreTransform(samples, after, transform);
        if (score < 24) candidates.push({ score, transform });
      }
    }
  }
  candidates.sort((a: ScoredTransform, b: ScoredTransform) => a.score - b.score);
  const refined: ScoredTransform[] = [];
  for (const candidate of candidates.slice(0, 12)) {
    let best = candidate;
    for (let ds = -2; ds <= 2; ds++) {
      const scale = candidate.transform.scale + ds * 0.024;
      if (scale < 0.65 || scale > 1.6) continue;
      const delta = candidate.transform.scale - scale;
      for (let dx = -3; dx <= 3; dx++) {
        for (let dy = -3; dy <= 3; dy++) {
          const transform: FrameTransform = {
            scale,
            x: candidate.transform.x + delta * FOLLOW_WIDTH / 2 + dx,
            y: candidate.transform.y + delta * FOLLOW_HEIGHT / 2 + dy
          };
          const score = scoreTransform(samples, after, transform);
          if (score < best.score) best = { score, transform };
        }
      }
    }
    refined.push(best);
  }
  refined.sort((a: ScoredTransform, b: ScoredTransform) => a.score - b.score);
  const best = refined[0];
  if (best === undefined || best.score > 12) return null;
  const ambiguous = refined.some((candidate: ScoredTransform) => candidate.score < best.score + 2 &&
    (Math.abs(candidate.transform.scale - best.transform.scale) > 0.09 ||
      Math.hypot(candidate.transform.x - best.transform.x, candidate.transform.y - best.transform.y) > 6));
  return ambiguous ? null : best.transform;
}

function estimateSupport(matches: FrameMatch[], transform: FrameTransform): number {
  let count = 0;
  for (const point of matches) {
    if (Math.hypot(point.x * transform.scale + transform.x - point.nextX,
      point.y * transform.scale + transform.y - point.nextY) <= 2.25) count++;
  }
  return count;
}

// Each tile supplies at most one independently matched feature. Repeated and flat patches
// are discarded before fitting a common translation and uniform scale.
export function matchWindowFrame(before: Uint8Array, after: Uint8Array): FrameTransform | null {
  if (before.length !== FOLLOW_WIDTH * FOLLOW_HEIGHT || after.length !== before.length) return null;
  let difference = 0;
  for (let i = 0; i < before.length; i++) difference += Math.abs(before[i] - after[i]);
  if (difference / before.length < 0.65) return { scale: 1, x: 0, y: 0 };
  const vertical = matchVerticalScroll(before, after);
  if (vertical !== null) return vertical;
  const matches: FrameMatch[] = [];
  const offsets = [-2, 0, 2];
  for (let y = 11; y < FOLLOW_HEIGHT - 8; y += 10) {
    for (let x = 10; x < FOLLOW_WIDTH - 8; x += 12) {
      const center = before[y * FOLLOW_WIDTH + x];
      let contrast = 0;
      for (const oy of offsets) {
        for (const ox of offsets) contrast += Math.abs(before[(y + oy) * FOLLOW_WIDTH + x + ox] - center);
      }
      if (contrast < 105) continue;
      let best = Infinity;
      let second = Infinity;
      let bestX = x;
      let bestY = y;
      const minY = Math.max(2, y - 27);
      const maxY = Math.min(FOLLOW_HEIGHT - 3, y + 27);
      const minX = Math.max(2, x - 20);
      const maxX = Math.min(FOLLOW_WIDTH - 3, x + 20);
      for (let yy = minY; yy <= maxY; yy++) {
        for (let xx = minX; xx <= maxX; xx++) {
          let error = 0;
          for (const oy of offsets) {
            for (const ox of offsets) {
              error += Math.abs(before[(y + oy) * FOLLOW_WIDTH + x + ox] -
                after[(yy + oy) * FOLLOW_WIDTH + xx + ox]);
            }
          }
          if (error < best) {
            second = best;
            best = error;
            bestX = xx;
            bestY = yy;
          } else if (error < second) {
            second = error;
          }
        }
      }
      if (best <= 200 && (best + 6) * 1.2 < second) matches.push({ x, y, nextX: bestX, nextY: bestY });
    }
  }
  if (matches.length < 4) return searchWindowZoom(before, after);
  let best: FrameTransform | null = null;
  let support = 0;
  for (const a of matches) {
    for (const b of matches) {
      const span = Math.hypot(a.x - b.x, a.y - b.y);
      if (span < 24) continue;
      const ratio = Math.hypot(a.nextX - b.nextX, a.nextY - b.nextY) / span;
      const scale = Math.abs(ratio - 1) < 0.035 ? 1 : ratio;
      if (scale < 0.65 || scale > 1.6) continue;
      const trial: FrameTransform = { scale, x: a.nextX - scale * a.x, y: a.nextY - scale * a.y };
      const count = estimateSupport(matches, trial);
      if (count > support) {
        support = count;
        best = trial;
      }
    }
  }
  if (best === null || support < Math.max(4, Math.ceil(matches.length * 0.6))) {
    return searchWindowZoom(before, after);
  }
  // Average the residual of matching features to reduce quantization jitter.
  let x = 0;
  let y = 0;
  for (const point of matches) {
    const dx = point.nextX - point.x * best.scale;
    const dy = point.nextY - point.y * best.scale;
    if (Math.hypot(dx - best.x, dy - best.y) <= 2.25) {
      x += dx;
      y += dy;
    }
  }
  return { scale: best.scale, x: x / support, y: y / support };
}
