import { Point2 } from '../math/Matrix3x2';
import { InkPoint } from './InkPoint';
import { InkStroke } from './InkStroke';
import { isHandwritingStroke, refineSmartScriptOnline } from './SmartScriptEngine';
import { clampScript, refineScriptGeometry } from './SmartScriptGeometry';
import type { SmartScriptOptions } from './SmartScriptLayout';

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

function contactBetween(a: InkStroke, b: InkStroke): InkContact {
  let known = CONTACTS.get(a);
  const cached = known?.get(b);
  if (cached !== undefined) return cached;
  if (known === undefined) {
    known = new WeakMap<InkStroke, InkContact>();
    CONTACTS.set(a, known);
  }
  const result: InkContact = { first: [], second: [] };
  known.set(b, result);
  const ab = a.bounds();
  const bb = b.bounds();
  const shorter = Math.min(Math.max(ab.width(), ab.height()), Math.max(bb.width(), bb.height()));
  const radius = Math.min(24, Math.max(2.5, (a.Attributes.BaseWidth + b.Attributes.BaseWidth) * 0.70, Math.min(13, shorter * 0.11)));
  if (!ab.inflate(radius).intersects(bb)) return result;
  const first = a.Points;
  const second = b.Points;
  const strideA = Math.max(1, Math.ceil((first.length - 1) / 56));
  const strideB = Math.max(1, Math.ceil((second.length - 1) / 56));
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

function connectStrokes(strokes: RecentHandwriting[]): InkTopology {
  const locked: Set<number>[] = [];
  const parents: number[] = [];
  const ordered: IndexedHandwriting[] = [];
  for (let i = 0; i < strokes.length; i++) {
    parents.push(i);
    locked.push(new Set<number>());
    ordered.push({ ink: strokes[i], index: i });
  }
  ordered.sort((a: IndexedHandwriting, b: IndexedHandwriting) => a.ink.original.bounds().Left - b.ink.original.bounds().Left);
  for (let i = 0; i < ordered.length; i++) {
    const a = ordered[i];
    const right = a.ink.original.bounds().Right;
    for (let j = i + 1; j < ordered.length; j++) {
      const b = ordered[j];
      if (b.ink.original.bounds().Left > right + 24) break;
      if (a.ink.original.InkLayerIndex !== b.ink.original.InkLayerIndex) continue;
      const contact = contactBetween(a.ink.original, b.ink.original);
      if (contact.first.length === 0) continue;
      for (const index of contact.first) locked[a.index].add(index);
      for (const index of contact.second) locked[b.index].add(index);
      parents[groupOf(parents, b.index)] = groupOf(parents, a.index);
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
  if (options.strength <= 0 || !isHandwritingStroke(latest)) return changes;
  const color = latest.Attributes.effectiveColor().packedArgb();
  const entries = recent.filter((entry: RecentHandwriting) => {
    const candidate = entry.original;
    return candidate.InkLayerIndex === latest.InkLayerIndex && candidate.Attributes.effectiveColor().packedArgb() === color &&
      isHandwritingStroke(candidate);
  });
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
}

export function preserveSmartScriptContacts(original: InkStroke[], refined: InkStroke[] | null,
  options: SmartScriptOptions): InkStroke[] | null {
  if (refined === null) return null;
  const entries: RecentHandwriting[] = [];
  const indexes: number[] = [];
  for (let i = 0; i < original.length; i++) {
    if (!isHandwritingStroke(original[i])) continue;
    entries.push({ original: original[i], current: original[i] });
    indexes.push(i);
  }
  const topology = connectStrokes(entries);
  const movements = new Map<number, GroupMovement>();
  for (let i = 0; i < entries.length; i++) {
    if (topology.locks[i].size === 0) continue;
    const a = entries[i].original;
    const b = refined[indexes[i]];
    const group = topology.groups[i];
    let movement = movements.get(group);
    if (movement === undefined) {
      movement = { x: [], y: [] };
      movements.set(group, movement);
    }
    movement.x.push(b.bounds().centerX() - a.bounds().centerX());
    movement.y.push(b.bounds().centerY() - a.bounds().centerY());
  }
  movements.forEach((movement: GroupMovement): void => {
    movement.x.sort((a: number, b: number) => a - b);
    movement.y.sort((a: number, b: number) => a - b);
  });
  const result = refined.slice();
  for (let i = 0; i < entries.length; i++) {
    const originalStroke = entries[i].original;
    const locks = topology.locks[i];
    const movement = movements.get(topology.groups[i]);
    if (movement === undefined || locks.size === 0) continue;
    const mid = (movement.x.length - 1) * 0.5;
    const dx = (movement.x[Math.floor(mid)] + movement.x[Math.ceil(mid)]) * 0.5;
    const dy = (movement.y[Math.floor(mid)] + movement.y[Math.ceil(mid)]) * 0.5;
    const intendedStroke = refined[indexes[i]];
    const points = constrainedPoints(entries[i], intendedStroke !== originalStroke ? intendedStroke : undefined, locks, options);
    for (const point of points) {
      point.X += dx;
      point.Y += dy;
    }
    result[indexes[i]] = displaced(originalStroke, points, 0.04) ? strokeWithPoints(originalStroke, points) : originalStroke;
  }
  return result.some((stroke: InkStroke, index: number) => stroke !== original[index]) ? result : null;
}
