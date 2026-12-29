// @parity src/InkCanvas.Core/Ink/SmartScriptSession.cs
import { InkPoint } from './InkPoint';
import { InkStroke } from './InkStroke';
import { isRawSmartScriptInk } from './SmartScriptEngine';
import { SCRIPT_CONTACT_RADIUS_LIMIT, ScriptContactPair } from './SmartScriptBatchBudget';

class AxisStroke {
  readonly first: InkPoint;
  readonly last: InkPoint;
  readonly extent: number;
  readonly vertical: boolean;

  constructor(first: InkPoint, last: InkPoint, extent: number, vertical: boolean) {
    this.first = first;
    this.last = last;
    this.extent = extent;
    this.vertical = vertical;
  }
}

function axisStroke(stroke: InkStroke): AxisStroke | null {
  if (stroke.Count < 3 || !isRawSmartScriptInk(stroke)) return null;
  const points = stroke.Points;
  const first = points[0];
  const last = points[points.length - 1];
  const dx = Math.abs(last.X - first.X);
  const dy = Math.abs(last.Y - first.Y);
  const vertical = dy > dx;
  const extent = Math.max(dx, dy);
  if (extent < 8 || Math.min(dx, dy) > extent * 0.25) return null;
  let length = 0;
  for (let i = 1; i < points.length; i++) length += Math.hypot(points[i].X - points[i - 1].X, points[i].Y - points[i - 1].Y);
  if (!(Math.hypot(dx, dy) >= length * 0.9)) return null;
  const reversed = vertical ? first.Y > last.Y : first.X > last.X;
  return new AxisStroke(reversed ? last : first, reversed ? first : last, extent, vertical);
}

interface BarMatch {
  bar: number;
  gap: number;
  top: boolean;
  attached: boolean;
}

interface CrossbarLink {
  stem: number;
  distance: number;
}

function matchingEnd(stem: AxisStroke, bar: AxisStroke, end: InkPoint, top: boolean): number | null {
  const position = (end.X - bar.first.X) / bar.extent;
  if (position < 0.20 || position > 0.80) return null;
  const y = bar.first.Y + position * (bar.last.Y - bar.first.Y);
  const gap = top ? end.Y - y : y - end.Y;
  const limit = Math.min(SCRIPT_CONTACT_RADIUS_LIMIT, Math.max(2.5, 0.22 * stem.extent));
  return gap >= -stem.extent * 0.075 && gap <= limit ? gap : null;
}

function alignedBars(a: AxisStroke, b: AxisStroke): boolean {
  const shorter = Math.min(a.extent, b.extent);
  const overlap = Math.min(a.last.X, b.last.X) - Math.max(a.first.X, b.first.X);
  return shorter >= Math.max(a.extent, b.extent) * 0.55 && overlap >= shorter * 0.60;
}

function matchesAtEnd(stem: AxisStroke, bar: AxisStroke, barIndex: number, attached: boolean): BarMatch | null {
  if (bar.extent < stem.extent * 0.35 || bar.extent > stem.extent * 1.5) return null;
  const top = matchingEnd(stem, bar, stem.first, true);
  if (top !== null) return { bar: barIndex, gap: top, top: true, attached: attached };
  const bottom = matchingEnd(stem, bar, stem.last, false);
  return bottom === null ? null : { bar: barIndex, gap: bottom, top: false, attached: attached };
}

const AMBIGUOUS_GAP_VP: number = 0.75;

// An inferred bar shares translation only. The contact graph still owns every locked pen sample.
export function inferCrossbars(strokes: InkStroke[], contacts: number[], candidates: ScriptContactPair[]): Map<number, number> {
  const axes = strokes.map(axisStroke);
  const groupSizes = new Map<number, number>();
  for (const root of contacts) groupSizes.set(root, (groupSizes.get(root) ?? 0) + 1);
  const matches = new Map<number, BarMatch[]>();
  for (const pair of candidates) {
    const first = axes[pair.first];
    const second = axes[pair.second];
    if (first === null || second === null || first.vertical === second.vertical) continue;
    const stem = first.vertical ? pair.first : pair.second;
    const bar = first.vertical ? pair.second : pair.first;
    if (strokes[stem].InkLayerIndex !== strokes[bar].InkLayerIndex ||
      strokes[stem].Attributes.effectiveColor().packedArgb() !== strokes[bar].Attributes.effectiveColor().packedArgb()) continue;
    const attached = contacts[bar] === contacts[stem];
    if (!attached && groupSizes.get(contacts[bar]) !== 1) continue;
    const match = matchesAtEnd(first.vertical ? first : second, first.vertical ? second : first, bar, attached);
    if (match === null || (!attached && match.gap <= 0)) continue;
    let list = matches.get(stem);
    if (list === undefined) {
      list = [];
      matches.set(stem, list);
    }
    list.push(match);
  }

  const offers = new Map<number, CrossbarLink[]>();
  matches.forEach((list: BarMatch[], stem: number): void => {
    const attached = list.filter((match: BarMatch): boolean => match.attached);
    if (attached.length === 0 || attached.some((match: BarMatch): boolean => match.top !== attached[0].top)) return;
    attached.sort((a: BarMatch, b: BarMatch): number => Math.abs(a.gap) - Math.abs(b.gap));
    const confirmed = attached[0];
    if (attached.length > 1 && Math.abs(attached[1].gap) - Math.abs(confirmed.gap) <= AMBIGUOUS_GAP_VP) return;
    const opposite = axes[confirmed.bar];
    if (opposite === null) return;
    const possible = list.filter((match: BarMatch): boolean => {
      const bar = axes[match.bar];
      return !match.attached && match.top !== confirmed.top && bar !== null && alignedBars(opposite, bar);
    }).sort((a: BarMatch, b: BarMatch): number => a.gap - b.gap);
    if (possible.length === 0 || (possible.length > 1 && possible[1].gap - possible[0].gap <= AMBIGUOUS_GAP_VP)) return;
    const choice = possible[0];
    let links = offers.get(choice.bar);
    if (links === undefined) {
      links = [];
      offers.set(choice.bar, links);
    }
    links.push({ stem: stem, distance: choice.gap });
  });
  const links = new Map<number, number>();
  offers.forEach((choices: CrossbarLink[], bar: number): void => {
    choices.sort((a: CrossbarLink, b: CrossbarLink): number => a.distance - b.distance);
    if (choices.length === 1 || choices[1].distance - choices[0].distance > AMBIGUOUS_GAP_VP) links.set(bar, choices[0].stem);
  });
  return links;
}
