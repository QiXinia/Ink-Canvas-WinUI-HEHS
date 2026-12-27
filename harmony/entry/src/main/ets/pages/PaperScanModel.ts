import { SCAN_PAGE_LIMIT, SCAN_TEXT_LIMIT, SCAN_EDGE, SCAN_PAGE_CHARS, SCAN_MIN_CROSS } from './OfficeContract';

export { SCAN_PAGE_LIMIT };

// Shared by the ArkUI editor and gallery. Coordinates are fractions of the source,
// independent of the preview size and display density.
export interface ScanPreview {
  encoded: string;
  width: number;
  height: number;
  corners: number[];
  galleryId?: string;
}

export function fullSheet(): number[] {
  return [0, 0, 1, 0, 1, 1, 0, 1];
}

export function validSheet(corners: number[]): boolean {
  if (corners.length !== 8 || corners.some((v: number) => !Number.isFinite(v) || v < 0 || v > 1)) return false;
  for (let i = 0; i < 4; i++) {
    const a = i * 2;
    const b = ((i + 1) % 4) * 2;
    const c = ((i + 2) % 4) * 2;
    if ((corners[b] - corners[a]) * (corners[c + 1] - corners[b + 1]) -
      (corners[b + 1] - corners[a + 1]) * (corners[c] - corners[b]) < SCAN_MIN_CROSS) return false;
  }
  return true;
}

export function pickCorner(corners: number[], x: number, y: number, width: number, height: number): number {
  let nearest = -1;
  let best = 32;
  for (let i = 0; i < 4; i++) {
    const distance = Math.hypot(x - corners[2 * i] * width, y - corners[2 * i + 1] * height);
    if (distance <= best) {
      best = distance;
      nearest = i;
    }
  }
  return nearest;
}

export function moveCorner(corners: number[], index: number, x: number, y: number,
  width: number, height: number, marking: boolean): number[] {
  if (!Number.isInteger(index) || index < 0 || index > 3 || width <= 0 || height <= 0) return corners;
  const next = corners.slice();
  next[index * 2] = Math.min(1, Math.max(0, x / width));
  next[index * 2 + 1] = Math.min(1, Math.max(0, y / height));
  // While marking all four points the intermediate polygon may temporarily self-intersect.
  return marking || validSheet(next) ? next : corners;
}

export function scanPagesFit(pages: ScanPreview[]): boolean {
  if (pages.length === 0 || pages.length > SCAN_PAGE_LIMIT) return false;
  let total = 0;
  for (const page of pages) {
    if (!Number.isInteger(page.width) || !Number.isInteger(page.height) ||
      Math.min(page.width, page.height) < 1 || Math.max(page.width, page.height) > SCAN_EDGE ||
      !page.encoded.startsWith('/9j/') || page.encoded.length > SCAN_PAGE_CHARS) return false;
    total += page.encoded.length;
  }
  return total <= SCAN_TEXT_LIMIT;
}

// A correction edits the selected slot. Only an explicit "add" consumes another page.
export function saveScanPage(pages: ScanPreview[], page: ScanPreview, replace: number): ScanPreview[] | null {
  if (!Number.isInteger(replace) || replace < -1 || replace >= pages.length) return null;
  const next = pages.slice();
  if (replace === -1) next.push(page);
  else next[replace] = page;
  return scanPagesFit(next) ? next : null;
}

export function comparisonPages(total: number, selected: number, count: number): number[] {
  if (!Number.isInteger(total) || total < count || total > SCAN_PAGE_LIMIT || (count !== 2 && count !== 4)) return [];
  const first = Number.isInteger(selected) && selected >= 0 && selected < total ? selected : 0;
  const indices: number[] = [];
  for (let slot = 0; slot < count; slot++) indices.push((first + slot) % total);
  return indices;
}

export function selectComparisonPage(current: number[], slot: number, index: number, total: number): number[] {
  if (!Number.isInteger(slot) || slot < 0 || slot >= current.length ||
    !Number.isInteger(index) || index < 0 || index >= total || current[slot] === index) return current;
  const next = current.slice();
  const previous = current.indexOf(index);
  if (previous >= 0) next[previous] = current[slot];
  next[slot] = index;
  return next;
}

export function reorderScan(pages: ScanPreview[], from: number, to: number): ScanPreview[] {
  if (!Number.isInteger(from) || !Number.isInteger(to) || from < 0 || to < 0 ||
    from >= pages.length || to >= pages.length || from === to) return pages;
  const next = pages.slice();
  next.splice(to, 0, next.splice(from, 1)[0]);
  return next;
}
