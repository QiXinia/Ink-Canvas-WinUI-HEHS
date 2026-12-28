type ReadEnbPoints = (raw: string) => number[][];
type ReadEnbPoint = (raw: string, pressure: boolean) => number[] | undefined;
type ReadEnbMatrix = (raw: string) => number[];

const SHAPES = new Set<string>(['StraightLine', 'Arrow', 'DottedLine', 'WavyLine', 'Polygon', 'Rectangle',
  'Parallelogram', 'Trapezoidal', 'IsoscelesTriangle', 'RightTriangle']);

function ellipse(data: Map<string, string>, budget: number, readPoint: ReadEnbPoint, readMatrix: ReadEnbMatrix): number[][][] {
  const start = readPoint(data.get('StartPoint') ?? '', false);
  const end = readPoint(data.get('EndPoint') ?? '', false);
  if (start === undefined || end === undefined) return [];
  const cx = (start[0] + end[0]) * 0.5;
  const cy = (start[1] + end[1]) * 0.5;
  const rx = Math.abs(end[0] - start[0]) * 0.5;
  const ry = Math.abs(end[1] - start[1]) * 0.5;
  if (rx === 0 && ry === 0) return [];
  const segments = Math.min(512, Math.max(24, Math.ceil(2 * Math.PI * Math.sqrt(Math.max(rx, ry) * 0.5))));
  if (segments + 1 > budget) return [];
  const m = readMatrix(data.get('Transform') ?? '');
  const points: number[][] = [];
  for (let i = 0; i < segments; i++) {
    const angle = 2 * Math.PI * i / segments;
    const x = cx + rx * Math.cos(angle);
    const y = cy + ry * Math.sin(angle);
    points.push([x * m[0] + y * m[2] + m[4], x * m[1] + y * m[3] + m[5]]);
  }
  points.push(points[0]);
  return [points];
}

function decorateLine(type: string, start: number[], end: number[], width: number, budget: number): number[][][] {
  const dx = end[0] - start[0];
  const dy = end[1] - start[1];
  const length = Math.hypot(dx, dy);
  if (length < 1e-4 || budget < 2) return [];
  const ux = dx / length;
  const uy = dy / length;
  const position = (along: number, across: number): number[] =>
    [start[0] + ux * along - uy * across, start[1] + uy * along + ux * across];
  if (type === 'Arrow') {
    if (budget < 5) return [[start, end]];
    const arrowLength = Math.sqrt(34);
    const size = Math.min(length, arrowLength * width * 0.5, length < arrowLength * 4 ? width * length / 8 : length);
    const base = length - size * 5 / arrowLength;
    const side = size * 3 / arrowLength;
    return [[start, end], [position(base, -side), end, position(base, side)]];
  }
  if (type === 'DottedLine') {
    const period = width * 4;
    const count = Math.ceil(length / period);
    if (period < 0.5 || count > Math.min(10000, Math.floor(budget / 2))) return [[start, end]];
    const segments: number[][][] = [];
    for (let i = 0; i < count; i++) {
      const leading = i * period;
      segments.push([position(leading, 0), position(Math.min(length, leading + width), 0)]);
    }
    return segments;
  }
  const diameter = width * 2;
  const arcs = Math.floor(length / diameter) + 1;
  const steps = 8;
  if (diameter < 0.5 || 1 + arcs * steps > Math.min(budget, 250000)) return [[start, end]];
  const wave: number[][] = [start];
  for (let i = 0; i < arcs; i++) {
    const cx = i * diameter + width;
    const sign = i % 2 === 0 ? 1 : -1;
    for (let j = 1; j <= steps; j++) {
      const angle = Math.PI * (1 - j / steps);
      wave.push(position(cx + width * Math.cos(angle), sign * width * Math.sin(angle)));
    }
  }
  return [wave];
}

export function enbShapePaths(type: string, data: Map<string, string>, width: number, budget: number,
  readPoints: ReadEnbPoints, readPoint: ReadEnbPoint, readMatrix: ReadEnbMatrix): number[][][] {
  if (type === 'Ellipse') return ellipse(data, budget, readPoint, readMatrix);
  if (!SHAPES.has(type)) return [];
  const points = readPoints(data.get('Points') ?? '');
  if (points.length < 2) return [];
  const start = points[0];
  const end = points[points.length - 1];
  if (type === 'Arrow' || type === 'DottedLine' || type === 'WavyLine') {
    return decorateLine(type, start, end, width, budget);
  }
  if (type !== 'StraightLine' && points.length >= 3 && points.length < Math.min(250000, budget) &&
    (start[0] !== end[0] || start[1] !== end[1])) {
    const raw = data.get('IsClosed')?.trim().toLowerCase();
    if (raw === 'true' || (raw !== 'false' && type !== 'Polygon')) points.push(start);
  }
  return [points];
}
