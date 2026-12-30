// @parity src/InkCanvas.Ink/InkController.cs
// InkController 1:1 移植（Phase B2/B3）：工具状态机、指针路由、双指手势、选区编辑、
// 图形工具（含两步体）、面积/整笔擦除、视图变换与撤销单元语义。
//
// 边界：
// - 不 import ArkUI/@kit；只依赖 @inkcanvas/core 与本模块 ControllerTypes。
// - 宿主通过 ControllerOptions 注入文档、重绘回调、时间源与手掌决策器（core PalmRejector）。
// - 双曲线渐近线去留与 C# 一致由 kind 决定
//   （hasHyperbolaAsymptotes）；HyperbolaAsymptoteOption/AskRemoveAsymptotes 仅保留为
//   兼容宿主的旧 API 字段，提交路径不再读取。
// - 选区 Move/Rotate 拖拽与选区双指手势延迟写点：期间以 SelectionPreviewTransform
//   表达预览（PreviewStrokes/IsPreviewStroke 供渲染层消费），抬指一次性落点。
//
// 已知基线差异（2026-11-19 同步后）：
// - 选区双指手势（Select 工具）走 Begin/Apply/EndSelectionGesture 延迟写点、整手势一个撤销单元，
//   与 C# 一致；GesturesTargetSelection 非 Select 工具路径两侧均为逐 move 单元（C# 631 同款）。
// - 两步体完成后尊重 StickyShape；一般图形仅在生成结果非空时回笔（C# 934/962/971）。
// - 单笔提交 Invalidated 两次（CommitStrokes 内一次 + Up 尾部一次）——与 C# OnPointerUp 完全一致。
// - G2 元素选区（SelectedElements，:489）、SelectionFrame 定向帧（selectionFrameSummary :2337 起）、
//   TransformSelectionUndoable（:2715）均已落地；仅落点圆点动画未建
//   （ConfirmTap 已收拢为单点，动画状态未建）。
// - G1 套索擦已移植：LassoGeometry（core/selection，向量互认）+ 视图 DIP 路径 +
//   4096 抽稀 + even/odd 命中 + 恢复保叠放序（insertRange）。
const LINE_HOLD_MS = 450;
const LINE_HOLD_RADIUS = 3;

interface LineEndpoint {
  X: number;
  Y: number;
  Since: number;
}
interface IndexedStroke {
  Index: number;
  Stroke: InkStroke;
}
interface HeldBoardInk {
  pointer: number;
  stroke: InkStroke;
  document: InkDocument;
  version: number;
  view: Matrix3x2;
  anchor: Point2;
  rejected: boolean;
  result: RecognitionSummary | null;
  pose: RecognitionSummary | null;
  sources: InkStroke[];
  preview: InkStroke[];
}
import type { InkWashOptions } from '@inkcanvas/core';
import { AdvancedSelectionMode, AdvancedSelectionSession, AdvancedSelectionState } from './AdvancedSelection';
import { attachGeometry, Construction, detachCutGeometry, expandGroups, fallbackGroupId,
  oneLogicalStroke, rekeyClones, transformGeometry } from './ShapeGroups';
import {
  InkDocument,
  InkStroke,
  Rect,
  InkPoint,
  LassoGeometry,
  SelectionRegion,
  InkColor,
  StrokeAttributes,
  SelectionFrameState,
  PenNib,
  washOptions,
  TaperKind,
  StrokePathMode,
  SmartScriptMode,
  SmartScriptStyle,
  smartScriptOptions,
  isHandwritingStroke,
  isRawSmartScriptInk,
  SMART_SCRIPT_ONLINE_STROKE_POINTS,
  refineStableSmartScriptOnline,
  calculateSmartScriptBatch,
  collectNearbyScriptStrokes,
  makeSmartScriptRequest,
  readSmartScriptResult,
  shouldQueueSmartScript,
  refineReaderPen,
  UndoStack,
  PalmRejector,
  BoardViewportPinch,
  TwoFingerManipulator,
  eraseDisc,
  isUnconfirmedLiftHook,
  EraseOutcome,
  generate,
  generateSolid,
  isTwoStepSolid,
  solidBaseEnd,
  isGridShape,
  GridShapeOptions,
  generateHyperbolaBranches,
  isHyperbola,
  hasHyperbolaFoci,
  hasHyperbolaAsymptotes,
  stroke as shapeStroke,
  recognizeHeld,
  adjustHeldRecognition,
  recognizeStrokes,
  ShapeKind,
  RecognizedShape,
  SelectionHandle,
  HANDLE_RADIUS,
  ROTATE_OFFSET,
  selectionDragMatrix,
  TouchIntent,
  measurePalmContact,
  resolvePivot,
  identityMatrix,
  matrixFromArray,
  matrixEquals,
  matrixToArray,
  multiplyMatrix,
  createTranslationMatrix,
  createRotationMatrix,
  invertMatrix,
  transformPointByMatrix,
  Point2,
  Matrix3x2
} from '@inkcanvas/core';
import type { UndoAction, StrokeSummary, TwoFingerUpdate, BoundsInput, LassoPoint, InkToShapeSettings,
  SmartScriptOptions, RecentHandwriting, ReaderInkOptions, RecognitionSummary } from '@inkcanvas/core';
import {
  InkTool,
  InkEraserMode,
  OptionalOperation,
  PointerKind,
  TransformCenterOption,
  PointerSample,
  PalmTouchMode,
  ControllerOptions
} from './ControllerTypes';
import type { ISelectionElement, ElementSnapshot } from './ControllerTypes';
import { InkDotAnimation } from './InkDotAnimation';
import { StrokeMorphs, StrokeMorphStart } from './StrokeMorphAnimation';
import { InkPlayback } from './InkPlayback';
import type { LaserPoint, HandlePoint } from './Renderer';
import { DrawingObject, LayerAction, sortDrawingObjects, nextLayerOrder, arrangeObjects } from './DrawingObject';
import type {
  ShapeAttributesInput,
  VoidCallback,
  SlideFlipCallback,
  TimeSource,
  AskRemoveAsymptotesCallback,
  ScenarioAdvanced,
  ScenarioInitial,
  ScenarioOp,
  ScenarioPointer,
  ScenarioSeed,
  ScenarioPoint,
  ControllerScenario,
  ControllerScenarioResult,
  ControllerTraceStep,
  ControllerFinalState,
  ControllerStrokeSummary,
  ControllerFrameSummary
} from './ControllerTypes';

// ---- 小型矩阵/矩形辅助 ------------------------------------------------

function cloneRect(value: Rect): Rect {
  return new Rect(value.Left, value.Top, value.Right, value.Bottom);
}

function cloneMatrix(value: Matrix3x2): Matrix3x2 {
  return new Matrix3x2(value.M11, value.M12, value.M21, value.M22, value.M31, value.M32);
}

function determinant(m: Matrix3x2): number {
  return m.M11 * m.M22 - m.M12 * m.M21;
}

/** C# Rendering.CommittedInkLayer.TransformBounds：中心 + 绝对值展幅的 AABB。 */
function transformBounds(bounds: Rect, m: Matrix3x2): Rect {
  if (bounds.isEmpty()) {
    return bounds;
  }
  const center = transformPointByMatrix(m, bounds.centerX(), bounds.centerY());
  const x = (Math.abs(m.M11) * bounds.width() + Math.abs(m.M21) * bounds.height()) / 2;
  const y = (Math.abs(m.M12) * bounds.width() + Math.abs(m.M22) * bounds.height()) / 2;
  return new Rect(center.X - x, center.Y - y, center.X + x, center.Y + y);
}

function distanceSquared(ax: number, ay: number, bx: number, by: number): number {
  const dx = ax - bx;
  const dy = ay - by;
  return dx * dx + dy * dy;
}

function transformNormal(m: Matrix3x2, x: number, y: number): Point2 {
  return new Point2(x * m.M11 + y * m.M21, x * m.M12 + y * m.M22);
}

function vectorLength(x: number, y: number): number {
  return Math.sqrt(x * x + y * y);
}

function createCurrentAttributes(): StrokeAttributes {
  const attributes = new StrokeAttributes();
  attributes.Color = InkColor.black();
  attributes.BaseWidth = 2.5;
  attributes.TaperKind = TaperKind.Tail;
  return attributes;
}

function attributesInput(attributes: StrokeAttributes): ShapeAttributesInput {
  return {
    ColorPacked: attributes.Color.packedArgb(),
    BaseWidth: attributes.BaseWidth,
    IsHighlighter: attributes.IsHighlighter,
    HighlighterAlpha: attributes.HighlighterAlpha,
    TaperKind: attributes.TaperKind
  };
}

/** 把 core ShapeGenerator 的 StrokeSummary 还原为 InkStroke（core 的 generate 只导出摘要）。 */
function strokeFromSummary(summary: StrokeSummary): InkStroke {
  const attributes = new StrokeAttributes();
  attributes.Color = InkColor.fromPackedArgb(summary.ColorPacked);
  attributes.BaseWidth = summary.BaseWidth;
  attributes.IsHighlighter = summary.IsHighlighter;
  attributes.HighlighterAlpha = summary.HighlighterAlpha;
  attributes.TaperKind = summary.TaperKind as TaperKind;
  const stroke = new InkStroke(attributes);
  stroke.IsRecognizedShape = summary.IsRecognizedShape;
  const points: InkPoint[] = [];
  for (let i = 0; i < summary.Points.length; i++) {
    const p = summary.Points[i];
    points.push(new InkPoint(p.X, p.Y, p.Pressure, p.Width, p.TimeMs));
  }
  stroke.restorePoints(points);
  stroke.complete();
  return stroke;
}

function strokesFromSummaries(summaries: StrokeSummary[]): InkStroke[] {
  const result: InkStroke[] = [];
  for (let i = 0; i < summaries.length; i++) {
    result.push(strokeFromSummary(summaries[i]));
  }
  return result;
}

/**
 * InkStroke 的 Transform 等价物（core ArkTS InkStroke 未提供 transform）。
 * 语义与 C# 一致：按行列式绝对值的平方根缩放点宽与 BaseWidth；ObjectFrame 以变换前包围盒
 * 为基准累积变换。
 */
export function transformStroke(stroke: InkStroke, m: Matrix3x2, scaleWidth: boolean): void {
  const prior = stroke.exportObjectFrame();
  const currentBounds = stroke.bounds();
  let frameBounds = cloneRect(currentBounds);
  let frameTransform = identityMatrix();
  if (prior !== null) {
    frameBounds = new Rect(prior[0], prior[1], prior[2], prior[3]);
    frameTransform = matrixFromArray([prior[4], prior[5], prior[6], prior[7], prior[8], prior[9]]);
  }
  let widthScale = 1;
  if (scaleWidth) {
    widthScale = Math.sqrt(Math.abs(determinant(m)));
    if (widthScale <= 0.0001) {
      widthScale = 1;
    }
  }
  const nextPoints: InkPoint[] = [];
  for (let i = 0; i < stroke.Points.length; i++) {
    const point = stroke.Points[i];
    const transformed = transformPointByMatrix(m, point.X, point.Y);
    const tiltX = point.TiltX * m.M11 + point.TiltY * m.M21;
    const tiltY = point.TiltX * m.M12 + point.TiltY * m.M22;
    const length = Math.hypot(tiltX, tiltY);
    const tiltScale = length > 0.01 ? Math.hypot(point.TiltX, point.TiltY) / length : 1;
    nextPoints.push(new InkPoint(
      transformed.X,
      transformed.Y,
      point.Pressure,
      point.Width * widthScale,
      point.TimeMs,
      tiltX * tiltScale,
      tiltY * tiltScale,
      point.HasPressure
    ));
  }
  if (stroke.Attributes.effectiveTaper() === TaperKind.InkWash) {
    const brush = washOptions(stroke.InkWash);
    const angle = -brush.Angle * Math.PI / 180;
    brush.Angle = -Math.atan2(Math.cos(angle) * m.M12 + Math.sin(angle) * m.M22,
      Math.cos(angle) * m.M11 + Math.sin(angle) * m.M21) * 180 / Math.PI;
    stroke.InkWash = brush;
  }
  if (stroke.Attributes.Nib === PenNib.Ellipse45) {
    const angle = -Math.PI / 4 + stroke.Attributes.NibRotation;
    stroke.Attributes.NibRotation = Math.atan2(Math.cos(angle) * m.M12 + Math.sin(angle) * m.M22,
      Math.cos(angle) * m.M11 + Math.sin(angle) * m.M21) + Math.PI / 4;
  }
  transformGeometry(stroke, m);
  stroke.restorePoints(nextPoints);
  stroke.Attributes.BaseWidth *= widthScale;
  if (!frameBounds.isEmpty()) {
    const frame = multiplyMatrix(frameTransform, m);
    stroke.importObjectFrame([
      frameBounds.Left, frameBounds.Top, frameBounds.Right, frameBounds.Bottom,
      frame.M11, frame.M12, frame.M21, frame.M22, frame.M31, frame.M32
    ]);
  }
}

/** C# DelegateAction 的 ArkTS 版本。 */
class ControllerAction implements UndoAction {
  Name: string;
  private applyCallback: VoidCallback;
  private revertCallback: VoidCallback;

  constructor(name: string, apply: VoidCallback, revert: VoidCallback) {
    this.Name = name;
    this.applyCallback = apply;
    this.revertCallback = revert;
  }

  Apply(): void {
    this.applyCallback();
  }

  Revert(): void {
    this.revertCallback();
  }
}

/** 与 C# SelectionFrame 值类型等价的定向选区框。 */
class OrientedFrame {
  Bounds: Rect;
  Transform: Matrix3x2;

  constructor(bounds: Rect, transform: Matrix3x2) {
    this.Bounds = bounds;
    this.Transform = transform;
  }
}

interface FrameDragResult {
  Delta: Matrix3x2;
  Rotation: number;
}

interface RecognizerPoint {
  X: number;
  Y: number;
}

const RESIZE_HANDLES: SelectionHandle[] = [
  SelectionHandle.TopLeft,
  SelectionHandle.Top,
  SelectionHandle.TopRight,
  SelectionHandle.Right,
  SelectionHandle.BottomRight,
  SelectionHandle.Bottom,
  SelectionHandle.BottomLeft,
  SelectionHandle.Left
];

function frameCenter(frame: OrientedFrame, view: Matrix3x2): Point2 {
  const transform = multiplyMatrix(frame.Transform, view);
  return transformPointByMatrix(transform, frame.Bounds.centerX(), frame.Bounds.centerY());
}

function frameContains(frame: OrientedFrame, x: number, y: number, view: Matrix3x2): boolean {
  if (frame.Bounds.isEmpty()) {
    return false;
  }
  const transform = multiplyMatrix(frame.Transform, view);
  if (Math.abs(determinant(transform)) < 1e-12) {
    return false;
  }
  const inverse = invertMatrix(transform);
  const local = transformPointByMatrix(inverse, x, y);
  return frame.Bounds.contains(local.X, local.Y);
}

function frameHandlePosition(frame: OrientedFrame, handle: SelectionHandle, view: Matrix3x2): Point2 {
  const transform = multiplyMatrix(frame.Transform, view);
  if (handle === SelectionHandle.Rotate) {
    const top = transformPointByMatrix(transform, frame.Bounds.centerX(), frame.Bounds.Top);
    let direction = transformNormal(transform, 0, -frame.Bounds.height() / 2);
    if (direction.X * direction.X + direction.Y * direction.Y < 0.001) {
      direction = new Point2(0, -1);
    }
    const length = vectorLength(direction.X, direction.Y);
    return new Point2(
      top.X + (direction.X / length) * ROTATE_OFFSET,
      top.Y + (direction.Y / length) * ROTATE_OFFSET
    );
  }
  let local: Point2 = new Point2(frame.Bounds.centerX(), frame.Bounds.centerY());
  if (handle === SelectionHandle.TopLeft) {
    local = new Point2(frame.Bounds.Left, frame.Bounds.Top);
  } else if (handle === SelectionHandle.TopRight) {
    local = new Point2(frame.Bounds.Right, frame.Bounds.Top);
  } else if (handle === SelectionHandle.BottomRight) {
    local = new Point2(frame.Bounds.Right, frame.Bounds.Bottom);
  } else if (handle === SelectionHandle.BottomLeft) {
    local = new Point2(frame.Bounds.Left, frame.Bounds.Bottom);
  } else if (handle === SelectionHandle.Top) {
    local = new Point2(frame.Bounds.centerX(), frame.Bounds.Top);
  } else if (handle === SelectionHandle.Right) {
    local = new Point2(frame.Bounds.Right, frame.Bounds.centerY());
  } else if (handle === SelectionHandle.Bottom) {
    local = new Point2(frame.Bounds.centerX(), frame.Bounds.Bottom);
  } else if (handle === SelectionHandle.Left) {
    local = new Point2(frame.Bounds.Left, frame.Bounds.centerY());
  }
  return transformPointByMatrix(transform, local.X, local.Y);
}

function handleVisible(handle: SelectionHandle, width: number, height: number): boolean {
  if (handle === SelectionHandle.Top || handle === SelectionHandle.Bottom) return width >= 48 && height >= 24;
  if (handle === SelectionHandle.Left || handle === SelectionHandle.Right) return height >= 48 && width >= 24;
  return true;
}

function frameHitTest(frame: OrientedFrame, x: number, y: number, view: Matrix3x2): SelectionHandle {
  if (frame.Bounds.isEmpty()) {
    return SelectionHandle.None;
  }
  const rotate = frameHandlePosition(frame, SelectionHandle.Rotate, view);
  if (distanceSquared(x, y, rotate.X, rotate.Y) <= HANDLE_RADIUS * HANDLE_RADIUS) {
    return SelectionHandle.Rotate;
  }

  const transform = multiplyMatrix(frame.Transform, view);
  const widthNormal = transformNormal(transform, frame.Bounds.width(), 0);
  const heightNormal = transformNormal(transform, 0, frame.Bounds.height());
  const width = vectorLength(widthNormal.X, widthNormal.Y);
  const height = vectorLength(heightNormal.X, heightNormal.Y);
  const center = frameCenter(frame, view);

  let nearest = SelectionHandle.None;
  let distance = HANDLE_RADIUS;
  for (let i = 0; i < RESIZE_HANDLES.length; i++) {
    const handle = RESIZE_HANDLES[i];
    if (!handleVisible(handle, width, height)) continue;
    const position = frameHandlePosition(frame, handle, view);
    const radius = Math.min(HANDLE_RADIUS, vectorLength(position.X - center.X, position.Y - center.Y) * 0.65);
    const current = vectorLength(position.X - x, position.Y - y);
    if (current <= radius && current < distance) {
      nearest = handle;
      distance = current;
    }
  }
  if (nearest !== SelectionHandle.None) {
    return nearest;
  }
  return frameContains(frame, x, y, view) ? SelectionHandle.Move : SelectionHandle.None;
}

function frameDrag(
  frame: OrientedFrame,
  handle: SelectionHandle,
  fromX: number,
  fromY: number,
  toX: number,
  toY: number,
  view: Matrix3x2,
  constrain: boolean
): FrameDragResult {
  if (Math.abs(determinant(view)) < 1e-12) {
    return { Delta: identityMatrix(), Rotation: 0 };
  }
  const inverseView = invertMatrix(view);
  if (handle === SelectionHandle.Move) {
    const local = transformNormal(inverseView, toX - fromX, toY - fromY);
    return { Delta: createTranslationMatrix(local.X, local.Y), Rotation: 0 };
  }
  if (handle === SelectionHandle.Rotate) {
    const center = frameCenter(frame, view);
    const ax = fromX - center.X;
    const ay = fromY - center.Y;
    const bx = toX - center.X;
    const by = toY - center.Y;
    if (ax * ax + ay * ay < 0.001 || bx * bx + by * by < 0.001) {
      return { Delta: identityMatrix(), Rotation: 0 };
    }
    let rotation = Math.atan2(by, bx) - Math.atan2(ay, ax);
    if (constrain) {
      const initial = Math.atan2(frame.Transform.M12, frame.Transform.M11);
      const step = Math.PI / 12;
      rotation = Math.round((initial + rotation) / step) * step - initial;
    }
    const delta = multiplyMatrix(
      multiplyMatrix(createTranslationMatrix(-center.X, -center.Y), createRotationMatrix(rotation)),
      createTranslationMatrix(center.X, center.Y)
    );
    return {
      Delta: multiplyMatrix(multiplyMatrix(cloneMatrix(view), delta), inverseView),
      Rotation: rotation
    };
  }

  const frameView = multiplyMatrix(frame.Transform, view);
  if (Math.abs(determinant(frameView)) < 1e-12 || Math.abs(determinant(frame.Transform)) < 1e-12) {
    return { Delta: identityMatrix(), Rotation: 0 };
  }
  const inverse = invertMatrix(frameView);
  const inverseFrame = invertMatrix(frame.Transform);
  const localFrom = transformPointByMatrix(inverse, fromX, fromY);
  const localTo = transformPointByMatrix(inverse, toX, toY);
  const local = dragMatrixRectValues(handle, frame.Bounds, localFrom.X, localFrom.Y, localTo.X, localTo.Y, constrain);
  return {
    Delta: multiplyMatrix(multiplyMatrix(inverseFrame, local), frame.Transform),
    Rotation: 0
  };
}

/**
 * core SelectionGeometry 的向量入口 selectionDragMatrix 返回 number[]；
 * 控制器需要矩阵实例，这里做一次结构转换（数学实现仍由 core 提供）。
 */
function dragMatrixRectValues(
  handle: SelectionHandle,
  bounds: Rect,
  fromX: number,
  fromY: number,
  toX: number,
  toY: number,
  keepAspect: boolean
): Matrix3x2 {
  const input: BoundsInput = {
    Left: bounds.Left,
    Top: bounds.Top,
    Right: bounds.Right,
    Bottom: bounds.Bottom
  };
  return matrixFromArray(selectionDragMatrix(handle, input, fromX, fromY, toX, toY, keepAspect));
}

interface ScriptSpacingSelection {
  original: InkStroke[];
  current: InkStroke[];
  versions: number[];
  document: InkDocument;
  characters: number;
  lines: number;
}

interface ScriptStyleOrigin {
  stroke: InkStroke;
  document: InkDocument;
  version: number;
}

export interface SmartScriptJob {
  request: ArrayBuffer;
  document: InkDocument;
  documentVersion: number;
  layer: number;
  tool: InkTool;
  selectionRevision: number;
  settings: string;
  selection: boolean;
  spacing: boolean;
  characters: number;
  lines: number;
  source: InkStroke[];
  current: InkStroke[];
  tracked: InkStroke[];
  versions: number[];
}

export enum SmartScriptApplyResult { Applied, Unchanged, Discarded, Refused }

export enum SmartScriptMorphEvent {
  Armed = 'armed', Disabled = 'disabled', NotPen = 'input-ineligible', Held = 'held-line', Reader = 'reader-ink',
  Off = 'mode-off', Ineligible = 'raw-ink-ineligible', Unchanged = 'geometry-unchanged',
  SystemMotion = 'system-motion-reduced', AppMotion = 'app-motion-reduced', OutsideBoard = 'outside-whiteboard',
  Unavailable = 'canvas-unavailable', Budget = 'scene-budget', NoPose = 'no-visible-pose',
  Online = 'online-started', Selection = 'selection-started', OnlineRetarget = 'online-retargeted',
  SelectionRetarget = 'selection-retargeted', Retargeted = 'retargeted', Superseded = 'superseded',
  Finished = 'finished', Interrupted = 'interrupted'
}

export class InkController {
  Document: InkDocument;
  History: UndoStack;
  private documentHistory: UndoStack | null = null;
  CurrentAttributes: StrokeAttributes;
  Palm: PalmRejector;

  private _tool: InkTool = InkTool.Pen;
  private _shapeKind: ShapeKind = ShapeKind.Line;
  NewShapeGroupId: () => string = fallbackGroupId;
  StickyShape: boolean = false;
  PolygonVertexCount: number = 5;
  GridOptions: GridShapeOptions = new GridShapeOptions();
  HyperbolaAsymptoteOption: number = OptionalOperation.Ask;
  AskRemoveAsymptotes: AskRemoveAsymptotesCallback | null = null;
  private _cloneMode: boolean = false;
  EraserRadius: number = 16;
  private _eraserMode: InkEraserMode = InkEraserMode.Area;
  PalmErases: boolean = true;
  PalmMode: number | null = null;
  UseCalibratedPalmInput: boolean = false;
  private calibratedPalmThreshold: number = 0;
  private mobilePalmContact: PointerSample | null = null;
  private mobilePalmLast: PointerSample | null = null;
  private mobilePalmContacts: Set<number> = new Set<number>();
  SpeedEraserEnabled: boolean = false;
  RepairLiftHook: boolean = false;
  ReconnectTouchEnabled: boolean = false;
  private pendingTouchLift: PointerSample | null = null;
  private reconnectTimer: number = -1;
  private parallelPalm: boolean = false;
  private eraserSample: PointerSample | null = null;
  private eraserSpeed: number = 0;
  private laserPointer: number | null = null;
  private laserTrail: LaserPoint[] = [];
  private laserTimer: number = -1;

  get LaserTrail(): LaserPoint[] { return this.laserTrail; }
  RecognizeShapes: boolean = true;
  RecognizeRoundShapes: boolean = true;
  RecognizePolygons: boolean = true;
  RecognizeCube: boolean = true;
  RecognizeAxes: boolean = true;
  private boardHoldRecognition = false;
  private heldBoardInk: HeldBoardInk | null = null;
  ShapeHoldChanged: VoidCallback | null = null;
  RecognitionHoldMs: number = LINE_HOLD_MS;
  AlignRecognizedLines: boolean = false;
  LineAlignmentAngle: number = 5;
  MultiTouchEnabled: boolean = true;
  ViewTransform: Matrix3x2 = identityMatrix();
  ActiveInkLayer: number = 0;
  private smartScriptMode: SmartScriptMode = SmartScriptMode.Off;
  private smartScriptStyle: SmartScriptStyle = SmartScriptStyle.Natural;
  private readonly scriptStyleOrigins = new WeakMap<InkStroke, ScriptStyleOrigin>();
  private smartScriptOptimizeCjk: boolean = true;
  private smartScriptRecent: RecentHandwriting[] = [];
  private smartScriptVersion: number = -1;
  private smartScriptProfile: string = '';
  private spacingSelection: ScriptSpacingSelection | null = null;
  private scriptJob: SmartScriptJob | null = null;
  SmartScriptWorkCanceled: VoidCallback | null = null;
  readonly SmartScriptMorphs: StrokeMorphs = new StrokeMorphs();
  SmartScriptMorphTime: (() => number | null) | null = null;
  SmartScriptMorphEvent: ((event: SmartScriptMorphEvent) => void) | null = null;
  SmartScriptCharacterSpacing: number = 1;
  SmartScriptLineSpacing: number = 1;
  SmartScriptStraightenStrokes: boolean = true;
  SmartScriptAlignLines: boolean = true;

  get SmartScriptMode(): SmartScriptMode { return this.smartScriptMode; }

  set SmartScriptMode(mode: SmartScriptMode) {
    if (this.smartScriptMode === mode) return;
    this.CancelSmartScriptWork();
    this.smartScriptMode = mode;
    this.SmartScriptMorphs.clear();
    this.clearSmartScriptRecent();
  }

  get SmartScriptStyle(): SmartScriptStyle { return this.smartScriptStyle; }

  set SmartScriptStyle(style: SmartScriptStyle) {
    if (this.smartScriptStyle === style) return;
    this.CancelSmartScriptWork();
    this.smartScriptStyle = style;
    this.SmartScriptMorphs.clear();
    this.clearSmartScriptRecent();
  }

  get SmartScriptOptimizeCjk(): boolean { return this.smartScriptOptimizeCjk; }

  set SmartScriptOptimizeCjk(value: boolean) {
    if (this.smartScriptOptimizeCjk === value) return;
    this.CancelSmartScriptWork();
    this.smartScriptOptimizeCjk = value;
    this.spacingSelection = null;
    this.clearSmartScriptRecent();
  }

  get HasHandwritingSelection(): boolean {
    return this.Selection.some((stroke: InkStroke) => isHandwritingStroke(stroke));
  }

  get SelectionCharacterSpacing(): number { return this.currentSpacingSelection()?.characters ?? 1; }

  get SelectionLineSpacing(): number { return this.currentSpacingSelection()?.lines ?? 1; }

  ConfigureShapeRecognition(settings: InkToShapeSettings): void {
    this.CancelHeldRecognition();
    this.RecognizeShapes = settings.isInkToShapeEnabled;
    this.RecognitionHoldMs = Math.max(300, Math.min(1500, settings.HoldMilliseconds));
    this.RecognizeRoundShapes = settings.RecognizeRoundShapes;
    this.RecognizePolygons = settings.RecognizePolygons;
    this.RecognizeCube = settings.RecognizeCube;
    this.RecognizeAxes = settings.RecognizeAxes;
    this.AlignRecognizedLines = settings.AutoAlign;
    this.LineAlignmentAngle = Math.max(1, Math.min(12, settings.AlignmentAngle));
    this._recentForRecognition = [];
  }

  set BoardHoldRecognition(value: boolean) {
    if (value === this.boardHoldRecognition) return;
    this.boardHoldRecognition = value;
    this.CancelHeldRecognition();
    this._recentForRecognition = [];
  }

  get HasHeldShapePreview(): boolean { return (this.currentHeldInk()?.preview.length ?? 0) > 0; }

  PendingShapeHoldCallback(): VoidCallback | null {
    const scheduled = this.currentHeldInk();
    if (scheduled === null || scheduled.rejected || scheduled.result !== null) return null;
    return (): void => {
      const current = this.currentHeldInk();
      if (current === scheduled && !scheduled.rejected && scheduled.result === null) this.fitHeldInk(scheduled);
    };
  }

  IsHeldRecognitionSource(stroke: InkStroke): boolean {
    const held = this.currentHeldInk();
    return held !== null && held.preview.length > 0 && held.sources.includes(stroke);
  }

  CancelHeldRecognition(redraw: boolean = true): void {
    const held = this.heldBoardInk;
    if (held === null) return;
    this.heldBoardInk = null;
    this.ShapeHoldChanged?.();
    if (redraw && held.preview.length > 0) this.invalidate();
  }

  SetActiveInkLayer(layer: number): boolean {
    if (!Number.isInteger(layer) || layer < 0 || layer >= this.Document.InkLayerCount ||
      this._liveIds.length > 0 || this._touches.size > 0 || this._erasing || this._lassoErasing || this.mobilePalmContact !== null) {
      return false;
    }
    if (this.ActiveInkLayer === layer) return true;
    this.ActiveInkLayer = layer;
    this.SmartScriptMorphs.clear();
    this.clearSmartScriptRecent();
    this.ClearSelection();
    this._recentForRecognition = [];
    this.resetShapeState(false);
    this.invalidate();
    return true;
  }

  InsertStrokes(strokes: InkStroke[], description: string): boolean {
    if (strokes.length === 0 || this._liveIds.length > 0 || this._touches.size > 0 || this._erasing ||
      this._lassoErasing || this.Playback !== null) return false;
    this.commitStrokes(strokes, description);
    return true;
  }

  ReplaceShapeGroup(group: string, strokes: InkStroke[], description: string): boolean {
    if (strokes.length === 0 || this._liveIds.length > 0 || this._touches.size > 0 || this._erasing ||
      this._lassoErasing || this.Playback !== null) return false;
    const original = this.Document.Strokes.filter((stroke: InkStroke): boolean => stroke.ShapeSource?.GroupId === group);
    if (original.length === 0) return false;
    const document = this.Document;
    for (const stroke of strokes) {
      stroke.LayerOrder = original[0].LayerOrder;
      stroke.InkLayerIndex = original[0].InkLayerIndex;
      stroke.complete();
    }
    const replace = (remove: InkStroke[], add: InkStroke[]): void => {
      this.ClearSelection();
      document.removeAll(remove);
      document.addRange(add);
      this.MarkLayerOrderDirty();
      this.invalidate();
    };
    replace(original, strokes);
    this.recordAction(new ControllerAction(description, (): void => replace(original, strokes),
      (): void => replace(strokes, original)));
    return true;
  }
  ViewCenter: Point2 = new Point2(960, 540);
  GetBoardViewportBounds: (() => Rect) | null = null;
  TransformCenterOption: number = TransformCenterOption.CanvasCenterPoint;
  Selection: InkStroke[] = [];
  // G2 元素选区桥：宿主注入可选元素（图片/视频），与墨迹共同参与选区语义。
  GetSelectableElements: (() => ISelectionElement[]) | null = null;
  SelectionElementTapped: ((id: string) => void) | null = null;
  SelectedElements: ISelectionElement[] = [];
  private _dragElements: ISelectionElement[] = [];
  private _dragElementSnapshots: ElementSnapshot[] = [];
  // 拖拽期间已对元素应用的累计矩阵（步进 delta = 新绝对 * 逆(旧绝对)）。
  private _dragElementMatrix: Matrix3x2 | null = null;
  private _dragLayerOrder: (number | null)[] = [];
  private _dragLayerObjects: DrawingObject[] = [];
  GesturesTargetSelection: boolean = false;

  /** 宿主重绘回调；每次逻辑失效调用一次（宿主负责合并）。 */
  Invalidated: VoidCallback | null = null;
  SelectionChanged: VoidCallback | null = null;
  ToolChanged: VoidCallback | null = null;
  SlideFlipRequested: SlideFlipCallback | null = null;
  PointerStrokeCommitted: VoidCallback | null = null;
  CommitAcrossPages: ((strokes: InkStroke[], canRefineReaderPen: boolean) => boolean) | null = null;
  ReaderInkContext: (() => ReaderInkOptions | null) | null = null;

  InvalidationCount: number = 0;
  SelectionChangedCount: number = 0;
  ToolChangedCount: number = 0;

  private _live: Map<number, InkStroke> = new Map<number, InkStroke>();
  private _liveIds: number[] = [];
  private _touches: Map<number, PointerSample> = new Map<number, PointerSample>();
  private _touchOrder: number[] = [];
  private _manipulator: TwoFingerManipulator = new TwoFingerManipulator();
  private _selectionManipulator: TwoFingerManipulator = new TwoFingerManipulator();
  private boardPinch: BoardViewportPinch | null = null;
  private boardPinchA: number = -1;
  private boardPinchB: number = -1;
  private boardPinchView: Matrix3x2 | null = null;
  private _recentForRecognition: InkStroke[] = [];
  // 基线演进：直线识别端点按住门控（450ms / 3px）+ 模拟压感笔锋相对时间起点。
  private _lineEndpoints: Map<number, LineEndpoint> = new Map<number, LineEndpoint>();
  private _strokeStartTimes: Map<number, number> = new Map<number, number>();
  // G1 套索擦：闭合手绘多边形（视图 DIP），even/odd 填充；4096 点抽稀。
  private _lassoPath: LassoPoint[] = [];
  private _lassoBounds: Rect = Rect.empty();
  private _lassoPointerId: number = -1;
  private _lassoViewAtStart: Matrix3x2 = identityMatrix();
  private _lassoErasing: boolean = false;
  private _shapeDragStart: Map<number, Point2> = new Map<number, Point2>();
  private _shapePreview: InkStroke[] = [];

  private _shapeStep: number = 0;
  private _stepAnchor: Point2 = new Point2(0, 0);
  private _stepSecond: Point2 = new Point2(0, 0);
  private _stepK: number = 0;
  private _stepPending: InkStroke[] = [];
  private _lastEraserPoint: Point2 = new Point2(0, 0);
  private _erasing: boolean = false;
  private _panPointerId: number | null = null;
  private _panStartX: number = 0;
  private _panStartY: number = 0;
  private _panView: Matrix3x2 = identityMatrix();

  private _selectionGesture: boolean = false;
  private _activeHandle: SelectionHandle = SelectionHandle.None;
  private _dragFromViewX: number = 0;
  private _dragFromViewY: number = 0;
  private _dragPointerOffset: Point2 | null = null;
  private _viewAtDragStart: Matrix3x2 = identityMatrix();
  private _dragSnapshot: InkStroke[] | null = null;
  private _dragTargets: InkStroke[] | null = null;
  private _cloneDrag: boolean = false;
  private _dragMoved: boolean = false;
  private _selectionPointerId: number = 0;
  private _dragFrame: OrientedFrame = new OrientedFrame(Rect.empty(), identityMatrix());
  // 拖拽预览：Move/Rotate 与选区手势延迟写点，期间以绝对矩阵 _selectionPreview 表达位移。
  private _selectionPreview: Matrix3x2 = identityMatrix();
  private _previewSet: Set<InkStroke> = new Set<InkStroke>();
  UseLassoSelection: boolean = false;
  RequireFullRegionSelection: boolean = true;
  private _isMarqueeSelecting: boolean = false;
  private _marqueeBounds: Rect = Rect.empty();
  private _marqueePoints: LassoPoint[] = [];
  private _marqueeView: Matrix3x2 = identityMatrix();
  private _marqueeAdditive: boolean = false;
  private _marqueeToggle: boolean = false;
  private _marqueeTap: DrawingObject | null = null;
  private _possibleElementTap: string | null = null;

  // C# SelectionFrame 是值类型：未记住过帧时默认 Transform 为全 0（不是 Identity）。
  private _cachedFrame: OrientedFrame = new OrientedFrame(Rect.empty(), new Matrix3x2(0, 0, 0, 0, 0, 0));
  private _frameStrokes: InkStroke[] = [];
  private _frameVersions: number[] = [];
  private _geometryVersions: Map<InkStroke, number> = new Map<InkStroke, number>();

  private _erasedThisGesture: InkStroke[] = [];
  private _eraseBeforeSnapshot: InkStroke[] | null = null;
  private _partialEraseGesture: boolean = false;
  private _eraserPointerId: number = 0;
  private _gestureEraserRadius: number | null = null;
  private _slideGestureActive: boolean = false;
  private _slideGestureStartX: number = 0;

  private _timeSource: TimeSource;

  constructor(options: ControllerOptions | null = null) {
    this.Document = new InkDocument();
    this.Palm = new PalmRejector();
    let capacity = 200;
    if (options !== null) {
      if (options.Document !== null) {
        this.Document = options.Document;
      }
      if (options.Palm !== null) {
        this.Palm = options.Palm;
      }
      if (options.RequestRender !== null) {
        this.Invalidated = options.RequestRender;
      }
      capacity = options.HistoryCapacity;
    }
    this.History = new UndoStack(capacity);
    this.CurrentAttributes = createCurrentAttributes();
    const source: TimeSource | null = options === null ? null : options.TimeSource;
    if (source !== null) {
      this._timeSource = source;
    } else {
      this._timeSource = (): number => Date.now();
    }
  }

  // ---- 工具 / 模式 -------------------------------------------------------

  get Tool(): InkTool {
    return this._tool;
  }

  set Tool(value: InkTool) {
    // C#：切工具（含同值设置）先结束画布内回放。
    this.EndPlayback();
    if (this._tool === value) {
      return;
    }
    this.CancelHeldRecognition(false);
    this.CancelCalibratedPalm();
    this.ResetBoardViewportPinch();
    this.FlushTouchLift();
    const previous = this._tool;
    this._tool = value;
    this.SmartScriptMorphs.clear();
    this.clearSmartScriptRecent();
    if (previous === InkTool.Laser) this.ClearLaser();
    // 笔/荧光笔独立宽度：配置过 ConfigurePenWidths 后，切工具换 BaseWidth（C# Tool setter）。
    if (this.configuredPenWidth !== null) {
      this.CurrentAttributes.BaseWidth = value === InkTool.Highlighter
        ? this.configuredHighlighterWidth
        : this.configuredPenWidth;
    }
    this._panPointerId = null;
    this.CancelLassoErase();
    if (this._erasing) {
      this.endErase();
    }
    if (previous === InkTool.Select) {
      this.ClearSelection();
      this.CloneMode = false;
    }
    // 离开图形模式放弃未完成的两步体并清除粘滞（upstream:104-112）。
    if (previous === InkTool.Shape) {
      this.resetShapeState();
      this.StickyShape = false;
    }
    this.notifyToolChanged();
  }

  // 配置笔/荧光笔独立宽度（null=未配置不换宽）；当前工具立即生效。
  private configuredPenWidth: number | null = null;
  private configuredHighlighterWidth: number = 2.5;
  InkWash: InkWashOptions = washOptions(null);
  private configuredInkWashWidth: number | null = null;

  get InkWashWidth(): number {
    return this.configuredInkWashWidth ?? this.CurrentAttributes.BaseWidth;
  }

  set InkWashWidth(value: number) {
    if (Number.isFinite(value)) this.configuredInkWashWidth = Math.min(120, Math.max(0.5, value));
  }

  ConfigurePenWidths(pen: number, highlighter: number): void {
    this.configuredPenWidth = pen;
    this.configuredHighlighterWidth = highlighter;
    this.CurrentAttributes.BaseWidth = this.Tool === InkTool.Highlighter ? highlighter : pen;
  }

  get ShapeKind(): ShapeKind {
    return this._shapeKind;
  }

  set ShapeKind(value: ShapeKind) {
    // 每次菜单选择都重置两步状态并清除粘滞（MW_ShapeDrawing.cs:124-467）。
    this.resetShapeState();
    this._shapeKind = value;
    this.StickyShape = false;
  }

  SelectShape(kind: ShapeKind, sticky: boolean = false): void {
    const replacingPreview = this.HasPendingShape || this._shapePreview.length > 0;
    this.ShapeKind = kind;
    this.StickyShape = sticky;
    this.Tool = InkTool.Shape;
    if (replacingPreview) this.invalidate();
  }

  get HasPendingShape(): boolean {
    return this._shapeStep > 0;
  }

  // Explicit Back cancels a preview. A tool change retains the first face like the Windows controller.
  CancelShapePreview(): void {
    this.resetShapeState(false);
    this.invalidate();
  }

  get CloneMode(): boolean {
    return this._cloneMode;
  }

  set CloneMode(value: boolean) {
    if (this._cloneMode === value) {
      return;
    }
    this._cloneMode = value;
    this.notifySelectionChanged();
    this.invalidate();
  }

  get EraserMode(): InkEraserMode {
    return this._eraserMode;
  }

  set EraserMode(value: InkEraserMode) {
    if (this._eraserMode === value) {
      return;
    }
    this.CancelLassoErase();
    if (this._erasing) {
      this.endErase();
    }
    this._eraserMode = value;
    if (this._tool === InkTool.Eraser) {
      this.notifyToolChanged();
    }
  }

  get LiveStrokes(): InkStroke[] {
    const result: InkStroke[] = [];
    for (let i = 0; i < this._liveIds.length; i++) {
      const stroke = this._live.get(this._liveIds[i]);
      if (stroke !== undefined) {
        result.push(stroke);
      }
    }
    return result;
  }

  get ShapePreview(): InkStroke[] {
    // 对齐 LiveStrokes 的克隆封装，避免外部持有内部数组引用被意外改写。
    const held = this.currentHeldInk();
    if (held !== null && held.preview.length > 0) return held.preview.slice();
    return this._shapePreview.slice();
  }

  /** 框选橡皮筋（视图 DIP 矩形 [left, top, right, bottom]）；空矩形返回 null。
   *  仅供渲染层读取，命中与选择口径仍由 updateMarquee/hitTestRect 负责，本 getter 不参与判断。 */
  get MarqueeBounds(): number[] | null {
    if (this.UseLassoSelection || this._marqueeBounds.isEmpty()) {
      return null;
    }
    const left = this._marqueeBounds.Left;
    const top = this._marqueeBounds.Top;
    const right = this._marqueeBounds.Right;
    const bottom = this._marqueeBounds.Bottom;
    // NaN 矩形会因 Rect.isEmpty 的 NaN<=0=false 漏判，导致渲染层每帧全屏重绘；四分量有限性校验兜底。
    if (!Number.isFinite(left) || !Number.isFinite(top) ||
        !Number.isFinite(right) || !Number.isFinite(bottom)) {
      return null;
    }
    return [left, top, right, bottom];
  }

  get MarqueePath(): number[] | null {
    if (!this._isMarqueeSelecting || !this.UseLassoSelection || this._marqueePoints.length < 2) return null;
    const path: number[] = [];
    for (const point of this._marqueePoints) path.push(point.X, point.Y);
    return path;
  }

  get RegionSelectionActive(): boolean {
    return this._isMarqueeSelecting && Math.max(this._marqueeBounds.width(), this._marqueeBounds.height()) >= 4;
  }

  /** 切换目标文档（画板页/课件页/批注）：清空历史与活动状态，避免跨文档撤销污染。 */
  BindDocument(doc: InkDocument, sharedHistory: UndoStack | null = null): void {
    this.CancelAdvancedSelection(false);
    this.ClearLaser();
    this.ResetBoardViewportPinch();
    this.ResetCalibratedPalm();
    this.FlushTouchLift();
    if (this._erasing) this.endErase();
    this.EndPlayback();
    this.FinishDotAnimations();
    this.SmartScriptMorphs.clear();
    this.Document = doc;
    this.ActiveInkLayer = 0;
    this.clearSmartScriptRecent();
    this._drawingOrderDirty = true;
    if (sharedHistory !== null) {
      if (this.documentHistory === null) this.documentHistory = this.History;
      this.History = sharedHistory;
    } else {
      if (this.documentHistory !== null) this.History = this.documentHistory;
      this.documentHistory = null;
      this.History.clear();
    }
    this.ClearSelection();
    this.CancelHeldRecognition(false);
    this._live.clear();
    this._liveIds = [];
    this._lineEndpoints.clear();
    this._strokeStartTimes.clear();
    this._recentForRecognition = [];
    this.resetShapeState(false);
    this._dragSnapshot = null;
    this._dragTargets = null;
    this._erasedThisGesture = [];
    this._touches.clear();
    this._touchOrder = [];
    this.Palm.reset();
  }

  /** 供渲染层读取当前正在书写的笔画（单指/首指）。 */
  get ActiveStroke(): InkStroke | null {
    let result: InkStroke | null = null;
    this._live.forEach((stroke: InkStroke) => {
      if (result === null) {
        result = stroke;
      }
    });
    return result;
  }

  liveStrokeFor(pointerId: number): InkStroke | null {
    return this._live.get(pointerId) ?? null;
  }

  get HasSelection(): boolean {
    return this.Selection.length > 0 || this.SelectedElements.length > 0;
  }

  private multiSelect = false;
  private advancedEnabled = false;
  private advancedSession: AdvancedSelectionSession | null = null;
  private advancedDocument: InkDocument | null = null;
  private advancedVersion = -1;

  get MultiSelect(): boolean { return this.multiSelect; }

  get SelectionTransformActive(): boolean {
    return this._dragMoved && (this._selectionGesture || this._activeHandle !== SelectionHandle.None);
  }

  get AdvancedSelectionEnabled(): boolean { return this.advancedEnabled; }

  set AdvancedSelectionEnabled(enabled: boolean) {
    this.advancedEnabled = enabled;
    if (!enabled) this.CancelAdvancedSelection();
  }

  private currentAdvancedSelection(): AdvancedSelectionSession | null {
    if (!this.advancedEnabled || !this.HasSelection || this.advancedDocument !== this.Document ||
      this.advancedVersion !== this.Document.Version || this._tool !== InkTool.Select) return null;
    return this.advancedSession;
  }

  get AdvancedSelection(): AdvancedSelectionState | null { return this.currentAdvancedSelection()?.State ?? null; }
  get AdvancedSelectionBounds(): Rect | null { return this.currentAdvancedSelection()?.SourceBounds ?? null; }
  get CanApplyAdvancedSelection(): boolean { return this.currentAdvancedSelection()?.CanApply ?? false; }
  get AdvancedRotationHandle(): Point2 | null { return this.currentAdvancedSelection()?.rotationHandle(this.ViewTransform) ?? null; }

  BeginAdvancedSelection(mode: AdvancedSelectionMode): boolean {
    if (!this.advancedEnabled || this._tool !== InkTool.Select || !this.HasSelection || this.Playback !== null ||
      this._isMarqueeSelecting || this._selectionGesture || this._activeHandle !== SelectionHandle.None || this._touches.size !== 0 ||
      mode !== AdvancedSelectionMode.Rotate && mode !== AdvancedSelectionMode.PointReflection && mode !== AdvancedSelectionMode.AxisReflection) return false;
    if (this.currentAdvancedSelection()?.IsDragging) return false;
    const bounds = this.SelectionBounds;
    if (bounds.isEmpty()) return false;
    this.SetMultiSelect(false);
    this.SmartScriptMorphs.clear();
    this.advancedDocument = this.Document;
    this.advancedVersion = this.Document.Version;
    this.advancedSession = new AdvancedSelectionSession(mode, bounds);
    this.invalidate();
    return true;
  }

  SetAdvancedRotationCenterToSelection(): boolean {
    if (!this.currentAdvancedSelection()?.useSelectionCenter()) return false;
    this.invalidate();
    return true;
  }

  SetAdvancedRotationAngle(angle: number): boolean {
    if (!this.currentAdvancedSelection()?.setAngle(angle)) return false;
    this.invalidate();
    return true;
  }

  CommitAdvancedSelection(): boolean {
    const session = this.currentAdvancedSelection();
    if (session === null || !session.CanApply) return false;
    const state = session.State;
    this.CancelAdvancedSelection(false);
    this.TransformSelectionUndoable(state.Matrix, state.Mode === AdvancedSelectionMode.Rotate ? 'rotate selection about point' :
      state.Mode === AdvancedSelectionMode.PointReflection ? 'reflect selection about point' : 'reflect selection across axis', false);
    return true;
  }

  CancelAdvancedSelection(redraw: boolean = true): boolean {
    if (this.advancedSession === null) return false;
    this.advancedSession = null;
    this.advancedDocument = null;
    this.advancedVersion = -1;
    if (redraw) this.invalidate();
    return true;
  }

  SetMultiSelect(enabled: boolean): boolean {
    if (this._tool !== InkTool.Select || this.multiSelect === enabled) return false;
    this.finishSelectionInput();
    this.multiSelect = enabled;
    this.notifySelectionChanged();
    this.invalidate();
    return true;
  }

  /** 世界坐标选区 AABB；空选区返回 Rect.empty()。预览笔画按预览矩阵变换后再并集；元素按其定向框角点并集。 */
  get SelectionBounds(): Rect {
    return this.selectionBounds(false);
  }

  get DisplaySelectionBounds(): Rect {
    return this.selectionBounds(this.HasAnimatedSelection);
  }

  get HasAnimatedSelection(): boolean {
    return this.SmartScriptMorphs.active && this.Selection.some((stroke: InkStroke): boolean =>
      this.SmartScriptMorphs.get(stroke) !== undefined);
  }

  private selectionBounds(display: boolean): Rect {
    let result = Rect.empty();
    for (let i = 0; i < this.Selection.length; i++) {
      const stroke = this.Selection[i];
      const displayed = display ? this.SmartScriptMorphs.get(stroke) ?? stroke : stroke;
      const bounds = this.IsPreviewStroke(stroke)
        ? transformBounds(displayed.bounds(), this._selectionPreview)
        : displayed.bounds();
      result = result.union(bounds);
    }
    for (let i = 0; i < this.SelectedElements.length; i++) {
      const element = this.SelectedElements[i];
      if (element.isPresent()) {
        result = result.union(this.frameWorldBounds(element.getFrame()));
      }
    }
    return result;
  }

  // ---- G2 元素框几何助手 -----------------------------------------------------

  private selectableElements(): ISelectionElement[] {
    if (this.GetSelectableElements === null) {
      return [];
    }
    return this.GetSelectableElements();
  }

  private editableLayerElements(): ISelectionElement[] {
    return this.ActiveInkLayer === 0 ? this.selectableElements() : [];
  }

  private frameWorldBounds(frame: SelectionFrameState): Rect {
    const b = frame.Bounds;
    const corners: Point2[] = [
      new Point2(b.Left, b.Top), new Point2(b.Right, b.Top),
      new Point2(b.Right, b.Bottom), new Point2(b.Left, b.Bottom)
    ];
    let left = Number.MAX_VALUE;
    let top = Number.MAX_VALUE;
    let right = -Number.MAX_VALUE;
    let bottom = -Number.MAX_VALUE;
    for (let i = 0; i < corners.length; i++) {
      const p = transformPointByMatrix(frame.Transform, corners[i].X, corners[i].Y);
      left = Math.min(left, p.X);
      top = Math.min(top, p.Y);
      right = Math.max(right, p.X);
      bottom = Math.max(bottom, p.Y);
    }
    return new Rect(left, top, right, bottom);
  }

  private frameContainsPoint(frame: SelectionFrameState, worldX: number, worldY: number): boolean {
    if (frame.Bounds.isEmpty()) {
      return false;
    }
    const local = transformPointByMatrix(invertMatrix(frame.Transform), worldX, worldY);
    return frame.Bounds.contains(local.X, local.Y);
  }

  /** C# DeferSelectionPoints：Move/Rotate 拖拽与选区双指手势把写点推迟到拖拽结束。 */
  private get DeferSelectionPoints(): boolean {
    return this._selectionGesture ||
      this._activeHandle === SelectionHandle.Move ||
      this._activeHandle === SelectionHandle.Rotate;
  }

  /** 延迟拖拽期间需按预览矩阵绘制的笔画；不在延迟拖拽中时为 null。 */
  get PreviewStrokes(): InkStroke[] | null {
    return this._dragMoved && this.DeferSelectionPoints ? this._dragTargets : null;
  }

  get SelectionPreviewTransform(): Matrix3x2 {
    return this._selectionPreview;
  }

  IsPreviewStroke(stroke: InkStroke): boolean {
    return this._dragMoved && this.DeferSelectionPoints && this._previewSet.has(stroke);
  }

  ConfigureGestures(zoom: boolean, translate: boolean, rotate: boolean): void {
    this.ResetBoardViewportPinch();
    this._manipulator.AllowZoom = zoom;
    this._manipulator.AllowTranslate = translate;
    this._manipulator.AllowRotation = rotate;
    this._selectionManipulator.AllowZoom = zoom;
    this._selectionManipulator.AllowTranslate = translate;
  }

  ResetBoardViewportPinch(): void {
    this.boardPinch = null;
    this.boardPinchView = null;
  }

  ApplyBoardViewportPinch(a: PointerSample, b: PointerSample): void {
    if (!Number.isFinite(a.X) || !Number.isFinite(a.Y) || !Number.isFinite(b.X) || !Number.isFinite(b.Y) ||
      this.GetBoardViewportBounds === null || this.ActiveStroke !== null || this._erasing || this._lassoErasing ||
      this.Playback !== null) return;
    const current = this.ViewTransform;
    if (this.boardPinch === null || a.Id !== this.boardPinchA || b.Id !== this.boardPinchB ||
      this.boardPinchView !== current) {
      const option = this.TransformCenterOption;
      const bounds = option === TransformCenterOption.SelectedElementsCenterPoint ? this.GetBoardViewportBounds() : Rect.empty();
      const content = bounds.isEmpty() ? this.ViewCenter : transformPointByMatrix(current, bounds.centerX(), bounds.centerY());
      const resolved = resolvePivot(option, this.ViewCenter.X, this.ViewCenter.Y, (a.X + b.X) / 2, (a.Y + b.Y) / 2,
        content.X, content.Y, true);
      const center = Number.isFinite(resolved.X) && Number.isFinite(resolved.Y) ? resolved : this.ViewCenter;
      this.boardPinch = new BoardViewportPinch(current, center.X, center.Y, a.X, a.Y, b.X, b.Y,
        { allowZoom: this._manipulator.AllowZoom, allowTranslate: this._manipulator.AllowTranslate,
          allowRotation: this._manipulator.AllowRotation, minScale: this._manipulator.MinScale,
          maxScale: this._manipulator.MaxScale, zoomDamping: this.ZoomDamping, zoomDeadZone: this.ZoomDeadZone });
      this.boardPinchA = a.Id;
      this.boardPinchB = b.Id;
      this.boardPinchView = current;
      return;
    }
    const next = this.boardPinch.transform(a.X, a.Y, b.X, b.Y);
    if (matrixEquals(current, next)) return;
    this.boardPinchView = next;
    this.ViewTransform = next;
    this.invalidate();
  }

  adjustViewport(x: number, y: number, dx: number, dy: number, requestedScale: number): void {
    if (this._liveIds.length > 0 || this._touches.size > 0 || this._erasing || this._lassoErasing ||
      this.Playback !== null || !Number.isFinite(x) || !Number.isFinite(y) || !Number.isFinite(dx) ||
      !Number.isFinite(dy) || !Number.isFinite(requestedScale) || requestedScale <= 0) return;
    const currentScale = this.viewScale();
    const scale = Math.max(0.125, Math.min(12, requestedScale * currentScale)) / currentScale;
    if (Math.abs(scale - 1) < 0.0001 && dx === 0 && dy === 0) return;
    const delta = new Matrix3x2(scale, 0, 0, scale, x * (1 - scale) + dx, y * (1 - scale) + dy);
    this.ViewTransform = multiplyMatrix(this.ViewTransform, delta);
    this.invalidate();
  }

  /** 测试版缩放阻尼：1 = 旧行为，0.85–0.9 有轻微回弹感。 */
  get ZoomDamping(): number {
    return this._manipulator.ZoomDamping;
  }

  set ZoomDamping(value: number) {
    this._manipulator.ZoomDamping = value;
    this._selectionManipulator.ZoomDamping = value;
  }

  /** 双指间距死区（DIP）。 */
  get ZoomDeadZone(): number {
    return this._manipulator.ZoomDeadZone;
  }

  set ZoomDeadZone(value: number) {
    this._manipulator.ZoomDeadZone = value;
    this._selectionManipulator.ZoomDeadZone = value;
  }

  // ---- 指针路由 ----------------------------------------------------------

  onPointerDown(p: PointerSample): void {
    this.CancelSmartScriptWork();
    // G9：画布内回放期间拒绝新输入（C# 语义）。
    if (this.Playback !== null) {
      return;
    }
    const advanced = this.currentAdvancedSelection();
    if (advanced !== null) {
      if (advanced.begin(p.Id, this.toWorld(p.X, p.Y), this.ViewTransform)) this.invalidate();
      return;
    }
    if (this.mobilePalmContact !== null && this.mobilePalmContact.Id !== p.Id) this.CancelCalibratedPalm();
    if (this.beginCalibratedPalm(p)) return;
    if (this.continueTouch(p)) return;
    const palmMode = this.effectivePalmMode();
    if (p.Kind === PointerKind.Touch && this.Palm.PenHasPriority && this.Palm.IsPenActive &&
      !(palmMode === PalmTouchMode.ParallelErase && this.Palm.isPalmContact(p.ContactWidth, p.ContactHeight))) return;
    const hasContact = !this.UseCalibratedPalmInput || measurePalmContact(p.ContactWidth, p.ContactHeight, false) > 0;
    this.Palm.onDown(p.Id, p.Kind, hasContact ? p.ContactWidth : 0, hasContact ? p.ContactHeight : 0);
    if (this._tool !== InkTool.Select &&
      (this._tool !== InkTool.Pen || this._touches.size > 0 || this.Palm.shouldErase(p.Id, p.Kind))) {
      this.SmartScriptMorphs.clear();
    }

    if (this._tool === InkTool.Laser) {
      if (this.laserPointer === null && !this.Palm.shouldErase(p.Id, p.Kind)) {
        this.laserPointer = p.Id;
        this.appendLaser(p, true);
      }
      return;
    }

    if (this._tool === InkTool.Pan) {
      if (this._panPointerId === null) {
        this._panPointerId = p.Id;
        this._panStartX = p.X;
        this._panStartY = p.Y;
        this._panView = cloneMatrix(this.ViewTransform);
      }
      return;
    }

    const world = this.toWorld(p.X, p.Y);

    if (this._tool === InkTool.Eraser && this._eraserMode === InkEraserMode.Lasso) {
      if (!this._lassoErasing) this.beginLassoErase(p);
      return;
    }

    if (this._tool === InkTool.Select) {
      if (p.Kind === PointerKind.Touch) {
        this.touchDown(p);
        if (this._touches.size > 1) this.SmartScriptMorphs.clear();
        if (this._selectionGesture) {
          return;
        }
        if (this._touches.size === 2 && !this.MultiTouchEnabled && this.HasSelection && !this._isMarqueeSelecting) {
          this.BeginSelectionGesture();
          this._selectionManipulator.AllowRotation = this.GesturesTargetSelection && !this._cloneMode;
          const pair = this.tryGetTouchPair();
          if (pair !== null) {
            const a = this.toWorld(pair[0].X, pair[0].Y);
            const b = this.toWorld(pair[1].X, pair[1].Y);
            this._selectionManipulator.begin(a.X, a.Y, b.X, b.Y);
          }
          return;
        }
      }
      if ((this._activeHandle !== SelectionHandle.None || this._isMarqueeSelecting) && p.Id !== this._selectionPointerId) {
        return;
      }
      this.beginSelectionInteraction(p, world);
      return;
    }

    if (p.Kind === PointerKind.Touch) {
      if (this._tool === InkTool.Pen || this._tool === InkTool.Highlighter) {
        const palm = palmMode !== PalmTouchMode.Off && this.Palm.shouldErase(p.Id, p.Kind);
        if (palm && palmMode === PalmTouchMode.Reject && (this.PalmMode !== null || this.Palm.Advanced === null)) return;
        if (palm && (palmMode === PalmTouchMode.ParallelErase ||
          palmMode === PalmTouchMode.ExclusiveErase && this.PalmMode !== null)) {
          if (!this._erasing) {
            this.parallelPalm = palmMode === PalmTouchMode.ParallelErase;
            this._gestureEraserRadius = Math.max(8, p.ContactWidth / 2, p.ContactHeight / 2) / this.viewScale();
            this.beginErase(p.Id, world, true);
          }
          return;
        }
      }
      this.touchDown(p);

      // 显式选择的橡皮保持模式/尺寸，不被当成隐含手掌擦或放映翻页。
      if (this._tool === InkTool.Eraser) {
        if (!this._erasing) {
          this.eraserSample = p;
          this.beginErase(p.Id, world, this._eraserMode === InkEraserMode.Area);
        }
        return;
      }

      // MultiTouchEnabled == true 表示多指书写（手势关闭）；仅 false 时第二指取消触摸墨迹。
      if (this._touches.size === 2 && !this.MultiTouchEnabled) {
        this.cancelTouchInk();
        const pair = this.tryGetTouchPair();
        if (pair !== null) {
          if (this.GetBoardViewportBounds !== null) this.ApplyBoardViewportPinch(pair[0], pair[1]);
          // C# 视图手势以屏幕坐标 Begin/Update（screenSpace 右乘），不做 ToWorld。
          this._manipulator.begin(pair[0].X, pair[0].Y, pair[1].X, pair[1].Y);
        }
        this.invalidate();
        return;
      }
      if (this.boardPinch !== null) return;

      if (palmMode === PalmTouchMode.ExclusiveErase && this.Palm.shouldErase(p.Id, p.Kind)) {
        this.beginErase(p.Id, world, true);
        return;
      }

      // 特殊屏分档（QuadIR / TouchMultiplier / nib-vs-finger bounds）。
      if (this.Palm.Advanced !== null && palmMode !== PalmTouchMode.Off) {
        const decision = this.Palm.classifyContact(p.Id, p.Kind, p.ContactWidth, p.ContactHeight);
        const intent = decision.intent;
        if (intent === TouchIntent.Ignore) {
          return;
        }
        if (intent === TouchIntent.GestureOnly) {
          this._slideGestureStartX = p.X;
          this._slideGestureActive = true;
          return;
        }
        if (intent === TouchIntent.EraseByPoint) {
          if (palmMode === PalmTouchMode.ExclusiveErase || palmMode === PalmTouchMode.ParallelErase) {
            if (this._erasing) return;
            this.parallelPalm = palmMode === PalmTouchMode.ParallelErase;
            this.removeTouchId(p.Id);
            this._gestureEraserRadius = decision.eraserDiameter / 2;
            this.beginErase(p.Id, world, true);
          }
          return;
        }
        if (intent === TouchIntent.EraseByStroke) {
          if (palmMode === PalmTouchMode.ExclusiveErase || palmMode === PalmTouchMode.ParallelErase) {
            if (this._erasing) return;
            this.parallelPalm = palmMode === PalmTouchMode.ParallelErase;
            this.removeTouchId(p.Id);
            this._gestureEraserRadius = 2.5;
            this.beginErase(p.Id, world, false);
          }
          return;
        }
      }

      if (palmMode !== PalmTouchMode.Off && !this.Palm.shouldDraw(p.Id, p.Kind) &&
        (this._tool === InkTool.Pen || this._tool === InkTool.Highlighter)) {
        return;
      }
    }

    if (this._tool === InkTool.Eraser) {
      if (!this._erasing) {
        this.eraserSample = p;
        this.beginErase(p.Id, world, this._eraserMode === InkEraserMode.Area);
      }
      return;
    }
    if (this._tool === InkTool.Shape) {
      // Hyperbola 第二步把 iniP 锁在中心（upstream MW_ShapeDrawing.cs:1646-1653）。
      const hyperbolaStep = this._shapeStep === 1 && isHyperbola(this._shapeKind);
      if (hyperbolaStep) {
        this._shapeDragStart.set(p.Id, new Point2(this._stepAnchor.X, this._stepAnchor.Y));
      } else {
        this._shapeDragStart.set(p.Id, new Point2(world.X, world.Y));
      }
      return;
    }
    this.startStroke(p, world);
  }

  onPointerMove(p: PointerSample): void {
    if (this.pendingTouchLift?.Id === p.Id) return;
    const advanced = this.currentAdvancedSelection();
    if (advanced !== null) {
      if (advanced.move(p.Id, this.toWorld(p.X, p.Y), this.ViewTransform, p.Shift)) this.invalidate();
      return;
    }
    if (this.moveCalibratedPalm(p)) return;
    if (this._tool === InkTool.Laser) {
      this.appendLaser(p, false);
      return;
    }
    if (this._tool === InkTool.Pan) {
      if (this._panPointerId === p.Id) {
        this.ViewTransform = multiplyMatrix(
          cloneMatrix(this._panView),
          createTranslationMatrix(p.X - this._panStartX, p.Y - this._panStartY)
        );
        this.invalidate();
      }
      return;
    }
    if (this._tool === InkTool.Eraser && this._eraserMode === InkEraserMode.Lasso) {
      if (this._lassoErasing && p.Id === this._lassoPointerId) {
        this.appendLassoPoint(p.X, p.Y);
      }
      return;
    }

    const world = this.toWorld(p.X, p.Y);
    if (this.promotePalm(p, world)) return;

    if (this._selectionGesture) {
      if (!this._touches.has(p.Id)) {
        return;
      }
      this.touchDown(p);
      const pair = this.tryGetTouchPair();
      if (pair !== null) {
        const a = this.toWorld(pair[0].X, pair[0].Y);
        const b = this.toWorld(pair[1].X, pair[1].Y);
        const x = (a.X + b.X) * 0.5, y = (a.Y + b.Y) * 0.5;
        const pivot = this.GetBoardViewportBounds !== null ? new Point2(x, y) : this.resolvePivot(x, y);
        const result: TwoFingerUpdate = this._selectionManipulator.update(
          a.X, a.Y, b.X, b.Y, identityMatrix(), pivot.X, pivot.Y
        );
        if (result.changed) {
          this.ApplySelectionGesture(result.transform);
        }
      }
      return;
    }

    if (this._isMarqueeSelecting) {
      if (p.Id === this._selectionPointerId) {
        this.updateMarquee(p.X, p.Y);
      }
      return;
    }

    if (p.Kind === PointerKind.Touch && this._touches.has(p.Id)) {
      this.touchDown(p);
      if (this._touches.size >= 2 && !this.MultiTouchEnabled && this._tool !== InkTool.Eraser) {
        const pair = this.tryGetTouchPair();
        if (pair === null) {
          return;
        }
        const a = this.toWorld(pair[0].X, pair[0].Y);
        const b = this.toWorld(pair[1].X, pair[1].Y);
        if (this.GesturesTargetSelection && this.Selection.length > 0) {
          // 手势作用于选区：世界坐标，每次 move 传入单位阵，返回单帧 delta。
          const pivot = this.resolvePivot((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
          const result = this._manipulator.update(a.X, a.Y, b.X, b.Y, identityMatrix(), pivot.X, pivot.Y);
          if (result.changed) {
            this.transformSelectionByGesture(result.transform);
            this.invalidate();
          }
          return;
        }
        if (this.GetBoardViewportBounds !== null) {
          this.ApplyBoardViewportPinch(pair[0], pair[1]);
          return;
        }
        // 视图手势：屏幕坐标 + screenSpace 右乘（transform * delta）；
        // pivot 用屏幕空间手势中心与选区中心（C# OnPointerMove 视图分支）。
        const screenAX = pair[0].X;
        const screenAY = pair[0].Y;
        const screenBX = pair[1].X;
        const screenBY = pair[1].Y;
        const bounds = this.SelectionBounds;
        const selectionCenterView = transformPointByMatrix(
          this.ViewTransform, bounds.centerX(), bounds.centerY()
        );
        const viewPivot = resolvePivot(
          this.TransformCenterOption,
          this.ViewCenter.X, this.ViewCenter.Y,
          (screenAX + screenBX) * 0.5, (screenAY + screenBY) * 0.5,
          selectionCenterView.X, selectionCenterView.Y,
          true
        );
        const result = this._manipulator.update(
          screenAX, screenAY, screenBX, screenBY,
          cloneMatrix(this.ViewTransform), viewPivot.X, viewPivot.Y, true
        );
        if (result.changed) {
          this.ViewTransform = result.transform;
          this.invalidate();
        }
        return;
      }
    }

    if (this._activeHandle !== SelectionHandle.None) {
      if (p.Id === this._selectionPointerId) {
        this.updateSelectionDrag(p.X, p.Y, p.Shift);
      }
      return;
    }

    if (this._erasing && (p.Id === this._eraserPointerId || !this.parallelPalm)) {
      if (p.Id !== this._eraserPointerId) return;
      this.updateEraserSpeed(p);
      this.eraseAlong(this._lastEraserPoint, world);
      this._lastEraserPoint = world;
      return;
    }

    if (this._tool === InkTool.Shape && this._shapeDragStart.has(p.Id)) {
      const start = this._shapeDragStart.get(p.Id);
      if (start !== undefined) {
        this._shapePreview = this.generateShapePreview(start, world);
        this.invalidate();
      }
      return;
    }

    const stroke = this._live.get(p.Id);
    if (stroke !== undefined) {
      const shape = this.currentHeldInk();
      if (shape !== null && shape.pointer === p.Id && shape.result !== null) {
        this.moveHeldInk(shape, world);
        return;
      }
      // 端点 = 指针最后一次"在移动"的位置及其时刻（3px 内的静止抖动不刷新）。
      const endpoint = this._lineEndpoints.get(p.Id);
      if (endpoint === undefined
        || (p.X - endpoint.X) * (p.X - endpoint.X) + (p.Y - endpoint.Y) * (p.Y - endpoint.Y)
          > LINE_HOLD_RADIUS * LINE_HOLD_RADIUS) {
        this._lineEndpoints.set(p.Id, { X: p.X, Y: p.Y, Since: p.TimeMs });
        this.armHeldInk(p.Id, stroke);
      }
      // 宽度在点到达时结算，绝不在抬笔后重算；模拟压感笔锋用相对时间。
      const startTime = this._strokeStartTimes.get(p.Id);
      const time = startTime !== undefined ? p.TimeMs - startTime : this.pointerTime(p);
      stroke.addPoint(world.X, world.Y, p.Pressure, time, p.TiltX, p.TiltY, p.HasPressure);
      this.markGeometry(stroke);
      this.invalidate();
    }
  }

  /** 抬笔；canceled=true 时输入被取消（不做落点收拢，但已写墨迹仍提交，与 C# 一致）。 */
  onPointerUp(p: PointerSample, canceled: boolean = false): void {
    const advanced = this.currentAdvancedSelection();
    if (advanced !== null) {
      if (advanced.finish(p.Id, this.toWorld(p.X, p.Y), this.ViewTransform, p.Shift, canceled)) this.invalidate();
      return;
    }
    if (!canceled && this.deferTouchLift(p)) return;
    this.finishPointer(p, canceled);
  }

  private finishPointer(p: PointerSample, canceled: boolean): void {
    if (this.mobilePalmContacts.delete(p.Id)) {
      if (this.mobilePalmContact?.Id === p.Id) this.CancelCalibratedPalm();
      return;
    }
    if (this._tool === InkTool.Laser) {
      if (!canceled) this.appendLaser(p, false);
      if (this.laserPointer === p.Id) this.laserPointer = null;
      this.Palm.onUp(p.Id);
      return;
    }
    if (this._tool === InkTool.Pan) {
      this.onPointerMove(p);
      if (this._panPointerId === p.Id) {
        this._panPointerId = null;
      }
      this.invalidate();
      this.Palm.onUp(p.Id);
      return;
    }
    if (this._tool === InkTool.Eraser && this._eraserMode === InkEraserMode.Lasso) {
      if (this._lassoErasing && p.Id === this._lassoPointerId) {
        if (canceled) this.CancelLassoErase();
        else {
          this.appendLassoPoint(p.X, p.Y, true);
          this.commitLassoErase();
        }
      }
      this.Palm.onUp(p.Id);
      return;
    }
    if (this._selectionGesture) {
      if (canceled) {
        this.Palm.onUp(p.Id);
        this.CancelSelectionInteraction();
        return;
      }
      this.onPointerMove(p);
      this.Palm.onUp(p.Id);
      this.removeTouchId(p.Id);
      if (this._touches.size < 2) {
        this.EndSelectionGesture();
      }
      return;
    }

    // C#：视图手势结束的那次抬指先补一个最终 move 样本，再统一失效一次。
    const viewGestureEnded = this.IsViewManipulating;
    if (viewGestureEnded && (!canceled || this.GetBoardViewportBounds === null)) {
      this.onPointerMove(p);
    }
    this.Palm.onUp(p.Id);
    this.removeTouchId(p.Id);
    if (this._touches.size < 2) {
      this._manipulator.reset();
      this.ResetBoardViewportPinch();
    } else if (this.boardPinch !== null && (p.Id === this.boardPinchA || p.Id === this.boardPinchB)) {
      const pair = this.tryGetTouchPair();
      if (pair !== null) this.ApplyBoardViewportPinch(pair[0], pair[1]);
    }
    if (viewGestureEnded) {
      this.invalidate();
    }

    const world = this.toWorld(p.X, p.Y);

    if (this._isMarqueeSelecting) {
      if (p.Id !== this._selectionPointerId) {
        return;
      }
      if (!canceled) {
        this.updateMarquee(p.X, p.Y, true);
        this.commitRegionSelection();
      }
      this.resetRegionSelection();
      this.invalidate();
      return;
    }

    // 放映中的手指横扫（原 GestureOnly 模式）；阈值 60 DIP。
    if (this._slideGestureActive) {
      this._slideGestureActive = false;
      const dx = p.X - this._slideGestureStartX;
      if (Math.abs(dx) > 60) {
        if (this.SlideFlipRequested !== null) {
          this.SlideFlipRequested(dx < 0);
        }
      }
      return;
    }

    if (this._activeHandle !== SelectionHandle.None) {
      if (p.Id !== this._selectionPointerId) {
        return;
      }
      if (!canceled) this.updateSelectionDrag(p.X, p.Y, p.Shift);
      const tapped = !canceled && !this._dragMoved ? this._possibleElementTap : null;
      this._possibleElementTap = null;
      this.EndSelectionDrag(false, canceled);
      if (tapped !== null) this.SelectionElementTapped?.(tapped);
      return;
    }

    if (this._erasing && p.Id === this._eraserPointerId) {
      // 抬笔可能带来新位置（即使没有 move 包）。
      if (!canceled) {
        this.updateEraserSpeed(p);
        this.eraseAlong(this._lastEraserPoint, world);
      }
      this.endErase();
      return;
    }

    if (this._tool === InkTool.Shape && this._shapeDragStart.has(p.Id)) {
      const start = this._shapeDragStart.get(p.Id);
      this._shapeDragStart.delete(p.Id);
      if (canceled) {
        this._shapePreview = this._stepPending.slice();
        this.invalidate();
      } else if (start !== undefined) {
        this.commitShapeDrag(start, world);
      }
      return;
    }

    const stroke = this._live.get(p.Id);
    if (stroke !== undefined) {
      // Straightening uses the configured hold time within 3 vp of the endpoint.
      const endpoint = this._lineEndpoints.get(p.Id);
      const held = endpoint !== undefined
        && (p.X - endpoint.X) * (p.X - endpoint.X) + (p.Y - endpoint.Y) * (p.Y - endpoint.Y)
          <= LINE_HOLD_RADIUS * LINE_HOLD_RADIUS
        && p.TimeMs - endpoint.Since >= this.RecognitionHoldMs;
      const shape = canceled ? null : this.currentHeldInk();
      if (shape !== null && shape.pointer === p.Id && held && shape.result === null && !shape.rejected) this.fitHeldInk(shape, false);
      const fitted = shape !== null && shape.pointer === p.Id && shape.preview.length > 0 ? shape : null;
      if (fitted !== null) this.moveHeldInk(fitted, world, false);
      if (fitted === null && !canceled && p.Kind === PointerKind.Pen && stroke.Count > 0) {
        const last = stroke.Points[stroke.Count - 1];
        const lastInput = stroke.LastPathInput;
        if ((p.HasPressure || last.HasPressure) && Math.hypot(world.X - (lastInput?.X ?? last.X), world.Y - (lastInput?.Y ?? last.Y)) > 0.1 &&
          (!this.RepairLiftHook || !isUnconfirmedLiftHook(stroke, world, this.ViewTransform))) {
          const start = this._strokeStartTimes.get(p.Id);
          const time = start === undefined ? this.pointerTime(p) : p.TimeMs - start;
          stroke.addPoint(world.X, world.Y, p.HasPressure ? p.Pressure : last.Pressure,
            time, p.TiltX, p.TiltY, p.HasPressure || last.HasPressure);
        }
      }
      stroke.complete();
      this.removeLive(p.Id);
      let final = stroke;
      if (!canceled) {
        final = this.confirmTap(stroke, world, p.Kind);
      }
      if (final.Count >= 1) {
        const strokes: InkStroke[] = [final];
        this.commitStrokes(strokes, 'ink', fitted !== null || held && !canceled, !canceled && this._tool === InkTool.Pen, fitted);
        if (!canceled) this.PointerStrokeCommitted?.();
      }
      this.invalidate();
    }
  }

  /** 取消的输入不做落点收拢；已写墨迹仍按 C# 语义提交。 */
  onPointerCanceled(p: PointerSample): void {
    if (this.pendingTouchLift?.Id === p.Id) {
      this.FlushTouchLift();
      return;
    }
    this.onPointerUp(p, true);
  }

  private viewScale(): number {
    return Math.max(0.01, Math.sqrt(Math.abs(determinant(this.ViewTransform))));
  }

  ConfigureCalibratedPalm(threshold: number): void {
    const value = Number.isFinite(threshold) && threshold > 0 && threshold <= 200 ? threshold : 0;
    if (this.calibratedPalmThreshold === value) return;
    this.CancelCalibratedPalm();
    this.calibratedPalmThreshold = value;
  }

  CancelCalibratedPalm(): void {
    const active = this.mobilePalmContact;
    this.mobilePalmContact = null;
    this.mobilePalmLast = null;
    if (active !== null && this._erasing && this._eraserPointerId === active.Id) this.endErase();
  }

  ResetCalibratedPalm(): void {
    this.CancelCalibratedPalm();
    this.mobilePalmContacts.clear();
  }

  private effectivePalmMode(): number {
    const mode = this.PalmMode ?? (this.PalmErases ? PalmTouchMode.ExclusiveErase : PalmTouchMode.Reject);
    if (this.UseCalibratedPalmInput && mode !== PalmTouchMode.Off) return PalmTouchMode.Reject;
    return mode;
  }

  IsCalibratedPalmContact(p: PointerSample): boolean {
    return this.mobilePalmContacts.has(p.Id) ||
      this.UseCalibratedPalmInput && this.calibratedPalmThreshold > 0 && this.PalmMode !== PalmTouchMode.Off &&
      p.Kind === PointerKind.Touch && (this._tool === InkTool.Pen || this._tool === InkTool.Highlighter) &&
      this.ActiveStroke === null && !this.Palm.IsPenActive && this._touches.size === 0 && !this._erasing &&
      this.mobilePalmContacts.size === 0 && measurePalmContact(p.ContactWidth, p.ContactHeight, false) > this.calibratedPalmThreshold;
  }

  private beginCalibratedPalm(p: PointerSample): boolean {
    if (!this.IsCalibratedPalmContact(p)) return false;
    if (this.mobilePalmContacts.has(p.Id)) return true;
    this.mobilePalmContact = p;
    this.mobilePalmLast = p;
    this.mobilePalmContacts.add(p.Id);
    this.SmartScriptMorphs.clear();
    return true;
  }

  private moveCalibratedPalm(p: PointerSample): boolean {
    const first = this.mobilePalmContact;
    const last = this.mobilePalmLast;
    if (first === null || last === null || first.Id !== p.Id) return this.mobilePalmContacts.has(p.Id);
    const active = this._erasing && this._eraserPointerId === p.Id;
    const stable = p.Kind === PointerKind.Touch && p.TimeMs >= last.TimeMs &&
      measurePalmContact(p.ContactWidth, p.ContactHeight, false) > this.calibratedPalmThreshold &&
      Math.hypot(p.X - last.X, p.Y - last.Y) <= 96;
    if (!stable || this.Palm.IsPenActive) {
      this.CancelCalibratedPalm();
      return true;
    }
    this.mobilePalmLast = p;
    if (active) {
      const world = this.toWorld(p.X, p.Y);
      this.eraseAlong(this._lastEraserPoint, world);
      this._lastEraserPoint = world;
    } else if (p.TimeMs - first.TimeMs >= 90 && Math.hypot(p.X - first.X, p.Y - first.Y) >= 3) {
      this._gestureEraserRadius = Math.max(8, Math.min(60, Math.max(p.ContactWidth, p.ContactHeight) / 2)) / this.viewScale();
      this.beginErase(p.Id, this.toWorld(p.X, p.Y), true);
    }
    return true;
  }

  private promotePalm(p: PointerSample, world: Point2): boolean {
    const mode = this.UseCalibratedPalmInput ? this.effectivePalmMode() : this.PalmMode;
    if (mode === null || mode === PalmTouchMode.Off || p.Kind !== PointerKind.Touch ||
      this.UseCalibratedPalmInput && measurePalmContact(p.ContactWidth, p.ContactHeight, false) <= 0 ||
      !this.Palm.isPalmContact(p.ContactWidth, p.ContactHeight)) return false;
    const stroke = this._live.get(p.Id);
    if (stroke === undefined || stroke.Count === 0) return false;
    const start = this._strokeStartTimes.get(p.Id) ?? stroke.Points[0].TimeMs;
    const dt = p.TimeMs - start;
    const origin = transformPointByMatrix(this.ViewTransform, stroke.Points[0].X, stroke.Points[0].Y);
    if (dt < 0 || dt > 110 || Math.hypot(p.X - origin.X, p.Y - origin.Y) > 20) return false;
    this.Palm.onDown(p.Id, p.Kind, p.ContactWidth, p.ContactHeight);
    this.removeLive(p.Id);
    this.removeTouchId(p.Id);
    if (mode !== PalmTouchMode.Reject && !this._erasing) {
      this.parallelPalm = mode === PalmTouchMode.ParallelErase;
      this._gestureEraserRadius = Math.max(8, p.ContactWidth / 2, p.ContactHeight / 2) / this.viewScale();
      this.beginErase(p.Id, world, true);
    }
    this.invalidate();
    return true;
  }

  private recentTouchMotion(id: number): Point2 | null {
    const stroke = this._live.get(id);
    if (stroke === undefined || stroke.Count < 3) return null;
    const last = stroke.Points[stroke.Count - 1];
    const first = stroke.Points[stroke.Count - 3];
    const elapsed = last.TimeMs - first.TimeMs;
    const x = last.X - first.X;
    const y = last.Y - first.Y;
    const view = this.ViewTransform;
    const dx = x * view.M11 + y * view.M21;
    const dy = x * view.M12 + y * view.M22;
    if (elapsed <= 0 || elapsed > 80 || Math.hypot(dx, dy) < 4) return null;
    return new Point2(dx / elapsed, dy / elapsed);
  }

  private deferTouchLift(p: PointerSample): boolean {
    if (!this.ReconnectTouchEnabled || p.Kind !== PointerKind.Touch ||
      (this._tool !== InkTool.Pen && this._tool !== InkTool.Highlighter) ||
      this.pendingTouchLift !== null || this._erasing || this._touches.size !== 1 ||
      this.recentTouchMotion(p.Id) === null) return false;
    this.pendingTouchLift = p;
    this.removeTouchId(p.Id);
    this.Palm.onUp(p.Id);
    this.reconnectTimer = setTimeout(() => this.FlushTouchLift(), 100);
    return true;
  }

  private continueTouch(p: PointerSample): boolean {
    const previous = this.pendingTouchLift;
    if (previous === null) return false;
    const motion = this.recentTouchMotion(previous.Id);
    const gap = p.TimeMs - previous.TimeMs;
    const dx = p.X - previous.X;
    const dy = p.Y - previous.Y;
    const distance = Math.hypot(dx, dy);
    const speed = motion === null ? 0 : Math.hypot(motion.X, motion.Y);
    const expected = speed * Math.max(12, gap);
    if (p.Kind !== PointerKind.Touch || motion === null || gap < 0 || gap > 100 ||
      this.Palm.isPalmContact(p.ContactWidth, p.ContactHeight) ||
      (this.Palm.PenHasPriority && this.Palm.IsPenActive) ||
      !Number.isFinite(distance) || (distance > 4 && (distance > Math.min(44, Math.max(8, expected * 2.5)) ||
        distance < expected * 0.25 || motion.X * dx + motion.Y * dy < 0.82 * speed * distance))) {
      this.FlushTouchLift();
      return false;
    }
    const stroke = this._live.get(previous.Id);
    if (stroke === undefined) {
      this.FlushTouchLift();
      return false;
    }
    this.clearTouchLift();
    const start = this._strokeStartTimes.get(previous.Id);
    this.removeLive(previous.Id);
    this._live.set(p.Id, stroke);
    this._liveIds.push(p.Id);
    this.armHeldInk(p.Id, stroke);
    if (start !== undefined) this._strokeStartTimes.set(p.Id, start);
    this.touchDown(p);
    this.onPointerMove(p);
    return true;
  }

  FlushTouchLift(): void {
    const sample = this.pendingTouchLift;
    if (sample === null) return;
    this.clearTouchLift();
    this.finishPointer(sample, false);
  }

  FinishStrokesBeforeViewportChange(): void {
    this.ResetCalibratedPalm();
    this.FlushTouchLift();
    for (const id of this._liveIds.slice()) {
      const stroke = this._live.get(id);
      if (stroke === undefined) continue;
      this.removeLive(id);
      stroke.complete();
      if (stroke.Count > 0) this.commitStrokes([stroke], 'ink');
    }
  }

  private clearTouchLift(): void {
    this.pendingTouchLift = null;
    if (this.reconnectTimer >= 0) clearTimeout(this.reconnectTimer);
    this.reconnectTimer = -1;
  }

  private appendLaser(p: PointerSample, start: boolean): void {
    if (p.Id !== this.laserPointer) return;
    const world = this.toWorld(p.X, p.Y);
    if (!Number.isFinite(world.X) || !Number.isFinite(world.Y)) return;
    const time = Date.now();
    const last = this.laserTrail[this.laserTrail.length - 1];
    start = start || last === undefined || time - last.Time > 180;
    if (!start && Math.hypot(world.X - last.X, world.Y - last.Y) * this.viewScale() < 1.25) return;
    if (this.laserTrail.length === 128) this.laserTrail.shift();
    this.laserTrail.push({ X: world.X, Y: world.Y, Time: time, Start: start });
    if (this.laserTimer < 0) this.laserTimer = setInterval(() => this.advanceLaser(), 16);
    this.invalidate();
  }

  private advanceLaser(): void {
    const now = Date.now();
    while (this.laserTrail.length > 0 && now - this.laserTrail[0].Time >= 940) this.laserTrail.shift();
    if (this.laserTrail.length === 0) {
      clearInterval(this.laserTimer);
      this.laserTimer = -1;
    }
    this.invalidate();
  }

  ClearLaser(notify: boolean = true): void {
    if (this.laserTimer >= 0) clearInterval(this.laserTimer);
    this.laserTimer = -1;
    this.laserPointer = null;
    const hadTrail = this.laserTrail.length > 0;
    this.laserTrail = [];
    if (notify && hadTrail) this.invalidate();
  }

  // 基线演进 ConfirmTap：屏幕空间容差内的小幅漂移收拢为单点圆点
  // （触摸 4–6px、笔 1.5–3px；超容差原样返回）。动画状态（InkDotAnimation）未建。
  private confirmTap(stroke: InkStroke, end: Point2, kind: number): InkStroke {
    if (stroke.Count === 0) {
      return stroke;
    }
    const view = this.ViewTransform;
    const first = stroke.Points[0];
    const firstScreen = transformPointByMatrix(view, first.X, first.Y);
    const endScreen = transformPointByMatrix(view, end.X, end.Y);
    const determinant = view.M11 * view.M22 - view.M12 * view.M21;
    const scale = Math.sqrt(Math.abs(determinant));
    const screenWidth = stroke.Attributes.BaseWidth * scale;
    const tolerance = kind === PointerKind.Touch
      ? Math.min(Math.max(screenWidth * 0.35, 4), 6)
      : Math.min(Math.max(screenWidth * 0.25, 1.5), 3);
    let minX = Math.min(firstScreen.X, endScreen.X);
    let minY = Math.min(firstScreen.Y, endScreen.Y);
    let maxX = Math.max(firstScreen.X, endScreen.X);
    let maxY = Math.max(firstScreen.Y, endScreen.Y);
    if (maxX - minX > tolerance * 2 || maxY - minY > tolerance * 2) {
      return stroke;
    }
    for (let i = 0; i < stroke.Count; i++) {
      const screen = transformPointByMatrix(view, stroke.Points[i].X, stroke.Points[i].Y);
      minX = Math.min(minX, screen.X);
      minY = Math.min(minY, screen.Y);
      maxX = Math.max(maxX, screen.X);
      maxY = Math.max(maxY, screen.Y);
      if (maxX - minX > tolerance * 2 || maxY - minY > tolerance * 2) {
        return stroke;
      }
    }
    const centerX = (minX + maxX) / 2;
    const centerY = (minY + maxY) / 2;
    const endDx = centerX - endScreen.X;
    const endDy = centerY - endScreen.Y;
    if (endDx * endDx + endDy * endDy > tolerance * tolerance) {
      return stroke;
    }
    for (let i = 0; i < stroke.Count; i++) {
      const screen = transformPointByMatrix(view, stroke.Points[i].X, stroke.Points[i].Y);
      const dx = centerX - screen.X;
      const dy = centerY - screen.Y;
      if (dx * dx + dy * dy > tolerance * tolerance) {
        return stroke;
      }
    }
    // invertMatrix 退化时返回单位阵（与 toWorld 同约定）。
    const inverse = invertMatrix(view);
    const worldCenter = transformPointByMatrix(inverse, centerX, centerY);
    const dot = new InkStroke(stroke.Attributes.clone());
    let dotPoint = first;
    let dotWidth = stroke.Attributes.BaseWidth;
    if (stroke.UsesHardwarePressure) {
      for (const point of stroke.Points) if (point.Width > dotPoint.Width) dotPoint = point;
      dotWidth = dotPoint.Width;
    }
    dot.restorePoints([new InkPoint(worldCenter.X, worldCenter.Y, dotPoint.Pressure, dotWidth,
      first.TimeMs, dotPoint.TiltX, dotPoint.TiltY, stroke.UsesHardwarePressure || dotPoint.HasPressure)]);
    // G6：确有收拢（多点/位移/宽度差）时记录 120ms 成形动画（C# InkDotAnimation(dot, stroke)：
    // 源=最终圆点、临时=原始笔画，向最终持久宽度过渡）。
    const firstDx = first.X - worldCenter.X;
    const firstDy = first.Y - worldCenter.Y;
    const firstWidth = Math.max(0.5, first.Width);
    const targetWidth = Math.max(0.5, dotWidth);
    if (stroke.Count > 1 || firstDx * firstDx + firstDy * firstDy > 0.001
      || Math.abs(firstWidth - targetWidth) > 0.001) {
      this._dotAnimations.push(new InkDotAnimation(dot, stroke));
      this.DotAnimationVersion += 1;
    }
    return dot;
  }

  // ---- G9 画布内回放（C# Playback/BeginPlayback/SeekPlayback/EndPlayback） ----------------
  // display-only：源笔画与历史不动；期间拒绝新输入，切工具/换文档自动结束。

  Playback: InkPlayback | null = null;
  PlaybackChanged: VoidCallback | null = null;

  BeginPlayback(): boolean {
    this.EndPlayback();
    this.FinishDotAnimations();
    this.SmartScriptMorphs.clear();
    if (this._liveIds.length > 0 || this._lassoErasing || this._erasing) {
      return false;
    }
    const source: InkStroke[] = [];
    const strokes = this.Document.Strokes;
    for (let i = 0; i < strokes.length; i++) {
      if (this.Selection.length === 0 || this.Selection.indexOf(strokes[i]) >= 0) {
        source.push(strokes[i]);
      }
    }
    if (source.length === 0) {
      return false;
    }
    this.Playback = new InkPlayback(source);
    if (this.PlaybackChanged !== null) {
      this.PlaybackChanged();
    }
    this.invalidate();
    return true;
  }

  SeekPlayback(elapsedMs: number): void {
    if (this.Playback === null) {
      return;
    }
    this.Playback.seek(elapsedMs);
    this.invalidate();
  }

  EndPlayback(): void {
    if (this.Playback === null) {
      return;
    }
    this.Playback = null;
    if (this.PlaybackChanged !== null) {
      this.PlaybackChanged();
    }
    this.invalidate();
  }

  // ---- G6 落点动画状态（C# DotAnimations/AdvanceDotAnimations/FinishDotAnimations） -------

  private _dotAnimations: InkDotAnimation[] = [];
  DotAnimationVersion: number = 0;
  DotAnimationChanged: VoidCallback | null = null;

  get DotAnimations(): InkDotAnimation[] {
    return this._dotAnimations;
  }

  IsAnimatingDot(stroke: InkStroke): boolean {
    for (let i = 0; i < this._dotAnimations.length; i++) {
      if (this._dotAnimations[i].Source === stroke) {
        return true;
      }
    }
    return false;
  }

  AdvanceDotAnimations(milliseconds: number): void {
    if (this._dotAnimations.length === 0 || !Number.isFinite(milliseconds) || milliseconds <= 0) {
      return;
    }
    for (let index = this._dotAnimations.length - 1; index >= 0; index--) {
      const animation = this._dotAnimations[index];
      if (animation.advance(milliseconds)) {
        this._dotAnimations.splice(index, 1);
        this.DotAnimationVersion += 1;
      }
    }
    if (this.DotAnimationChanged !== null) {
      this.DotAnimationChanged();
    }
  }

  FinishDotAnimations(): void {
    if (this._dotAnimations.length === 0) {
      return;
    }
    this._dotAnimations = [];
    this.DotAnimationVersion += 1;
    if (this.DotAnimationChanged !== null) {
      this.DotAnimationChanged();
    }
  }

  // ---- 视图 --------------------------------------------------------------

  /** C# IsViewManipulating：平移中，或双指视图手势进行中（非选择/橡皮工具）。 */
  get IsViewManipulating(): boolean {
    return this._panPointerId !== null || this.boardPinch !== null ||
      (!this._selectionGesture && !this.MultiTouchEnabled && this._touches.size >= 2 &&
        this._tool !== InkTool.Select && this._tool !== InkTool.Eraser);
  }

  toWorld(x: number, y: number): Point2 {
    const inverse = invertMatrix(this.ViewTransform);
    return transformPointByMatrix(inverse, x, y);
  }

  private resolvePivot(gestureX: number, gestureY: number): Point2 {
    const bounds = this.SelectionBounds;
    return resolvePivot(
      this.TransformCenterOption,
      this.ViewCenter.X, this.ViewCenter.Y,
      gestureX, gestureY,
      bounds.centerX(), bounds.centerY(),
      true
    );
  }

  // ---- 笔迹提交 ----------------------------------------------------------

  private startStroke(p: PointerSample, world: Point2): void {
    const attributes = this.CurrentAttributes.clone();
    attributes.IsHighlighter = this._tool === InkTool.Highlighter;
    if (attributes.effectiveTaper() === TaperKind.InkWash) attributes.BaseWidth = this.InkWashWidth;
    const stroke = new InkStroke(attributes);
    if (attributes.effectiveTaper() === TaperKind.InkWash) {
      stroke.InkWash = washOptions(this.InkWash);
      stroke.InkWashSeed = 1 + Math.floor(Math.random() * 9999);
    }
    // 动态笔锋和重采样使用笔画相对时间，避免设备运行时间影响相邻样本的间隔。
    const taper = attributes.effectiveTaper();
    const relativeTime = attributes.PathMode !== StrokePathMode.Simple || p.HasPressure || taper === TaperKind.SmoothPen ||
      taper === TaperKind.SoftPen || taper === TaperKind.Natural || taper === TaperKind.Calligraphy || taper === TaperKind.InkWash;
    if (relativeTime) {
      this._strokeStartTimes.set(p.Id, p.TimeMs);
    }
    stroke.addPoint(
      world.X,
      world.Y,
      p.Pressure,
      relativeTime ? 0 : this.pointerTime(p),
      p.TiltX,
      p.TiltY,
      p.HasPressure
    );
    this._lineEndpoints.set(p.Id, { X: p.X, Y: p.Y, Since: p.TimeMs });
    if (!this._live.has(p.Id)) {
      this._liveIds.push(p.Id);
    }
    this._live.set(p.Id, stroke);
    this.markGeometry(stroke);
    this.invalidate();
  }

  /**
   * Complete + 移入文档 + 记录历史，然后只失效一次。
   * 注意：C# OnPointerUp 在 CommitStrokes 之后还会再发一次 Invalidated —— 保留该基线行为。
   */
  private commitStrokes(strokes: InkStroke[], name: string, lineEndpointHeld: boolean = false, smartScript: boolean = false,
    held: HeldBoardInk | null = null): void {
    const splitErase = this._erasing && this.parallelPalm && this._partialEraseGesture;
    if (splitErase) this.recordPartialErase();
    for (const stroke of strokes) stroke.complete();
    const freehand = smartScript && !lineEndpointHeld && !splitErase && strokes.length === 1;
    if (name === 'ink' && this.CommitAcrossPages?.(strokes, freehand)) {
      if (splitErase) this._eraseBeforeSnapshot = this.Document.Strokes.slice();
      this.MarkLayerOrderDirty();
      this.invalidate();
      return;
    }
    const reader = name === 'ink' ? this.ReaderInkContext?.() ?? null : null;
    if (name === 'ink' && this.SmartScriptMorphEvent !== null) {
      if (reader !== null) this.SmartScriptMorphEvent(SmartScriptMorphEvent.Reader);
      else if (lineEndpointHeld) this.SmartScriptMorphEvent(SmartScriptMorphEvent.Held);
      else if (!freehand) this.SmartScriptMorphEvent(SmartScriptMorphEvent.NotPen);
    }
    if (freehand && reader !== null && reader.enabled) {
      strokes = [refineReaderPen(strokes[0], this.Document.Strokes, reader)];
    }
    // D1：提交墨迹领取层号（自后向前递增）。
    let layer = this.NextLayerOrder();
    for (let i = 0; i < strokes.length; i++) {
      strokes[i].LayerOrder = layer;
      strokes[i].InkLayerIndex = this.ActiveInkLayer;
      layer += 1;
    }
    const refined = reader === null && freehand && this.tryCommitSmartScript(strokes[0], name);
    if (!refined) {
      this.Document.addRange(strokes);
      this.recordAction(new ControllerAction(
        name,
        (): void => { this.Document.addRange(strokes); },
        (): void => { this.Document.removeAll(strokes); }
      ));
      let recognized = false;
      if (this.RecognizeShapes && name === 'ink') {
        if (this.boardHoldRecognition && smartScript && !splitErase && reader === null) {
          recognized = this.commitBoardRecognition(strokes[0], held);
        } else if (!this.boardHoldRecognition) this.tryRecognize(strokes, lineEndpointHeld);
      }
      if (!recognized && reader === null && smartScript && !splitErase && !lineEndpointHeld && this.smartScriptMode !== SmartScriptMode.Off) {
        for (const stroke of strokes) this.trackSmartScript(stroke);
      }
    }
    if (splitErase) this._eraseBeforeSnapshot = this.Document.Strokes.slice();
    this.MarkLayerOrderDirty();
    this.invalidate();
  }

  private scriptOptions(mode: SmartScriptMode, style: SmartScriptStyle = this.smartScriptStyle): SmartScriptOptions {
    return smartScriptOptions(mode, this.SmartScriptCharacterSpacing, this.SmartScriptLineSpacing,
      this.SmartScriptStraightenStrokes, this.SmartScriptAlignLines, this.SmartScriptOptimizeCjk, style);
  }

  private scriptSettings(): string {
    return `${this.smartScriptMode}|${this.smartScriptStyle}|${this.smartScriptOptimizeCjk}|${this.SmartScriptCharacterSpacing}|` +
      `${this.SmartScriptLineSpacing}|${this.SmartScriptStraightenStrokes}|${this.SmartScriptAlignLines}`;
  }

  private selectedStyleSources(strokes: InkStroke[]): InkStroke[] {
    return strokes.map((stroke: InkStroke): InkStroke => {
      const saved = this.scriptStyleOrigins.get(stroke);
      if (saved === undefined || saved.document !== this.Document || saved.version !== stroke.GeometryVersion) return stroke;
      const original = saved.stroke;
      return original.InkLayerIndex === stroke.InkLayerIndex && original.LayerOrder === stroke.LayerOrder &&
        original.Attributes.Color.equals(stroke.Attributes.Color) ? original : stroke;
    });
  }

  private manualScriptMode(selection: boolean, style: SmartScriptStyle): SmartScriptMode {
    if (this.smartScriptMode !== SmartScriptMode.Off) return this.smartScriptMode;
    return selection && style !== SmartScriptStyle.Natural ? SmartScriptMode.Strong : SmartScriptMode.Balanced;
  }

  CancelSmartScriptWork(): void {
    if (this.scriptJob === null) return;
    this.scriptJob = null;
    this.SmartScriptWorkCanceled?.();
  }

  private isCurrentScriptJob(job: SmartScriptJob): boolean {
    return this.scriptJob === job && !this.inkEditInProgress() && this.Document === job.document &&
      this.Document.Version === job.documentVersion && this.ActiveInkLayer === job.layer && this.Tool === job.tool &&
      this.SelectionChangedCount === job.selectionRevision && this.scriptSettings() === job.settings &&
      (!job.selection || (this.Selection.length === job.current.length &&
        this.Selection.every((stroke: InkStroke, index: number): boolean => stroke === job.current[index]))) &&
      job.tracked.every((stroke: InkStroke, index: number): boolean => stroke.GeometryVersion === job.versions[index]);
  }

  // undefined uses the short synchronous path. null means there is no valid pending operation.
  PrepareSmartScriptJob(selection: boolean, characters?: number, lines?: number,
    style: SmartScriptStyle = this.smartScriptStyle): SmartScriptJob | SmartScriptApplyResult | null | undefined {
    const spacing = characters !== undefined || lines !== undefined;
    const pending = this.scriptJob;
    const carriesSpacing = spacing && pending !== null && pending.spacing && this.isCurrentScriptJob(pending);
    this.CancelSmartScriptWork();
    if (this.inkEditInProgress() || (selection && this.Selection.length === 0) || (spacing && !selection)) return null;
    const current = selection ? this.Selection.slice() : this.Document.Strokes.filter((stroke: InkStroke) =>
      stroke.InkLayerIndex === this.ActiveInkLayer);
    if (!shouldQueueSmartScript(current) && (!selection || !shouldQueueSmartScript(this.Document.Strokes))) return undefined;
    const state = spacing ? this.currentSpacingSelection() : null;
    const source = state?.original ?? (selection && !spacing ? this.selectedStyleSources(current) : current);
    const lastCharacters = state?.characters ?? 1;
    const lastLines = state?.lines ?? 1;
    const nextCharacters = characters !== undefined && Number.isFinite(characters) ? Math.min(1.8, Math.max(0.6, characters)) :
      carriesSpacing && pending !== null ? pending.characters : lastCharacters;
    const nextLines = lines !== undefined && Number.isFinite(lines) ? Math.min(2, Math.max(0.8, lines)) :
      carriesSpacing && pending !== null ? pending.lines : lastLines;
    if (spacing && ((nextCharacters === lastCharacters && nextLines === lastLines) || (nextCharacters === 1 && nextLines === 1))) {
      return undefined;
    }
    const mode = spacing ? SmartScriptMode.Off : this.manualScriptMode(selection, style);
    const fixed = selection ? collectNearbyScriptStrokes(source.filter(isHandwritingStroke), this.unselectedScriptStrokes()) : [];
    if (fixed === null) return SmartScriptApplyResult.Refused;
    if (!shouldQueueSmartScript(current.concat(fixed))) return undefined;
    const request = makeSmartScriptRequest(source, fixed, this.scriptOptions(mode, style),
      !spacing || nextCharacters === 1 ? undefined : nextCharacters, !spacing || nextLines === 1 ? undefined : nextLines, true);
    if (request === null) return SmartScriptApplyResult.Refused;
    const tracked = source === current ? current.concat(fixed) : current.concat(source, fixed);
    const job: SmartScriptJob = {
      request, document: this.Document, documentVersion: this.Document.Version, layer: this.ActiveInkLayer, tool: this.Tool,
      selectionRevision: this.SelectionChangedCount, settings: this.scriptSettings(), selection, spacing,
      characters: nextCharacters, lines: nextLines, source, current, tracked,
      versions: tracked.map((stroke: InkStroke): number => stroke.GeometryVersion)
    };
    this.scriptJob = job;
    return job;
  }

  FinishSmartScriptJob(job: SmartScriptJob, result: ArrayBuffer | null): SmartScriptApplyResult {
    if (!this.isCurrentScriptJob(job)) {
      if (this.scriptJob === job) this.CancelSmartScriptWork();
      return SmartScriptApplyResult.Discarded;
    }
    this.scriptJob = null;
    if (result === null) return SmartScriptApplyResult.Refused;
    if (result.byteLength === 0 && (!job.selection || job.spacing)) return SmartScriptApplyResult.Unchanged;
    const refined = result.byteLength === 0 ? job.source : readSmartScriptResult(result, job.source);
    if (refined === null) return SmartScriptApplyResult.Refused;
    if (job.spacing) {
      return this.commitScriptSpacing(job.source, job.current, refined, job.characters, job.lines) ?
        SmartScriptApplyResult.Applied : SmartScriptApplyResult.Unchanged;
    }
    if (job.selection) return this.commitSelectedStyle(job.current, job.source, refined);
    this.spacingSelection = null;
    return this.replaceSmartScriptStrokes(job.current, refined, 'smart-script') ?
      SmartScriptApplyResult.Applied : SmartScriptApplyResult.Unchanged;
  }

  private clearSmartScriptRecent(): void {
    this.smartScriptRecent = [];
    this.smartScriptVersion = -1;
  }

  private trackSmartScript(stroke: InkStroke, original: InkStroke = stroke): void {
    if (!isRawSmartScriptInk(stroke) || !this.Document.Strokes.includes(stroke)) return;
    this.smartScriptRecent.push({ current: stroke, original: original });
    if (this.smartScriptRecent.length > 40) this.smartScriptRecent.shift();
    this.smartScriptVersion = this.Document.Version;
  }

  private tryCommitSmartScript(stroke: InkStroke, name: string): boolean {
    if (this.smartScriptMode === SmartScriptMode.Off) {
      this.SmartScriptMorphEvent?.(SmartScriptMorphEvent.Off);
      return false;
    }
    if (!isRawSmartScriptInk(stroke)) {
      this.SmartScriptMorphEvent?.(SmartScriptMorphEvent.Ineligible);
      return false;
    }
    const options = this.scriptOptions(this.smartScriptMode);
    const profile = `${this.smartScriptMode}|${options.style}|${options.characterSpacing}|${options.lineSpacing}|` +
      `${options.straightenStrokes}|${options.levelBaseline}|${options.optimizeCjk}`;
    if (this.smartScriptVersion !== this.Document.Version || this.smartScriptProfile !== profile) {
      // History or a manual document edit invalidates the old refinements. Current long ink still protects nearby writing.
      this.smartScriptRecent = this.Document.Strokes.slice(-40)
        .filter((candidate: InkStroke): boolean => candidate.InkLayerIndex === stroke.InkLayerIndex &&
          candidate.Count > SMART_SCRIPT_ONLINE_STROKE_POINTS && isRawSmartScriptInk(candidate))
        .map((candidate: InkStroke): RecentHandwriting => ({ current: candidate, original: candidate }));
      this.smartScriptVersion = this.Document.Version;
    }
    this.smartScriptProfile = profile;
    const updates = refineStableSmartScriptOnline(stroke, this.smartScriptRecent, options);
    if (updates.size === 0) {
      this.SmartScriptMorphEvent?.(SmartScriptMorphEvent.Unchanged);
      return false;
    }
    const latest = updates.get(stroke) ?? stroke;
    updates.delete(stroke);
    const reverse = this.reverseStrokeUpdates(updates);
    this.Document.replaceStrokes(updates);
    this.Document.add(latest);
    for (const candidate of this.smartScriptRecent) candidate.current = updates.get(candidate.current) ?? candidate.current;
    this.trackSmartScript(latest, stroke);
    this._recentForRecognition = [];
    this.recordAction(new ControllerAction(name,
      (): void => {
        this.Document.replaceStrokes(updates);
        this.Document.add(latest);
      },
      (): void => {
        this.Document.remove(latest);
        this.Document.replaceStrokes(reverse);
      }));
    const visualUpdates = latest === stroke ? updates : new Map<InkStroke, InkStroke>(updates).set(stroke, latest);
    this.morphSmartScript(visualUpdates, true);
    return true;
  }

  private morphSmartScript(updates: Map<InkStroke, InkStroke>, online: boolean): void {
    const now = this.SmartScriptMorphTime?.() ?? null;
    if (now === null) {
      this.SmartScriptMorphs.clear();
      return;
    }
    const result = this.SmartScriptMorphs.retarget(updates, now, online);
    if (this.SmartScriptMorphEvent === null) return;
    if (result === StrokeMorphStart.None) this.SmartScriptMorphEvent(SmartScriptMorphEvent.NoPose);
    else if (result === StrokeMorphStart.Retargeted) {
      this.SmartScriptMorphEvent(online ? SmartScriptMorphEvent.OnlineRetarget : SmartScriptMorphEvent.SelectionRetarget);
    } else this.SmartScriptMorphEvent(online ? SmartScriptMorphEvent.Online : SmartScriptMorphEvent.Selection);
  }

  private reverseStrokeUpdates(updates: Map<InkStroke, InkStroke>): Map<InkStroke, InkStroke> {
    const reverse = new Map<InkStroke, InkStroke>();
    updates.forEach((next: InkStroke, previous: InkStroke): void => { reverse.set(next, previous); });
    return reverse;
  }

  RefineHandwriting(useSelection: boolean, style: SmartScriptStyle = this.smartScriptStyle): boolean {
    return this.RefineHandwritingResult(useSelection, style) === SmartScriptApplyResult.Applied;
  }

  RefineHandwritingResult(useSelection: boolean, style: SmartScriptStyle = this.smartScriptStyle): SmartScriptApplyResult {
    this.CancelSmartScriptWork();
    if (this.inkEditInProgress()) return SmartScriptApplyResult.Discarded;
    const strokes = useSelection ? this.Selection : this.Document.Strokes.filter((stroke: InkStroke) =>
      stroke.InkLayerIndex === this.ActiveInkLayer);
    const source = useSelection ? this.selectedStyleSources(strokes) : strokes;
    const options = this.scriptOptions(this.manualScriptMode(useSelection, style), style);
    const result = calculateSmartScriptBatch(source, options, undefined, undefined,
      useSelection ? this.unselectedScriptStrokes() : []);
    if (result.refused) return SmartScriptApplyResult.Refused;
    if (useSelection) return this.commitSelectedStyle(strokes, source, result.strokes ?? source);
    if (result.strokes !== null) this.spacingSelection = null;
    return this.replaceSmartScriptStrokes(strokes, result.strokes, 'smart-script') ?
      SmartScriptApplyResult.Applied : SmartScriptApplyResult.Unchanged;
  }

  private commitSelectedStyle(current: InkStroke[], source: InkStroke[], refined: InkStroke[]): SmartScriptApplyResult {
    const replacements = refined.map((next: InkStroke, index: number): InkStroke => {
      const previous = current[index];
      if (next === previous || next.Points.every((point: InkPoint, i: number): boolean => {
        const prior = previous.Points[i];
        return point.X === prior.X && point.Y === prior.Y && point.Width === prior.Width;
      })) return previous;
      this.scriptStyleOrigins.set(next, { stroke: source[index], document: this.Document, version: next.GeometryVersion });
      return next;
    });
    if (!this.replaceSmartScriptStrokes(current, replacements, 'smart-script')) return SmartScriptApplyResult.Unchanged;
    this.spacingSelection = null;
    return SmartScriptApplyResult.Applied;
  }

  AdjustSelectionSpacing(characterSpacing?: number, lineSpacing?: number): boolean {
    return this.AdjustSelectionSpacingResult(characterSpacing, lineSpacing) === SmartScriptApplyResult.Applied;
  }

  AdjustSelectionSpacingResult(characterSpacing?: number, lineSpacing?: number): SmartScriptApplyResult {
    this.CancelSmartScriptWork();
    if (this.inkEditInProgress() || this.Selection.length === 0) return SmartScriptApplyResult.Discarded;
    const state = this.currentSpacingSelection();
    const previousCharacters = state?.characters ?? 1;
    const previousLines = state?.lines ?? 1;
    const characters = characterSpacing !== undefined && Number.isFinite(characterSpacing) ?
      Math.min(1.8, Math.max(0.6, characterSpacing)) : previousCharacters;
    const lines = lineSpacing !== undefined && Number.isFinite(lineSpacing) ? Math.min(2, Math.max(0.8, lineSpacing)) : previousLines;
    if (characters === previousCharacters && lines === previousLines) return SmartScriptApplyResult.Unchanged;
    const original = state?.original ?? this.Selection.slice();
    const current = this.Selection.slice();
    let next: InkStroke[] | null = original;
    if (characters !== 1 || lines !== 1) {
      const result = calculateSmartScriptBatch(original, this.scriptOptions(SmartScriptMode.Off),
        characters === 1 ? undefined : characters, lines === 1 ? undefined : lines, this.unselectedScriptStrokes());
      if (result.refused) return SmartScriptApplyResult.Refused;
      next = result.strokes;
    }
    return next !== null && this.commitScriptSpacing(original, current, next, characters, lines) ?
      SmartScriptApplyResult.Applied : SmartScriptApplyResult.Unchanged;
  }

  private commitScriptSpacing(original: InkStroke[], current: InkStroke[], next: InkStroke[], characters: number,
    lines: number): boolean {
    const replacements = current.map((stroke: InkStroke, i: number) => this.sameScriptPositions(stroke, next[i]) ? stroke : next[i]);
    if (replacements.every((stroke: InkStroke, i: number) => stroke === current[i])) return false;
    this.spacingSelection = { original: original, current: replacements, document: this.Document, characters: characters, lines: lines,
      versions: replacements.map((stroke: InkStroke) => stroke.GeometryVersion) };
    return this.replaceSmartScriptStrokes(current, replacements, 'smart-script-spacing');
  }

  private unselectedScriptStrokes(): InkStroke[] {
    const selected = new Set(this.Selection);
    return this.Document.Strokes.filter((stroke: InkStroke): boolean => !selected.has(stroke));
  }

  private currentSpacingSelection(): ScriptSpacingSelection | null {
    const state = this.spacingSelection;
    if (state !== null && (state.document !== this.Document || state.current.length !== this.Selection.length ||
      this.Selection.some((stroke: InkStroke, index: number) => stroke !== state.current[index] ||
        stroke.GeometryVersion !== state.versions[index]))) {
      this.spacingSelection = null;
    }
    return this.spacingSelection;
  }

  private sameScriptPositions(a: InkStroke, b: InkStroke): boolean {
    if (a === b) return true;
    return a.Count === b.Count && a.Points.every((point: InkPoint, index: number) =>
      Math.abs(point.X - b.Points[index].X) <= 1e-7 && Math.abs(point.Y - b.Points[index].Y) <= 1e-7);
  }

  private inkEditInProgress(): boolean {
    return this._liveIds.length > 0 || this._touches.size > 0 || this._erasing || this._lassoErasing ||
      this._activeHandle !== SelectionHandle.None || this._selectionGesture || this.Playback !== null;
  }

  private replaceSmartScriptStrokes(original: InkStroke[], refined: InkStroke[] | null, name: string): boolean {
    if (refined === null) return false;
    const updates = new Map<InkStroke, InkStroke>();
    for (let i = 0; i < original.length; i++) if (original[i] !== refined[i]) updates.set(original[i], refined[i]);
    if (updates.size === 0) return false;
    const reverse = this.reverseStrokeUpdates(updates);
    const document = this.Document;
    const apply = (changes: Map<InkStroke, InkStroke>): boolean => {
      document.replaceStrokes(changes);
      this.MarkLayerOrderDirty();
      if (!this.Selection.some((stroke: InkStroke) => changes.has(stroke))) return false;
      this.Selection = this.Selection.map((stroke: InkStroke) => changes.get(stroke) ?? stroke);
      return true;
    };
    const selectionChanged = apply(updates);
    this.recordAction(new ControllerAction(name,
      (): void => { if (apply(updates)) this.notifySelectionChanged(); },
      (): void => { if (apply(reverse)) this.notifySelectionChanged(); }));
    this.clearSmartScriptRecent();
    this.morphSmartScript(updates, false);
    if (selectionChanged) this.notifySelectionChanged();
    this.invalidate();
    return true;
  }

  private recognitionGroups(strokes: InkStroke[]): RecognizerPoint[][] {
    const groups: RecognizerPoint[][] = [];
    for (let i = 0; i < strokes.length; i++) {
      const points = strokes[i].Points;
      const group: RecognizerPoint[] = [];
      for (let j = 0; j < points.length; j++) {
        group.push({ X: points[j].X, Y: points[j].Y });
      }
      groups.push(group);
    }
    return groups;
  }

  private currentHeldInk(): HeldBoardInk | null {
    const held = this.heldBoardInk;
    if (!this.boardHoldRecognition || !this.RecognizeShapes || this._tool !== InkTool.Pen || held === null ||
      this._liveIds.length !== 1 || this.Document !== held.document || this.Document.Version !== held.version ||
      !matrixEquals(this.ViewTransform, held.view) || this._live.get(held.pointer) !== held.stroke) return null;
    return held;
  }

  private canRecognizeBoardStroke(stroke: InkStroke): boolean {
    return !stroke.Attributes.IsHighlighter && stroke.Attributes.effectiveTaper() !== TaperKind.InkWash &&
      stroke.ShapeSource === null && !stroke.IsRecognizedShape && stroke.Count <= 4096;
  }

  private armHeldInk(pointer: number, stroke: InkStroke): void {
    if (!this.boardHoldRecognition || !this.RecognizeShapes || this._tool !== InkTool.Pen || this._liveIds.length !== 1 ||
      !this.canRecognizeBoardStroke(stroke)) {
      this.CancelHeldRecognition();
      return;
    }
    const point = stroke.Points[stroke.Count - 1];
    if (!point) return;
    this.heldBoardInk = { pointer: pointer, stroke: stroke, document: this.Document, version: this.Document.Version,
      view: cloneMatrix(this.ViewTransform),
      anchor: new Point2(point.X, point.Y), rejected: false, result: null, pose: null, sources: [], preview: [] };
    this.ShapeHoldChanged?.();
  }

  private boardRecognizes(kind: number): boolean {
    if (kind === RecognizedShape.Line) return true;
    if (kind === RecognizedShape.Circle || kind === RecognizedShape.Ellipse) return this.RecognizeRoundShapes;
    if (kind === RecognizedShape.Cube) return this.RecognizeCube;
    if (kind === RecognizedShape.CoordinateAxes) return this.RecognizeAxes;
    return kind !== RecognizedShape.None && this.RecognizePolygons;
  }

  private fitHeldInk(held: HeldBoardInk, redraw: boolean = true): void {
    const stroke = held.stroke;
    if (!this.canRecognizeBoardStroke(stroke)) {
      held.rejected = true;
      this.ShapeHoldChanged?.();
      return;
    }
    let sources: InkStroke[] = [stroke];
    let result = recognizeHeld(this.recognitionGroups(sources));
    if ((result.kind === RecognizedShape.None || result.kind === RecognizedShape.Line) &&
      (this.RecognizeCube || this.RecognizeAxes)) {
      const color = stroke.Attributes.effectiveColor().packedArgb();
      const recent = this._recentForRecognition.filter((item: InkStroke): boolean => this.canRecognizeBoardStroke(item) &&
        item.InkLayerIndex === this.ActiveInkLayer && item.Attributes.effectiveColor().packedArgb() === color &&
        this.Document.Strokes.includes(item)).slice(-12);
      recent.push(stroke);
      let points = 0;
      for (let i = recent.length - 1; i >= 0; i--) {
        points += recent[i].Count;
        if (points > 8192) { recent.splice(0, i + 1); break; }
      }
      const groups = this.recognitionGroups(recent);
      for (let count = 2; count <= recent.length; count++) {
        const candidate = recent.slice(-count);
        const device = recognizeHeld(groups.slice(-count));
        if ((device.kind === RecognizedShape.Cube || device.kind === RecognizedShape.CoordinateAxes) &&
          this.boardRecognizes(device.kind)) {
          result = device;
          sources = candidate;
          break;
        }
      }
    }
    if (this.boardRecognizes(result.kind)) {
      const point = stroke.Points[stroke.Count - 1];
      held.anchor = new Point2(point.X, point.Y);
      held.result = result;
      held.pose = result;
      held.sources = sources;
      held.preview = this.makeBoardRecognition(result, stroke.Attributes);
    }
    if (held.preview.length === 0) {
      held.result = null;
      held.rejected = true;
    }
    this.ShapeHoldChanged?.();
    if (redraw && held.preview.length > 0) this.invalidate();
  }

  private moveHeldInk(held: HeldBoardInk, world: Point2, redraw: boolean = true): void {
    if (held.result === null) return;
    const pose = adjustHeldRecognition(held.result, { X: held.anchor.X, Y: held.anchor.Y }, { X: world.X, Y: world.Y });
    const preview = this.makeBoardRecognition(pose, held.stroke.Attributes);
    if (preview.length === 0) return;
    held.pose = pose;
    held.preview = preview;
    if (redraw) this.invalidate();
  }

  private alignBoardLine(start: Point2, end: Point2): Point2 {
    if (!this.AlignRecognizedLines) return end;
    const view = this.ViewTransform;
    const determinant = view.M11 * view.M22 - view.M12 * view.M21;
    if (Math.abs(determinant) < 1e-8 || !Number.isFinite(determinant)) return end;
    const dx = end.X - start.X, dy = end.Y - start.Y;
    const x = dx * view.M11 + dy * view.M21, y = dx * view.M12 + dy * view.M22;
    const angle = Math.atan2(y, x);
    const step = Math.PI / 4;
    const aligned = Math.round(angle / step) * step;
    if (Math.abs(angle - aligned) > this.LineAlignmentAngle * Math.PI / 180) return end;
    const length = Math.hypot(x, y);
    const screenX = Math.cos(aligned) * length, screenY = Math.sin(aligned) * length;
    return new Point2(start.X + (screenX * view.M22 - screenY * view.M21) / determinant,
      start.Y + (screenY * view.M11 - screenX * view.M12) / determinant);
  }

  private makeBoardRecognition(result: RecognitionSummary, original: StrokeAttributes): InkStroke[] {
    const attributes = original.clone();
    attributes.TaperKind = TaperKind.None;
    const input = attributesInput(attributes);
    let shapes: InkStroke[] = [];
    const points = result.corners.map((p: RecognizerPoint): Point2 => new Point2(p.X, p.Y));
    if (result.kind === RecognizedShape.Circle) {
      const radius = Math.max(result.radiusX, result.radiusY);
      shapes = strokesFromSummaries(generate(ShapeKind.CircleFromCenter, result.centerX, result.centerY,
        result.centerX + radius, result.centerY, input));
    } else if (result.kind === RecognizedShape.Ellipse) {
      shapes = strokesFromSummaries(generate(ShapeKind.Ellipse, result.centerX - result.radiusX, result.centerY - result.radiusY,
        result.centerX + result.radiusX, result.centerY + result.radiusY, input));
    } else if (result.kind === RecognizedShape.Line) {
      const end = this.alignBoardLine(points[0], points[1]);
      shapes = [shapeStroke(input, [points[0], end])];
    } else if (result.kind === RecognizedShape.Cube) {
      for (let mask = 0; mask < 8; mask++) for (let axis = 0; axis < 3; axis++) {
        if ((mask & (1 << axis)) === 0) shapes.push(shapeStroke(input, [points[mask], points[mask | (1 << axis)]]));
      }
    } else if (result.kind === RecognizedShape.CoordinateAxes) {
      for (let i = 0; i < 4; i += 2) {
        const start = points[i];
        const end = this.alignBoardLine(start, points[i + 1]);
        shapes.push(...strokesFromSummaries(generate(ShapeKind.Arrow, start.X, start.Y, end.X, end.Y, input)));
      }
    } else if (points.length >= 3) {
      if ((result.kind === RecognizedShape.Rectangle || result.kind === RecognizedShape.Parallelogram) && this.AlignRecognizedLines) {
        const first = points[0];
        const end = this.alignBoardLine(first, points[1]);
        const turn = Math.atan2(end.Y - first.Y, end.X - first.X) - Math.atan2(points[1].Y - first.Y, points[1].X - first.X);
        const rotation = multiplyMatrix(multiplyMatrix(createTranslationMatrix(-result.centerX, -result.centerY),
          createRotationMatrix(turn)), createTranslationMatrix(result.centerX, result.centerY));
        for (let i = 0; i < points.length; i++) points[i] = transformPointByMatrix(rotation, points[i].X, points[i].Y);
      }
      points.push(points[0]);
      shapes = [shapeStroke(input, points)];
    }
    for (const shape of shapes) { shape.IsRecognizedShape = true; shape.complete(); }
    return shapes;
  }

  private commitBoardRecognition(stroke: InkStroke, held: HeldBoardInk | null): boolean {
    if (!this.canRecognizeBoardStroke(stroke)) return false;
    let pose = held?.pose ?? null;
    let replacement = held?.preview ?? [];
    const removed: InkStroke[] = held === null ? [stroke] : held.sources.map((item: InkStroke): InkStroke =>
      item === held.stroke ? stroke : item);
    if (pose === null && this.RecognizeRoundShapes) {
      const round = recognizeStrokes(this.recognitionGroups([stroke]), true);
      if (round.kind !== RecognizedShape.None) {
        pose = round;
        replacement = this.makeBoardRecognition(round, stroke.Attributes);
      }
    }
    const document = this.Document;
    if (pose === null || !replacement.length || removed.some((item: InkStroke): boolean =>
      item.InkLayerIndex !== this.ActiveInkLayer || !document.Strokes.includes(item))) {
      this._recentForRecognition.push(stroke);
      if (this._recentForRecognition.length > 12) this._recentForRecognition.shift();
      return false;
    }
    this.groupBoardRecognition(pose, replacement);
    let order = this.NextLayerOrder();
    for (const item of replacement) {
      item.InkLayerIndex = this.ActiveInkLayer;
      item.LayerOrder = order++;
    }
    const original: IndexedStroke[] = removed.map((item: InkStroke): IndexedStroke =>
      ({ Index: document.Strokes.indexOf(item), Stroke: item })).sort((a: IndexedStroke, b: IndexedStroke): number => a.Index - b.Index);
    const apply = (): void => { document.removeAll(removed); document.addRange(replacement); };
    apply();
    this.recordAction(new ControllerAction('recognize', apply,
      (): void => { document.removeAll(replacement); document.insertRange(original); }));
    this._recentForRecognition = [];
    return true;
  }

  private groupBoardRecognition(pose: RecognitionSummary, strokes: InkStroke[]): void {
    const kind = pose.kind;
    const group = this.NewShapeGroupId();
    if (kind === RecognizedShape.Cube || kind === RecognizedShape.CoordinateAxes) {
      attachGeometry(strokes, group, kind === RecognizedShape.Cube ? ShapeKind.Cube : ShapeKind.CoordinateBoth,
        Construction.Contours, [0, 0, 0, 0]);
    } else if (kind === RecognizedShape.Circle) {
      attachGeometry(strokes, group, ShapeKind.CircleFromCenter, Construction.Bounds,
        [pose.centerX, pose.centerY, pose.centerX + Math.max(pose.radiusX, pose.radiusY), pose.centerY]);
    } else if (kind === RecognizedShape.Line) {
      const points = strokes[0].Points;
      attachGeometry(strokes, group, ShapeKind.Line, Construction.Bounds,
        [points[0].X, points[0].Y, points[points.length - 1].X, points[points.length - 1].Y]);
    } else {
      const shape = kind === RecognizedShape.Ellipse ? ShapeKind.Ellipse : kind === RecognizedShape.Triangle ? ShapeKind.Triangle :
        kind === RecognizedShape.Parallelogram ? ShapeKind.Parallelogram : kind === RecognizedShape.Polygon ? ShapeKind.Polygon : ShapeKind.Rectangle;
      const bounds = strokes[0].bounds();
      attachGeometry(strokes, group, shape, Construction.Bounds, [bounds.Left, bounds.Top, bounds.Right, bounds.Bottom]);
    }
  }

  private tryRecognize(committed: InkStroke[], lineEndpointHeld: boolean = false): void {
    for (let i = 0; i < committed.length; i++) {
      this._recentForRecognition.push(committed[i]);
    }
    while (this._recentForRecognition.length > 4) {
      this._recentForRecognition.shift();
    }
    const kept: InkStroke[] = [];
    for (let i = 0; i < this._recentForRecognition.length; i++) {
      const stroke = this._recentForRecognition[i];
      if (this.Document.Strokes.indexOf(stroke) >= 0) {
        kept.push(stroke);
      }
    }
    this._recentForRecognition = kept;
    if (this._recentForRecognition.length === 0) {
      return;
    }

    // C#：直线属于刚提交的笔画（单笔优先）；附近的手写绝不被合并直线拟合替换。
    const single = recognizeStrokes(this.recognitionGroups(committed));
    const result = single.kind === RecognizedShape.Line
      ? single
      : recognizeStrokes(this.recognitionGroups(this._recentForRecognition));
    if (result.kind === RecognizedShape.None) return;
    if (!this.RecognizeRoundShapes && (result.kind === RecognizedShape.Circle || result.kind === RecognizedShape.Ellipse)) return;
    if (!this.RecognizePolygons && (result.kind === RecognizedShape.Triangle || result.kind === RecognizedShape.Rectangle)) return;
    // 直线额外门控（C# TryRecognize）：端点按住、单笔、非荧光笔，缺一不认。
    if (result.kind === RecognizedShape.Line && (!lineEndpointHeld || committed.length !== 1
      || single.kind !== RecognizedShape.Line || committed[0].Attributes.IsHighlighter)) {
      return;
    }

    const attributes = committed[0].Attributes.clone();
    attributes.TaperKind = TaperKind.None;
    const input = attributesInput(attributes);
    let replacement: InkStroke[] = [];
    if (result.kind === RecognizedShape.Circle) {
      // C#：圆生成改为 中心+半径（CircleFromCenter），锚定识别出的圆心。
      const radius = Math.max(result.radiusX, result.radiusY);
      replacement = strokesFromSummaries(generate(
        ShapeKind.CircleFromCenter, result.centerX, result.centerY, result.centerX + radius, result.centerY, input
      ));
    } else if (result.kind === RecognizedShape.Ellipse) {
      replacement = strokesFromSummaries(generate(
        ShapeKind.Ellipse,
        result.centerX - result.radiusX, result.centerY - result.radiusY,
        result.centerX + result.radiusX, result.centerY + result.radiusY,
        input
      ));
    } else if (result.kind === RecognizedShape.Line) {
      if (result.corners.length >= 2) {
        const start = result.corners[0];
        const end = result.corners[1];
        let endX = end.X;
        let endY = end.Y;
        if (this.AlignRecognizedLines) {
          const dx = end.X - start.X;
          const dy = end.Y - start.Y;
          const angle = Math.atan2(dy, dx);
          const increment = Math.PI / 4;
          const snapped = Math.round(angle / increment) * increment;
          if (Math.abs(angle - snapped) <= this.LineAlignmentAngle * Math.PI / 180) {
            const length = Math.hypot(dx, dy);
            endX = start.X + length * Math.cos(snapped);
            endY = start.Y + length * Math.sin(snapped);
          }
        }
        replacement = strokesFromSummaries(generate(
          ShapeKind.Line, start.X, start.Y, endX, endY, input
        ));
      }
    } else if (result.kind === RecognizedShape.Rectangle || result.kind === RecognizedShape.Triangle) {
      if (result.corners.length >= 1) {
        const points: Point2[] = [];
        for (let i = 0; i < result.corners.length; i++) {
          points.push(new Point2(result.corners[i].X, result.corners[i].Y));
        }
        points.push(new Point2(result.corners[0].X, result.corners[0].Y));
        // Preserve the outline representation used by rectangle recognition.
        replacement = [shapeStroke(input, points)];
      }
    } else {
      return;
    }
    if (replacement.length === 0) {
      return;
    }

    const removed = result.kind === RecognizedShape.Line
      ? committed.slice()
      : this._recentForRecognition.slice();
    // D1：识别替换笔画领取层号。
    let layer = this.NextLayerOrder();
    for (let i = 0; i < replacement.length; i++) {
      replacement[i].LayerOrder = layer;
      replacement[i].InkLayerIndex = this.ActiveInkLayer;
      layer += 1;
    }
    this.Document.removeAll(removed);
    this.Document.addRange(replacement);
    this.recordAction(new ControllerAction(
      'recognize',
      (): void => {
        this.Document.removeAll(removed);
        this.Document.addRange(replacement);
      },
      (): void => {
        this.Document.removeAll(replacement);
        this.Document.addRange(removed);
      }
    ));
    this._recentForRecognition = [];
  }

  // ---- 图形工具 ----------------------------------------------------------

  /**
   * 放弃两步状态。仅长方体前面或带渐近线双曲线的 step-1 墨迹作为独立 "shape"
   * 撤销单元提交（C# ResetShapeState），避免切换工具时丢笔。
   */
  private resetShapeState(retain: boolean = true): void {
    const pending = this._stepPending;
    this._stepPending = [];
    if (retain && pending.length && (isTwoStepSolid(this._shapeKind) || hasHyperbolaAsymptotes(this._shapeKind))) {
      attachGeometry(pending, this.NewShapeGroupId(), this._shapeKind, Construction.Contours, [0, 0, 0, 0]);
      this.commitStrokes(pending, 'shape');
    }
    this._shapeStep = 0;
    this._stepK = 0;
    this._stepAnchor = new Point2(0, 0);
    this._stepSecond = new Point2(0, 0);
    this._shapePreview = [];
    this._shapeDragStart.clear();
  }

  /** WPF 图形等宽：手写笔锋不作用于图形墨迹。 */
  private shapeAttributes(): StrokeAttributes {
    const attributes = this.CurrentAttributes.clone();
    attributes.TaperKind = TaperKind.None;
    return attributes;
  }

  // The pyramid's second point is the absolute apex. All other solids use a signed depth vector.
  private completeSolid(start: Point2, end: Point2, commit: boolean = false): InkStroke[] {
    const apex = this._shapeKind === ShapeKind.SquarePyramid;
    const dx = end.X - (apex ? (this._stepAnchor.X + this._stepSecond.X) / 2 : start.X);
    const dy = end.Y - (apex ? (this._stepAnchor.Y + this._stepSecond.Y) / 2 : start.Y);
    const screen = transformNormal(this.ViewTransform, dx, dy);
    if (screen.X * screen.X + screen.Y * screen.Y < 9) return [];
    const strokes = strokesFromSummaries(generateSolid(this._shapeKind, this._stepAnchor.X, this._stepAnchor.Y,
      this._stepSecond.X, this._stepSecond.Y, dx, dy, attributesInput(this.shapeAttributes())));
    if (commit && strokes.length) {
      attachGeometry(strokes, this.NewShapeGroupId(), this._shapeKind, Construction.Solid,
        [this._stepAnchor.X, this._stepAnchor.Y, this._stepSecond.X, this._stepSecond.Y, dx, dy]);
    }
    return strokes;
  }

  private generateShapePreview(start: Point2, end: Point2): InkStroke[] {
    if (this._shapeStep === 1) {
      if (isTwoStepSolid(this._shapeKind)) {
        const preview = this.completeSolid(start, end);
        return preview.length > 0 ? preview : this._stepPending.slice();
      }
      if (isHyperbola(this._shapeKind)) {
        const preview: InkStroke[] = this._stepPending.slice();
        const generated = strokesFromSummaries(generateHyperbolaBranches(
          this._stepAnchor.X, this._stepAnchor.Y, this._stepK, end.X, end.Y,
          hasHyperbolaFoci(this._shapeKind), attributesInput(this.shapeAttributes())
        ));
        for (let i = 0; i < generated.length; i++) {
          preview.push(generated[i]);
        }
        return preview;
      }
    }
    return strokesFromSummaries(generate(
      this._shapeKind, start.X, start.Y, end.X, end.Y, attributesInput(this.shapeAttributes()),
      this.PolygonVertexCount, this.GridOptions
    ));
  }

  private commitShapeDrag(start: Point2, end: Point2): void {
    const kind = this._shapeKind;
    const attributes = this.shapeAttributes();
    const input = attributesInput(attributes);

    const scale = this.viewScale();
    const w = Math.abs(end.X - start.X) * scale;
    const h = Math.abs(end.Y - start.Y) * scale;
    // A tap must not leave a dot or switch to the pen. Hit slop is in screen units at every zoom.
    if (this._shapeStep === 0 && (w * w + h * h < 9 || (isGridShape(kind) && Math.min(w, h) < 4))) {
      this._shapePreview = [];
      this.invalidate();
      return;
    }
    if (isTwoStepSolid(kind)) {
      if (this._shapeStep === 0) {
        const corner = solidBaseEnd(kind, start, end);
        if (Math.min(Math.abs(corner.X - start.X), Math.abs(corner.Y - start.Y)) * scale < 3) {
          this._shapePreview = [];
          this.invalidate();
          return;
        }
        this._stepPending = strokesFromSummaries(generate(kind, start.X, start.Y, corner.X, corner.Y, input));
        if (!this._stepPending.length) return;
        this._stepAnchor = new Point2(Math.min(start.X, corner.X), Math.min(start.Y, corner.Y));
        this._stepSecond = new Point2(Math.max(start.X, corner.X), Math.max(start.Y, corner.Y));
        this._shapeStep = 1;
        this._shapePreview = this._stepPending.slice();
        this.invalidate();
        return;
      }
      const solid = this.completeSolid(start, end, true);
      if (!solid.length) {
        this._shapePreview = this._stepPending.slice();
        this.invalidate();
        return;
      }
      this.resetShapeState(false);
      this.commitStrokes(solid, 'shape');
      if (!this.StickyShape) this.Tool = InkTool.Pen;
      return;
    }

    if (isHyperbola(kind)) {
      if (this._shapeStep === 0) {
        // 第一步：虚线渐近线锁定 k（upstream:894-902,1550-1555）。
        const asymptotes = strokesFromSummaries(generate(kind, start.X, start.Y, end.X, end.Y, input));
        if (asymptotes.length === 0) {
          this.invalidate(); // 退化拖拽：可重试
          return;
        }
        this._stepPending = asymptotes;
        this._stepK = Math.abs((end.Y - start.Y) / (end.X - start.X));
        this._stepAnchor = new Point2(start.X, start.Y);
        this._stepSecond = new Point2(end.X, end.Y);
        this._shapeStep = 1;
        this._shapePreview = this._stepPending.slice();
        this.invalidate();
        return;
      }
      const branches = strokesFromSummaries(generateHyperbolaBranches(
        this._stepAnchor.X, this._stepAnchor.Y, this._stepK, end.X, end.Y,
        hasHyperbolaFoci(kind), input
      ));
      if (branches.length === 0) {
        this.invalidate();
        return;
      }
      const kept = this._stepPending;
      this._stepPending = [];
      this._shapeStep = 0;
      this._shapePreview = [];
      // C#：是否保留第一步渐近线由 kind 决定（HasHyperbolaAsymptotes），不再询问。
      let hyperbola: InkStroke[] = branches;
      if (hasHyperbolaAsymptotes(kind)) {
        hyperbola = kept.slice();
        for (let i = 0; i < branches.length; i++) {
          hyperbola.push(branches[i]);
        }
      }
      if (hyperbola.length > 0) {
        attachGeometry(hyperbola, this.NewShapeGroupId(), kind, Construction.Hyperbola,
          [this._stepAnchor.X, this._stepAnchor.Y, this._stepSecond.X, this._stepSecond.Y, end.X, end.Y]);
        this.commitStrokes(hyperbola, 'shape');
      }
      if (!this.StickyShape) {
        this.Tool = InkTool.Pen; // 基线演进：尊重 StickyShape（C# 962）
      }
      return;
    }

    const shapes = strokesFromSummaries(generate(kind, start.X, start.Y, end.X, end.Y, input,
      this.PolygonVertexCount, this.GridOptions));
    this._shapePreview = [];
    if (shapes.length > 0) {
      attachGeometry(shapes, this.NewShapeGroupId(), kind, Construction.Bounds,
        [start.X, start.Y, end.X, end.Y], this.GridOptions);
      this.commitStrokes(shapes, 'shape');
    }
    this.invalidate();
    if (shapes.length > 0 && !this.StickyShape) {
      this.Tool = InkTool.Pen; // upstream:1502-1518；退化拖拽（空结果）留在图形模式（C# 971）
    }
  }

  // ---- 擦除 --------------------------------------------------------------

  private beginErase(pointerId: number, world: Point2, partialStroke: boolean): void {
    this._eraserPointerId = pointerId;
    this._erasing = true;
    this._partialEraseGesture = partialStroke;
    this._lastEraserPoint = new Point2(world.X, world.Y);
    this._erasedThisGesture = [];
    if (partialStroke) {
      this._eraseBeforeSnapshot = this.Document.Strokes.slice();
    } else {
      this._eraseBeforeSnapshot = null;
    }
    this.eraseAlong(world, world);
  }

  get effectiveEraserRadius(): number {
    return this._gestureEraserRadius ?? this.EraserRadius;
  }

  private updateEraserSpeed(p: PointerSample): void {
    const previous = this.eraserSample;
    if (!this.SpeedEraserEnabled || this._tool !== InkTool.Eraser || !this._partialEraseGesture ||
      previous === null || p.TimeMs <= previous.TimeMs) return;
    this.eraserSample = p;
    const elapsed = p.TimeMs - previous.TimeMs;
    const speed = Math.hypot(p.X - previous.X, p.Y - previous.Y) * 1000 / elapsed;
    if (!Number.isFinite(speed)) return;
    const dt = Math.min(100, elapsed);
    this.eraserSpeed += (Math.min(speed, 5000) - this.eraserSpeed) * (1 - Math.exp(-dt / 52));
    const ramp = Math.max(0, Math.min(1, Math.log2(Math.max(1, this.eraserSpeed / 85)) / 3.8));
    const scale = this.viewScale();
    const target = Math.max(Math.min(this.EraserRadius, 8 / scale),
      Math.min(Math.max(this.EraserRadius, 80 / scale), this.EraserRadius * (0.75 + 1.05 * ramp)));
    const radius = this.effectiveEraserRadius;
    this._gestureEraserRadius = radius + (target - radius) * (1 - Math.exp(-dt / (target > radius ? 38 : 96)));
  }

  private eraseAlong(from: Point2, to: Point2): void {
    const radius = this._gestureEraserRadius === null ? this.EraserRadius : this._gestureEraserRadius;
    // 沿扫掠采样，避免快速划动跳过笔迹。
    const dx = to.X - from.X;
    const dy = to.Y - from.Y;
    const dist = Math.sqrt(dx * dx + dy * dy);
    const stepLength = Math.max(4, radius * 0.5);
    const steps = Math.max(1, Math.trunc(dist / stepLength));
    let any = false;
    for (let i = 0; i <= steps; i++) {
      const t = steps === 0 ? 0 : i / steps;
      const px = from.X + dx * t;
      const py = from.Y + dy * t;
      if (this._partialEraseGesture) {
        const currentStrokes = this.Document.Strokes.slice();
        for (let s = 0; s < currentStrokes.length; s++) {
          const stroke = currentStrokes[s];
          if (stroke.InkLayerIndex !== this.ActiveInkLayer) continue;
          const outcome: EraseOutcome = eraseDisc(stroke, px, py, radius);
          if (!outcome.Touched) {
            continue;
          }
          if (stroke.ShapeSource?.Provider === 'inkcanvas.shape') {
            for (const fragment of outcome.Fragments) fragment.ShapeSource = stroke.ShapeSource;
          }
          this.Document.replace(stroke, outcome.Fragments);
          any = true;
        }
      } else {
        const hits = expandGroups(this.Document.Strokes, this.Document.hitTestPoint(px, py, radius, this.ActiveInkLayer), true);
        if (hits.length > 0) {
          this.Document.removeAll(hits);
          for (let h = 0; h < hits.length; h++) {
            this._erasedThisGesture.push(hits[h]);
          }
          any = true;
        }
      }
    }
    if (any) {
      this.MarkLayerOrderDirty();
      this.invalidate();
    }
  }

  private endErase(): void {
    this._erasing = false;
    this.parallelPalm = false;
    this.eraserSample = null;
    this.eraserSpeed = 0;
    this._gestureEraserRadius = null;
    if (this._partialEraseGesture) {
      this.recordPartialErase();
      this._eraseBeforeSnapshot = null;
      this._partialEraseGesture = false;
    } else if (this._erasedThisGesture.length > 0) {
      const removed = this._erasedThisGesture.slice();
      this.recordAction(new ControllerAction(
        'erase',
        (): void => {
          this.Document.removeAll(removed);
        },
        (): void => {
          this.Document.addRange(removed);
        }
      ));
      this._erasedThisGesture = [];
    }
    this.invalidate();
  }

  private recordPartialErase(): void {
    const before = this._eraseBeforeSnapshot;
    if (before === null) return;
    const after = this.Document.Strokes.slice();
    if (before.length === after.length && before.every((stroke: InkStroke, index: number) => stroke === after[index])) return;
    if (detachCutGeometry(before, after)) {
      this.restoreDocument(after);
      this.MarkLayerOrderDirty();
    }
    this.recordAction(new ControllerAction('area erase', () => this.restoreDocument(after),
      () => this.restoreDocument(before)));
  }

  private restoreDocument(strokes: InkStroke[]): void {
    this.Document.clear();
    this.Document.addRange(strokes);
    this.Selection = [];
    this._frameStrokes = [];
    this._frameVersions = [];
    this.notifySelectionChanged();
    this.invalidate();
  }

  private cloneStrokes(strokes: InkStroke[]): InkStroke[] {
    const result: InkStroke[] = [];
    for (let i = 0; i < strokes.length; i++) {
      result.push(strokes[i].clone());
    }
    return result;
  }

  // ---- 选区 --------------------------------------------------------------

  ClearSelection(): void {
    this.finishSelectionInput();
    this.multiSelect = false;
    this.Selection = [];
    this.spacingSelection = null;
    this.SelectedElements = [];
    this.notifySelectionChanged();
    this.invalidate();
  }

  CancelSelectionInteraction(): boolean {
    if (!this._isMarqueeSelecting && !this._selectionGesture && this._activeHandle === SelectionHandle.None) return false;
    this.finishSelectionInput(true);
    this.invalidate();
    return true;
  }

  private finishSelectionInput(canceled: boolean = false): void {
    if (this._selectionGesture) {
      this.EndSelectionGesture(canceled);
    } else if (this._activeHandle !== SelectionHandle.None) {
      this.EndSelectionDrag(false, canceled);
    }
    this.resetRegionSelection();
    this._selectionPointerId = -1;
    this._possibleElementTap = null;
    this._touches.clear();
    this._touchOrder = [];
  }

  SelectAll(): void {
    this.Tool = InkTool.Select;
    this.finishSelectionInput();
    this.spacingSelection = null;
    this.Selection = [];
    this.SelectedElements = [];
    for (let i = 0; i < this.Document.Strokes.length; i++) {
      const stroke = this.Document.Strokes[i];
      if (stroke.InkLayerIndex === this.ActiveInkLayer) this.Selection.push(stroke);
    }
    const elements = this.editableLayerElements();
    for (let i = 0; i < elements.length; i++) {
      if (elements[i].isPresent()) {
        this.SelectedElements.push(elements[i]);
      }
    }
    this.notifySelectionChanged();
    this.invalidate();
  }

  InvertSelection(): void {
    this.Tool = InkTool.Select;
    this.finishSelectionInput();
    const strokes = new Set<InkStroke>(expandGroups(this.Document.Strokes, this.Selection));
    const ids = new Set<string>(this.SelectedElements.map((element: ISelectionElement) => element.id()));
    this.spacingSelection = null;
    this.Selection = this.Document.Strokes.filter((stroke: InkStroke) =>
      stroke.InkLayerIndex === this.ActiveInkLayer && !strokes.has(stroke));
    this.SelectedElements = this.editableLayerElements().filter((element: ISelectionElement) =>
      element.isPresent() && !ids.has(element.id()));
    this.notifySelectionChanged();
    this.invalidate();
  }

  SelectElement(id: string): boolean {
    const element = this.editableLayerElements().find((option: ISelectionElement) => option.id() === id && option.isPresent());
    if (element === undefined) return false;
    this.Tool = InkTool.Select;
    this.ClearSelection();
    this.SelectedElements = [element];
    this.notifySelectionChanged();
    this.invalidate();
    return true;
  }

  private beginSelectionInteraction(p: PointerSample, world: Point2): void {
    const viewPointX = p.X;
    const viewPointY = p.Y;
    this._selectionPointerId = p.Id;
    const visualFrame = this.HasAnimatedSelection ? this.displaySelectionFrame() : null;
    const additive = this.multiSelect || p.Control || p.Shift;
    let handle = this.HasSelection && !additive
      ? frameHitTest(visualFrame ?? this.selectionFrame(), viewPointX, viewPointY, this.ViewTransform)
      : SelectionHandle.None;
    const oneObject = this.SelectedElements.length === 1 && this.Selection.length === 0 ||
      this.SelectedElements.length === 0 && oneLogicalStroke(this.Selection);
    const hit = handle === SelectionHandle.None || handle === SelectionHandle.Move && oneObject
      ? this.hitTestDrawingObject(world.X, world.Y) : null;
    if (handle === SelectionHandle.Move && oneObject && hit !== null && !this.isSelectedObject(hit)) {
      handle = SelectionHandle.None;
    }
    this.SmartScriptMorphs.clear();
    this._possibleElementTap = null;

    let offset: Point2 | null = null;
    if (visualFrame !== null && handle !== SelectionHandle.None && handle !== SelectionHandle.Move) {
      const drawn = frameHandlePosition(visualFrame, handle, this.ViewTransform);
      const canonical = frameHandlePosition(this.selectionFrame(), handle, this.ViewTransform);
      offset = new Point2(canonical.X - drawn.X, canonical.Y - drawn.Y);
    }

    if (handle === SelectionHandle.None) {
      // D1：z 序统一命中（自顶向下，元素框与墨迹带宽混合；C# HitTestDrawingObject）。
      if (additive || this.UseLassoSelection || hit === null || hit.Element !== null && !this.isSelectedObject(hit)) {
        this._isMarqueeSelecting = true;
        this._dragFromViewX = viewPointX;
        this._dragFromViewY = viewPointY;
        this._marqueeView = cloneMatrix(this.ViewTransform);
        this._marqueeAdditive = additive;
        this._marqueeToggle = this.multiSelect || p.Control;
        this._marqueeTap = hit;
        this._marqueePoints = [{ X: viewPointX, Y: viewPointY }];
        this.invalidate();
        return;
      }
      this.selectHit(hit, false, false);
      if (!this.HasSelection) {
        this.invalidate();
        return;
      }
      handle = SelectionHandle.Move;
    }
    if (handle === SelectionHandle.Move && !p.Control && !p.Shift && this.Selection.length === 0 &&
      this.SelectedElements.length === 1 &&
      this.frameContainsPoint(this.SelectedElements[0].getFrame(), world.X, world.Y)) {
      this._possibleElementTap = this.SelectedElements[0].id();
    }

    this._activeHandle = handle;
    this.beginElementAwareDrag(handle, viewPointX, viewPointY, offset);
    this.invalidate();
  }

  // 选区拖拽起点公共初始化（含 G2 元素快照与累计矩阵复位）。
  private beginElementAwareDrag(handle: SelectionHandle, viewPointX: number, viewPointY: number, offset: Point2 | null = null): void {
    this._dragFromViewX = viewPointX;
    this._dragFromViewY = viewPointY;
    this._dragPointerOffset = offset;
    this._viewAtDragStart = cloneMatrix(this.ViewTransform);
    this._dragFrame = this.selectionFrame();
    this._dragTargets = this.Selection.slice();
    this._dragElements = this.SelectedElements.slice();
    this._dragElementSnapshots = [];
    for (let i = 0; i < this._dragElements.length; i++) {
      this._dragElementSnapshots.push(this._dragElements[i].capture());
    }
    this._dragElementMatrix = identityMatrix();
    this._cloneDrag = false;
    this._dragMoved = false;
    this._selectionPreview = identityMatrix();
    this._previewSet.clear();
    this._dragSnapshot = this.cloneStrokes(this._dragTargets);
  }

  private updateSelectionDrag(viewPointX: number, viewPointY: number, constrain: boolean): void {
    if (this._dragSnapshot === null || this._dragTargets === null ||
      this._dragTargets.length !== this._dragSnapshot.length) {
      return;
    }
    if (!this._dragMoved && distanceSquared(viewPointX, viewPointY, this._dragFromViewX, this._dragFromViewY) < 9) {
      return;
    }
    this._dragMoved = true;

    if (this.CloneMode && this._activeHandle === SelectionHandle.Move && !this._cloneDrag) {
      const clones = this.cloneSelection();
      this.Document.addRange(clones);
      // G2：克隆拖拽同时复制元素（共享字节、新 Id、在场）。
      const elementClones: ISelectionElement[] = [];
      for (let i = 0; i < this._dragElements.length; i++) {
        elementClones.push(this._dragElements[i].duplicate());
      }
      // D1 SetCloneLayerOrder：副本按源对象的 z 序领取连续新层号。
      this.setCloneLayerOrder(this.Selection.slice(), clones, this._dragElements.slice(), elementClones);
      this._dragElements = elementClones;
      this._dragElementSnapshots = [];
      for (let i = 0; i < elementClones.length; i++) {
        this._dragElementSnapshots.push(elementClones[i].capture());
      }
      this._dragTargets = clones;
      this._cloneDrag = true;
    }

    const drag = frameDrag(
      this._dragFrame, this._activeHandle,
      this._dragFromViewX + (this._dragPointerOffset?.X ?? 0), this._dragFromViewY + (this._dragPointerOffset?.Y ?? 0),
      viewPointX + (this._dragPointerOffset?.X ?? 0), viewPointY + (this._dragPointerOffset?.Y ?? 0),
      this._viewAtDragStart, constrain
    );
    // 绝对矩阵（相对拖拽起点快照），长拖拽不累计舍入误差。
    this._selectionPreview = drag.Delta;
    // G2：元素随拖拽实时步进变换（步进 = 新绝对 × 逆(已应用)；元素无延迟写点）。
    if (this._dragElements.length > 0) {
      const previous = this._dragElementMatrix === null ? identityMatrix() : this._dragElementMatrix;
      const step = multiplyMatrix(drag.Delta, invertMatrix(previous));
      for (let i = 0; i < this._dragElements.length; i++) {
        this._dragElements[i].transform(step);
      }
      this._dragElementMatrix = cloneMatrix(drag.Delta);
    }
    if (this._previewSet.size === 0) {
      this._dragTargets.forEach((stroke: InkStroke) => {
        this._previewSet.add(stroke);
      });
    }
    if (!this.DeferSelectionPoints) {
      applySnapshot(this._dragTargets, this._dragSnapshot);
      for (let i = 0; i < this._dragTargets.length; i++) {
        transformStroke(this._dragTargets[i], drag.Delta, true);
        this.markGeometry(this._dragTargets[i]);
      }
      this.Document.touch();
    }
    this.invalidate();
  }

  private EndSelectionDrag(gesture: boolean = false, canceled: boolean = false): void {
    const targets = this._dragTargets === null ? this.Selection.slice() : this._dragTargets;
    const elements = this._dragElements;
    const beforeElements = this._dragElementSnapshots;
    const before = this._dragSnapshot;
    const cloneDrag = this._cloneDrag;
    const moved = this._dragMoved && !canceled;
    const beforeFrame = this._dragFrame;
    const afterFrame = this.selectionFrame();
    const defer = this.DeferSelectionPoints;
    if (canceled && this._dragMoved) {
      if (cloneDrag) {
        this.Document.removeAll(targets);
        for (const element of elements) element.setPresent(false);
        for (let i = 0; i < this._dragLayerObjects.length; i++) {
          this._dragLayerObjects[i].LayerOrder = this._dragLayerOrder[i];
        }
        this.MarkLayerOrderDirty();
      } else {
        if (before !== null && !defer && !gesture) this.applySnapshotState(targets, before);
        for (let i = 0; i < elements.length; i++) elements[i].restore(beforeElements[i]);
        this.restoreSelectionFrame(targets, beforeFrame);
      }
      this.Document.touch();
    }
    // 延迟写点的拖拽（Move/Rotate/手势）在结束时一次性应用预览矩阵；元素已在拖拽中实时变换。
    if (moved && (defer || gesture)) {
      for (let i = 0; i < targets.length; i++) {
        transformStroke(targets[i], this._selectionPreview, true);
        this.markGeometry(targets[i]);
      }
    }
    this._activeHandle = SelectionHandle.None;
    this._dragPointerOffset = null;
    this._dragSnapshot = null;
    this._dragTargets = null;
    this._dragElements = [];
    this._dragElementSnapshots = [];
    this._dragElementMatrix = null;
    this._dragLayerOrder = [];
    this._dragLayerObjects = [];
    this._cloneDrag = false;
    this._dragMoved = false;
    this._selectionPreview = identityMatrix();
    this._previewSet.clear();
    if (moved) {
      if (!cloneDrag) {
        this.rememberFrame(afterFrame);
      }
      this.Document.touch();
    }

    if (cloneDrag && moved) {
      // 一个撤销单元：撤销移除副本（元素离场），重做放回落点（元素按逆序在场保 z 序）。
      const clones = targets;
      const elementClones = elements;
      this.recordAction(new ControllerAction(
        'clone selection',
        (): void => {
          this.Document.addRange(clones);
          for (let i = elementClones.length - 1; i >= 0; i--) {
            elementClones[i].setPresent(true);
          }
          this.invalidate();
        },
        (): void => {
          this.Document.removeAll(clones);
          for (let i = 0; i < elementClones.length; i++) {
            elementClones[i].setPresent(false);
          }
          this.invalidate();
        }
      ));
    } else if (moved && before !== null && before.length === targets.length
      && beforeElements.length === elements.length) {
      const after = this.cloneStrokes(targets);
      const afterElements: ElementSnapshot[] = [];
      for (let i = 0; i < elements.length; i++) {
        afterElements.push(elements[i].capture());
      }
      this.recordAction(new ControllerAction(
        'transform selection',
        (): void => {
          this.applySnapshotState(targets, after);
          for (let i = 0; i < elements.length; i++) {
            elements[i].restore(afterElements[i]);
          }
          this.restoreSelectionFrame(targets, afterFrame);
          this.Document.touch();
          this.notifySelectionChanged();
          this.invalidate();
        },
        (): void => {
          this.applySnapshotState(targets, before);
          for (let i = 0; i < elements.length; i++) {
            elements[i].restore(beforeElements[i]);
          }
          this.restoreSelectionFrame(targets, beforeFrame);
          this.Document.touch();
          this.notifySelectionChanged();
          this.invalidate();
        }
      ));
    }
    this.notifySelectionChanged();
    this.invalidate();
  }

  private selectHit(hit: DrawingObject | null, additive: boolean, toggle: boolean): void {
    if (!additive) {
      this.Selection = [];
      this.SelectedElements = [];
    }
    const element = hit?.Element;
    if (element !== null && element !== undefined) {
      const existing = this.SelectedElements.findIndex((item: ISelectionElement) => item.id() === element.id());
      if (existing < 0) this.SelectedElements.push(element);
      else if (toggle) this.SelectedElements.splice(existing, 1);
    }
    const stroke = hit?.Stroke;
    if (stroke !== null && stroke !== undefined) {
      const group = expandGroups(this.Document.Strokes, [stroke]);
      const groupMembers = new Set<InkStroke>(group);
      if (toggle && this.Selection.some((candidate: InkStroke) => groupMembers.has(candidate))) {
        this.Selection = this.Selection.filter((candidate: InkStroke) => !groupMembers.has(candidate));
      } else this.extendSelection(group);
    }
    this.notifySelectionChanged();
  }

  private updateMarquee(x: number, y: number, final: boolean = false): void {
    if (!Number.isFinite(x) || !Number.isFinite(y)) return;
    if (this.UseLassoSelection) {
      const points = this._marqueePoints;
      const last = points[points.length - 1];
      if (distanceSquared(x, y, last.X, last.Y) < (final ? 0.01 : 4)) return;
      if (points.length >= 512) this._marqueePoints = points.filter((_point: LassoPoint, i: number) => i % 2 === 0);
      this._marqueePoints.push({ X: x, Y: y });
      this._marqueeBounds = points.length === 1 ? new Rect(Math.min(last.X, x), Math.min(last.Y, y),
        Math.max(last.X, x), Math.max(last.Y, y)) :
        new Rect(Math.min(this._marqueeBounds.Left, x), Math.min(this._marqueeBounds.Top, y),
          Math.max(this._marqueeBounds.Right, x), Math.max(this._marqueeBounds.Bottom, y));
    } else {
      this._marqueeBounds = new Rect(Math.min(this._dragFromViewX, x), Math.min(this._dragFromViewY, y),
        Math.max(this._dragFromViewX, x), Math.max(this._dragFromViewY, y));
    }
    if (!final) this.invalidate();
  }

  private commitRegionSelection(): void {
    const box = this._marqueeBounds;
    const rectangular = !this.UseLassoSelection;
    const region = new SelectionRegion(rectangular ? [
      { X: box.Left, Y: box.Top }, { X: box.Right, Y: box.Top },
      { X: box.Right, Y: box.Bottom }, { X: box.Left, Y: box.Bottom }
    ] : this._marqueePoints, rectangular);
    const view = this._marqueeView;
    if (!matrixEquals(view, this.ViewTransform)) return;
    if (!region.IsValid) {
      const tap = Math.max(box.width(), box.height()) < 4;
      if (!tap) return;
      const hit = this._marqueeTap;
      if (hit === null && this.multiSelect) {
        this.multiSelect = false;
        this.notifySelectionChanged();
        return;
      }
      this.selectHit(hit, this._marqueeAdditive, this._marqueeToggle);
      if (!this._marqueeAdditive && hit?.Element) this.SelectionElementTapped?.(hit.Element.id());
      return;
    }
    const full = this.RequireFullRegionSelection;
    const strokes: InkStroke[] = [];
    for (const stroke of this.Document.Strokes) {
      if (stroke.InkLayerIndex === this.ActiveInkLayer && region.MatchesStroke(stroke, view, full)) strokes.push(stroke);
      if (region.HasExceededBudget) return;
    }
    const elements: ISelectionElement[] = [];
    for (const element of this.editableLayerElements()) {
      if (element.isPresent() && region.MatchesFrame(element.getFrame(), view, full)) elements.push(element);
      if (region.HasExceededBudget) return;
    }
    const grouped = expandGroups(this.Document.Strokes, strokes, false, full);
    if (!this._marqueeAdditive) {
      this.Selection = grouped;
      this.SelectedElements = elements;
    } else {
      const strokeSet = new Set<InkStroke>(grouped);
      const elementIds = new Set<string>(elements.map((element: ISelectionElement) => element.id()));
      const previousStrokes = new Set<InkStroke>(this.Selection);
      const previousElements = new Set<string>(this.SelectedElements.map((element: ISelectionElement) => element.id()));
      if (this._marqueeToggle && !this.multiSelect) {
        this.Selection = this.Selection.filter((stroke: InkStroke) => !strokeSet.has(stroke));
        this.SelectedElements = this.SelectedElements.filter((element: ISelectionElement) => !elementIds.has(element.id()));
      }
      for (const stroke of grouped) if (!previousStrokes.has(stroke)) this.Selection.push(stroke);
      for (const element of elements) if (!previousElements.has(element.id())) this.SelectedElements.push(element);
    }
    this.notifySelectionChanged();
  }

  CancelRegionSelection(): boolean {
    if (!this._isMarqueeSelecting) return false;
    this.resetRegionSelection();
    this.invalidate();
    return true;
  }

  private resetRegionSelection(): void {
    this._isMarqueeSelecting = false;
    this._marqueeBounds = Rect.empty();
    this._marqueePoints = [];
    this._marqueeTap = null;
  }

  BeginSelectionGesture(): void {
    if (this._selectionGesture || !this.HasSelection) {
      return;
    }
    this.SmartScriptMorphs.clear();
    if (this._activeHandle !== SelectionHandle.None) {
      this.EndSelectionDrag();
    }
    this.resetRegionSelection();
    this._dragTargets = this.Selection.slice();
    this._dragSnapshot = this.cloneStrokes(this.Selection);
    // G2：手势同时覆盖元素（快照 + 复位累计矩阵；元素随每帧 delta 实时变换）。
    this._dragElements = this.SelectedElements.slice();
    this._dragElementSnapshots = [];
    for (let i = 0; i < this._dragElements.length; i++) {
      this._dragElementSnapshots.push(this._dragElements[i].capture());
    }
    this._dragElementMatrix = identityMatrix();
    this._dragFrame = this.selectionFrame();
    this._cloneDrag = false;
    this._dragMoved = false;
    this._selectionPreview = identityMatrix();
    this._previewSet.clear();
    this._selectionGesture = true;
  }

  ApplySelectionGesture(delta: Matrix3x2): void {
    if (matrixEqualsValue(delta, identityMatrix()) || this._dragTargets === null) {
      return;
    }
    if (this.CloneMode && !this._cloneDrag) {
      const clones = this.cloneSelection();
      this.Document.addRange(clones);
      const elementClones: ISelectionElement[] = [];
      for (let i = 0; i < this._dragElements.length; i++) {
        elementClones.push(this._dragElements[i].duplicate());
      }
      // D1 SetCloneLayerOrder（C# ApplySelectionGesture 克隆路径）。
      this.setCloneLayerOrder(this.Selection.slice(), clones, this._dragElements.slice(), elementClones);
      this._dragElements = elementClones;
      this._dragElementSnapshots = [];
      for (let i = 0; i < elementClones.length; i++) {
        this._dragElementSnapshots.push(elementClones[i].capture());
      }
      this._dragTargets = clones;
      this._cloneDrag = true;
    }
    this._dragMoved = true;
    // C#：手势期间只累计预览矩阵（_selectionPreview *= delta），落指结束才写点。
    this._selectionPreview = multiplyMatrix(this._selectionPreview, delta);
    if (this._previewSet.size === 0) {
      this._dragTargets.forEach((stroke: InkStroke) => {
        this._previewSet.add(stroke);
      });
    }
    // G2：元素随每帧 delta 实时变换（无延迟写点）。
    for (let i = 0; i < this._dragElements.length; i++) {
      this._dragElements[i].transform(delta);
    }
    this.invalidate();
  }

  EndSelectionGesture(canceled: boolean = false): void {
    if (!this._selectionGesture) {
      return;
    }
    this._selectionGesture = false;
    this._selectionManipulator.reset();
    this.EndSelectionDrag(true, canceled);
  }

  /** 将手势矩阵应用到选区，并记录一个可撤销步骤（基线：每次 move 一单元）。 */
  private transformSelectionByGesture(worldDelta: Matrix3x2): void {
    const targets = this.Selection.slice();
    const before = this.cloneStrokes(targets);
    for (let i = 0; i < targets.length; i++) {
      transformStroke(targets[i], worldDelta, true);
      this.markGeometry(targets[i]);
    }
    const after = this.cloneStrokes(targets);
    this.recordAction(new ControllerAction(
      'gesture selection',
      (): void => {
        this.applySnapshotState(targets, after);
        this.Document.touch();
        this.invalidate();
      },
      (): void => {
        this.applySnapshotState(targets, before);
        this.Document.touch();
        this.invalidate();
      }
    ));
    this.Document.touch();
  }

  DeleteSelection(): void {
    if (this._selectionGesture) {
      this.EndSelectionGesture();
    } else if (this._activeHandle !== SelectionHandle.None) {
      this.EndSelectionDrag();
    }
    if (!this.HasSelection) {
      return;
    }
    this.SmartScriptMorphs.clear();
    const document = this.Document;
    const selected = new Set<InkStroke>(this.Selection);
    const removed: IndexedStroke[] = [];
    const strokes: InkStroke[] = [];
    if (selected.size > 0) {
      for (let i = 0; i < document.Strokes.length; i++) {
        const stroke = document.Strokes[i];
        if (!selected.has(stroke)) continue;
        removed.push({ Index: i, Stroke: stroke });
        strokes.push(stroke);
      }
    }
    const elements = this.SelectedElements.slice();
    const apply = (): void => {
      document.removeAll(strokes);
      for (const element of elements) element.setPresent(false);
    };
    apply();
    this.recordAction(new ControllerAction(
      'delete',
      apply,
      (): void => {
        document.insertRange(removed);
        // 逆序在场恢复原 z 序（C# DeleteSelection 恢复序）；失效由 Undo/Redo 外层统一一次。
        for (let i = elements.length - 1; i >= 0; i--) {
          elements[i].setPresent(true);
        }
      }
    ));
    this.MarkLayerOrderDirty();
    this.ClearSelection();
  }

  RemoveRecentInk(strokes: InkStroke[]): boolean {
    const document = this.Document;
    const all = document.Strokes;
    const first = all.length - strokes.length;
    if (first < 0 || strokes.length === 0 || this.ActiveStroke !== null ||
      !strokes.every((stroke: InkStroke, index: number) => all[first + index] === stroke)) return false;
    document.removeAll(strokes);
    this.recordAction(new ControllerAction('remove accidental dots',
      (): void => { document.removeAll(strokes); },
      (): void => { document.addRange(strokes); }));
    this.MarkLayerOrderDirty();
    this.invalidate();
    return true;
  }

  /** 直接变换选区（不记历史，调用方自行管理撤销）。 */
  TransformSelection(m: Matrix3x2): void {
    if (this.Selection.length === 0) {
      return;
    }
    for (let i = 0; i < this.Selection.length; i++) {
      transformStroke(this.Selection[i], m, true);
      this.markGeometry(this.Selection[i]);
    }
    this.invalidate();
  }

  /** 供向量/宿主读取的选区框快照。 */
  selectionFrameSummary(display: boolean = false): ControllerFrameSummary {
    const frame = display ? this.displaySelectionFrame() : this.selectionFrame();
    return {
      Bounds: [frame.Bounds.Left, frame.Bounds.Top, frame.Bounds.Right, frame.Bounds.Bottom],
      Transform: matrixToArray(frame.Transform)
    };
  }

  // Use the same frame and fixed view-space rotate offset as hit testing, including live drag previews.
  selectionScreenHandles(display: boolean = false): HandlePoint[] {
    if (!this.HasSelection) return [];
    const frame = display ? this.displaySelectionFrame() : this.selectionFrame();
    if (frame.Bounds.isEmpty()) return [];
    const transform = multiplyMatrix(frame.Transform, this.ViewTransform);
    const width = frame.Bounds.width() * Math.hypot(transform.M11, transform.M12);
    const height = frame.Bounds.height() * Math.hypot(transform.M21, transform.M22);
    const handles: HandlePoint[] = [];
    for (const handle of [SelectionHandle.TopLeft, SelectionHandle.TopRight, SelectionHandle.BottomRight,
      SelectionHandle.BottomLeft, SelectionHandle.Rotate, SelectionHandle.Top, SelectionHandle.Right,
      SelectionHandle.Bottom, SelectionHandle.Left]) {
      if (!handleVisible(handle, width, height)) continue;
      const point = frameHandlePosition(frame, handle, this.ViewTransform);
      handles.push({ X: point.X, Y: point.Y });
      // The four corners still outline selected content while multi-select reserves dragging for regions.
      if (this.multiSelect && handles.length === 4) break;
    }
    return handles;
  }

  private displaySelectionFrame(): OrientedFrame {
    return this.HasAnimatedSelection ? new OrientedFrame(this.selectionBounds(true), identityMatrix()) : this.selectionFrame();
  }

  private selectionFrame(): OrientedFrame {
    // C# SelectionFrame：已移动的非克隆拖拽期间，帧 = 拖拽起点帧 * 预览矩阵。
    if (this._dragMoved && !this._cloneDrag) {
      return new OrientedFrame(
        cloneRect(this._dragFrame.Bounds),
        multiplyMatrix(cloneMatrix(this._dragFrame.Transform), this._selectionPreview)
      );
    }
    if (this.SelectedElements.length > 0) {
      if (!this.Selection.length && this.SelectedElements.length === 1) {
        const element = this.SelectedElements[0].getFrame();
        return new OrientedFrame(cloneRect(element.Bounds), cloneMatrix(element.Transform));
      }
      return new OrientedFrame(this.SelectionBounds, identityMatrix());
    }
    let valid = this._frameStrokes.length === this.Selection.length;
    for (let i = 0; valid && i < this.Selection.length; i++) {
      if (this._frameStrokes[i] !== this.Selection[i] ||
        this._frameVersions[i] !== this.geometryVersion(this.Selection[i])) {
        valid = false;
      }
    }
    if (!valid) {
      let frame: OrientedFrame;
      if (this.Selection.length === 1) {
        frame = this.singleStrokeFrame(this.Selection[0]);
      } else {
        frame = new OrientedFrame(this.SelectionBounds, identityMatrix());
      }
      this.rememberFrame(frame);
    }
    return this._cachedFrame;
  }

  private singleStrokeFrame(stroke: InkStroke): OrientedFrame {
    const data = stroke.exportObjectFrame();
    if (data !== null) {
      return new OrientedFrame(
        new Rect(data[0], data[1], data[2], data[3]),
        matrixFromArray([data[4], data[5], data[6], data[7], data[8], data[9]])
      );
    }
    return new OrientedFrame(stroke.bounds(), identityMatrix());
  }

  private rememberFrame(frame: OrientedFrame): void {
    this._cachedFrame = frame;
    this._frameStrokes = this.Selection.slice();
    this._frameVersions = [];
    for (let i = 0; i < this.Selection.length; i++) {
      this._frameVersions.push(this.geometryVersion(this.Selection[i]));
    }
  }

  /** C# RestoreSelectionFrame：选区成员未变才恢复帧缓存，否则清空缓存。 */
  private restoreSelectionFrame(strokes: InkStroke[], frame: OrientedFrame): void {
    let same = this.Selection.length === strokes.length;
    for (let i = 0; same && i < strokes.length; i++) {
      if (this.Selection[i] !== strokes[i]) {
        same = false;
      }
    }
    if (same) {
      this.rememberFrame(frame);
    } else {
      this._frameStrokes = [];
      this._frameVersions = [];
    }
  }

  private geometryVersion(stroke: InkStroke): number {
    const version = this._geometryVersions.get(stroke);
    return version === undefined ? 0 : version;
  }

  private markGeometry(stroke: InkStroke): void {
    this._geometryVersions.set(stroke, this.geometryVersion(stroke) + 1);
  }

  /** restorePoints 改变了几何：恢复快照并让选区框缓存失效。 */
  private applySnapshotState(targets: InkStroke[], snapshot: InkStroke[]): void {
    applySnapshot(targets, snapshot);
    for (let i = 0; i < targets.length; i++) {
      this.markGeometry(targets[i]);
    }
  }

  private extendSelection(hits: InkStroke[]): void {
    const selected = new Set<InkStroke>(this.Selection);
    for (const stroke of hits) if (!selected.has(stroke)) this.Selection.push(stroke);
  }

  private cloneSelection(): InkStroke[] {
    const clones = this.Selection.map((stroke: InkStroke) => stroke.cloneAsNew());
    rekeyClones(clones, this.NewShapeGroupId);
    return clones;
  }

  // ---- 命令 --------------------------------------------------------------

  private recordAction(action: UndoAction): void {
    if (this.documentHistory === null) {
      this.History.push(action);
      return;
    }
    const document = this.Document;
    const run = (apply: boolean): void => {
      const active = this.Document;
      this.Document = document;
      try {
        if (apply) action.Apply();
        else action.Revert();
      } finally {
        this.Document = active;
      }
    };
    this.History.push(new ControllerAction(action.Name, () => run(true), () => run(false)));
  }

  Undo(): void {
    if (this.CancelAdvancedSelection()) return;
    this.CancelSmartScriptWork();
    if (this.HasPendingShape) { this.CancelShapePreview(); return; }
    this.FlushTouchLift();
    this.SmartScriptMorphs.clear();
    if (this._erasing) this.endErase();
    this.CancelLassoErase();
    this.spacingSelection = null;
    if (this.History.undo()) {
      this.clearSmartScriptRecent();
      this.pruneSelection();
      this.MarkLayerOrderDirty();
      this.invalidate();
    }
  }

  Redo(): void {
    if (this.CancelAdvancedSelection()) return;
    this.CancelSmartScriptWork();
    if (this.HasPendingShape) return;
    this.FlushTouchLift();
    this.SmartScriptMorphs.clear();
    if (this._erasing) this.endErase();
    this.CancelLassoErase();
    this.spacingSelection = null;
    if (this.History.redo()) {
      this.clearSmartScriptRecent();
      this.pruneSelection();
      this.MarkLayerOrderDirty();
      this.invalidate();
    }
  }

  private pruneSelection(): void {
    const kept: InkStroke[] = [];
    let removed = 0;
    for (let i = 0; i < this.Selection.length; i++) {
      if (this.Document.Strokes.indexOf(this.Selection[i]) >= 0) {
        kept.push(this.Selection[i]);
      } else {
        removed += 1;
      }
    }
    this.Selection = kept;
    const keptElements: ISelectionElement[] = [];
    for (let i = 0; i < this.SelectedElements.length; i++) {
      if (this.SelectedElements[i].isPresent()) {
        keptElements.push(this.SelectedElements[i]);
      } else {
        removed += 1;
      }
    }
    this.SelectedElements = keptElements;
    if (removed > 0) {
      this.notifySelectionChanged();
    }
  }

  // ---- D1 层排列系统（C# InkLayers partial） --------------------------------
  // 墨迹+元素统一自后向前 z 序；排列命令单撤销单元；ShapeSource 同组整体移动。

  private _drawingObjects: DrawingObject[] = [];
  private _drawingOrderDirty: boolean = true;
  LayerVersion: number = 0;
  LayersChanged: VoidCallback | null = null;

  get DrawingObjects(): DrawingObject[] {
    if (this._drawingOrderDirty) {
      const objects: DrawingObject[] = [];
      const elements = this.selectableElements();
      for (let i = 0; i < elements.length; i++) {
        if (elements[i].isPresent()) {
          objects.push(new DrawingObject(null, elements[i]));
        }
      }
      const strokes = this.Document.Strokes;
      for (let i = 0; i < strokes.length; i++) {
        objects.push(new DrawingObject(strokes[i], null));
      }
      this._drawingObjects = sortDrawingObjects(objects);
      this._drawingOrderDirty = false;
    }
    return this._drawingObjects;
  }

  /** 文档/元素变动后由宿主或内部路径调用：置脏 + LayerVersion。 */
  MarkLayerOrderDirty(): void {
    this._drawingOrderDirty = true;
    this.LayerVersion += 1;
    if (this.LayersChanged !== null) {
      this.LayersChanged();
    }
  }

  NextLayerOrder(): number {
    return this.allocateLayerOrder(false);
  }

  private allocateLayerOrder(drag: boolean): number {
    const objects = this.DrawingObjects;
    const orders: (number | null)[] = [];
    for (let i = 0; i < objects.length; i++) {
      orders.push(objects[i].LayerOrder);
    }
    const next = nextLayerOrder(orders);
    // 全体重排（存在 null 或接近溢出）时把结果写回对象。
    if (objects.length > 0 && next === objects.length) {
      if (drag) {
        this._dragLayerObjects = objects;
        this._dragLayerOrder = orders;
      }
      for (let i = 0; i < objects.length; i++) {
        objects[i].LayerOrder = i;
      }
    }
    return next;
  }

  private isSelectedObject(item: DrawingObject): boolean {
    if (item.Stroke !== null) {
      return this.Selection.indexOf(item.Stroke) >= 0;
    }
    return item.Element !== null && this.SelectedElements.some((element: ISelectionElement) => element.id() === item.id());
  }

  private isOnActiveInkLayer(item: DrawingObject): boolean {
    return (item.Stroke?.InkLayerIndex ?? 0) === this.ActiveInkLayer;
  }

  /** 自顶向下 z 序命中：元素框含点，或墨迹带宽内（半径 = 6/缩放 + 半笔宽）。 */
  private hitTestDrawingObject(worldX: number, worldY: number): DrawingObject | null {
    const scale = Math.sqrt(Math.abs(determinant(this.ViewTransform)));
    const radius = 6 / Math.max(0.1, scale);
    const objects = this.DrawingObjects;
    for (let i = objects.length - 1; i >= 0; i--) {
      const item = objects[i];
      if (!this.isOnActiveInkLayer(item)) continue;
      if (item.Element !== null) {
        const frame = item.Element.getFrame();
        const local = transformPointByMatrix(invertMatrix(frame.Transform), worldX, worldY);
        if (frame.Bounds.contains(local.X, local.Y)) {
          return item;
        }
      }
      if (item.Stroke !== null) {
        const stroke = this.SmartScriptMorphs.get(item.Stroke) ?? item.Stroke;
        const bounds = stroke.bounds().inflate(radius);
        if (bounds.contains(worldX, worldY)
          && stroke.distanceTo(worldX, worldY) <= radius + stroke.Attributes.BaseWidth / 2) {
          return item;
        }
      }
    }
    return null;
  }

  CanArrangeSelection(action: number): boolean {
    if (!this.HasSelection || action < 0 || action > 3) {
      return false;
    }
    const objects = this.DrawingObjects;
    let sawSelected = false;
    let sawOther = false;
    const forward = action === LayerAction.BringToFront || action === LayerAction.MoveForward;
    for (let i = 0; i < objects.length; i++) {
      const item = objects[i];
      if (!this.isOnActiveInkLayer(item)) continue;
      const selected = this.isSelectedObject(item);
      if (forward && !selected && sawSelected) {
        return true;
      }
      if (!forward && selected && sawOther) {
        return true;
      }
      sawSelected = sawSelected || selected;
      sawOther = sawOther || !selected;
    }
    return false;
  }

  // D1 SetCloneLayerOrder：副本按源对象在 z 序中的出现顺序领取连续新层号（C# 语义）。
  private setCloneLayerOrder(
    sourceStrokes: InkStroke[],
    strokeCopies: InkStroke[],
    sourceElements: ISelectionElement[],
    elementCopies: ISelectionElement[]
  ): void {
    const next = this.allocateLayerOrder(true);
    const copyOf = new Map<string, DrawingObject>();
    for (let i = 0; i < sourceStrokes.length && i < strokeCopies.length; i++) {
      copyOf.set(sourceStrokes[i].Id, new DrawingObject(strokeCopies[i], null));
    }
    for (let i = 0; i < sourceElements.length && i < elementCopies.length; i++) {
      copyOf.set(sourceElements[i].id(), new DrawingObject(null, elementCopies[i]));
    }
    let order = next;
    const objects = this.DrawingObjects;
    for (let i = 0; i < objects.length; i++) {
      const copy = copyOf.get(objects[i].id());
      if (copy !== undefined) {
        copy.LayerOrder = order;
        order += 1;
      }
    }
    // NextLayerOrder used the source ordering. Rebuild hit targets with the new identities.
    this.MarkLayerOrderDirty();
  }

  /** 排列选中对象（置顶/前移/后移/置底），一个可撤销单元；ShapeSource 同组绑定排名。 */
  ArrangeSelection(action: number): void {
    if (this._selectionGesture) {
      this.EndSelectionGesture();
    } else if (this._activeHandle !== SelectionHandle.None) {
      this.EndSelectionDrag();
    }
    if (!this.HasSelection || action < 0 || action > 3) return;
    const objects = this.DrawingObjects.filter((item: DrawingObject) => this.isOnActiveInkLayer(item));
    const ids: string[] = [];
    const orders: (number | null)[] = [];
    const groupIds: (string | null)[] = [];
    const selectedIds: string[] = [];
    for (let i = 0; i < objects.length; i++) {
      const item = objects[i];
      ids.push(item.id());
      orders.push(item.LayerOrder);
      groupIds.push(item.Stroke !== null && item.Stroke.ShapeSource !== null ? item.Stroke.ShapeSource.GroupId : null);
      if (this.isSelectedObject(item)) {
        selectedIds.push(item.id());
      }
    }
    const result = arrangeObjects({ Ids: ids, Orders: orders, SelectedIds: selectedIds, GroupIds: groupIds, Action: action });
    if (result.Order === null) {
      return;
    }
    const before = orders.slice();
    const next = result.Orders.slice();
    const apply = (values: (number | null)[]): void => {
      const present = new Set<string>();
      const current = this.DrawingObjects;
      for (let i = 0; i < current.length; i++) {
        present.add(current[i].id());
      }
      for (let i = 0; i < ids.length; i++) {
        if (present.has(ids[i])) {
          const item = objects[i];
          item.LayerOrder = values[i];
        }
      }
      this._drawingOrderDirty = true;
      this.LayerVersion += 1;
      if (this.LayersChanged !== null) {
        this.LayersChanged();
      }
      this.notifySelectionChanged();
      this.invalidate();
    };
    apply(next);
    this.recordAction(new ControllerAction('arrange selection',
      (): void => apply(next),
      (): void => apply(before)));
  }

  // ---- G3 选区命令（C# Recolor/ScaleWidth/RestoreWidth/TransformSelectionUndoable） ----

  RecolorSelection(color: InkColor): void {
    this.changeSelectionAttributes('selection color', (attributes: StrokeAttributes): void => {
      attributes.Color = color;
    });
  }

  ScaleSelectionWidth(factor: number): void {
    if (!Number.isFinite(factor) || factor <= 0) return;
    this.changeSelectionAttributes('selection width', (attributes: StrokeAttributes): void => {
      const max = attributes.effectiveTaper() === TaperKind.InkWash ? 120 : 60;
      attributes.BaseWidth = Math.min(Math.max(attributes.BaseWidth * factor, 0.5), max);
    });
  }

  RestoreSelectionWidth(): void {
    this.changeSelectionAttributes('selection width restore', (attributes: StrokeAttributes): void => {
      attributes.BaseWidth = attributes.effectiveTaper() === TaperKind.InkWash ?
        this.InkWashWidth : this.CurrentAttributes.BaseWidth;
    });
  }

  private changeSelectionAttributes(name: string, change: (attributes: StrokeAttributes) => void): void {
    const targets = this.Selection.filter((stroke: InkStroke) => !stroke.ShapeSource?.FilledContourLengths?.length);
    if (targets.length === 0) return;
    const before: StrokeAttributes[] = [];
    const after: StrokeAttributes[] = [];
    const widths: number[][] = [];
    let changed = false;
    for (const stroke of targets) {
      const current = stroke.Attributes;
      const updated = current.clone();
      change(updated);
      before.push(current.clone());
      after.push(updated);
      const resize = updated.BaseWidth !== current.BaseWidth;
      widths.push(resize ? stroke.Points.map((p: InkPoint) => p.Width) : []);
      if (resize || !updated.Color.equals(current.Color)) changed = true;
    }
    if (!changed) return;
    this.SmartScriptMorphs.clear();
    const apply = (attributes: StrokeAttributes[], undo: boolean): void => {
      for (let i = 0; i < targets.length; i++) {
        targets[i].Attributes.Color = attributes[i].Color;
        if (before[i].BaseWidth !== after[i].BaseWidth) {
          targets[i].setBaseWidth(attributes[i].BaseWidth, undo ? widths[i] : null);
          this.markGeometry(targets[i]);
        }
      }
      this.Document.touch();
      this.notifySelectionChanged();
      this.invalidate();
    };
    this.recordAction(new ControllerAction(name, (): void => apply(after, false), (): void => apply(before, true)));
    apply(after, false);
  }

  /** Uses the center of the selection bounds and keeps the stored pen widths. */
  TransformSelectionAroundCenter(matrix: Matrix3x2, name: string): boolean {
    if (!this.HasSelection || this.inkEditInProgress() || matrixEquals(matrix, identityMatrix()) ||
      this.Selection.some((stroke: InkStroke): boolean => stroke.InkLayerIndex !== this.ActiveInkLayer) ||
      this.SelectedElements.some((item: ISelectionElement): boolean => !item.isPresent()) ||
      !matrixToArray(matrix).every(Number.isFinite) || Math.abs(determinant(matrix)) < 1e-8) return false;
    const bounds = this.SelectionBounds;
    if (bounds.isEmpty()) return false;
    const x = bounds.centerX();
    const y = bounds.centerY();
    this.CancelSmartScriptWork();
    this.TransformSelectionUndoable(multiplyMatrix(multiplyMatrix(createTranslationMatrix(-x, -y), matrix),
      createTranslationMatrix(x, y)), name, false);
    return true;
  }

  /** 对选区应用矩阵（可选随缩放改笔宽），一个可撤销单元；元素同步变换。 */
  TransformSelectionUndoable(matrix: Matrix3x2, name: string, scaleWidth: boolean = true): void {
    if (!this.HasSelection) {
      return;
    }
    this.SmartScriptMorphs.clear();
    const strokes = this.Selection.slice();
    const elements = this.SelectedElements.slice();
    const beforeFrame = this.selectionFrame();
    const before = this.cloneStrokes(strokes);
    const beforeElements: ElementSnapshot[] = [];
    for (let i = 0; i < elements.length; i++) {
      beforeElements.push(elements[i].capture());
    }
    for (let i = 0; i < strokes.length; i++) {
      transformStroke(strokes[i], matrix, scaleWidth);
      this.markGeometry(strokes[i]);
    }
    for (let i = 0; i < elements.length; i++) {
      elements[i].transform(matrix);
    }
    const after = this.cloneStrokes(strokes);
    const afterElements: ElementSnapshot[] = [];
    for (let i = 0; i < elements.length; i++) {
      afterElements.push(elements[i].capture());
    }
    const afterFrame = new OrientedFrame(beforeFrame.Bounds, multiplyMatrix(beforeFrame.Transform, matrix));
    this.rememberFrame(afterFrame);
    const restore = (state: InkStroke[], elementState: ElementSnapshot[], frame: OrientedFrame): void => {
      this.applySnapshotState(strokes, state);
      for (let i = 0; i < elements.length; i++) {
        elements[i].restore(elementState[i]);
      }
      this.restoreSelectionFrame(strokes, frame);
      this.Document.touch();
      this.notifySelectionChanged();
      this.invalidate();
    };
    this.recordAction(new ControllerAction(
      name,
      (): void => restore(after, afterElements, afterFrame),
      (): void => restore(before, beforeElements, beforeFrame)
    ));
    this.Document.touch();
    this.notifySelectionChanged();
    this.invalidate();
  }

  Clear(): void {
    this.FlushTouchLift();
    if (this._erasing) this.endErase();
    this.ClearLaser();
    this.CancelLassoErase();
    this.ClearSelection();
    if (this.HasPendingShape || this._shapeDragStart.size > 0) this.CancelShapePreview();
    if (this.Document.Count === 0) {
      return;
    }
    const removed = this.Document.Strokes.filter((stroke: InkStroke) => stroke.InkLayerIndex === this.ActiveInkLayer);
    if (removed.length === 0) return;
    this.Document.removeAll(removed);
    this.recordAction(new ControllerAction(
      'clear',
      (): void => {
        this.Document.removeAll(removed);
      },
      (): void => {
        this.Document.addRange(removed);
      }
    ));
    this.invalidate();
  }

  Delete(): void {
    this.DeleteSelection();
  }

  // ---- 套索擦（G1，C# BeginLassoErase/AppendLassoPoint/CommitLassoErase/CancelLassoErase） ----

  get IsLassoErasing(): boolean {
    return this._lassoErasing;
  }

  get LassoPath(): LassoPoint[] {
    return this._lassoPath;
  }

  get LassoVisualBounds(): Rect {
    return this._lassoErasing ? this._lassoBounds.inflate(4) : Rect.empty();
  }

  private beginLassoErase(p: PointerSample): void {
    this._lassoPath = [];
    this._lassoPointerId = p.Id;
    this._lassoViewAtStart = this.ViewTransform;
    this._lassoBounds = new Rect(p.X, p.Y, p.X, p.Y);
    this._lassoErasing = true;
    this.appendLassoPoint(p.X, p.Y, true);
  }

  private appendLassoPoint(x: number, y: number, final: boolean = false): void {
    if (!Number.isFinite(x) || !Number.isFinite(y)) {
      return;
    }
    if (this._lassoPath.length > 0) {
      const last = this._lassoPath[this._lassoPath.length - 1];
      const dx = x - last.X;
      const dy = y - last.Y;
      if (dx * dx + dy * dy < (final ? 0.001 : 4)) {
        return;
      }
    }
    // 超长手势限内存与路径渲染量：保序抽稀（隔点保留）。
    if (this._lassoPath.length >= 4096) {
      const thinned: LassoPoint[] = [this._lassoPath[0]];
      for (let i = 2; i < this._lassoPath.length; i += 2) {
        thinned.push(this._lassoPath[i]);
      }
      this._lassoPath = thinned;
    }
    this._lassoPath.push({ X: x, Y: y });
    this._lassoBounds = new Rect(
      Math.min(this._lassoBounds.Left, x), Math.min(this._lassoBounds.Top, y),
      Math.max(this._lassoBounds.Right, x), Math.max(this._lassoBounds.Bottom, y));
    this.invalidate();
  }

  private commitLassoErase(): void {
    const lasso = new LassoGeometry(this._lassoPath.slice());
    const view = this._lassoViewAtStart;
    // 文档通知可渲染已提交帧之前，先清瞬态路径。
    this._lassoErasing = false;
    this._lassoPointerId = -1;
    this._lassoPath = [];
    this._lassoBounds = Rect.empty();
    if (lasso.IsValid) {
      const removed: { Index: number; Stroke: InkStroke }[] = [];
      const strokes = this.Document.Strokes;
      const direct = strokes.filter((stroke: InkStroke) =>
        stroke.InkLayerIndex === this.ActiveInkLayer && lasso.IntersectsStroke(stroke, view));
      const hits = new Set<InkStroke>(expandGroups(strokes, direct, true));
      for (let i = 0; i < strokes.length; i++) {
        if (hits.has(strokes[i])) {
          removed.push({ Index: i, Stroke: strokes[i] });
        }
      }
      // G2：套索同时擦命中的元素（定向框相交；整体在框内也算命中）。
      const elements: ISelectionElement[] = [];
      const selectable = this.editableLayerElements();
      for (let i = 0; i < selectable.length; i++) {
        const element = selectable[i];
        if (element.isPresent() && lasso.IntersectsFrame(element.getFrame(), view)) {
          elements.push(element);
        }
      }
      if (removed.length > 0 || elements.length > 0) {
        const removedStrokes: InkStroke[] = [];
        for (let i = 0; i < removed.length; i++) {
          removedStrokes.push(removed[i].Stroke);
        }
        const apply = (): void => {
          this.Document.removeAll(removedStrokes);
          for (let i = 0; i < elements.length; i++) {
            elements[i].setPresent(false);
          }
        };
        const restore = (): void => {
          this.Document.insertRange(removed);
          // 逆序在场恢复原 z 序。
          for (let i = elements.length - 1; i >= 0; i--) {
            elements[i].setPresent(true);
          }
        };
        apply();
        this.recordAction(new ControllerAction('lasso erase', apply, restore));
        this.pruneSelection();
        this.MarkLayerOrderDirty();
      }
    }
    this.invalidate();
  }

  CancelLassoErase(): void {
    if (!this._lassoErasing) {
      return;
    }
    this._lassoErasing = false;
    this._lassoPointerId = -1;
    this._lassoPath = [];
    this._lassoBounds = Rect.empty();
    this.invalidate();
  }

  private cancelTouchInk(): void {
    // 只取消触摸指针产生的 live stroke，不动笔/鼠标。
    const ids = this._touchOrder.slice();
    for (let i = 0; i < ids.length; i++) {
      this.removeLive(ids[i]);
    }
  }

  private tryGetTouchPair(): PointerSample[] | null {
    const result: PointerSample[] = [];
    for (let i = 0; i < this._touchOrder.length && result.length < 2; i++) {
      const sample = this._touches.get(this._touchOrder[i]);
      if (sample !== undefined) {
        result.push(sample);
      }
    }
    if (result.length < 2) {
      return null;
    }
    return result;
  }

  Dispose(): void {
    this.clearTouchLift();
    this.ResetCalibratedPalm();
    this.ResetBoardViewportPinch();
    this.ClearLaser(false);
    this._panPointerId = null;
    this._live.clear();
    this._liveIds = [];
    this._touches.clear();
    this._touchOrder = [];
    this.Selection = [];
    this._frameStrokes = [];
    this._frameVersions = [];
    this.resetShapeState(false);
    this.resetRegionSelection();
  }

  // ---- 内部事件/集合辅助 -------------------------------------------------

  private touchDown(p: PointerSample): void {
    if (!this._touches.has(p.Id)) {
      this._touchOrder.push(p.Id);
    }
    this._touches.set(p.Id, p);
  }

  private removeTouchId(id: number): void {
    this._touches.delete(id);
    const index = this._touchOrder.indexOf(id);
    if (index >= 0) {
      this._touchOrder.splice(index, 1);
    }
  }

  private removeLive(id: number): void {
    this._live.delete(id);
    this._lineEndpoints.delete(id);
    this._strokeStartTimes.delete(id);
    const index = this._liveIds.indexOf(id);
    if (index >= 0) {
      this._liveIds.splice(index, 1);
    }
    if (this.heldBoardInk?.pointer === id) this.CancelHeldRecognition(false);
  }

  private pointerTime(p: PointerSample): number {
    if (Number.isFinite(p.TimeMs)) {
      return p.TimeMs;
    }
    return this._timeSource();
  }

  private invalidate(): void {
    this.InvalidationCount += 1;
    if (this.Invalidated !== null) {
      this.Invalidated();
    }
  }

  private notifySelectionChanged(): void {
    this.CancelAdvancedSelection(false);
    this.CancelSmartScriptWork();
    this.SelectionChangedCount += 1;
    if (this.SelectionChanged !== null) {
      this.SelectionChanged();
    }
  }

  private notifyToolChanged(): void {
    this.CancelSmartScriptWork();
    this.ToolChangedCount += 1;
    if (this.ToolChanged !== null) {
      this.ToolChanged();
    }
  }
}

function matrixEqualsValue(a: Matrix3x2, b: Matrix3x2): boolean {
  return a.M11 === b.M11 && a.M12 === b.M12 && a.M21 === b.M21 &&
    a.M22 === b.M22 && a.M31 === b.M31 && a.M32 === b.M32;
}

function applySnapshot(targets: InkStroke[], snapshot: InkStroke[]): void {
  for (let i = 0; i < targets.length && i < snapshot.length; i++) {
    targets[i].restorePoints(snapshot[i].Points);
    targets[i].Attributes.BaseWidth = snapshot[i].Attributes.BaseWidth;
    targets[i].Attributes.NibRotation = snapshot[i].Attributes.NibRotation;
    targets[i].ShapeSource = snapshot[i].ShapeSource;
    targets[i].InkWash = snapshot[i].InkWash;
    targets[i].InkWashSeed = snapshot[i].InkWashSeed;
    const data = snapshot[i].exportObjectFrame();
    if (data !== null) {
      targets[i].importObjectFrame(data);
    } else {
      const bounds = targets[i].bounds();
      if (!bounds.isEmpty()) {
        targets[i].importObjectFrame([
          bounds.Left, bounds.Top, bounds.Right, bounds.Bottom,
          1, 0, 0, 1, 0, 0
        ]);
      }
    }
  }
}

// ---- 黄金向量场景驱动 ----------------------------------------------------

function scenarioPointer(pointer: ScenarioPointer | undefined): PointerSample {
  if (pointer === undefined) {
    throw new Error('controller scenario: pointer missing');
  }
  const pressure = pointer.Pressure === undefined ? 0.5 : pointer.Pressure;
  const contactWidth = pointer.ContactWidth === undefined ? 0 : pointer.ContactWidth;
  const contactHeight = pointer.ContactHeight === undefined ? 0 : pointer.ContactHeight;
  const timeMs = pointer.TimeMs === undefined ? 0 : pointer.TimeMs;
  return new PointerSample(
    pointer.Id, pointer.X, pointer.Y, pressure, contactWidth, contactHeight,
    pointer.Kind, timeMs, pointer.Shift === true, pointer.Control === true
  );
}

function scenarioSeedStroke(seed: ScenarioSeed): InkStroke {
  const attributes = new StrokeAttributes();
  attributes.Color = InkColor.black();
  attributes.BaseWidth = 3;
  attributes.TaperKind = TaperKind.Tail;
  if (seed.Attributes !== undefined) {
    const input = seed.Attributes;
    attributes.Color = InkColor.fromPackedArgb(input.ColorPacked);
    attributes.BaseWidth = input.BaseWidth;
    attributes.IsHighlighter = input.IsHighlighter;
    attributes.HighlighterAlpha = input.HighlighterAlpha;
    attributes.TaperKind = input.TaperKind as TaperKind;
  }
  const stroke = new InkStroke(attributes);
  const points: InkPoint[] = [];
  for (let i = 0; i < seed.Points.length; i++) {
    const p = seed.Points[i];
    const pressure = p.Pressure === undefined ? 0.5 : p.Pressure;
    const width = p.Width === undefined ? 0 : p.Width;
    const timeMs = p.TimeMs === undefined ? 0 : p.TimeMs;
    points.push(new InkPoint(p.X, p.Y, pressure, width, timeMs));
  }
  stroke.restorePoints(points);
  if (seed.IsCompleted === true) {
    stroke.complete();
  }
  return stroke;
}

function applyScenarioInitial(controller: InkController, initial: ScenarioInitial): void {
  if (initial.Tool !== undefined) {
    controller.Tool = initial.Tool as InkTool;
  }
  if (initial.ShapeKind !== undefined) {
    controller.ShapeKind = initial.ShapeKind as ShapeKind;
  }
  if (initial.EraserMode !== undefined) {
    controller.EraserMode = initial.EraserMode as InkEraserMode;
  }
  if (initial.EraserRadius !== undefined) {
    controller.EraserRadius = initial.EraserRadius;
  }
  if (initial.ViewTransform !== undefined && initial.ViewTransform.length >= 6) {
    controller.ViewTransform = matrixFromArray(initial.ViewTransform);
  }
  if (initial.ViewCenter !== undefined && initial.ViewCenter.length >= 2) {
    controller.ViewCenter = new Point2(initial.ViewCenter[0], initial.ViewCenter[1]);
  }
  if (initial.MultiTouchEnabled !== undefined) {
    controller.MultiTouchEnabled = initial.MultiTouchEnabled;
  }
  if (initial.PalmErases !== undefined) {
    controller.PalmErases = initial.PalmErases;
  }
  if (initial.RecognizeShapes !== undefined) {
    controller.RecognizeShapes = initial.RecognizeShapes;
  }
  if (initial.GesturesTargetSelection !== undefined) {
    controller.GesturesTargetSelection = initial.GesturesTargetSelection;
  }
  if (initial.CloneMode !== undefined) {
    controller.CloneMode = initial.CloneMode;
  }
  if (initial.StickyShape !== undefined) {
    controller.StickyShape = initial.StickyShape;
  }
  if (initial.HyperbolaAsymptoteOption !== undefined) {
    controller.HyperbolaAsymptoteOption = initial.HyperbolaAsymptoteOption;
  }
  if (initial.AskRemoveAsymptotes !== undefined) {
    if (initial.AskRemoveAsymptotes === null) {
      controller.AskRemoveAsymptotes = null;
    } else {
      const answer = initial.AskRemoveAsymptotes;
      controller.AskRemoveAsymptotes = (): boolean => answer;
    }
  }
  if (initial.TransformCenterOption !== undefined) {
    controller.TransformCenterOption = initial.TransformCenterOption;
  }
  const zoom = initial.AllowZoom === undefined ? true : initial.AllowZoom;
  const translate = initial.AllowTranslate === undefined ? true : initial.AllowTranslate;
  const rotate = initial.AllowRotation === undefined ? false : initial.AllowRotation;
  controller.ConfigureGestures(zoom, translate, rotate);
  if (initial.CurrentAttributes !== undefined) {
    const input = initial.CurrentAttributes;
    controller.CurrentAttributes.Color = InkColor.fromPackedArgb(input.ColorPacked);
    controller.CurrentAttributes.BaseWidth = input.BaseWidth;
    controller.CurrentAttributes.IsHighlighter = input.IsHighlighter;
    controller.CurrentAttributes.HighlighterAlpha = input.HighlighterAlpha;
    controller.CurrentAttributes.TaperKind = input.TaperKind as TaperKind;
  }
  if (initial.Palm !== undefined) {
    const palm = initial.Palm;
    if (palm.Advanced !== undefined) {
      if (palm.Advanced === null) {
        controller.Palm.Advanced = null;
      } else {
        const advanced: ScenarioAdvanced = palm.Advanced;
        controller.Palm.Advanced = {
          isSpecialScreen: advanced.isSpecialScreen,
          isQuadIR: advanced.isQuadIR,
          touchMultiplier: advanced.touchMultiplier,
          nibModeBoundsWidth: advanced.nibModeBoundsWidth,
          fingerModeBoundsWidth: advanced.fingerModeBoundsWidth,
          nibModeBoundsWidthThresholdValue: advanced.nibModeBoundsWidthThresholdValue,
          fingerModeBoundsWidthThresholdValue: advanced.fingerModeBoundsWidthThresholdValue,
          nibModeBoundsWidthEraserSize: advanced.nibModeBoundsWidthEraserSize,
          fingerModeBoundsWidthEraserSize: advanced.fingerModeBoundsWidthEraserSize
        };
      }
    }
    if (palm.NibMode !== undefined) {
      controller.Palm.NibMode = palm.NibMode;
    }
    if (palm.ForceEraser !== undefined) {
      controller.Palm.ForceEraser = palm.ForceEraser;
    }
    if (palm.ForcePointEraser !== undefined) {
      controller.Palm.ForcePointEraser = palm.ForcePointEraser;
    }
    if (palm.PptGestureEligible !== undefined) {
      controller.Palm.PptGestureEligible = palm.PptGestureEligible;
    }
    if (palm.PalmContactThreshold !== undefined) {
      controller.Palm.PalmContactThreshold = palm.PalmContactThreshold;
    }
    if (palm.PenHasPriority !== undefined) {
      controller.Palm.PenHasPriority = palm.PenHasPriority;
    }
  }
}

function applyScenarioOp(controller: InkController, op: ScenarioOp): void {
  const name = op.Op;
  if (name === 'down') {
    controller.onPointerDown(scenarioPointer(op.Pointer));
  } else if (name === 'move') {
    controller.onPointerMove(scenarioPointer(op.Pointer));
  } else if (name === 'up') {
    controller.onPointerUp(scenarioPointer(op.Pointer));
  } else if (name === 'cancel') {
    controller.onPointerCanceled(scenarioPointer(op.Pointer));
  } else if (name === 'seed') {
    if (op.Stroke === undefined) {
      throw new Error('controller scenario: seed stroke missing');
    }
    controller.Document.add(scenarioSeedStroke(op.Stroke));
  } else if (name === 'undo') {
    controller.Undo();
  } else if (name === 'redo') {
    controller.Redo();
  } else if (name === 'clear') {
    controller.Clear();
  } else if (name === 'deleteSelection') {
    controller.DeleteSelection();
  } else if (name === 'clearSelection') {
    controller.ClearSelection();
  } else if (name === 'selectAll') {
    controller.SelectAll();
  } else if (name === 'selectIndex') {
    const value = op.Value === undefined ? -1 : op.Value;
    controller.Selection.push(controller.Document.Strokes[value]);
  } else if (name === 'setTool') {
    controller.Tool = (op.Value === undefined ? 0 : op.Value) as InkTool;
  } else if (name === 'setEraserMode') {
    controller.EraserMode = (op.Value === undefined ? 0 : op.Value) as InkEraserMode;
  } else if (name === 'setShapeKind') {
    controller.ShapeKind = (op.Value === undefined ? 0 : op.Value) as ShapeKind;
  } else if (name === 'selectShape') {
    controller.SelectShape((op.Value === undefined ? 0 : op.Value) as ShapeKind, op.Flag === true);
  } else if (name === 'setCloneMode') {
    controller.CloneMode = op.Flag === true;
  } else if (name === 'configureGestures') {
    controller.ConfigureGestures(op.Zoom === true, op.Translate === true, op.Rotate === true);
  } else {
    throw new Error('controller scenario: unknown op ' + name);
  }
}

function scenarioSelectionIndices(controller: InkController): number[] {
  const result: number[] = [];
  for (let i = 0; i < controller.Selection.length; i++) {
    result.push(controller.Document.Strokes.indexOf(controller.Selection[i]));
  }
  return result;
}

function scenarioTrace(controller: InkController, inv: number, selCh: number, toolCh: number, slides: number): ControllerTraceStep {
  const doc: number[] = [];
  const docFirst: number[][] = [];
  for (let i = 0; i < controller.Document.Strokes.length; i++) {
    const stroke = controller.Document.Strokes[i];
    doc.push(stroke.Count);
    if (stroke.Count > 0) {
      docFirst.push([stroke.Points[0].X, stroke.Points[0].Y]);
    } else {
      docFirst.push([]);
    }
  }
  return {
    Doc: doc,
    DocFirst: docFirst,
    Live: controller.LiveStrokes.length,
    Preview: controller.ShapePreview.length,
    Sel: scenarioSelectionIndices(controller),
    Undo: controller.History.UndoCount,
    Redo: controller.History.RedoCount,
    Tool: controller.Tool,
    View: matrixToArray(controller.ViewTransform),
    Inv: inv,
    SelCh: selCh,
    ToolCh: toolCh,
    Slides: slides
  };
}

function scenarioFinal(controller: InkController): ControllerFinalState {
  const strokes: ControllerStrokeSummary[] = [];
  for (let i = 0; i < controller.Document.Strokes.length; i++) {
    const stroke = controller.Document.Strokes[i];
    const points: number[][] = [];
    for (let p = 0; p < stroke.Points.length; p++) {
      const point = stroke.Points[p];
      points.push([point.X, point.Y, point.Pressure, point.Width, point.TimeMs]);
    }
    strokes.push({
      Points: points,
      BaseWidth: stroke.Attributes.BaseWidth,
      ColorPacked: stroke.Attributes.Color.packedArgb(),
      IsHighlighter: stroke.Attributes.IsHighlighter,
      HighlighterAlpha: stroke.Attributes.HighlighterAlpha,
      TaperKind: stroke.Attributes.TaperKind,
      IsRecognizedShape: stroke.IsRecognizedShape,
      IsCompleted: stroke.IsCompleted
    });
  }
  const bounds = controller.SelectionBounds;
  const frame = controller.selectionFrameSummary();
  return {
    Strokes: strokes,
    Sel: scenarioSelectionIndices(controller),
    Tool: controller.Tool,
    EraserMode: controller.EraserMode,
    CloneMode: controller.CloneMode,
    View: matrixToArray(controller.ViewTransform),
    ViewCenter: [controller.ViewCenter.X, controller.ViewCenter.Y],
    Undo: controller.History.UndoCount,
    Redo: controller.History.RedoCount,
    SelectionBounds: [bounds.Left, bounds.Top, bounds.Right, bounds.Bottom],
    SelectionFrame: frame
  };
}

/**
 * 黄金向量入口：执行与 C# ControllerVectors 相同的场景，返回逐步 trace 与最终状态。
 * 两侧共同消费 parity/vectors/controller.json。
 */
export function runControllerScenario(scenario: ControllerScenario): ControllerScenarioResult {
  const controller = new InkController();
  let inv = 0;
  let selCh = 0;
  let toolCh = 0;
  const slides: boolean[] = [];
  controller.Invalidated = (): void => {
    inv += 1;
  };
  controller.SelectionChanged = (): void => {
    selCh += 1;
  };
  controller.ToolChanged = (): void => {
    toolCh += 1;
  };
  controller.SlideFlipRequested = (next: boolean): void => {
    slides.push(next);
  };

  applyScenarioInitial(controller, scenario.Initial);
  const trace: ControllerTraceStep[] = [];
  for (let i = 0; i < scenario.Ops.length; i++) {
    applyScenarioOp(controller, scenario.Ops[i]);
    trace.push(scenarioTrace(controller, inv, selCh, toolCh, slides.length));
  }
  const finalState = scenarioFinal(controller);
  controller.Dispose();
  return { Trace: trace, Final: finalState, SlideFlips: slides };
}
