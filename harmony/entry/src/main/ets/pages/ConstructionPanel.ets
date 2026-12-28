import { InkPoint, Matrix3x2, t, transformPointByMatrix } from '@inkcanvas/core';
import { IconGlyph, WindowsGlyph } from '@inkcanvas/controls';
import { ConstructionPoint, ConstructionShape, GeometryConstruction, constructionNumber, constructionShapePaths,
  constructionPlacement, newConstruction, solveConstruction } from './GeometryConstruction';
import { ConstructionHistory, appendConstruction, constructionInputs, constructionOperand, constructionPosition,
  copyConstruction, hitConstructionPoint, moveConstructionPoint } from './ConstructionEditor';
import { ConstructionFrameQueue, ConstructionPinch, constructionCompactLabels, constructionDockWidth, constructionGridStep, constructionPanelPadding,
  constructionQuickTileWidth, constructionSideDock, constructionStacksCoordinates, constructionTrayHeight, constructionTrayOverlays,
  hitConstructionShape, resizeConstructionViewport,
  zoomConstructionViewport } from './ConstructionViewport';
import type { ConstructionTouch } from './ConstructionViewport';
import type { ConstructionSolution } from './ConstructionSolver';
import { ConstructionToolIcon } from './ConstructionToolIcon';
import { DocumentFrame } from './DocumentFrame';

const QUICK_CONSTRUCTION_TOOLS: string[] = ['moveSelect', 'point', 'segment', 'line', 'circle', 'polygon'];
const CONSTRUCTION_TABS: string[] = ['viewAlgebra', 'viewTools', 'viewProperties'];
const CONSTRUCTION_TAB_GLYPHS: number[] = [WindowsGlyph.Calculator, WindowsGlyph.Tools, WindowsGlyph.Settings];
const CONSTRUCTION_TAB_SYMBOLS: string[] = ['calculator', '', 'gearshape'];
const TOOL_GROUPS: string[][] = [
  ['moveSelect', 'point', 'midpoint', 'intersect', 'closestPoint', 'segment', 'line', 'ray', 'vector'],
  ['parallel', 'perpendicular', 'perpendicularBisector', 'angleBisector'],
  ['polygon'],
  ['circle', 'threePointCircle']
];
const TOOL_GROUP_LABELS: string[] = [
  'groupPointsAndDrawing', 'groupLinesAndFunctions', 'groupPolygons', 'groupCirclesAndConics'
];

@Component
export struct ConstructionPanel {
  @Prop @Watch('reload') original: GeometryConstruction = newConstruction();
  @Prop @Watch('draw') dark: boolean = false;
  @Prop editing: boolean = false;
  @Prop busy: boolean = false;
  @Prop viewWidth: number = 800;
  @Prop viewHeight: number = 640;
  @Prop error: string = '';
  onClose: () => void = () => {};
  onImport: () => void = () => {};
  onExport: (model: GeometryConstruction) => void = () => {};
  onApply: (model: GeometryConstruction) => void = () => {};
  @State model: GeometryConstruction = newConstruction();
  @State tool: string = 'moveSelect';
  @State active: string = '';
  @State picked: string[] = [];
  @State warning: string = '';
  @State xText: string = '';
  @State yText: string = '';
  @State canUndo: boolean = false;
  @State canRedo: boolean = false;
  @State unresolved: number = 0;
  @State private dockTab: string = 'viewAlgebra';
  @State private dockOpen: boolean = true;
  @State private phoneTray: boolean = false;
  @State private fileActions: boolean = false;
  @State private showGrid: boolean = true;
  @State private showAxes: boolean = true;
  private context: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private history: ConstructionHistory = new ConstructionHistory();
  private placement: Matrix3x2 = new Matrix3x2();
  private ready: boolean = false;
  private beforeDrag: GeometryConstruction | null = null;
  private drag: string = '';
  private lastX: number = 0;
  private lastY: number = 0;
  private pinch: ConstructionPinch = new ConstructionPinch();
  private trackpadScale: number = 1;
  private pan: boolean = false;
  private canvasWidth: number = 0;
  private canvasHeight: number = 0;
  private draft: GeometryConstruction | null = null;
  private pointer: number = -1;
  private downX: number = 0;
  private downY: number = 0;
  private downLabel: string = '';
  private cancelTap: boolean = false;
  private frames: ConstructionFrameQueue = new ConstructionFrameQueue((run: () => void) => {
    this.getUIContext().postFrameCallback(new DocumentFrame(run));
  }, () => { this.applyDrag(); this.draw(); });
  private pendingDrag: number[] | null = null;
  private dragOffsetX: number = 0;
  private dragOffsetY: number = 0;
  private solvedModel: GeometryConstruction | null = null;
  private solved: ConstructionSolution | null = null;

  aboutToAppear(): void { this.reload(); }

  aboutToDisappear(): void {
    this.frames.reset();
    this.pendingDrag = null;
    this.solvedModel = null;
    this.solved = null;
  }

  private reload(): void {
    this.frames.reset();
    this.pendingDrag = null;
    this.pointer = -1;
    this.beforeDrag = null;
    this.drag = '';
    this.pan = false;
    this.cancelTap = false;
    this.pinch.reset();
    this.trackpadScale = 1;
    this.history = new ConstructionHistory();
    this.tool = 'moveSelect';
    this.update(copyConstruction(this.original), this.original.points.find((p: ConstructionPoint): boolean => !p.inputs.length)?.label ?? '');
    this.fit();
  }

  private update(model: GeometryConstruction, label: string = ''): void {
    this.model = model;
    this.draft = null;
    this.warning = '';
    this.picked = [];
    this.canUndo = this.history.canUndo();
    this.canRedo = this.history.canRedo();
    this.select(label);
  }

  private select(label: string): void {
    this.active = label;
    const point = this.activePoint();
    this.xText = point?.x.toString() ?? '';
    this.yText = point?.y.toString() ?? '';
    this.draw();
  }

  private activePoint(): ConstructionPoint | undefined {
    return this.model.points.find((point: ConstructionPoint): boolean => point.label === this.active);
  }

  private activeShape(): ConstructionShape | undefined {
    return this.model.shapes.find((shape: ConstructionShape): boolean => shape.label === this.active);
  }

  private coordinatesValid(): boolean {
    if (this.activePoint()?.inputs.length !== 0) return true;
    return constructionNumber(this.xText) !== undefined && constructionNumber(this.yText) !== undefined;
  }

  private commitCoordinates(): boolean {
    const point = this.activePoint();
    if (!point || point.inputs.length > 0) return true;
    const x = constructionNumber(this.xText);
    const y = constructionNumber(this.yText);
    if (x === undefined || y === undefined) return false;
    if (x !== point.x || y !== point.y) {
      const model = copyConstruction(this.model);
      const updated = model.points.find((p: ConstructionPoint): boolean => p.label === this.active);
      if (updated) {
        updated.x = x;
        updated.y = y;
        this.history.push(this.model);
        this.update(model, point.label);
      }
    }
    return true;
  }

  private fit(): void {
    if (!this.ready || this.context.width <= 0 || this.context.height <= 0) return;
    this.placement = constructionPlacement(this.model, this.context.width, this.context.height, 0.72);
    this.canvasWidth = this.context.width;
    this.canvasHeight = this.context.height;
    this.draw();
  }

  private resizeCanvas(): void {
    const width = this.context.width;
    const height = this.context.height;
    if (!this.ready || width <= 0 || height <= 0) return;
    if (this.canvasWidth === 0 || this.canvasHeight === 0) {
      this.fit();
      return;
    }
    this.placement = resizeConstructionViewport(this.placement, this.canvasWidth, this.canvasHeight, width, height);
    this.canvasWidth = width;
    this.canvasHeight = height;
    this.draw();
  }

  private solution(model: GeometryConstruction): ConstructionSolution {
    if (this.solvedModel === model && this.solved !== null) return this.solved;
    const solved = solveConstruction(model);
    this.solvedModel = model;
    this.solved = solved;
    return solved;
  }

  private drawNextFrame(): void {
    if (this.ready) this.frames.request();
  }

  private draw(): void {
    if (!this.ready) return;
    const ctx = this.context;
    const working = this.draft ?? this.model;
    const state = this.solution(working);
    this.unresolved = state.unresolved + working.skipped;
    ctx.clearRect(0, 0, ctx.width, ctx.height);
    const unit = constructionGridStep(this.placement.M11);
    const step = unit * this.placement.M11;
    if (this.showGrid && step >= 12 && step < 2000) {
      ctx.beginPath();
      for (let x = this.placement.M31 % step; x <= ctx.width; x += step) {
        ctx.moveTo(x, 0);
        ctx.lineTo(x, ctx.height);
      }
      for (let y = this.placement.M32 % step; y <= ctx.height; y += step) {
        ctx.moveTo(0, y);
        ctx.lineTo(ctx.width, y);
      }
      ctx.strokeStyle = this.dark ? '#333A48' : '#E5ECF5';
      ctx.lineWidth = 1;
      ctx.stroke();
    }
    if (this.showAxes) this.drawAxes(step, unit);
    ctx.lineWidth = 2;
    ctx.lineJoin = 'round';
    ctx.lineCap = 'round';
    for (const shape of working.shapes) {
      const path = state.paths.get(shape.label);
      if (!shape.visible || path === undefined) continue;
      const selected = shape.label === this.active || this.picked.includes(shape.label);
      ctx.strokeStyle = selected ? (this.dark ? '#FFC272' : '#A74500') : this.dark ? '#C5D7EF' : '#20354F';
      ctx.lineWidth = selected ? 3 : 2;
      const origin = transformPointByMatrix(this.placement, path.vertices[0].X, path.vertices[0].Y);
      const extent = Math.hypot(ctx.width + Math.abs(origin.X), ctx.height + Math.abs(origin.Y)) / this.placement.M11;
      for (const part of constructionShapePaths(path, extent)) {
        this.drawPath(part);
        if (path.kind === 'polygon') {
          ctx.fillStyle = this.dark ? 'rgba(93,181,237,0.13)' : 'rgba(0,103,192,0.08)';
          ctx.fill();
        }
        ctx.stroke();
      }
    }
    const pickedPoints: InkPoint[] = [];
    for (const label of this.picked) {
      const value = state.points.get(label);
      if (value !== undefined) pickedPoints.push(value);
    }
    if (pickedPoints.length > 1 && (this.tool === 'polygon' || this.tool === 'threePointCircle' || this.tool === 'angleBisector')) {
      ctx.setLineDash([5, 4]);
      ctx.lineWidth = 1.5;
      ctx.strokeStyle = this.dark ? '#FFC272' : '#A74500';
      this.drawPath(pickedPoints);
      ctx.stroke();
      ctx.setLineDash([]);
    }
    ctx.font = 'bold 13vp sans-serif';
    for (const point of working.points) {
      const value = state.points.get(point.label);
      if (!value || !point.visible) continue;
      const p = transformPointByMatrix(this.placement, value.X, value.Y);
      const selected = point.label === this.active || this.picked.includes(point.label);
      ctx.fillStyle = selected ? (this.dark ? '#FFC272' : '#BC4F00') :
        point.inputs.length === 0 ? (this.dark ? '#8BBFFF' : '#0067C0') : (this.dark ? '#79D3CA' : '#08786F');
      ctx.beginPath();
      ctx.arc(p.X, p.Y, selected ? 6 : 4.5, 0, Math.PI * 2);
      ctx.fill();
      ctx.fillText(point.label.slice(0, 14), p.X + 8, p.Y - 8);
    }
  }

  private drawPath(points: InkPoint[]): void {
    this.context.beginPath();
    for (let index = 0; index < points.length; index++) {
      const point = transformPointByMatrix(this.placement, points[index].X, points[index].Y);
      if (index === 0) this.context.moveTo(point.X, point.Y);
      else this.context.lineTo(point.X, point.Y);
    }
  }

  private drawAxes(step: number, unit: number): void {
    const ctx = this.context;
    const ox = this.placement.M31;
    const oy = this.placement.M32;
    ctx.strokeStyle = this.dark ? '#8397B1' : '#637A92';
    ctx.fillStyle = this.dark ? '#A4B6CC' : '#465D75';
    ctx.font = '12vp sans-serif';
    ctx.lineWidth = 1.5;
    ctx.beginPath();
    if (ox >= 0 && ox <= ctx.width) { ctx.moveTo(ox, 0); ctx.lineTo(ox, ctx.height); }
    if (oy >= 0 && oy <= ctx.height) { ctx.moveTo(0, oy); ctx.lineTo(ctx.width, oy); }
    ctx.stroke();
    if (step < 28 || step > 180) return;
    if (oy >= 0 && oy <= ctx.height - 16) {
      for (let x = (ox % step + step) % step; x < ctx.width - 14; x += step) {
        const value = Math.round((x - ox) / step) * unit;
        if (value !== 0) ctx.fillText(Number(value.toPrecision(5)).toString(), x + 3, oy + 14);
      }
    }
    if (ox >= 0 && ox <= ctx.width - 32) {
      for (let y = (oy % step + step) % step; y < ctx.height; y += step) {
        const value = Math.round((oy - y) / step) * unit;
        if (value !== 0) ctx.fillText(Number(value.toPrecision(5)).toString(), ox + 4, y - 3);
      }
    }
  }

  private appendObject(x: number = 0, y: number = 0): void {
    const working = this.draft ?? this.model;
    const model = appendConstruction(working, this.tool, this.picked, x, y);
    if (!model) {
      this.picked = [];
      this.draft = null;
      this.warning = t('app.construction.invalid');
      this.draw();
      return;
    }
    this.history.push(this.model);
    const point = model.points[working.points.length];
    const label = point ? point.label : model.shapes[model.shapes.length - 1].label;
    this.update(model, label);
  }

  private pick(label: string): void {
    if (!this.commitCoordinates()) return;
    this.warning = '';
    if (this.tool === 'moveSelect' || this.tool === 'point') {
      this.select(label);
      return;
    }
    const working = this.draft ?? this.model;
    const point = working.points.some((value: ConstructionPoint) => value.label === label);
    const operand = constructionOperand(this.tool, this.picked.length);
    if (!this.picked.includes(label) && ((operand === 'point' && !point) || (operand === 'shape' && point))) {
      this.warning = t('app.construction.invalid');
      return;
    }
    if (this.tool === 'polygon' && this.picked.length >= 3 && this.picked[0] === label) {
      this.appendObject();
      return;
    }
    this.picked = this.picked.includes(label) ? this.picked.filter((item: string): boolean => item !== label) :
      this.picked.concat([label]);
    this.pruneDraft();
    this.select(label);
    const shape = this.activeShape();
    if (this.picked.length >= constructionInputs(this.tool) ||
      (shape && this.picked.length === 1 && (this.tool === 'midpoint' || this.tool === 'perpendicularBisector'))) this.appendObject();
  }

  private pruneDraft(): void {
    if (this.draft === null) return;
    const base = this.model.points.length;
    const temporary = this.draft.points.slice(base).filter((point: ConstructionPoint) => this.picked.includes(point.label));
    if (temporary.length === 0) this.draft = null;
    else if (temporary.length + base !== this.draft.points.length) {
      this.draft = { points: this.model.points.concat(temporary), shapes: this.draft.shapes, skipped: this.draft.skipped,
        placement: this.draft.placement, labelScale: this.draft.labelScale };
    }
  }

  private hit(x: number, y: number): string {
    const working = this.draft ?? this.model;
    const operand = constructionOperand(this.tool, this.picked.length);
    if (operand !== 'shape') {
      const point = hitConstructionPoint(working, this.placement, x, y, 17, this.solution(working));
      if (point) return point;
    }
    return operand === 'point' ? '' : hitConstructionShape(working, this.solution(working), this.placement, x, y);
  }

  private tap(x: number, y: number, label: string): void {
    if (label) {
      this.pick(label);
      return;
    }
    if (this.tool === 'moveSelect') {
      this.select('');
      return;
    }
    const operand = constructionOperand(this.tool, this.picked.length);
    if (operand === 'shape') return;
    const position = constructionPosition(this.placement, x, y);
    if (this.tool === 'point') {
      this.appendObject(position[0], position[1]);
      return;
    }
    const next = appendConstruction(this.draft ?? this.model, 'point', [], position[0], position[1]);
    if (next !== undefined) {
      this.draft = next;
      this.pick(next.points[next.points.length - 1].label);
    }
  }

  private applyDrag(): void {
    const position = this.pendingDrag;
    this.pendingDrag = null;
    if (position === null || !this.drag) return;
    const next = moveConstructionPoint(this.model, this.drag, position[0], position[1]);
    if (next === this.model) return;
    this.model = next;
    this.xText = position[0].toString();
    this.yText = position[1].toString();
  }

  private stopGesture(cancel: boolean): void {
    const before = this.beforeDrag;
    if (before !== null) {
      this.frames.reset();
      if (cancel) {
        this.pendingDrag = null;
        this.update(before, this.drag);
      } else {
        this.applyDrag();
        const start = before.points.find((point: ConstructionPoint): boolean => point.label === this.drag);
        const end = this.model.points.find((point: ConstructionPoint): boolean => point.label === this.drag);
        if (start !== undefined && end !== undefined && (start.x !== end.x || start.y !== end.y)) {
          this.history.push(before);
          this.canUndo = true;
          this.canRedo = false;
        }
        this.draw();
      }
    }
    this.beforeDrag = null;
    this.drag = '';
    this.pan = false;
    this.pinch.reset();
  }

  private releasePointer(x?: number, y?: number): void {
    if (this.pointer < 0) return;
    if (!this.cancelTap && !this.pan && !this.drag) this.tap(this.downX, this.downY, this.downLabel);
    if (this.drag && x !== undefined && y !== undefined && Number.isFinite(x) && Number.isFinite(y)) {
      this.pendingDrag = constructionPosition(this.placement, x + this.dragOffsetX, y + this.dragOffsetY);
    }
    this.stopGesture(false);
    this.pointer = -1;
  }

  private touch(event: TouchEvent): void {
    if (event.type === TouchType.Cancel) {
      this.stopGesture(true);
      this.pointer = -1;
      this.cancelTap = false;
      return;
    }
    if (this.busy) return;
    if (event.type === TouchType.Up) {
      const released = event.changedTouches.find((touch: TouchObject) => touch.id === this.pointer);
      if (released !== undefined || !event.touches.some((touch: TouchObject) => touch.id === this.pointer)) {
        this.releasePointer(released?.x, released?.y);
      }
      if (event.touches.length < 2) this.pinch.reset();
      if (event.touches.length === 0) this.cancelTap = false;
      return;
    }
    if (!event.touches.length) return;
    const first = event.touches[0];
    if (event.touches.length > 1) {
      if (this.drag) this.stopGesture(false);
      this.cancelTap = true;
      this.pan = false;
      const view = this.pinch.update(this.placement, event.touches.map((touch: TouchObject): ConstructionTouch => {
        return { id: touch.id, x: touch.x, y: touch.y };
      }));
      if (view !== this.placement) {
        this.placement = view;
        this.drawNextFrame();
      }
      return;
    }
    if (event.type === TouchType.Down) {
      if (!this.commitCoordinates() || this.pointer >= 0) return;
      this.pointer = first.id;
      this.cancelTap = false;
      this.downX = first.x;
      this.downY = first.y;
      this.lastX = first.x;
      this.lastY = first.y;
      this.downLabel = this.hit(first.x, first.y);
      return;
    }
    if (first.id !== this.pointer || this.cancelTap) return;
    if (!this.drag && !this.pan && Math.hypot(first.x - this.downX, first.y - this.downY) >= 5) {
      if (this.tool === 'moveSelect' && this.downLabel) {
        const point = this.model.points.find((p: ConstructionPoint) => p.label === this.downLabel);
        if (point && !point.inputs.length) {
          this.select(point.label);
          this.drag = point.label;
          this.beforeDrag = this.model;
          const center = transformPointByMatrix(this.placement, point.x, point.y);
          this.dragOffsetX = center.X - this.downX;
          this.dragOffsetY = center.Y - this.downY;
        }
      }
      this.pan = this.drag.length === 0;
    }
    if (this.drag) {
      this.pendingDrag = constructionPosition(this.placement, first.x + this.dragOffsetX, first.y + this.dragOffsetY);
      this.drawNextFrame();
    } else if (this.pan) {
      this.placement.M31 += first.x - this.lastX;
      this.placement.M32 += first.y - this.lastY;
      this.lastX = first.x;
      this.lastY = first.y;
      this.drawNextFrame();
    }
  }

  private mouseReleased(event: MouseEvent): void {
    if (event.action === MouseAction.Release && (this.drag.length > 0 || this.pan)) {
      this.releasePointer(event.x, event.y);
      this.cancelTap = false;
    }
  }

  private toggleVisibility(): void {
    if (!this.commitCoordinates()) return;
    const next = copyConstruction(this.model);
    const point = next.points.find((p: ConstructionPoint): boolean => p.label === this.active);
    const shape = next.shapes.find((s: ConstructionShape): boolean => s.label === this.active);
    if (point) point.visible = !point.visible;
    else if (shape) shape.visible = !shape.visible;
    else return;
    this.history.push(this.model);
    this.update(next, this.active);
  }

  private message(): string {
    if (this.error) return this.error;
    if (!this.coordinatesValid()) return t('app.construction.invalid');
    if (this.warning) return this.warning;
    if (this.unresolved > 0) return t('app.construction.skipped', this.unresolved);
    if (this.tool === 'point') return t('app.construction.pointHint');
    return t('modules.geometry.tools.' + this.tool + '.help');
  }

  private chooseTool(tool: string): void {
    if (!this.commitCoordinates()) return;
    this.tool = tool;
    this.draft = null;
    this.picked = [];
    this.warning = '';
    this.select('');
    if (!constructionSideDock(this.viewWidth, this.viewHeight)) this.phoneTray = false;
  }

  private zoomView(factor: number): void {
    if (this.canvasWidth <= 0 || this.canvasHeight <= 0) return;
    this.placement = zoomConstructionViewport(this.placement, factor, this.canvasWidth / 2, this.canvasHeight / 2);
    this.draw();
  }

  private zoomFromAxis(event: AxisEvent): void {
    if (this.busy || this.pointer >= 0 || this.cancelTap) return;
    let factor = 1;
    if (event.hasAxis(AxisType.PINCH_AXIS)) {
      const scale = event.getPinchAxisScaleValue();
      if (event.action === AxisAction.UPDATE && Number.isFinite(scale) && scale > 0) factor = scale / this.trackpadScale;
      this.trackpadScale = event.action === AxisAction.END || !Number.isFinite(scale) || scale <= 0 ? 1 : scale;
    } else {
      factor = Math.exp(Math.max(-1, Math.min(1, -event.getVerticalAxisValue() / 420)));
    }
    if (!Number.isFinite(factor) || factor === 1) return;
    this.placement = zoomConstructionViewport(this.placement, factor, event.x, event.y);
    this.drawNextFrame();
  }

  @Builder
  private Chip(label: string, action: () => void, active: boolean = false, enabled: boolean = true) {
    Text(label).fontSize(14).height(44).padding({ left: 12, right: 12 })
      .fontColor(active ? Color.White : (this.dark ? '#F0F4FD' : '#202A37'))
      .backgroundColor(active ? '#0765B8' : (this.dark ? '#363C46' : '#EDF1F7')).borderRadius(10)
      .maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
      .accessibilityRole(AccessibilityRoleType.BUTTON).accessibilitySelected(active)
      .enabled(enabled && !this.busy).opacity(enabled && !this.busy ? 1 : 0.46)
      .onClick(() => action())
  }

  @Builder
  private Icon(label: string, glyph: number, symbol: string, run: () => void, enabled: boolean = true) {
    Row() {
      IconGlyph({ symbol, fallback: label, size: 20, color: this.dark ? '#ECF3FF' : '#172A40', enabled: true,
        fluentCodepoint: glyph, useIconFont: true })
    }.width(44).height(44).justifyContent(FlexAlign.Center).borderRadius(9)
      .backgroundColor(this.dark ? '#313E50' : '#E8EEF7')
      .accessibilityRole(AccessibilityRoleType.BUTTON).accessibilityText(label)
      .enabled(enabled && !this.busy).opacity(enabled && !this.busy ? 1 : 0.45).onClick(() => run())
  }

  @Builder
  private HistoryButton(undo: boolean) {
    Button({ type: ButtonType.Normal }) {
      IconGlyph({ symbol: undo ? 'undo' : 'redo', fallback: undo ? '↶' : '↷', size: 20,
        color: this.dark ? '#ECF3FF' : '#172A40', enabled: true, fluentCodepoint: undo ? WindowsGlyph.Undo : WindowsGlyph.Redo,
        useIconFont: true })
    }.width(44).height(44).padding(0).borderRadius(9).backgroundColor(this.dark ? '#313E50' : '#E8EEF7')
      .accessibilityText(t(undo ? 'board.toolbar.undo' : 'board.toolbar.redo'))
      .enabled(!this.busy && (undo ? this.canUndo : this.canRedo))
      .opacity(!this.busy && (undo ? this.canUndo : this.canRedo) ? 1 : 0.45)
      .onClick(() => { this.update(undo ? this.history.undo(this.model) : this.history.redo(this.model)); })
  }

  @Builder
  private QuickTools() {
    Scroll() {
      Row({ space: 4 }) {
        ForEach(QUICK_CONSTRUCTION_TOOLS, (tool: string, index: number) => {
          if (this.viewWidth >= 760 && (index === 2 || index === 4)) {
            Divider().vertical(true).height(30).color(this.dark ? '#4A576C' : '#CDDAEA').margin({ left: 3, right: 3 })
          }
          this.ToolTile(tool, constructionQuickTileWidth(this.viewWidth, this.viewHeight, QUICK_CONSTRUCTION_TOOLS.length),
            this.viewHeight < 430, !constructionCompactLabels(this.viewWidth, this.viewHeight))
        }, (tool: string) => tool)
      }
    }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off).width('100%')
      .height(this.viewHeight < 430 || constructionCompactLabels(this.viewWidth, this.viewHeight) ? 46 : 58).align(Alignment.Start)
  }

  @Builder
  private ToolTile(tool: string, tileWidth: number, compressed: boolean = false, caption: boolean = true) {
    Button({ type: ButtonType.Normal }) {
      Column({ space: 2 }) {
        ConstructionToolIcon({ tool, foreground: this.tool === tool || this.dark ? '#FFFFFF' : '#172A40' })
        if (caption) {
          Text(t('modules.geometry.tools.' + tool + '.name')).fontSize(compressed ? 10 : 11).maxLines(compressed ? 1 : 2)
            .textOverflow({ overflow: TextOverflow.Ellipsis }).textAlign(TextAlign.Center).width('100%')
            .fontColor(this.tool === tool || this.dark ? '#FFFFFF' : '#172A40')
        }
      }.width('100%').justifyContent(FlexAlign.Center)
    }.width(tileWidth).height(compressed || !caption ? 44 : 56).padding({ left: 2, right: 2 }).borderRadius(9)
      .backgroundColor(this.tool === tool ? '#0765B8' : (this.dark ? '#323E50' : '#E8EEF7'))
      .accessibilityText(t('modules.geometry.tools.' + tool + '.name')).accessibilitySelected(this.tool === tool)
      .enabled(!this.busy).onClick(() => this.chooseTool(tool))
  }

  @Builder
  private ToolList() {
    Column({ space: 9 }) {
      ForEach(TOOL_GROUPS, (group: string[], index: number) => {
        if (index > 0) { Divider().color(this.dark ? '#3D4C61' : '#CDD9E7') }
        Text(t('modules.geometry.tools.' + TOOL_GROUP_LABELS[index])).fontSize(13).fontWeight(FontWeight.Medium)
          .fontColor(this.dark ? '#D5E0F0' : '#344D68').width('100%')
        Flex({ wrap: FlexWrap.Wrap }) {
          ForEach(group, (tool: string) => {
            Row() { this.ToolTile(tool, 70) }.margin({ right: 4, bottom: 5 })
          }, (tool: string) => tool)
        }.width('100%')
      }, (group: string[]) => group[0])
    }.width('100%')
  }

  @Builder
  private ObjectRow(label: string, value: string, visible: boolean) {
    Row({ space: 8 }) {
      Circle().width(8).height(8).fill(visible ? '#4BA4E6' : '#777D86')
      Text(label).fontWeight(FontWeight.Medium).fontSize(15).maxLines(1)
        .textOverflow({ overflow: TextOverflow.Ellipsis }).constraintSize({ maxWidth: '35%' })
        .fontColor(this.dark ? '#F5F8FC' : '#172A40')
      Text(value).fontSize(13).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis }).layoutWeight(1)
        .fontColor(this.dark ? '#B9CAE1' : '#465C76')
    }.width('100%').constraintSize({ minHeight: 42 }).padding({ top: 7, bottom: 7, left: 9, right: 9 })
      .borderRadius(8).backgroundColor(this.active === label || this.picked.includes(label) ?
        (this.dark ? '#324C6F' : '#DCEEFF') : Color.Transparent)
      .accessibilityRole(AccessibilityRoleType.BUTTON).accessibilitySelected(this.active === label)
      .accessibilityText(label + ' ' + value).enabled(!this.busy).onClick(() => this.pick(label))
  }

  @Builder
  private ObjectList() {
    Column({ space: 3 }) {
      ForEach(this.model.points, (point: ConstructionPoint) => {
        this.ObjectRow(point.label, point.inputs.length > 0 ? point.inputs.join(', ') : '(' + point.x + ', ' + point.y + ')',
          point.visible)
      }, (point: ConstructionPoint) => 'p' + point.label + ':' + point.x + ':' + point.y + ':' + point.visible)
      ForEach(this.model.shapes, (shape: ConstructionShape) => {
        this.ObjectRow(shape.label, shape.inputs.join(', '), shape.visible)
      }, (shape: ConstructionShape) => 's' + shape.label + ':' + shape.visible)
    }.width('100%')
  }

  @Builder
  private CoordinateInput(xAxis: boolean) {
    Row({ space: 6 }) {
      Text(xAxis ? 'x' : 'y').width(14).fontSize(15).fontWeight(FontWeight.Medium)
        .fontColor(this.dark ? '#C4CCD9' : '#3F556F').textAlign(TextAlign.Center).accessibilityLevel('no')
      TextInput({ text: xAxis ? this.xText : this.yText }).layoutWeight(1).height(44).fontSize(15)
        .padding({ left: 8, right: 8 }).enterKeyType(EnterKeyType.Done)
        .accessibilityText(t(xAxis ? 'app.construction.xAxisPoint' : 'app.construction.yAxisPoint', this.active))
        .onChange((text: string) => { if (xAxis) this.xText = text; else this.yText = text; })
        .onSubmit(() => { this.commitCoordinates(); }).onBlur(() => { this.commitCoordinates(); })
    }.layoutWeight(constructionStacksCoordinates(this.viewWidth, this.viewHeight) ? 0 : 1).height(44)
      .width(constructionStacksCoordinates(this.viewWidth, this.viewHeight) ? '100%' : undefined)
  }

  @Builder
  private Detail() {
    Column({ space: 2 }) {
      if (this.active.length > 0) {
        Row({ space: 6 }) {
          Checkbox().select(this.activePoint()?.visible ?? this.activeShape()?.visible ?? false)
            .accessibilityText(t('modules.geometry.contextMenu.showObject'))
            .onChange((visible: boolean) => {
              if (visible !== (this.activePoint()?.visible ?? this.activeShape()?.visible)) this.toggleVisibility();
            })
          Text(this.active).layoutWeight(1).fontSize(15).fontWeight(FontWeight.Medium)
            .maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis }).fontColor(this.dark ? Color.White : Color.Black)
        }.height(44).width('100%')
        if (this.activePoint()?.inputs.length === 0) {
          if (constructionStacksCoordinates(this.viewWidth, this.viewHeight)) {
            this.CoordinateInput(true)
            this.CoordinateInput(false)
          } else {
            Row({ space: 8 }) {
              this.CoordinateInput(true)
              this.CoordinateInput(false)
            }.width('100%')
          }
        } else {
          Text(t('app.construction.dependsOn', (this.activePoint()?.inputs ?? this.activeShape()?.inputs ?? []).join(', ')))
            .fontSize(14).width('100%').maxLines(4).textOverflow({ overflow: TextOverflow.Ellipsis })
            .fontColor(this.dark ? '#E2E8F0' : '#374151')
        }
      }
    }.width('100%').constraintSize({ minHeight: 42 })
  }

  @Builder
  private Header() {
    Row({ space: 5 }) {
      this.Icon(t('dialogs.common.back'), WindowsGlyph.Back, 'chevron_left', this.onClose)
      Text(t('app.construction.title')).layoutWeight(1).fontSize(constructionCompactLabels(this.viewWidth, this.viewHeight) ? 16 : 19)
        .fontWeight(FontWeight.Medium).maxLines(constructionCompactLabels(this.viewWidth, this.viewHeight) ? 2 : 1)
        .textOverflow({ overflow: TextOverflow.Ellipsis }).fontColor(this.dark ? Color.White : '#172A40')
      if (this.viewWidth >= 430) {
        this.HistoryButton(true)
        this.HistoryButton(false)
      }
      this.Icon(t('modules.geometry.workbench.fileMenu'), WindowsGlyph.More, 'more', () => {
        this.fileActions = !this.fileActions;
      })
      if (constructionSideDock(this.viewWidth, this.viewHeight)) {
        this.Icon(t('modules.geometry.workbench.toggleSidebar'), WindowsGlyph.SlideList, 'doc_text', () => {
          this.dockOpen = !this.dockOpen;
        })
      }
      if (constructionCompactLabels(this.viewWidth, this.viewHeight)) {
        this.Icon(this.editing ? t('app.construction.applyPoints') : t('app.construction.insertBoard'),
          this.editing ? WindowsGlyph.CheckMark : WindowsGlyph.BoardWpf, this.editing ? 'checkmark' : 'square_and_pencil',
          () => this.applyConstruction(), this.coordinatesValid() && this.model.points.length > 0)
      } else {
        this.Chip(this.editing ? t('app.construction.applyPoints') : t('app.construction.insertBoard'),
          () => this.applyConstruction(), true, this.coordinatesValid() && this.model.points.length > 0)
      }
    }.width('100%').height(48)
  }

  private applyConstruction(): void {
    if (this.commitCoordinates()) this.onApply(copyConstruction(this.model));
  }

  @Builder
  private FileActions() {
    Scroll() {
      Row({ space: 5 }) {
        this.Chip(t('modules.geometry.workbench.newConstruction'), () => {
          this.history.push(this.model);
          this.tool = 'point';
          this.fileActions = false;
          this.update({ points: [], shapes: [], skipped: 0, placement: this.model.placement });
          this.fit();
        }, false, this.model.points.length > 0)
        this.Chip(t('app.construction.importGgb'), () => { this.fileActions = false; this.onImport(); })
        this.Chip(t('dialogs.common.export') + ' GGB', () => {
          if (this.commitCoordinates()) { this.fileActions = false; this.onExport(copyConstruction(this.model)); }
        }, false, this.model.points.length > 0 && this.unresolved === 0)
        this.Chip(t('modules.geometry.workbench.toggleGrid'), () => { this.showGrid = !this.showGrid; this.draw(); }, this.showGrid)
        this.Chip(t('modules.geometry.workbench.toggleAxes'), () => { this.showAxes = !this.showAxes; this.draw(); }, this.showAxes)
      }
    }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off).width('100%').height(44).align(Alignment.Start)
  }

  @Builder
  private DockTabs(phone: boolean) {
    Row({ space: 4 }) {
      ForEach(CONSTRUCTION_TABS, (tab: string, index: number) => {
        Button({ type: ButtonType.Normal }) {
          if (constructionCompactLabels(this.viewWidth, this.viewHeight) || (!phone && constructionDockWidth(this.viewWidth) < 220)) {
            IconGlyph({ symbol: CONSTRUCTION_TAB_SYMBOLS[index], fallback: t('modules.geometry.workbench.' + tab), size: 20,
              color: (!phone || this.phoneTray) && this.dockTab === tab || this.dark ? '#FFFFFF' : '#202A37',
              enabled: true, fluentCodepoint: CONSTRUCTION_TAB_GLYPHS[index], useIconFont: true })
          } else {
            Text(t('modules.geometry.workbench.' + tab)).fontSize(this.viewWidth < 550 ? 12 : 13)
              .textAlign(TextAlign.Center).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
              .fontColor((!phone || this.phoneTray) && this.dockTab === tab || this.dark ? Color.White : '#202A37')
          }
        }.layoutWeight(1).height(44).padding({ left: 3, right: 3 }).borderRadius(10)
          .backgroundColor((!phone || this.phoneTray) && this.dockTab === tab ? '#0765B8' :
            (this.dark ? '#363C46' : '#EDF1F7'))
          .accessibilityText(t('modules.geometry.workbench.' + tab))
          .accessibilitySelected((!phone || this.phoneTray) && this.dockTab === tab).enabled(!this.busy)
          .onClick(() => {
            if (phone) this.phoneTray = !this.phoneTray || this.dockTab !== tab;
            this.dockTab = tab;
          })
      }, (tab: string) => tab)
      if (phone && this.viewWidth < 430) {
        this.HistoryButton(true)
        this.HistoryButton(false)
      }
    }.width('100%').height(44)
  }

  @Builder
  private PhoneDock() {
    Column({ space: 5 }) {
      this.DockTabs(true)
      if (this.phoneTray && !constructionTrayOverlays(this.viewWidth, this.viewHeight)) {
        Scroll() {
          this.DockContents()
        }.width('100%').height(this.phoneTrayHeight()).align(Alignment.TopStart)
      }
    }.padding(5).width('100%').borderRadius(10).backgroundColor(this.dark ? '#202B3A' : '#F4F7FC')
  }

  private phoneTrayHeight(): number {
    return constructionTrayHeight(this.viewHeight, this.fileActions || !!this.warning || !!this.error || !this.coordinatesValid());
  }

  @Builder
  private DockContents() {
    if (this.dockTab === 'viewTools') {
      this.ToolList()
    } else if (this.dockTab === 'viewAlgebra') {
      this.ObjectList()
    } else if (this.active) {
      this.Detail()
    } else {
      Text(t('modules.geometry.workbench.selectObjectHint')).fontSize(14).width('100%').padding(8)
        .fontColor(this.dark ? '#C4CCD9' : '#3F556F')
    }
  }

  @Builder
  private Graph() {
    Column({ space: 3 }) {
      Stack({ alignContent: Alignment.BottomEnd }) {
        Canvas(this.context).width('100%').height('100%')
          .backgroundColor(this.dark ? '#172232' : '#FBFCFF')
          .accessibilityText(t('app.construction.title'))
          .onReady(() => { this.ready = true; this.fit(); })
          .onAreaChange(() => this.resizeCanvas())
          .onTouch((event: TouchEvent) => this.touch(event))
          .onMouse((event: MouseEvent) => this.mouseReleased(event))
          .onAxisEvent((event: AxisEvent) => this.zoomFromAxis(event))
        if (this.tool === 'polygon' && this.picked.length >= 3) {
          Row() {
            this.Chip(t('modules.geometry.workbench.done'), () => this.appendObject(), true)
          }.align(Alignment.TopEnd).position({ x: 10, y: 10 })
        }
        if (this.phoneTray && constructionTrayOverlays(this.viewWidth, this.viewHeight)) {
          Scroll() {
            this.DockContents()
          }.width('100%').height(Math.min(140, this.viewHeight * 0.4)).constraintSize({ maxHeight: '100%' })
            .padding(6).align(Alignment.TopStart).borderRadius(10).backgroundColor(this.dark ? '#202B3A' : '#F4F7FC')
        }
      }.layoutWeight(1).width('100%').borderRadius(10).clip(true)
      if (!this.zoomInDock()) {
        Row({ space: 4 }) { this.ZoomControls() }.width('100%').height(44).justifyContent(FlexAlign.End)
      }
    }.layoutWeight(1).height('100%')
  }

  private zoomInDock(): boolean {
    return this.dockOpen && this.viewHeight < 460 && constructionSideDock(this.viewWidth, this.viewHeight);
  }

  @Builder
  private ZoomControls() {
    this.Icon(t('modules.geometry.workbench.zoomInView'), WindowsGlyph.ZoomIn, 'magnifyingglass', () => this.zoomView(1.36))
    this.Icon(t('modules.geometry.workbench.zoomOutView'), WindowsGlyph.ZoomOut, 'magnifyingglass', () => this.zoomView(1 / 1.36))
    this.Icon(t('modules.geometry.workbench.resetView'), WindowsGlyph.FitPage, 'magnifyingglass', () => this.fit())
  }

  build() {
    Column({ space: 5 }) {
      this.Header()
      if (this.fileActions) { this.FileActions() }
      if (this.viewHeight >= 300 || !constructionSideDock(this.viewWidth, this.viewHeight) || !this.dockOpen) {
        this.QuickTools()
      }
      Row({ space: 8 }) {
        if (constructionSideDock(this.viewWidth, this.viewHeight) && this.dockOpen) {
          Column({ space: 6 }) {
            this.DockTabs(false)
            Scroll() {
              this.DockContents()
            }.width('100%').layoutWeight(1).align(Alignment.TopStart).scrollBar(BarState.Auto)
            if (this.zoomInDock()) {
              Row({ space: 4 }) { this.ZoomControls() }.width('100%').height(44).justifyContent(FlexAlign.Center)
            }
          }.width(constructionDockWidth(this.viewWidth)).height('100%').padding(7).borderRadius(10)
            .backgroundColor(this.dark ? '#202B3A' : '#F4F7FC')
        }
        this.Graph()
      }.width('100%').layoutWeight(1)
      if ((this.viewHeight >= 430 && !constructionCompactLabels(this.viewWidth, this.viewHeight)) ||
        this.warning || this.error || !this.coordinatesValid() || this.unresolved > 0) {
        Text(this.message()).fontSize(13).width('100%').maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
          .padding({ left: 4, right: 4 })
          .fontColor(this.error || this.warning || !this.coordinatesValid() ? (this.dark ? '#FFB4AB' : '#9C251F') :
            (this.dark ? '#C4CCD9' : '#3F556F'))
      }
      if (!constructionSideDock(this.viewWidth, this.viewHeight)) {
        this.PhoneDock()
      }
    }.width('100%').height('100%').padding(constructionPanelPadding(this.viewHeight))
      .backgroundColor(this.dark ? '#192231' : '#F3F6FB')
  }
}
