// @parity src/InkCanvas.Core/Ink/InkStroke.cs
import { util } from '@kit.ArkTS';
import { InkPoint } from './InkPoint';
import { StrokeAttributes, TaperKind } from './StrokeAttributes';
import { TaperProfile, createTaperProfile } from './TaperProfile';
import { OneEuroFilter } from './OneEuroFilter';
import { HardwarePressureProfile } from './HardwarePressureProfile';
import { StrokePathBuilder, StrokePathMode } from './StrokePathBuilder';
import { Matrix3x2, Point2, matrixFromArray } from '../math/Matrix3x2';

// Rect：LTRB，与 C# 语义一致（IsEmpty 包含退化矩形）。
export class Rect {
  Left: number;
  Top: number;
  Right: number;
  Bottom: number;

  constructor(left: number = 0, top: number = 0, right: number = 0, bottom: number = 0) {
    this.Left = left;
    this.Top = top;
    this.Right = right;
    this.Bottom = bottom;
  }

  static empty(): Rect {
    return new Rect(0, 0, 0, 0);
  }

  width(): number {
    return this.Right - this.Left;
  }

  height(): number {
    return this.Bottom - this.Top;
  }

  isEmpty(): boolean {
    return this.width() <= 0 || this.height() <= 0;
  }

  centerX(): number {
    return (this.Left + this.Right) / 2;
  }

  centerY(): number {
    return (this.Top + this.Bottom) / 2;
  }

  contains(x: number, y: number): boolean {
    return x >= this.Left && x <= this.Right && y >= this.Top && y <= this.Bottom;
  }

  intersects(other: Rect): boolean {
    return !(other.Left > this.Right || other.Right < this.Left || other.Top > this.Bottom || other.Bottom < this.Top);
  }

  union(other: Rect): Rect {
    if (this.isEmpty()) {
      return new Rect(other.Left, other.Top, other.Right, other.Bottom);
    }
    if (other.isEmpty()) {
      return new Rect(this.Left, this.Top, this.Right, this.Bottom);
    }
    return new Rect(
      Math.min(this.Left, other.Left),
      Math.min(this.Top, other.Top),
      Math.max(this.Right, other.Right),
      Math.max(this.Bottom, other.Bottom)
    );
  }

  inflate(delta: number): Rect {
    return new Rect(this.Left - delta, this.Top - delta, this.Right + delta, this.Bottom + delta);
  }
}

export class SelectionFrameState {
  Bounds: Rect;
  Transform: Matrix3x2;

  constructor(bounds: Rect, transform: Matrix3x2) {
    this.Bounds = bounds;
    this.Transform = transform;
  }
}

export class InkStroke {
  Id: string;
  Attributes: StrokeAttributes;
  IsCompleted: boolean = false;
  IsRecognizedShape: boolean = false;
  // 基线演进：图层序（null = 未分层，按文档序）与形状来源（可选中形状共享的公式数据）。
  LayerOrder: number | null = null;
  InkLayerIndex: number = 0;
  FileId: string | null = null;
  InkWash: Object | null = null;
  InkWashSeed: number = 0;
  ShapeSource: ShapeSourceData | null = null;
  private points: InkPoint[] = [];
  private cachedBounds: Rect | null = null;
  private objectFrame: SelectionFrameState | null = null;
  private hardware: HardwarePressureProfile | null = null;
  private restoredHardware: boolean = false;
  private taper: TaperProfile;
  private filter: OneEuroFilter | null = null;
  private pathBuilder: StrokePathBuilder | null = null;
  private lastPathInput: Point2 | null = null;
  private readonly emitPathSample: (sample: InkPoint) => void = (sample: InkPoint) => this.appendSettledPoint(sample);
  private geometryVersion: number = 0;

  constructor(attributes: StrokeAttributes, identity: string = util.generateRandomUUID()) {
    this.Attributes = attributes;
    this.Id = identity;
    this.taper = createTaperProfile(attributes.effectiveTaper());
    this.configureTaperPressure();
    if (attributes.PathMode !== StrokePathMode.Simple) this.pathBuilder = new StrokePathBuilder(attributes.PathMode);
    if (attributes.PathMode !== StrokePathMode.Modeled && this.isSimulatedPressureKind(attributes.effectiveTaper())) {
      this.filter = new OneEuroFilter();
    }
  }

  private isSimulatedPressureKind(kind: TaperKind): boolean {
    return kind === TaperKind.SmoothPen || kind === TaperKind.SoftPen
      || kind === TaperKind.Natural || kind === TaperKind.Calligraphy || kind === TaperKind.InkWash;
  }

  get Points(): InkPoint[] {
    return this.points;
  }

  get Count(): number {
    return this.points.length;
  }

  // 宽度不会再被后续采样改变的前缀点数（撤销/回放可安全复用的前缀）。
  get StablePointCount(): number {
    return this.IsCompleted || this.hardware !== null ? this.Count : this.taper.StablePointCount(this.Count);
  }

  get UsesHardwarePressure(): boolean {
    return this.hardware !== null || this.restoredHardware;
  }

  get LastPathInput(): Point2 | null {
    return this.lastPathInput;
  }

  // 仅当点位置或宽度变化时递增；渲染缓存可据此保留未触碰的墨迹。
  get GeometryVersion(): number {
    return this.geometryVersion;
  }

  get TaperKind(): TaperKind {
    return this.taper.Kind;
  }

  set TaperKind(value: TaperKind) {
    if (this.taper.Kind === value) {
      return;
    }
    // 与 C# 一致：替换笔锋实例（重建用全新状态）；同步 Attributes 以保持存档格式一致。
    this.Attributes.TaperKind = value;
    this.hardware = null;
    const effective = this.Attributes.effectiveTaper();
    this.taper = createTaperProfile(effective);
    this.configureTaperPressure();
    this.filter = this.Attributes.PathMode !== StrokePathMode.Modeled && this.isSimulatedPressureKind(effective) ? new OneEuroFilter() : null;
    // 仅对已完成笔画从头重算（如设置变更作用于历史）；书写中的笔画不走此路径。
    if (this.IsCompleted) {
      this.rebuildWidths();
    }
  }

  addPoint(
    x: number,
    y: number,
    pressure: number = 0.5,
    timeMs: number = 0,
    tiltX: number = 0,
    tiltY: number = 0,
    hasPressure: boolean = false
  ): void {
    if (this.pathBuilder !== null) this.lastPathInput = new Point2(x, y);
    if (this.filter !== null) {
      const filtered = this.filter.update(x, y, timeMs);
      x = filtered.X;
      y = filtered.Y;
    }
    const valid = hasPressure && Number.isFinite(pressure);
    pressure = Number.isFinite(pressure) ? Math.min(1, Math.max(0, pressure)) : 0.5;
    tiltX = Number.isFinite(tiltX) ? Math.min(89, Math.max(-89, tiltX)) : 0;
    tiltY = Number.isFinite(tiltY) ? Math.min(89, Math.max(-89, tiltY)) : 0;
    const sample = new InkPoint(x, y, pressure, 0, timeMs, tiltX, tiltY, valid);
    if (this.pathBuilder === null) this.appendSettledPoint(sample);
    else this.pathBuilder.add(sample, this.emitPathSample);
  }

  private appendSettledPoint(sample: InkPoint): void {
    this.points.push(sample);
    this.applyWidth(this.points.length - 1);
    this.cachedBounds = null;
    this.objectFrame = null;
    this.geometryVersion++;
  }

  complete(): void {
    if (this.IsCompleted) return;
    if (this.pathBuilder !== null) {
      this.pathBuilder.flush(this.emitPathSample);
      this.pathBuilder = null;
      this.lastPathInput = null;
    }
    this.IsCompleted = true;
  }

  private configureTaperPressure(): void {
    this.taper.PressureCurve = this.Attributes.PressureCurve;
    this.taper.PressureCalibration = this.Attributes.PressureCalibration;
  }

  private applyWidth(index: number): void {
    const point = this.points[index];
    if (point.HasPressure && this.hardware === null) {
      this.hardware = new HardwarePressureProfile(this.Attributes.effectiveTaper(), this.Attributes.IsHighlighter,
        this.Attributes.PressureCurve, this.Attributes.PressureCalibration);
    }
    if (this.hardware !== null) this.hardware.apply(point, this.Attributes.BaseWidth);
    else this.taper.Apply(this.points, index, this.Attributes.BaseWidth);
  }

  private rebuildWidths(): void {
    for (let i = 0; i < this.points.length; i++) {
      this.points[i].Width = 0;
    }
    for (let tip = 0; tip < this.points.length; tip++) {
      this.applyWidth(tip);
    }
    this.cachedBounds = null;
    this.geometryVersion++;
  }

  // Existing samples can be pressure-sensitive, imported or partially erased. Replaying
  // the taper would change those profiles. Keep positions, object frames and pressure intact.
  setBaseWidth(width: number, original: number[] | null = null): void {
    const previous = this.Attributes.BaseWidth;
    if (!Number.isFinite(width) || width <= 0 || previous === width) return;
    const ratio = previous > 0 ? width / previous : 1;
    const restore = original !== null && original.length === this.points.length;
    for (let i = 0; i < this.points.length; i++) {
      this.points[i].Width = restore && original !== null ? original[i] : this.points[i].Width * ratio;
    }
    this.Attributes.BaseWidth = width;
    this.cachedBounds = null;
    this.geometryVersion++;
  }

  restorePoints(points: InkPoint[]): void {
    const copy: InkPoint[] = [];
    for (let i = 0; i < points.length; i++) {
      copy.push(points[i].clone());
    }
    this.points = copy;
    this.restoredHardware = copy.some((point: InkPoint) => point.HasPressure);
    this.cachedBounds = null;
    this.geometryVersion++;
  }

  exportObjectFrame(): number[] | null {
    if (this.objectFrame === null) {
      return null;
    }
    const b = this.objectFrame.Bounds;
    const m = this.objectFrame.Transform;
    return [b.Left, b.Top, b.Right, b.Bottom, m.M11, m.M12, m.M21, m.M22, m.M31, m.M32];
  }

  importObjectFrame(data: number[] | null): void {
    if (data === null || data === undefined || data.length !== 10) {
      return;
    }
    for (let i = 0; i < 10; i++) {
      if (!isFinite(data[i])) {
        return;
      }
    }
    const bounds = new Rect(data[0], data[1], data[2], data[3]);
    const transform = matrixFromArray([data[4], data[5], data[6], data[7], data[8], data[9]]);
    const determinant = transform.M11 * transform.M22 - transform.M12 * transform.M21;
    if (!bounds.isEmpty() && Math.abs(determinant) > 1e-6) {
      this.objectFrame = new SelectionFrameState(bounds, transform);
    }
  }

  restorePrefix(points: InkPoint[], count: number): void {
    const copy: InkPoint[] = [];
    const n = Math.min(count, points.length);
    for (let i = 0; i < n; i++) {
      copy.push(points[i].clone());
    }
    this.points = copy;
    this.restoredHardware = copy.some((point: InkPoint) => point.HasPressure);
    this.cachedBounds = null;
    this.objectFrame = null;
    this.geometryVersion++;
  }

  bounds(): Rect {
    if (this.cachedBounds !== null) {
      return this.cachedBounds;
    }
    if (this.points.length === 0) {
      this.cachedBounds = Rect.empty();
      return this.cachedBounds;
    }
    let minX = this.points[0].X;
    let minY = this.points[0].Y;
    let maxX = minX;
    let maxY = minY;
    let maxHalf = 0;
    for (let i = 1; i < this.points.length; i++) {
      const p = this.points[i];
      minX = Math.min(minX, p.X);
      minY = Math.min(minY, p.Y);
      maxX = Math.max(maxX, p.X);
      maxY = Math.max(maxY, p.Y);
      maxHalf = Math.max(maxHalf, p.Width);
    }
    maxHalf = Math.max(Math.max(maxHalf, this.points[0].Width), 0.5) * 0.5;
    const nib = this.Attributes.nibTransform();
    const rx = maxHalf * Math.sqrt(nib.M11 * nib.M11 + nib.M21 * nib.M21);
    const ry = maxHalf * Math.sqrt(nib.M12 * nib.M12 + nib.M22 * nib.M22);
    this.cachedBounds = new Rect(minX - rx, minY - ry, maxX + rx, maxY + ry);
    return this.cachedBounds;
  }

  distanceTo(x: number, y: number): number {
    if (this.points.length === 0) {
      return Number.MAX_VALUE;
    }
    if (this.points.length === 1) {
      return Math.sqrt((x - this.points[0].X) * (x - this.points[0].X) + (y - this.points[0].Y) * (y - this.points[0].Y));
    }
    let best = Number.MAX_VALUE;
    for (let i = 1; i < this.points.length; i++) {
      const d = InkStroke.distanceToSegment(x, y, this.points[i - 1], this.points[i]);
      if (d < best) {
        best = d;
      }
    }
    return best;
  }

  static distanceToSegment(x: number, y: number, a: InkPoint, b: InkPoint): number {
    const abx = b.X - a.X;
    const aby = b.Y - a.Y;
    const len2 = abx * abx + aby * aby;
    const px = x - a.X;
    const py = y - a.Y;
    if (len2 < 1e-6) {
      return Math.sqrt(px * px + py * py);
    }
    let t = (px * abx + py * aby) / len2;
    t = Math.min(Math.max(t, 0), 1);
    const dx = x - (a.X + abx * t);
    const dy = y - (a.Y + aby * t);
    return Math.sqrt(dx * dx + dy * dy);
  }

  clone(preserveObjectFrame: boolean = true): InkStroke {
    return this.copy(preserveObjectFrame, true);
  }

  cloneAsNew(): InkStroke {
    return this.copy(true, false);
  }

  private copy(preserveObjectFrame: boolean, preserveIdentity: boolean): InkStroke {
    const copy = new InkStroke(this.Attributes.clone(), preserveIdentity ? this.Id : util.generateRandomUUID());
    copy.IsRecognizedShape = this.IsRecognizedShape;
    copy.IsCompleted = this.IsCompleted;
    copy.LayerOrder = this.LayerOrder;
    copy.InkLayerIndex = this.InkLayerIndex;
    copy.FileId = preserveIdentity ? this.FileId : null;
    copy.InkWash = this.InkWash;
    copy.InkWashSeed = this.InkWashSeed;
    copy.ShapeSource = this.ShapeSource === null ? null : {
      GroupId: this.ShapeSource.GroupId,
      Provider: this.ShapeSource.Provider,
      Definition: this.ShapeSource.Definition,
      FilledContourLengths: this.ShapeSource.FilledContourLengths?.slice()
    };
    copy.restorePoints(this.points);
    if (preserveObjectFrame && this.objectFrame !== null) {
      copy.objectFrame = new SelectionFrameState(this.objectFrame.Bounds, this.objectFrame.Transform);
    }
    return copy;
  }
}

/** C# ShapeSource record：提供方所有的形状公式数据（同一可选形状的各轮廓共享 GroupId）。 */
export interface ShapeSourceData {
  GroupId: string;
  Provider: string;
  Definition: string;
  FilledContourLengths?: number[];
}

export interface StrokePointInput {
  X: number;
  Y: number;
  Width: number;
}

function buildStroke(points: StrokePointInput[], baseWidth: number): InkStroke {
  const stroke = new InkStroke(new StrokeAttributes());
  stroke.Attributes.BaseWidth = baseWidth;
  const inputPoints: InkPoint[] = [];
  for (let i = 0; i < points.length; i++) {
    inputPoints.push(new InkPoint(points[i].X, points[i].Y, 0.5, points[i].Width, 0));
  }
  stroke.restorePoints(inputPoints);
  return stroke;
}

export function strokeBounds(points: StrokePointInput[], baseWidth: number): number[] {
  const b = buildStroke(points, baseWidth).bounds();
  return [b.Left, b.Top, b.Right, b.Bottom];
}

export function setTaperAndWidths(points: StrokePointInput[], baseWidth: number, kind: number): number[] {
  const stroke = buildStroke(points, baseWidth);
  stroke.complete();
  stroke.TaperKind = kind as TaperKind;
  const widths: number[] = [];
  for (let i = 0; i < stroke.Count; i++) {
    widths.push(stroke.Points[i].Width);
  }
  return widths;
}

// 确定性向量入口：InkStroke 全链路（OneEuroFilter 位置滤波 → 状态化笔锋 → StablePointCount）。
export interface StrokeTaperSampleInput {
  X: number;
  Y: number;
  TimeMs: number;
}

interface HardwarePressureSample extends StrokeTaperSampleInput {
  Pressure: number;
  HasPressure: boolean;
}

interface HardwarePressureResult {
  widths: number[];
  stable: number[];
  final: number[];
}

export function hardwarePressureProbe(baseWidth: number, samples: HardwarePressureSample[],
  kind: number, highlighter: boolean): HardwarePressureResult {
  const attributes = new StrokeAttributes();
  attributes.BaseWidth = baseWidth;
  attributes.TaperKind = kind as TaperKind;
  attributes.IsHighlighter = highlighter;
  const stroke = new InkStroke(attributes);
  const widths: number[] = [];
  const stable: number[] = [];
  for (const sample of samples) {
    stroke.addPoint(sample.X, sample.Y, sample.Pressure, sample.TimeMs, 0, 0, sample.HasPressure);
    widths.push(stroke.Points[stroke.Count - 1].Width);
    stable.push(stroke.StablePointCount);
  }
  stroke.complete();
  return { widths, stable, final: stroke.Points.map((point: InkPoint) => point.Width) };
}

export interface StrokeTaperProbeResult {
  widths: number[];
  stable: number[];
  x: number[];
  y: number[];
}

export function strokeTaperProbe(
  baseWidth: number,
  samples: StrokeTaperSampleInput[],
  kind: number
): StrokeTaperProbeResult {
  const attributes = new StrokeAttributes();
  attributes.BaseWidth = baseWidth;
  attributes.TaperKind = kind as TaperKind;
  const stroke = new InkStroke(attributes);
  const widths: number[] = [];
  const stable: number[] = [];
  const xs: number[] = [];
  const ys: number[] = [];
  for (let i = 0; i < samples.length; i++) {
    stroke.addPoint(samples[i].X, samples[i].Y, 0.5, samples[i].TimeMs);
    const last = stroke.Points[stroke.Count - 1];
    widths.push(last.Width);
    stable.push(stroke.StablePointCount);
    xs.push(last.X);
    ys.push(last.Y);
  }
  return { widths, stable, x: xs, y: ys };
}
