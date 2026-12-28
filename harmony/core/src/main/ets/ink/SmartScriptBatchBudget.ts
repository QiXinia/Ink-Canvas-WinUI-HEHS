// @parity src/InkCanvas.Core/Ink/SmartScriptSession.cs
import { InkStroke } from './InkStroke';

export const SCRIPT_CONTACT_RADIUS_LIMIT: number = 24;
export const SCRIPT_CONTACT_SEGMENT_LIMIT: number = 56;

const TILE_SIZE: number = 96;
export const SCRIPT_BATCH_STROKE_LIMIT: number = 4096;
export const SCRIPT_BATCH_POINT_LIMIT: number = 180000;
export const SCRIPT_BATCH_PATH_LIMIT: number = 8192;
const MAX_TILES_PER_STROKE: number = 96;
const MAX_CANDIDATES: number = 260000;
const MAX_CONTACT_PAIRS: number = 24000;
const MAX_CONTACT_SEGMENT_PAIRS: number = 2800000;

export class ScriptContactPair {
  readonly first: number;
  readonly second: number;

  constructor(first: number, second: number) {
    this.first = first;
    this.second = second;
  }
}

export function withinScriptBatchBudget(strokes: InkStroke[]): boolean {
  if (strokes.length > SCRIPT_BATCH_STROKE_LIMIT) return false;
  let points = 0;
  for (const ink of strokes) {
    points += ink.Count;
    if (ink.Count > SCRIPT_BATCH_PATH_LIMIT || points > SCRIPT_BATCH_POINT_LIMIT) return false;
  }
  return true;
}

// The result bounds the work for the exact contact pass. Refuse an overly dense batch before
// running layout or allocating an entry for every pair, so the document and undo stack stay intact.
export function budgetScriptContacts(strokes: InkStroke[], editableCount: number = strokes.length): ScriptContactPair[] | null {
  if (!withinScriptBatchBudget(strokes)) return null;
  let candidateCount = 0;
  let checks = 0;
  const tiles = new Map<string, number[]>();
  const result: ScriptContactPair[] = [];
  for (let i = 0; i < strokes.length; i++) {
    const ink = strokes[i];
    const bounds = ink.bounds();
    const x0 = Math.floor((bounds.Left - SCRIPT_CONTACT_RADIUS_LIMIT) / TILE_SIZE);
    const x1 = Math.floor((bounds.Right + SCRIPT_CONTACT_RADIUS_LIMIT) / TILE_SIZE);
    const y0 = Math.floor((bounds.Top - SCRIPT_CONTACT_RADIUS_LIMIT) / TILE_SIZE);
    const y1 = Math.floor((bounds.Bottom + SCRIPT_CONTACT_RADIUS_LIMIT) / TILE_SIZE);
    if ((x1 - x0 + 1) * (y1 - y0 + 1) > MAX_TILES_PER_STROKE) return null;
    const search = bounds.inflate(SCRIPT_CONTACT_RADIUS_LIMIT);
    const visited = new Set<number>();
    for (let y = y0; y <= y1; y++) {
      for (let x = x0; x <= x1; x++) {
        const nearby = tiles.get(ink.InkLayerIndex + '/' + x + '/' + y);
        if (nearby === undefined) continue;
        for (const j of nearby) {
          if (visited.has(j)) continue;
          visited.add(j);
          candidateCount++;
          if (candidateCount > MAX_CANDIDATES) return null;
          const previous = strokes[j];
          if (!search.intersects(previous.bounds())) continue;
          const first = Math.max(1, Math.min(SCRIPT_CONTACT_SEGMENT_LIMIT, previous.Count - 1));
          const second = Math.max(1, Math.min(SCRIPT_CONTACT_SEGMENT_LIMIT, ink.Count - 1));
          checks += first * second;
          if (checks > MAX_CONTACT_SEGMENT_PAIRS || result.length >= MAX_CONTACT_PAIRS) return null;
          result.push(new ScriptContactPair(j, i));
        }
      }
    }
    // Unselected strokes check against the selection without comparing against one another.
    if (i >= editableCount) continue;
    const left = Math.floor(bounds.Left / TILE_SIZE);
    const right = Math.floor(bounds.Right / TILE_SIZE);
    const top = Math.floor(bounds.Top / TILE_SIZE);
    const bottom = Math.floor(bounds.Bottom / TILE_SIZE);
    for (let y = top; y <= bottom; y++) {
      for (let x = left; x <= right; x++) {
        const key = ink.InkLayerIndex + '/' + x + '/' + y;
        const tile = tiles.get(key);
        if (tile === undefined) tiles.set(key, [i]);
        else tile.push(i);
      }
    }
  }
  return result;
}
