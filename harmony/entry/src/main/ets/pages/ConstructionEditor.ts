import { Matrix3x2, transformPointByMatrix } from '@inkcanvas/core';
import type { ConstructionPoint, ConstructionShape, ConstructionSolution, GeometryConstruction } from './ConstructionSolver';
import { solveConstruction } from './ConstructionSolver';

export const constructionTools: string[] = ['moveSelect', 'point', 'segment', 'line', 'ray', 'vector', 'polygon',
  'midpoint', 'circle', 'threePointCircle', 'intersect', 'perpendicularBisector', 'parallel', 'perpendicular',
  'angleBisector', 'closestPoint'];

export function constructionInputs(tool: string): number {
  if (tool === 'point' || tool === 'moveSelect') return 0;
  if (tool === 'angleBisector' || tool === 'threePointCircle') return 3;
  if (tool === 'polygon') return 128;
  return 2;
}

export function constructionOperand(tool: string, index: number): string {
  if (tool === 'moveSelect') return 'either';
  if (tool === 'intersect') return 'shape';
  if (tool === 'parallel' || tool === 'perpendicular') return index === 0 ? 'point' : 'shape';
  if (tool === 'closestPoint') return index === 0 ? 'shape' : 'point';
  if ((tool === 'midpoint' || tool === 'perpendicularBisector') && index === 0) return 'either';
  return 'point';
}

export function copyConstruction(model: GeometryConstruction): GeometryConstruction {
  return JSON.parse(JSON.stringify(model)) as GeometryConstruction;
}

function uniqueLabel(model: GeometryConstruction, point: boolean): string {
  const names = new Set<string>();
  for (const p of model.points) names.add(p.label);
  for (const s of model.shapes) names.add(s.label);
  for (let index = 0; ; index++) {
    const label = String.fromCharCode((point ? 65 : 97) + index % 26) +
      (index >= 26 ? Math.floor(index / 26).toString() : '');
    if (!names.has(label)) return label;
  }
}

export function constructionPosition(placement: Matrix3x2, x: number, y: number): number[] {
  // The preview is axis-aligned. Very large GGB coordinates can put its scale below a generic inverse's cutoff.
  return [Math.round((x - placement.M31) / placement.M11 * 1000) / 1000,
    Math.round((y - placement.M32) / placement.M22 * 1000) / 1000];
}

export function hitConstructionPoint(model: GeometryConstruction, placement: Matrix3x2,
  x: number, y: number, tolerance: number = 22, state: ConstructionSolution = solveConstruction(model)): string {
  let closest = tolerance;
  let label = '';
  for (const point of model.points) {
    const value = state.points.get(point.label);
    if (!point.visible || !value) continue;
    const screen = transformPointByMatrix(placement, value.X, value.Y);
    const distance = Math.hypot(x - screen.X, y - screen.Y);
    if (distance < closest) {
      closest = distance;
      label = point.label;
    }
  }
  return label;
}

export function moveConstructionPoint(model: GeometryConstruction, label: string, x: number, y: number): GeometryConstruction {
  if (!(Math.max(Math.abs(x), Math.abs(y)) <= 1e8)) return model;
  const index = model.points.findIndex((point: ConstructionPoint): boolean => point.label === label);
  if (index < 0) return model;
  const point = model.points[index];
  if (point.inputs.length > 0 || (point.x === x && point.y === y)) return model;
  const moved: ConstructionPoint = { label: point.label, x, y, inputs: point.inputs, visible: point.visible,
    kind: point.kind, branch: point.branch };
  const points = model.points.slice();
  points[index] = moved;
  return { points, shapes: model.shapes, skipped: model.skipped, placement: model.placement, labelScale: model.labelScale };
}

export function appendConstruction(model: GeometryConstruction, tool: string, picked: string[],
  x: number = 0, y: number = 0): GeometryConstruction | undefined {
  if (!constructionTools.includes(tool) || tool === 'moveSelect') return undefined;
  const args = picked.slice();
  const single = tool === 'midpoint' || tool === 'perpendicularBisector' || tool === 'vector';
  if (tool === 'polygon' ? args.length < 3 || args.length > 128 :
    args.length !== constructionInputs(tool) && !(single && args.length === 1)) return undefined;
  if (new Set<string>(args).size !== args.length || !(Math.max(Math.abs(x), Math.abs(y)) <= 1e8)) return undefined;
  const next = copyConstruction(model);
  const base = model.shapes.find((s: ConstructionShape): boolean => s.label === args[0]);
  const point = tool === 'point' || tool === 'midpoint' || tool === 'intersect' || tool === 'closestPoint';
  const label = uniqueLabel(next, point);
  if (point) {
    const kind = tool === 'intersect' ? 'intersection' : tool === 'midpoint' && base?.kind === 'circle' ? 'center' :
      tool === 'closestPoint' ? 'closest' : tool;
    const added: ConstructionPoint = { label, x, y, inputs: args, visible: true };
    if (args.length > 0) added.kind = kind;
    next.points.push(added);
    if (tool === 'intersect') {
      const second = uniqueLabel(next, true);
      next.points.push({ label: second, x: 0, y: 0, inputs: args.slice(), visible: true, kind, branch: 1 });
      if (!solveConstruction(next).points.has(second)) next.points.pop();
    }
  } else {
    const kind = tool === 'threePointCircle' ? 'circle' : tool === 'perpendicularBisector' ? 'bisector' : tool;
    next.shapes.push({ label, kind, inputs: args, visible: true });
  }
  if (JSON.stringify(next).length > 15840) return undefined;
  const state = solveConstruction(next);
  if (point ? !state.points.has(label) : !state.paths.has(label)) return undefined;
  return next;
}

// A change is recorded once per gesture, not once per finger movement or individual keystroke.
export class ConstructionHistory {
  private past: GeometryConstruction[] = [];
  private future: GeometryConstruction[] = [];

  canUndo(): boolean { return this.past.length > 0; }
  canRedo(): boolean { return this.future.length > 0; }

  push(previous: GeometryConstruction): void {
    this.past.push(copyConstruction(previous));
    if (this.past.length > 32) this.past.shift();
    this.future = [];
  }

  undo(current: GeometryConstruction): GeometryConstruction {
    const previous = this.past.pop();
    if (!previous) return current;
    this.future.push(copyConstruction(current));
    return previous;
  }

  redo(current: GeometryConstruction): GeometryConstruction {
    const next = this.future.pop();
    if (!next) return current;
    this.past.push(copyConstruction(current));
    return next;
  }
}
