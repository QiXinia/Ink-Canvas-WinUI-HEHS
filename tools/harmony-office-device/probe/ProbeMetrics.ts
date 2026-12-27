// Same thresholds and 36 x 36 density grid as OfficeDeviceMetrics.kt.
const CELLS = 36;
export const EDGE = CELLS * 8;

export interface Frame {
  width: number;
  height: number;
  printed: number;
  colors: number[];
  density: Float64Array;
}

export interface PageMetrics {
  width: number;
  height: number;
  printed: number;
  colors: number;
  referenceColors: number;
  textRecall: number;
  layout: number;
  aspectError: number;
  colorOverlap: number;
  pdfLayout: number;
}

function normalize(value: string): string {
  return value.normalize('NFKC').toLowerCase().replace(/[^\p{L}\p{N}]/gu, '');
}

export function textRecall(reference: string, actual: string): number {
  const a = normalize(reference);
  const b = normalize(actual);
  if (a.length < 2) return b.includes(a) ? 1 : 0;
  const available = new Map<number, number>();
  for (let i = 1; i < b.length; i++) {
    const key = (b.charCodeAt(i - 1) << 16) | b.charCodeAt(i);
    available.set(key, (available.get(key) ?? 0) + 1);
  }
  let matches = 0;
  for (let i = 1; i < a.length; i++) {
    const key = (a.charCodeAt(i - 1) << 16) | a.charCodeAt(i);
    const left = available.get(key) ?? 0;
    if (left > 0) {
      available.set(key, left - 1);
      matches++;
    }
  }
  return matches / (a.length - 1);
}

function white(channel: number, alpha: number, premultiplied: boolean): number {
  if (alpha === 255) return channel;
  return Math.min(255, (premultiplied ? channel : Math.round(channel * alpha / 255)) + 255 - alpha);
}

// PixelMap may be BGRA or RGBA. Composite transparency onto white as on Android's Canvas.
export function frame(width: number, height: number, pixels: Uint8Array, stride: number, order: string,
  opaque: boolean, premultiplied: boolean): Frame {
  if (!Number.isInteger(width) || !Number.isInteger(height) || width < 1 || height < 1 ||
    width > 8192 || height > 8192 || !Number.isInteger(stride) || stride < EDGE * 4 ||
    pixels.length < (EDGE - 1) * stride + EDGE * 4 || !['RGBA', 'BGRA', 'ARGB'].includes(order)) {
    throw new Error('pixel-format');
  }
  const density = new Float64Array(CELLS * CELLS);
  const colors: number[] = [0, 0, 0];
  const red = order.indexOf('R');
  const green = order.indexOf('G');
  const blue = order.indexOf('B');
  const alpha = order.indexOf('A');
  for (let y = 0; y < EDGE; y++) {
    for (let x = 0; x < EDGE; x++) {
      const index = y * stride + x * 4;
      const a = opaque ? 255 : pixels[index + alpha];
      const r = white(pixels[index + red], a, premultiplied);
      const g = white(pixels[index + green], a, premultiplied);
      const b = white(pixels[index + blue], a, premultiplied);
      const low = Math.min(r, g, b);
      const high = Math.max(r, g, b);
      if (255 - low > 18) density[(y >> 3) * CELLS + (x >> 3)] += (255 - low) / (255 * 64);
      if (high - low > 36) colors[high === r ? 0 : high === g ? 1 : 2]++;
    }
  }
  let printed = 0;
  for (let i = 0; i < density.length; i++) if (density[i] > 0.005) printed++;
  return { width, height, density, colors, printed };
}

function coverage(a: Float64Array, b: Float64Array): number {
  let total = 0;
  let matching = 0;
  for (let i = 0; i < a.length; i++) {
    if (a[i] === 0) continue;
    total += a[i];
    const x = i % CELLS;
    const y = Math.floor(i / CELLS);
    let best = 0;
    for (let row = Math.max(0, y - 1); row <= Math.min(y + 1, CELLS - 1); row++) {
      for (let col = Math.max(0, x - 1); col <= Math.min(x + 1, CELLS - 1); col++) {
        best = Math.max(best, b[row * CELLS + col]);
      }
    }
    matching += Math.min(a[i], best);
  }
  return total > 0 ? matching / total : 0;
}

export function layoutF1(reference: Frame, actual: Frame): number {
  const recall = coverage(reference.density, actual.density);
  const precision = coverage(actual.density, reference.density);
  return 2 * recall * precision / Math.max(0.00001, recall + precision);
}

export function measure(reference: Frame, actual: Frame, expectedText: string, actualText: string,
  aspect: number): PageMetrics {
  if (!Number.isFinite(aspect) || aspect <= 0) throw new Error('aspect');
  const expected = reference.colors[0] + reference.colors[1] + reference.colors[2];
  let overlap = 0;
  for (let i = 0; i < 3; i++) overlap += Math.min(reference.colors[i], actual.colors[i]);
  return {
    width: actual.width, height: actual.height, printed: actual.printed,
    colors: actual.colors[0] + actual.colors[1] + actual.colors[2], referenceColors: expected,
    textRecall: textRecall(expectedText, actualText), layout: layoutF1(reference, actual),
    aspectError: Math.abs(1 - actual.width / actual.height / aspect),
    colorOverlap: expected < 150 ? 1 : overlap / expected, pdfLayout: 0
  };
}

export function passed(page: PageMetrics): boolean {
  return page.printed > 0 && page.textRecall >= 0.90 && page.layout >= 0.65 &&
    page.aspectError <= 0.05 && page.colorOverlap >= 0.20 && page.pdfLayout >= 0.60 &&
    (page.referenceColors < 150 || page.colors > 0);
}
