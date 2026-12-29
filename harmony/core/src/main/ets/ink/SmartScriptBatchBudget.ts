// @parity src/InkCanvas.Core/Ink/SmartScriptSession.cs
import { InkStroke, Rect } from './InkStroke';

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

class NeighborRegions {
  bounds: Rect = Rect.empty();
  readonly all: Rect[] = [];
  readonly wide: Rect[] = [];
  readonly tiles = new Map<string, Rect[]>();
}

function boundsTiles(bounds: Rect): number[] {
  return [Math.floor(bounds.Left / TILE_SIZE), Math.floor(bounds.Top / TILE_SIZE),
    Math.floor(bounds.Right / TILE_SIZE), Math.floor(bounds.Bottom / TILE_SIZE)];
}

function isWide(bounds: number[]): boolean {
  return (bounds[2] - bounds[0] + 1) * (bounds[3] - bounds[1] + 1) > MAX_TILES_PER_STROKE;
}

function validBounds(bounds: Rect): boolean {
  // Tile indices must permit unit increments even when an imported position is malformed.
  return Number.isSafeInteger(Math.floor(bounds.Left / TILE_SIZE)) && Number.isSafeInteger(Math.floor(bounds.Top / TILE_SIZE)) &&
    Number.isSafeInteger(Math.floor(bounds.Right / TILE_SIZE)) && Number.isSafeInteger(Math.floor(bounds.Bottom / TILE_SIZE));
}

export function collectNearbyScriptStrokes(eligible: InkStroke[], fixed: InkStroke[], canceled: () => boolean = () => false): InkStroke[] | null {
  if (eligible.length === 0 || fixed.length === 0) return [];
  const layers = new Map<number, NeighborRegions>();
  let pointCount = 0;
  for (let i = 0; i < eligible.length; i++) {
    if (i % 32 === 0 && canceled()) return null;
    const stroke = eligible[i];
    const bounds = stroke.bounds().inflate(SCRIPT_CONTACT_RADIUS_LIMIT);
    if (!validBounds(bounds)) return null;
    let region = layers.get(stroke.InkLayerIndex);
    if (region === undefined) {
      region = new NeighborRegions();
      layers.set(stroke.InkLayerIndex, region);
    }
    const tiles = boundsTiles(bounds);
    region.all.push(bounds);
    region.bounds = region.bounds.union(bounds);
    pointCount += stroke.Count;
    if (isWide(tiles)) {
      region.wide.push(bounds);
      continue;
    }
    for (let y = tiles[1]; y <= tiles[3]; y++) {
      for (let x = tiles[0]; x <= tiles[2]; x++) {
        const key = x + '/' + y;
        const existing = region.tiles.get(key);
        if (existing === undefined) region.tiles.set(key, [bounds]);
        else existing.push(bounds);
      }
    }
  }
  const neighbors: InkStroke[] = [];
  let checks = 0;
  for (let i = 0; i < fixed.length; i++) {
    if ((i % 64 === 0) && canceled()) return null;
    const stroke = fixed[i];
    const region = layers.get(stroke.InkLayerIndex);
    if (region === undefined || stroke.Count === 0) continue;
    const bounds = stroke.bounds();
    if (!validBounds(bounds)) return null;
    if (!region.bounds.intersects(bounds)) continue;
    const touches = (area: Rect): boolean => ++checks > MAX_CANDIDATES || area.intersects(bounds);
    const tiles = boundsTiles(bounds);
    let hit = region.wide.some(touches);
    if (!hit && isWide(tiles)) hit = region.all.some(touches);
    else {
      for (let y = tiles[1]; y <= tiles[3] && !hit; y++) {
        for (let x = tiles[0]; x <= tiles[2] && !hit; x++) hit = region.tiles.get(x + '/' + y)?.some(touches) ?? false;
      }
    }
    if (checks > MAX_CANDIDATES) return null;
    if (!hit) continue;
    pointCount += stroke.Count;
    if (stroke.Count > SCRIPT_BATCH_PATH_LIMIT || pointCount > SCRIPT_BATCH_POINT_LIMIT ||
      eligible.length + neighbors.length >= SCRIPT_BATCH_STROKE_LIMIT) return null;
    neighbors.push(stroke);
  }
  return neighbors;
}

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
export function budgetScriptContacts(strokes: InkStroke[], editableCount: number = strokes.length,
  canceled: () => boolean = () => false): ScriptContactPair[] | null {
  if (!withinScriptBatchBudget(strokes)) return null;
  let candidateCount = 0;
  let checks = 0;
  const tiles = new Map<string, number[]>();
  const result: ScriptContactPair[] = [];
  for (let i = 0; i < strokes.length; i++) {
    if ((i % 32 === 0) && canceled()) return null;
    const ink = strokes[i];
    const bounds = ink.bounds();
    if (!validBounds(bounds)) return null;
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
          if (candidateCount > MAX_CANDIDATES || (candidateCount % 256 === 0 && canceled())) return null;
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
