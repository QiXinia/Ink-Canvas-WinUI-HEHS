// @parity src/InkCanvas.Core/Ink/SmartScriptSession.cs
import { Point2 } from '../math/Matrix3x2';
import { InkPoint } from './InkPoint';
import { InkStroke, Rect } from './InkStroke';
import { isHandwritingBody, isHandwritingStroke, isRawSmartScriptInk, refineSmartScriptOnline,
  refineSmartScriptStrokes } from './SmartScriptEngine';
import { ScriptStroke, groupScriptLines, prepareScriptLine } from './SmartScriptClusters';
import { SCRIPT_CONTACT_RADIUS_LIMIT, SCRIPT_CONTACT_SEGMENT_LIMIT, ScriptContactPair, budgetScriptContacts,
  withinScriptBatchBudget } from './SmartScriptBatchBudget';
import { clampScript, refineScriptGeometry } from './SmartScriptGeometry';
import { connectedScriptSpacing } from './SmartScriptSpacing';
import type { SmartScriptOptions } from './SmartScriptLayout';

export const SMART_SCRIPT_ONLINE_STROKE_POINTS: number = 1024;
const ONLINE_TOTAL_POINTS: number = 12000;

export interface RecentHandwriting {
  original: InkStroke;
  current: InkStroke;
}

interface InkContact {
  first: number[];
  second: number[];
}

interface InkTopology {
  locks: Set<number>[];
  groups: number[];
}

interface IndexedHandwriting {
  ink: RecentHandwriting;
  index: number;
}

const CONTACTS = new WeakMap<InkStroke, WeakMap<InkStroke, InkContact>>();

function vertexDistanceSquared(point: InkPoint, start: InkPoint, end: InkPoint): number {
  const dx = end.X - start.X;
  const dy = end.Y - start.Y;
  const len = dx * dx + dy * dy;
  const weight = len > 1e-8 ? clampScript(((point.X - start.X) * dx + (point.Y - start.Y) * dy) / len, 0, 1) : 0;
  const offX = point.X - start.X - weight * dx;
  const offY = point.Y - start.Y - weight * dy;
  return offX * offX + offY * offY;
}

function orientation(a: InkPoint, b: InkPoint, c: InkPoint): number {
  return (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
}

function touches(a: InkPoint, b: InkPoint, c: InkPoint, d: InkPoint, radius: number): boolean {
  if (Math.max(a.X, b.X) + radius < Math.min(c.X, d.X) || Math.max(c.X, d.X) + radius < Math.min(a.X, b.X) ||
    Math.max(a.Y, b.Y) + radius < Math.min(c.Y, d.Y) || Math.max(c.Y, d.Y) + radius < Math.min(a.Y, b.Y)) return false;
  if (orientation(a, b, c) * orientation(a, b, d) < 0 && orientation(c, d, a) * orientation(c, d, b) < 0) return true;
  const squared = radius * radius;
  return vertexDistanceSquared(a, c, d) <= squared || vertexDistanceSquared(b, c, d) <= squared ||
    vertexDistanceSquared(c, a, b) <= squared || vertexDistanceSquared(d, a, b) <= squared;
}

function contactBetween(a: InkStroke, b: InkStroke, cachedOnlyOnline: boolean): InkContact {
  let known = cachedOnlyOnline ? CONTACTS.get(a) : undefined;
  const cached = known?.get(b);
  if (cached !== undefined) return cached;
  if (cachedOnlyOnline && known === undefined) {
    known = new WeakMap<InkStroke, InkContact>();
    CONTACTS.set(a, known);
  }
  const result: InkContact = { first: [], second: [] };
  known?.set(b, result);
  const ab = a.bounds();
  const bb = b.bounds();
  const shorter = Math.min(Math.max(ab.width(), ab.height()), Math.max(bb.width(), bb.height()));
  const radius = Math.min(SCRIPT_CONTACT_RADIUS_LIMIT, Math.max(2.5,
    (a.Attributes.BaseWidth + b.Attributes.BaseWidth) * 0.70, Math.min(13, shorter * 0.11)));
  if (!ab.inflate(radius).intersects(bb)) return result;
  const first = a.Points;
  const second = b.Points;
  const strideA = Math.max(1, Math.ceil((first.length - 1) / SCRIPT_CONTACT_SEGMENT_LIMIT));
  const strideB = Math.max(1, Math.ceil((second.length - 1) / SCRIPT_CONTACT_SEGMENT_LIMIT));
  const lockA = new Set<number>();
  const lockB = new Set<number>();
  for (let i = 0; i < Math.max(1, first.length - 1); i += strideA) {
    const endA = Math.min(first.length - 1, i + strideA);
    for (let j = 0; j < Math.max(1, second.length - 1); j += strideB) {
      const endB = Math.min(second.length - 1, j + strideB);
      if (!touches(first[i], first[endA], second[j], second[endB], radius)) continue;
      for (let k = i; k <= endA; k++) lockA.add(k);
      for (let k = j; k <= endB; k++) lockB.add(k);
    }
  }
  result.first = Array.from(lockA);
  result.second = Array.from(lockB);
  return result;
}

function groupOf(parents: number[], start: number): number {
  let index = start;
  while (parents[index] !== index) {
    parents[index] = parents[parents[index]];
    index = parents[index];
  }
  return index;
}

function connectStrokes(strokes: RecentHandwriting[], candidates?: ScriptContactPair[]): InkTopology {
  const locked: Set<number>[] = [];
  const parents: number[] = [];
  const ordered: IndexedHandwriting[] = [];
  for (let i = 0; i < strokes.length; i++) {
    parents.push(i);
    locked.push(new Set<number>());
    if (candidates === undefined) ordered.push({ ink: strokes[i], index: i });
  }
  const connect = (first: number, second: number): void => {
    const contact = contactBetween(strokes[first].original, strokes[second].original, candidates === undefined);
    if (contact.first.length === 0) return;
    for (const index of contact.first) locked[first].add(index);
    for (const index of contact.second) locked[second].add(index);
    parents[groupOf(parents, second)] = groupOf(parents, first);
  };
  if (candidates !== undefined) {
    for (const pair of candidates) connect(pair.first, pair.second);
  } else {
    ordered.sort((a: IndexedHandwriting, b: IndexedHandwriting) => a.ink.original.bounds().Left - b.ink.original.bounds().Left);
    for (let i = 0; i < ordered.length; i++) {
      const a = ordered[i];
      const right = a.ink.original.bounds().Right;
      for (let j = i + 1; j < ordered.length; j++) {
        const b = ordered[j];
        if (b.ink.original.bounds().Left > right + SCRIPT_CONTACT_RADIUS_LIMIT) break;
        if (a.ink.original.InkLayerIndex === b.ink.original.InkLayerIndex) connect(a.index, b.index);
      }
    }
  }
  return { locks: locked, groups: parents.map((_value: number, index: number) => groupOf(parents, index)) };
}

function constrainedPoints(entry: RecentHandwriting, intended: InkStroke | undefined, locks: Set<number>,
  options: SmartScriptOptions): InkPoint[] {
  const original = entry.original;
  const connected = locks.size > 0;
  const bounds = original.bounds();
  const maxMove = connected ? 0.75 : clampScript(Math.max(bounds.width(), bounds.height()) * 0.085, 1.1, 3);
  // Intersecting strokes already form a glyph. Smooth their individual paths and keep
  // the original contact segments fixed until the user explicitly runs batch layout.
  const raw = original.Points;
  const refined = connected && intended !== undefined ? refineScriptGeometry(raw.map((p: InkPoint) => new Point2(p.X, p.Y)),
    original.Attributes.BaseWidth, options.strength, options.straightenStrokes, options.optimizeCjk) : null;
  return raw.map((point: InkPoint, index: number) => {
    const p = connected ? refined?.[index] : intended?.Points[index];
    const next = point.clone();
    if (p !== undefined && !locks.has(index)) {
      const dx = p.X - point.X;
      const dy = p.Y - point.Y;
      const delta = Math.sqrt(dx * dx + dy * dy);
      const weight = delta > maxMove ? maxMove / delta : 1;
      next.X += dx * weight;
      next.Y += dy * weight;
    }
    next.Width = intended?.Points[index]?.Width ?? point.Width;
    return next;
  });
}

function strokeWithPoints(original: InkStroke, points: InkPoint[]): InkStroke {
  const replacement = original.clone(false);
  replacement.restorePoints(points);
  replacement.complete();
  return replacement;
}

function displaced(current: InkStroke, points: InkPoint[], threshold: number): boolean {
  return points.some((point: InkPoint, index: number) => {
    const old = current.Points[index];
    const dx = point.X - old.X;
    const dy = point.Y - old.Y;
    return dx * dx + dy * dy > threshold;
  });
}

export function refineStableSmartScriptOnline(latest: InkStroke, recent: RecentHandwriting[],
  options: SmartScriptOptions): Map<InkStroke, InkStroke> {
  const changes = new Map<InkStroke, InkStroke>();
  if (options.strength <= 0 || latest.Count > SMART_SCRIPT_ONLINE_STROKE_POINTS || !isHandwritingStroke(latest)) return changes;
  const color = latest.Attributes.effectiveColor().packedArgb();
  const nearby = latest.bounds().inflate(SCRIPT_CONTACT_RADIUS_LIMIT);
  const entries: RecentHandwriting[] = [];
  let pointCount = latest.Count;
  for (const entry of recent) {
    const candidate = entry.original;
    if (candidate.InkLayerIndex !== latest.InkLayerIndex || !isRawSmartScriptInk(candidate)) continue;
    if (candidate.Count > SMART_SCRIPT_ONLINE_STROKE_POINTS) {
      if (nearby.intersects(candidate.bounds())) return changes;
      continue;
    }
    pointCount += candidate.Count;
    if (pointCount > ONLINE_TOTAL_POINTS) return changes;
    if (candidate.Attributes.effectiveColor().packedArgb() === color && isHandwritingStroke(candidate)) entries.push(entry);
  }
  const intended = refineSmartScriptOnline(latest, entries.map((entry: RecentHandwriting) => entry.original), options);
  entries.push({ current: latest, original: latest });
  const topology = connectStrokes(entries);
  const latestGroup = topology.groups[entries.length - 1];
  for (let i = 0; i < entries.length; i++) {
    const entry = entries[i];
    const next = intended.get(entry.original);
    const joining = topology.groups[i] === latestGroup && topology.locks[i].size > 0;
    if (next === undefined && (!joining || entry.current === entry.original)) continue;
    const points = constrainedPoints(entry, next, topology.locks[i], options);
    const threshold = entry.current === latest || joining ? 0.04 : 0.36;
    if (displaced(entry.current, points, threshold)) changes.set(entry.current, strokeWithPoints(entry.original, points));
  }
  return changes;
}

interface GroupMovement {
  x: number[];
  y: number[];
  bounds: Rect;
  shift: Point2;
}

interface SideMatch {
  body: number;
  distance: number;
}

function isSideComponent(stroke: InkStroke, a: Rect, b: Rect): boolean {
  const height = b.height();
  const gap = Math.max(a.Left - b.Right, b.Left - a.Right);
  const width = Math.max(a.Right, b.Right) - Math.min(a.Left, b.Left);
  if (stroke.Count < 3 || height <= 0 || gap > height * 0.08 || width < height * 0.66 || width > height * 1.24 ||
    b.width() > height * 0.88 || a.width() < height * 0.22 || a.width() > height * 0.60 ||
    a.height() < height * 0.32 || a.height() > height * 0.77 || a.Top < b.Top - height * 0.04 ||
    a.Bottom > b.Bottom + height * 0.04) return false;
  const first = stroke.Points[0];
  const last = stroke.Points[stroke.Count - 1];
  const turn = Math.max(Math.min(first.X, last.X) - a.Left, a.Right - Math.max(first.X, last.X));
  return turn > a.width() * 0.58 && Math.abs(first.Y - last.Y) > a.height() * 0.58;
}

function nearestSideBodies(strokes: InkStroke[], groups: number[], candidates: ScriptContactPair[]): Map<number, SideMatch> {
  const bounds = new Map<number, Rect>();
  const counts = new Map<number, number>();
  for (let i = 0; i < strokes.length; i++) {
    const group = groups[i];
    bounds.set(group, (bounds.get(group) ?? Rect.empty()).union(strokes[i].bounds()));
    counts.set(group, (counts.get(group) ?? 0) + 1);
  }
  const compared = new Map<number, Set<number>>();
  const results = new Map<number, SideMatch>();
  const consider = (side: number, body: number): void => {
    if (counts.get(side) !== 1 || (counts.get(body) ?? 0) < 2) return;
    if (strokes[side].Attributes.effectiveColor().packedArgb() !== strokes[body].Attributes.effectiveColor().packedArgb()) return;
    let known = compared.get(side);
    if (known === undefined) {
      known = new Set<number>();
      compared.set(side, known);
    }
    if (known.has(body)) return;
    known.add(body);
    const a = bounds.get(side) as Rect;
    const b = bounds.get(body) as Rect;
    if (!isSideComponent(strokes[side], a, b)) return;
    const dx = a.centerX() - b.centerX();
    const dy = a.centerY() - b.centerY();
    const distance = dx * dx + dy * dy;
    const previous = results.get(side);
    if (previous === undefined || distance < previous.distance - 1e-7) results.set(side, { body, distance });
    else if (Math.abs(distance - previous.distance) <= 1e-7) results.set(side, { body: -1, distance });
  };
  for (const pair of candidates) {
    if (pair.second >= strokes.length) continue;
    const a = groups[pair.first];
    const b = groups[pair.second];
    if (a === b) continue;
    consider(a, b);
    consider(b, a);
  }
  return results;
}

function cjkSpacingGroups(strokes: InkStroke[], groups: number[], candidates: ScriptContactPair[]): number[] {
  const parents = groups.slice();
  const sides = nearestSideBodies(strokes, groups, candidates);
  const indexes = new Map<InkStroke, number>();
  const layers = new Map<number, ScriptStroke[]>();
  for (let i = 0; i < strokes.length; i++) {
    const stroke = strokes[i];
    indexes.set(stroke, i);
    let layer = layers.get(stroke.InkLayerIndex);
    if (layer === undefined) {
      layer = [];
      layers.set(stroke.InkLayerIndex, layer);
    }
    const points = stroke.Points.map((point: InkPoint): Point2 => new Point2(point.X, point.Y));
    layer.push(new ScriptStroke(stroke, points, !isHandwritingBody(stroke), false));
  }
  for (const layer of layers.values()) {
    for (const line of groupScriptLines(layer, true)) {
      prepareScriptLine(line, true);
      for (const glyph of line.glyphs) {
        if (!glyph.cjk || glyph.strokes.length < 2) continue;
        let first = -1;
        for (const stroke of glyph.strokes) {
          const next = indexes.get(stroke.source) as number;
          if (sides.has(next)) continue;
          if (first < 0) first = next;
          else parents[groupOf(parents, next)] = groupOf(parents, first);
        }
      }
    }
  }
  sides.forEach((match: SideMatch, side: number): void => {
    if (match.body >= 0) parents[groupOf(parents, side)] = groupOf(parents, match.body);
  });
  return parents.map((_: number, index: number): number => groupOf(parents, index));
}

function translateScriptSpacing(original: InkStroke[], eligible: InkStroke[], indexes: number[], groups: number[],
  characters?: number, lines?: number, preserveClearance: boolean = false, anchors?: Set<number>): InkStroke[] | null {
  const offsets = connectedScriptSpacing(eligible, groups, characters, lines, preserveClearance, anchors);
  let result: InkStroke[] | null = null;
  for (let i = 0; i < eligible.length; i++) {
    const offset = offsets[i];
    if (Math.abs(offset.X) <= 1e-7 && Math.abs(offset.Y) < 0.4) continue;
    const stroke = eligible[i];
    const points = stroke.Points.map((point: InkPoint) => new InkPoint(point.X + offset.X, point.Y + offset.Y,
      point.Pressure, point.Width, point.TimeMs, point.TiltX, point.TiltY, point.HasPressure));
    result ??= original.slice();
    result[indexes[i]] = strokeWithPoints(stroke, points);
  }
  return result;
}

function resolveGroupMovement(movement: GroupMovement, bounded: boolean): void {
  movement.x.sort((a: number, b: number) => a - b);
  movement.y.sort((a: number, b: number) => a - b);
  const mid = (movement.x.length - 1) * 0.5;
  const dx = (movement.x[Math.floor(mid)] + movement.x[Math.ceil(mid)]) * 0.5;
  const dy = (movement.y[Math.floor(mid)] + movement.y[Math.ceil(mid)]) * 0.5;
  const distance = Math.sqrt(dx * dx + dy * dy);
  const cap = clampScript(0.10 * Math.max(movement.bounds.width(), movement.bounds.height()), 2, 12);
  const weight = bounded && distance > cap ? cap / distance : 1;
  movement.shift.X = dx * weight;
  movement.shift.Y = dy * weight;
}

function spaceBetween(first: GroupMovement, second: GroupMovement, horizontal: boolean): void {
  const one = first.bounds;
  const two = second.bounds;
  const gap = horizontal ? two.Left - one.Right : two.Top - one.Bottom;
  if (gap < 0 || gap > SCRIPT_CONTACT_RADIUS_LIMIT) return;
  const perpendicularGap = horizontal ? Math.max(0, one.Top - two.Bottom, two.Top - one.Bottom) :
    Math.max(0, one.Left - two.Right, two.Left - one.Right);
  if (perpendicularGap > SCRIPT_CONTACT_RADIUS_LIMIT) return;
  const a = horizontal ? first.shift.X : first.shift.Y;
  const b = horizontal ? second.shift.X : second.shift.Y;
  const approach = Math.max(0, a) + Math.max(0, -b);
  const allowance = Math.max(0, gap - Math.max(2, gap * 0.45));
  if (approach <= allowance) return;
  const weight = allowance / approach;
  if (horizontal) {
    if (a > 0) first.shift.X *= weight;
    if (b < 0) second.shift.X *= weight;
  } else {
    if (a > 0) first.shift.Y *= weight;
    if (b < 0) second.shift.Y *= weight;
  }
}

function preserveGroupGaps(movements: Map<number, GroupMovement>, groups: number[], candidates: ScriptContactPair[]): void {
  for (const pair of candidates) {
    if (pair.second >= groups.length) continue;
    const a = groups[pair.first];
    const b = groups[pair.second];
    if (a === b) continue;
    const first = movements.get(a);
    const second = movements.get(b);
    if (first === undefined || second === undefined) continue;
    if (first.bounds.Left <= second.bounds.Left) spaceBetween(first, second, true);
    else spaceBetween(second, first, true);
    if (first.bounds.Top <= second.bounds.Top) spaceBetween(first, second, false);
    else spaceBetween(second, first, false);
  }
}

export function nearbyFixedScriptStrokes(eligible: InkStroke[], fixed: InkStroke[]): InkStroke[] {
  if (fixed.length === 0 || eligible.length === 0) return [];
  const regions = new Map<number, Rect>();
  for (const stroke of eligible) {
    const bounds = stroke.bounds().inflate(SCRIPT_CONTACT_RADIUS_LIMIT);
    const region = regions.get(stroke.InkLayerIndex);
    regions.set(stroke.InkLayerIndex, region === undefined ? bounds : region.union(bounds));
  }
  return fixed.filter((stroke: InkStroke): boolean => stroke.Count > 0 &&
    (regions.get(stroke.InkLayerIndex)?.intersects(stroke.bounds()) ?? false));
}

export interface SmartScriptBatchOutcome {
  strokes: InkStroke[] | null;
  refused: boolean;
}

export function calculateSmartScriptBatch(original: InkStroke[], options: SmartScriptOptions,
  characterSpacing?: number, lineSpacing?: number, fixed: InkStroke[] = [], proposed?: InkStroke[]): SmartScriptBatchOutcome {
  if (!withinScriptBatchBudget(original) || (proposed !== undefined &&
    (proposed.length !== original.length || proposed.some((stroke: InkStroke, index: number) => stroke.Count !== original[index].Count)))) {
    return { strokes: null, refused: true };
  }
  const entries: RecentHandwriting[] = [];
  const indexes: number[] = [];
  for (let i = 0; i < original.length; i++) {
    if (!isHandwritingStroke(original[i])) continue;
    entries.push({ original: original[i], current: original[i] });
    indexes.push(i);
  }
  const eligible = entries.map((entry: RecentHandwriting) => entry.original);
  const neighbors = nearbyFixedScriptStrokes(eligible, fixed);
  const candidates = budgetScriptContacts(eligible.concat(neighbors), eligible.length);
  if (candidates === null) return { strokes: null, refused: true };
  const spacingOnly = characterSpacing !== undefined || lineSpacing !== undefined;
  const adjustment = (options.characterSpacing - 1) * Math.max(0.82, options.strength);
  // Use the same optical geometry at every character spacing. Apply changes to that gap as glyph translations.
  const baseline: SmartScriptOptions = adjustment === 0 ? options : {
    strength: options.strength, levelBaseline: options.levelBaseline, harmonizeSlant: options.harmonizeSlant,
    harmonizeHeight: options.harmonizeHeight, harmonizeSpacing: options.harmonizeSpacing, characterSpacing: 1,
    lineSpacing: options.lineSpacing, straightenStrokes: options.straightenStrokes, optimizeCjk: options.optimizeCjk
  };
  const refined = spacingOnly ? null : proposed ?? refineSmartScriptStrokes(original, baseline);
  if (!spacingOnly && refined === null && adjustment === 0) return { strokes: null, refused: false };
  const topology = connectStrokes(entries.concat(neighbors.map((stroke: InkStroke): RecentHandwriting =>
    ({ original: stroke, current: stroke }))), candidates);
  // Group the original ink before normalizing motion. Disconnected radicals can belong to the same glyph.
  const editableGroups = topology.groups.slice(0, eligible.length);
  const groups = options.optimizeCjk ? cjkSpacingGroups(eligible, editableGroups, candidates) : editableGroups;
  const fixedGroups = new Set(topology.groups.slice(eligible.length));
  const anchors = new Set<number>();
  for (let i = 0; i < eligible.length; i++) if (fixedGroups.has(editableGroups[i])) anchors.add(groups[i]);
  if (spacingOnly) {
    return { strokes: translateScriptSpacing(original, eligible, indexes, groups, characterSpacing, lineSpacing, false, anchors),
      refused: false };
  }
  if (refined === null) {
    return { strokes: translateScriptSpacing(original, eligible, indexes, groups, 1 + adjustment, undefined, true, anchors),
      refused: false };
  }
  const bounded = Math.abs(options.lineSpacing - 1) <= 0.01;
  const groupSizes = new Map<number, number>();
  for (const group of groups) groupSizes.set(group, (groupSizes.get(group) ?? 0) + 1);
  const movements = new Map<number, GroupMovement>();
  for (let i = 0; i < entries.length; i++) {
    const group = groups[i];
    if (!bounded && !anchors.has(group) && groupSizes.get(group) === 1) continue;
    const a = entries[i].original;
    const b = refined[indexes[i]];
    let movement = movements.get(group);
    if (movement === undefined) {
      movement = { x: [], y: [], bounds: Rect.empty(), shift: new Point2() };
      movements.set(group, movement);
    }
    movement.x.push(b.bounds().centerX() - a.bounds().centerX());
    movement.y.push(b.bounds().centerY() - a.bounds().centerY());
    movement.bounds = movement.bounds.union(a.bounds());
  }
  movements.forEach((movement: GroupMovement, group: number): void => {
    if (!anchors.has(group)) resolveGroupMovement(movement, bounded);
  });
  if (bounded) preserveGroupGaps(movements, groups, candidates);
  const result = refined.slice();
  for (let i = 0; i < entries.length; i++) {
    const originalStroke = entries[i].original;
    const locks = topology.locks[i];
    const movement = movements.get(groups[i]);
    if (movement === undefined) continue;
    const intendedStroke = refined[indexes[i]];
    let points: InkPoint[];
    let dx = movement.shift.X;
    let dy = movement.shift.Y;
    if (locks.size > 0) {
      points = constrainedPoints(entries[i], intendedStroke !== originalStroke ? intendedStroke : undefined, locks, options);
    } else {
      points = intendedStroke.Points.map((point: InkPoint) => point.clone());
      dx -= intendedStroke.bounds().centerX() - originalStroke.bounds().centerX();
      dy -= intendedStroke.bounds().centerY() - originalStroke.bounds().centerY();
    }
    for (const point of points) {
      point.X += dx;
      point.Y += dy;
    }
    result[indexes[i]] = displaced(originalStroke, points, 0.04) ? strokeWithPoints(originalStroke, points) : originalStroke;
  }
  if (adjustment !== 0) {
    const shaped = indexes.map((index: number) => result[index]);
    const spaced = translateScriptSpacing(result, shaped, indexes, groups, 1 + adjustment, undefined, true, anchors);
    if (spaced !== null) return { strokes: spaced, refused: false };
  }
  return { strokes: result.some((stroke: InkStroke, index: number) => stroke !== original[index]) ? result : null, refused: false };
}

export function refineStableSmartScriptBatch(original: InkStroke[], options: SmartScriptOptions,
  characterSpacing?: number, lineSpacing?: number, fixed: InkStroke[] = [], proposed?: InkStroke[]): InkStroke[] | null {
  return calculateSmartScriptBatch(original, options, characterSpacing, lineSpacing, fixed, proposed).strokes;
}
