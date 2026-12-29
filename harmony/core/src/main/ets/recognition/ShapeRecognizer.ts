// @parity src/InkCanvas.Core/Recognition/ShapeRecognizer.cs
// 托管几何图形识别：阈值与判定顺序 1:1 照抄 C#。
export enum RecognizedShape {
  None = 0,
  Line = 1,
  Circle = 2,
  Ellipse = 3,
  Triangle = 4,
  Rectangle = 5,
  Parallelogram = 6,
  Cube = 7,
  CoordinateAxes = 8,
  Polygon = 9
}

export interface InkPointLike extends RecognitionPoint {
  Pressure?: number;
}

export interface RecognitionPoint {
  X: number;
  Y: number;
}

export interface RecognitionSummary {
  kind: number;
  centerX: number;
  centerY: number;
  radiusX: number;
  radiusY: number;
  confidence: number;
  corners: RecognitionPoint[];
}

interface BoundsInfo {
  minX: number;
  minY: number;
  maxX: number;
  maxY: number;
  width: number;
  height: number;
}

interface CircleFit {
  radius: number;
  residual: number;
}

interface EllipseFit {
  rx: number;
  ry: number;
  residual: number;
}

interface Solve3Result {
  valid: boolean;
  x: number;
  y: number;
  z: number;
}

/** 最小图形尺寸（px，世界坐标）；小于此值不猜测。 */
export const MinSize: number = 40;

function none(): RecognitionSummary {
  return {
    kind: RecognizedShape.None,
    centerX: 0,
    centerY: 0,
    radiusX: 0,
    radiusY: 0,
    confidence: 0,
    corners: []
  };
}

function distance(a: RecognitionPoint, b: RecognitionPoint): number {
  const dx = b.X - a.X;
  const dy = b.Y - a.Y;
  return Math.sqrt(dx * dx + dy * dy);
}

function normalize(x: number, y: number): RecognitionPoint {
  const len = Math.sqrt(x * x + y * y);
  return { X: x / len, Y: y / len };
}

function clamp(value: number, min: number, max: number): number {
  return Math.min(Math.max(value, min), max);
}

function centroid(pts: RecognitionPoint[]): RecognitionPoint {
  let sumX = 0;
  let sumY = 0;
  for (let i = 0; i < pts.length; i++) {
    sumX += pts[i].X;
    sumY += pts[i].Y;
  }
  return { X: sumX / pts.length, Y: sumY / pts.length };
}

function boundsOf(pts: RecognitionPoint[]): BoundsInfo {
  let minX = Number.MAX_VALUE;
  let minY = Number.MAX_VALUE;
  let maxX = -Number.MAX_VALUE;
  let maxY = -Number.MAX_VALUE;
  for (let i = 0; i < pts.length; i++) {
    const p = pts[i];
    if (p.X < minX) {
      minX = p.X;
    }
    if (p.Y < minY) {
      minY = p.Y;
    }
    if (p.X > maxX) {
      maxX = p.X;
    }
    if (p.Y > maxY) {
      maxY = p.Y;
    }
  }
  return { minX: minX, minY: minY, maxX: maxX, maxY: maxY, width: maxX - minX, height: maxY - minY };
}

function distanceToSegment(p: RecognitionPoint, a: RecognitionPoint, b: RecognitionPoint): number {
  const abX = b.X - a.X;
  const abY = b.Y - a.Y;
  const len2 = abX * abX + abY * abY;
  if (len2 < 1e-6) {
    return distance(p, a);
  }
  const dot = (p.X - a.X) * abX + (p.Y - a.Y) * abY;
  const t = clamp(dot / len2, 0, 1);
  return distance(p, { X: a.X + abX * t, Y: a.Y + abY * t });
}

function tryLine(pts: RecognitionPoint[]): RecognitionSummary | null {
  const c = centroid(pts);
  let sxx = 0;
  let syy = 0;
  let sxy = 0;
  for (let i = 0; i < pts.length; i++) {
    const dx = pts[i].X - c.X;
    const dy = pts[i].Y - c.Y;
    sxx += dx * dx;
    syy += dy * dy;
    sxy += dx * dy;
  }
  const trace = sxx + syy;
  if (trace < 1e-6) {
    return null;
  }
  const det = sxx * syy - sxy * sxy;
  const disc = Math.sqrt(Math.max(0, trace * trace * 0.25 - det));
  const major = trace * 0.5 + disc;
  const minor = trace * 0.5 - disc;
  if (major < 1e-6) {
    return null;
  }

  const spread = Math.sqrt(Math.max(0, minor) / pts.length);
  const length = 2 * Math.sqrt(major / pts.length);
  if (length < MinSize) {
    return null;
  }
  if (spread / length > 0.035) {
    return null;
  }

  let axis = normalize(sxy, major - sxx);
  const axisLengthSquared = axis.X * axis.X + axis.Y * axis.Y;
  if (Number.isNaN(axis.X) || axisLengthSquared < 0.5) {
    axis = { X: 1, Y: 0 };
  }
  let min = Number.MAX_VALUE;
  let max = -Number.MAX_VALUE;
  for (let i = 0; i < pts.length; i++) {
    const t = (pts[i].X - c.X) * axis.X + (pts[i].Y - c.Y) * axis.Y;
    if (t < min) {
      min = t;
    }
    if (t > max) {
      max = t;
    }
  }
  const corners: RecognitionPoint[] = [
    { X: c.X + axis.X * min, Y: c.Y + axis.Y * min },
    { X: c.X + axis.X * max, Y: c.Y + axis.Y * max }
  ];
  // 基线演进加固：最大垂偏（2.5px 或跨度 2%）+ 路径/直线长比 ≥0.97（钩笔/回笔是手写，
  // 即使 RMS 展幅小）；<3px 的静止抖动包不计入路径（按住端点时笔包抖动）。
  const directLength = distance(pts[0], pts[pts.length - 1]);
  let pathLength = 0;
  const maxDeviation = Math.max(2.5, (max - min) * 0.02);
  for (let i = 0; i < pts.length; i++) {
    if (Math.abs((pts[i].X - c.X) * axis.Y - (pts[i].Y - c.Y) * axis.X) > maxDeviation) {
      return null;
    }
  }
  let lastProgress = pts[0];
  for (let i = 1; i < pts.length; i++) {
    const step = distance(lastProgress, pts[i]);
    if (step < 3) {
      continue;
    }
    pathLength += step;
    lastProgress = pts[i];
  }
  pathLength += distance(lastProgress, pts[pts.length - 1]);
  if (pathLength <= 0 || directLength / pathLength < 0.97) {
    return null;
  }
  return {
    kind: RecognizedShape.Line,
    centerX: c.X,
    centerY: c.Y,
    radiusX: 0,
    radiusY: 0,
    confidence: 1 - spread / length,
    corners: corners
  };
}

function solve3(m: number[][], rhs: number[]): Solve3Result {
  const a: number[][] = [];
  for (let r = 0; r < 3; r++) {
    a.push([m[r][0], m[r][1], m[r][2]]);
  }
  const b: number[] = [rhs[0], rhs[1], rhs[2]];
  for (let col = 0; col < 3; col++) {
    let pivot = col;
    for (let r = col + 1; r < 3; r++) {
      if (Math.abs(a[r][col]) > Math.abs(a[pivot][col])) {
        pivot = r;
      }
    }
    if (Math.abs(a[pivot][col]) < 1e-12) {
      return { valid: false, x: 0, y: 0, z: 0 };
    }
    if (pivot !== col) {
      for (let k = 0; k < 3; k++) {
        const temp = a[col][k];
        a[col][k] = a[pivot][k];
        a[pivot][k] = temp;
      }
      const tempB = b[col];
      b[col] = b[pivot];
      b[pivot] = tempB;
    }
    for (let r = col + 1; r < 3; r++) {
      const f = a[r][col] / a[col][col];
      for (let k = col; k < 3; k++) {
        a[r][k] -= f * a[col][k];
      }
      b[r] -= f * b[col];
    }
  }
  const z = b[2] / a[2][2];
  const y = (b[1] - a[1][2] * z) / a[1][1];
  const x = (b[0] - a[0][1] * y - a[0][2] * z) / a[0][0];
  if (Number.isNaN(x) || Number.isNaN(y) || Number.isNaN(z)) {
    return { valid: false, x: 0, y: 0, z: 0 };
  }
  return { valid: true, x: x, y: y, z: z };
}

function tryCircle(pts: RecognitionPoint[], guess: RecognitionPoint): CircleFit | null {
  let sxx = 0;
  let sxy = 0;
  let syy = 0;
  let sxz = 0;
  let syz = 0;
  let sx = 0;
  let sy = 0;
  let sz = 0;
  const n = pts.length;
  for (let i = 0; i < n; i++) {
    const x = pts[i].X - guess.X;
    const y = pts[i].Y - guess.Y;
    const z = x * x + y * y;
    sxx += x * x;
    sxy += x * y;
    syy += y * y;
    sxz += x * z;
    syz += y * z;
    sx += x;
    sy += y;
    sz += z;
  }
  const m: number[][] = [
    [sxx, sxy, sx],
    [sxy, syy, sy],
    [sx, sy, n]
  ];
  const rhs: number[] = [-sxz, -syz, -sz];
  const solved = solve3(m, rhs);
  if (!solved.valid) {
    return null;
  }

  const cx = -solved.x / 2;
  const cy = -solved.y / 2;
  const r2 = cx * cx + cy * cy - solved.z;
  if (r2 <= 1) {
    return null;
  }
  const r = Math.sqrt(r2);

  let err = 0;
  const center: RecognitionPoint = { X: cx + guess.X, Y: cy + guess.Y };
  for (let i = 0; i < n; i++) {
    const d = distance(pts[i], center) - r;
    err += d * d;
  }
  const radius = r;
  const residual = Math.sqrt(err / n) / r;
  if (!(radius > 1)) {
    return null;
  }
  return { radius: radius, residual: residual };
}

function tryEllipse(pts: RecognitionPoint[], c: RecognitionPoint, bounds: BoundsInfo): EllipseFit {
  const rx = Math.max(bounds.width * 0.5, 1);
  const ry = Math.max(bounds.height * 0.5, 1);
  let err = 0;
  for (let i = 0; i < pts.length; i++) {
    const u = (pts[i].X - c.X) / rx;
    const v = (pts[i].Y - c.Y) / ry;
    const d = Math.sqrt(u * u + v * v) - 1;
    err += d * d;
  }
  const residual = Math.sqrt(err / pts.length);
  return { rx: rx, ry: ry, residual: residual };
}

function simplify(pts: RecognitionPoint[], epsilon: number): RecognitionPoint[] {
  if (pts.length < 3) {
    const copy: RecognitionPoint[] = [];
    for (let i = 0; i < pts.length; i++) {
      copy.push(pts[i]);
    }
    return copy;
  }
  const keep: boolean[] = [];
  for (let i = 0; i < pts.length; i++) {
    keep.push(false);
  }
  keep[0] = true;
  keep[pts.length - 1] = true;
  const stack: number[] = [];
  stack.push(0);
  stack.push(pts.length - 1);
  while (stack.length > 0) {
    const last = stack[stack.length - 1];
    stack.pop();
    const first = stack[stack.length - 1];
    stack.pop();
    let maxDist = 0;
    let index = first;
    for (let i = first + 1; i < last; i++) {
      const d = distanceToSegment(pts[i], pts[first], pts[last]);
      if (d > maxDist) {
        maxDist = d;
        index = i;
      }
    }
    if (maxDist > epsilon && index > first && index < last) {
      keep[index] = true;
      stack.push(first);
      stack.push(index);
      stack.push(index);
      stack.push(last);
    }
  }
  const result: RecognitionPoint[] = [];
  for (let i = 0; i < pts.length; i++) {
    if (keep[i]) {
      result.push(pts[i]);
    }
  }
  return result;
}

function tryPolygon(pts: RecognitionPoint[]): RecognitionPoint[] | null {
  const simplified = simplify(pts, 6);
  if (simplified.length < 4) {
    return null;
  }

  const found: RecognitionPoint[] = [];
  for (let i = 1; i < simplified.length - 1; i++) {
    const v1 = normalize(simplified[i].X - simplified[i - 1].X, simplified[i].Y - simplified[i - 1].Y);
    const v2 = normalize(simplified[i + 1].X - simplified[i].X, simplified[i + 1].Y - simplified[i].Y);
    const dot = clamp(v1.X * v2.X + v1.Y * v2.Y, -1, 1);
    const angle = Math.acos(dot) * 180 / Math.PI;
    if (angle > 45) {
      if (found.length === 0 || distance(found[found.length - 1], simplified[i]) > 20) {
        found.push(simplified[i]);
      }
    }
  }
  if (found.length === 3 || found.length === 4) {
    return found;
  }
  return null;
}

/**
 * 与 C# ShapeRecognizer.Recognize(IReadOnlyList<InkStroke>) 等价：
 * 每个内层数组代表一条笔画的点序列。
 */
export function recognizeStrokes(strokes: InkPointLike[][], roundOnly: boolean = false): RecognitionSummary {
  if (strokes === null || strokes === undefined || strokes.length === 0) {
    return none();
  }

  const pts: RecognitionPoint[] = [];
  let arc = 0;
  for (let si = 0; si < strokes.length; si++) {
    const stroke = strokes[si];
    let prev: RecognitionPoint | null = null;
    for (let pi = 0; pi < stroke.length; pi++) {
      const point: RecognitionPoint = { X: stroke[pi].X, Y: stroke[pi].Y };
      pts.push(point);
      if (prev !== null) {
        arc += distance(prev, point);
      }
      prev = point;
    }
  }
  if (pts.length < 8 || arc < MinSize) {
    return none();
  }

  const bounds = boundsOf(pts);
  if (bounds.width < MinSize && bounds.height < MinSize) {
    return none();
  }

  const c = centroid(pts);

  // 基线演进：直线只认单笔输入（多笔拼接不走直线分支）。
  const line = strokes.length === 1 ? tryLine(pts) : null;
  if (line !== null) {
    return roundOnly ? none() : line;
  }

  const closed = distance(pts[0], pts[pts.length - 1]) < Math.max(12, arc * 0.18);
  if (!closed) {
    return none();
  }

  const circle = tryCircle(pts, c);
  if (circle !== null) {
    const aspect = bounds.height <= 0.01 ? 1 : bounds.width / bounds.height;
    if (circle.residual < 0.10 && aspect > 0.82 && aspect < 1.22) {
      return {
        kind: RecognizedShape.Circle,
        centerX: c.X,
        centerY: c.Y,
        radiusX: circle.radius,
        radiusY: circle.radius,
        confidence: 1 - circle.residual,
        corners: []
      };
    }
  }

  const ellipse = tryEllipse(pts, c, bounds);
  if (ellipse.residual < 0.14) {
    return {
      kind: RecognizedShape.Ellipse,
      centerX: c.X,
      centerY: c.Y,
      radiusX: ellipse.rx,
      radiusY: ellipse.ry,
      confidence: 1 - ellipse.residual,
      corners: []
    };
  }

  const corners = roundOnly ? null : tryPolygon(pts);
  if (corners !== null) {
    if (corners.length === 3) {
      return {
        kind: RecognizedShape.Triangle,
        centerX: c.X,
        centerY: c.Y,
        radiusX: 0,
        radiusY: 0,
        confidence: 0.8,
        corners: corners
      };
    }
    if (corners.length === 4) {
      return {
        kind: RecognizedShape.Rectangle,
        centerX: c.X,
        centerY: c.Y,
        radiusX: 0,
        radiusY: 0,
        confidence: 0.8,
        corners: corners
      };
    }
  }

  return none();
}

interface RecognitionSegment {
  a: RecognitionPoint;
  b: RecognitionPoint;
}

interface RecognitionEdge {
  a: number;
  b: number;
}

function heldResult(kind: RecognizedShape, center: RecognitionPoint, confidence: number,
  corners: RecognitionPoint[]): RecognitionSummary {
  return { kind: kind, centerX: center.X, centerY: center.Y, radiusX: 0, radiusY: 0, confidence: confidence, corners: corners };
}

function vector(a: RecognitionPoint, b: RecognitionPoint): RecognitionPoint { return { X: a.X - b.X, Y: a.Y - b.Y }; }
function dot(a: RecognitionPoint, b: RecognitionPoint): number { return a.X * b.X + a.Y * b.Y; }
function cross(a: RecognitionPoint, b: RecognitionPoint): number { return a.X * b.Y - a.Y * b.X; }

function area(points: RecognitionPoint[]): number {
  let total = 0;
  const origin = points[0];
  for (let i = 1; i < points.length - 1; i++) total += cross(vector(points[i], origin), vector(points[i + 1], origin));
  return Math.abs(total) / 2;
}

function uniformHoldPoints(points: RecognitionPoint[]): RecognitionPoint[] {
  const spacing = 3;
  const result: RecognitionPoint[] = [points[0]];
  let remaining = spacing;
  for (let i = 1; i < points.length && result.length < 4096; i++) {
    let from = points[i - 1];
    const to = points[i];
    let length = distance(from, to);
    while (length >= remaining && length > 0 && result.length < 4096) {
      const ratio = remaining / length;
      from = { X: from.X + (to.X - from.X) * ratio, Y: from.Y + (to.Y - from.Y) * ratio };
      result.push(from);
      length -= remaining;
      remaining = spacing;
    }
    remaining -= length;
  }
  const last = points[points.length - 1];
  if (distance(result[result.length - 1], last) > .1) result.push(last);
  return result;
}

function heldPolygon(points: RecognitionPoint[], bounds: BoundsInfo): RecognitionPoint[] {
  let farthest = 0;
  let longest = 0;
  for (let i = 1; i < points.length; i++) {
    const separation = distance(points[0], points[i]);
    if (separation > longest) { longest = separation; farthest = i; }
  }
  if (!farthest) return [];
  const epsilon = Math.max(3, (bounds.width + bounds.height) * .015);
  const left = simplify(points.slice(0, farthest + 1), epsilon);
  left.pop();
  const simplified = left.concat(simplify(points.slice(farthest), epsilon));
  if (distance(simplified[0], simplified[simplified.length - 1]) < epsilon * 2) simplified.pop();
  if (simplified.length < 3 || simplified.length > 10) return [];
  const corners: RecognitionPoint[] = [];
  for (let i = 0; i < simplified.length; i++) {
    const current = simplified[i];
    const before = vector(current, simplified[(i + simplified.length - 1) % simplified.length]);
    const after = vector(simplified[(i + 1) % simplified.length], current);
    if (dot(normalize(before.X, before.Y), normalize(after.X, after.Y)) < .866) corners.push(current);
  }
  return corners;
}

function heldQuadrilateral(corners: RecognitionPoint[], center: RecognitionPoint): RecognitionSummary | null {
  if (area(corners) < MinSize * MinSize / 2) return null;
  const a = vector(corners[1], corners[0]);
  const b = vector(corners[2], corners[1]);
  const c = vector(corners[3], corners[2]);
  const d = vector(corners[0], corners[3]);
  if ([a, b, c, d].some((v: RecognitionPoint): boolean => Math.hypot(v.X, v.Y) < 20) ||
    dot(normalize(a.X, a.Y), normalize(c.X, c.Y)) > -.96 || dot(normalize(b.X, b.Y), normalize(d.X, d.Y)) > -.96) return null;
  const middle = centroid(corners);
  const u: RecognitionPoint = { X: (a.X - c.X) / 4, Y: (a.Y - c.Y) / 4 };
  let v: RecognitionPoint = { X: (b.X - d.X) / 4, Y: (b.Y - d.Y) / 4 };
  const right = Math.abs(dot(normalize(u.X, u.Y), normalize(v.X, v.Y))) < .16;
  if (right) {
    const normal = normalize(-u.Y, u.X);
    const projection = dot(v, normal);
    v = { X: normal.X * projection, Y: normal.Y * projection };
  }
  const fitted: RecognitionPoint[] = [
    { X: middle.X - u.X - v.X, Y: middle.Y - u.Y - v.Y }, { X: middle.X + u.X - v.X, Y: middle.Y + u.Y - v.Y },
    { X: middle.X + u.X + v.X, Y: middle.Y + u.Y + v.Y }, { X: middle.X - u.X + v.X, Y: middle.Y - u.Y + v.Y }
  ];
  return heldResult(right ? RecognizedShape.Rectangle : RecognizedShape.Parallelogram, center, .9, fitted);
}

function heldAxes(first: RecognitionSegment, second: RecognitionSegment): RecognitionSummary | null {
  const u = vector(first.b, first.a);
  const v = vector(second.b, second.a);
  if (Math.abs(dot(normalize(u.X, u.Y), normalize(v.X, v.Y))) > .15) return null;
  const determinant = cross(u, v);
  const offset = vector(second.a, first.a);
  const a = cross(offset, v) / determinant;
  const b = cross(offset, u) / determinant;
  // Adjacent ends or a T-junction are common in writing and do not form four axis rays.
  if (a < .12 || a > .88 || b < .12 || b > .88) return null;
  return heldResult(RecognizedShape.CoordinateAxes, { X: first.a.X + a * u.X, Y: first.a.Y + a * u.Y }, .95,
    [first.a, first.b, second.a, second.b]);
}

function heldWireframe(strokes: InkPointLike[][]): RecognitionSummary | null {
  const segments: RecognitionSegment[] = [];
  for (const stroke of strokes) {
    const simple = simplify(stroke, 4);
    if (simple.length > 30) return null;
    for (let i = 1; i < simple.length; i++) {
      if (distance(simple[i - 1], simple[i]) < MinSize) continue;
      segments.push({ a: simple[i - 1], b: simple[i] });
      if (segments.length > 30) return null;
    }
  }
  if (segments.length < 2) return null;
  if (segments.length === 2) return heldAxes(segments[0], segments[1]);

  const vertices: RecognitionPoint[] = [];
  const indexOfVertex = (point: RecognitionPoint): number => {
    const prior = vertices.findIndex((item: RecognitionPoint): boolean => distance(item, point) < 8);
    return prior >= 0 ? prior : vertices.push(point) - 1;
  };
  const edges = new Map<string, RecognitionEdge>();
  for (const segment of segments) {
    const i = indexOfVertex(segment.a), j = indexOfVertex(segment.b);
    if (i === j) continue;
    const a = Math.min(i, j), b = Math.max(i, j);
    edges.set(a + ':' + b, { a: a, b: b });
  }
  if (vertices.length !== 8 || edges.size !== 12) return null;
  const degree = new Array<number>(8).fill(0);
  const neighbors: RecognitionPoint[] = [];
  for (const edge of edges.values()) {
    degree[edge.a]++;
    degree[edge.b]++;
    if (edge.a === 0) neighbors.push(vector(vertices[edge.b], vertices[0]));
  }
  if (degree.some((d: number): boolean => d !== 3)) return null;

  const origin = vertices[0];
  const ideal: RecognitionPoint[] = [];
  for (let mask = 0; mask < 8; mask++) {
    let x = origin.X, y = origin.Y;
    for (let axis = 0; axis < 3; axis++) {
      if ((mask & (1 << axis)) === 0) continue;
      x += neighbors[axis].X;
      y += neighbors[axis].Y;
    }
    ideal.push({ X: x, Y: y });
  }
  const tolerance = Math.max(7, .12 * Math.min(...neighbors.map((n: RecognitionPoint): number => Math.hypot(n.X, n.Y))));
  const pairs = ideal.map((point: RecognitionPoint): number =>
    vertices.findIndex((item: RecognitionPoint): boolean => distance(item, point) < tolerance));
  if (pairs.some((index: number): boolean => index < 0) || new Set<number>(pairs).size !== 8) return null;
  for (let mask = 0; mask < 8; mask++) {
    for (let axis = 0; axis < 3; axis++) {
      const a = pairs[mask], b = pairs[mask ^ (1 << axis)];
      if (!edges.has(Math.min(a, b) + ':' + Math.max(a, b))) return null;
    }
  }
  return heldResult(RecognizedShape.Cube, centroid(vertices), .93, ideal);
}

/** A stationary endpoint triggers distance sampling and construction fitting on both platforms. */
export function recognizeHeld(strokes: InkPointLike[][]): RecognitionSummary {
  if (strokes.length === 0 || strokes.length > 13) return none();
  const points: RecognitionPoint[] = [];
  for (const stroke of strokes) {
    if (!stroke.length || points.length + stroke.length > 8192) return none();
    for (const point of stroke) {
      if (!Number.isFinite(point.X) || !Number.isFinite(point.Y)) return none();
      points.push(point);
    }
  }
  const wireframe = heldWireframe(strokes);
  if (wireframe !== null) return wireframe;
  const sampled = uniformHoldPoints(points);
  if (sampled.length < 8) return none();
  const bounds = boundsOf(sampled);
  if (Math.max(bounds.width, bounds.height) < MinSize) return none();
  if (strokes.length === 1) {
    const line = tryLine(sampled);
    if (line !== null) return line;
  }
  if (distance(sampled[0], sampled[sampled.length - 1]) > Math.max(10, (bounds.width + bounds.height) * .08)) return none();
  const center: RecognitionPoint = { X: (bounds.minX + bounds.maxX) / 2, Y: (bounds.minY + bounds.maxY) / 2 };
  const corners = heldPolygon(sampled, bounds);
  if (corners.length === 3 && area(corners) > MinSize * MinSize / 4) return heldResult(RecognizedShape.Triangle, center, .9, corners);
  if (corners.length === 4) {
    const quad = heldQuadrilateral(corners, center);
    if (quad !== null) return quad;
  }
  const round = recognizeStrokes([sampled.map((p: RecognitionPoint): InkPointLike => ({ X: p.X, Y: p.Y }))], true);
  if (round.kind !== RecognizedShape.None) {
    round.centerX = center.X;
    round.centerY = center.Y;
  }
  return round;
}

/** Refit from the original gesture anchor on every move so successive drag samples do not accumulate error. */
export function adjustHeldRecognition(result: RecognitionSummary, anchor: RecognitionPoint,
  position: RecognitionPoint): RecognitionSummary {
  if (![anchor.X, anchor.Y, position.X, position.Y].every((value: number): boolean => Number.isFinite(value))) return result;
  const center: RecognitionPoint = { X: result.centerX, Y: result.centerY };
  const delta = vector(position, anchor);
  if (result.kind === RecognizedShape.Circle || result.kind === RecognizedShape.Ellipse) {
    const factor = clamp(distance(position, center) / Math.max(1, distance(anchor, center)), .1, 10);
    return { ...result, radiusX: result.radiusX * factor, radiusY: result.radiusY * factor };
  }
  const corners = result.corners.slice();
  let nearest = 0;
  for (let i = 1; i < corners.length; i++) {
    if (distance(corners[i], anchor) <= distance(corners[nearest], anchor)) nearest = i;
  }
  if (result.kind === RecognizedShape.Line || result.kind === RecognizedShape.Triangle || result.kind === RecognizedShape.Polygon) {
    if (!corners.length) return result;
    corners[nearest] = { X: corners[nearest].X + delta.X, Y: corners[nearest].Y + delta.Y };
    if (corners.length > 2 && area(corners) < 1) return result;
    return { ...result, corners: corners };
  }
  if (result.kind === RecognizedShape.Rectangle || result.kind === RecognizedShape.Parallelogram) {
    if (corners.length !== 4) return result;
    const opposite = (nearest + 2) % 4;
    const pivot = corners[opposite];
    const u = vector(corners[(opposite + 1) % 4], pivot);
    const v = vector(corners[(opposite + 3) % 4], pivot);
    const target: RecognitionPoint = { X: corners[nearest].X + delta.X - pivot.X, Y: corners[nearest].Y + delta.Y - pivot.Y };
    const determinant = cross(u, v);
    if (!Number.isFinite(determinant) || Math.abs(determinant) < 1e-6) return result;
    const x = clamp(cross(target, v) / determinant, .1, 10);
    const y = clamp(cross(u, target) / determinant, .1, 10);
    corners[(opposite + 1) % 4] = { X: pivot.X + u.X * x, Y: pivot.Y + u.Y * x };
    corners[(opposite + 3) % 4] = { X: pivot.X + v.X * y, Y: pivot.Y + v.Y * y };
    corners[nearest] = { X: pivot.X + u.X * x + v.X * y, Y: pivot.Y + u.Y * x + v.Y * y };
    return { ...result, corners: corners, centerX: (pivot.X + corners[nearest].X) / 2,
      centerY: (pivot.Y + corners[nearest].Y) / 2 };
  }
  if ((result.kind === RecognizedShape.Cube || result.kind === RecognizedShape.CoordinateAxes) && corners.length >= 4) {
    const bounds = boundsOf(corners);
    const pivot: RecognitionPoint = {
      X: anchor.X > (bounds.minX + bounds.maxX) / 2 ? bounds.minX : bounds.maxX,
      Y: anchor.Y > (bounds.minY + bounds.maxY) / 2 ? bounds.minY : bounds.maxY
    };
    const before = vector(anchor, pivot);
    const rate = clamp(dot(vector(position, pivot), before) / Math.max(1, dot(before, before)), .1, 10);
    return { ...result, corners: corners.map((p: RecognitionPoint): RecognitionPoint =>
      ({ X: pivot.X + (p.X - pivot.X) * rate, Y: pivot.Y + (p.Y - pivot.Y) * rate })),
      centerX: pivot.X + (center.X - pivot.X) * rate, centerY: pivot.Y + (center.Y - pivot.Y) * rate };
  }
  return result;
}

/** 向量入口：单条笔画的点序列。 */
export function recognize(points: InkPointLike[]): RecognitionSummary {
  return recognizeStrokes([points]);
}
