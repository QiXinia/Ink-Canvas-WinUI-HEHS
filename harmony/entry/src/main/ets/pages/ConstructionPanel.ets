import { Matrix3x2, t, transformPointByMatrix } from '@inkcanvas/core';
import { ConstructionPoint, ConstructionShape, GeometryConstruction, constructionNumber, constructionPaths,
  constructionPlacement, newConstruction, solveConstruction } from './GeometryConstruction';
import { ConstructionHistory, appendConstruction, constructionInputs, constructionPosition, constructionTools,
  copyConstruction, hitConstructionPoint } from './ConstructionEditor';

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
  private context: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private history: ConstructionHistory = new ConstructionHistory();
  private placement: Matrix3x2 = new Matrix3x2();
  private ready: boolean = false;
  private beforeDrag: GeometryConstruction | null = null;
  private drag: string = '';
  private lastX: number = 0;
  private lastY: number = 0;
  private pinch: number = 0;
  private pan: boolean = false;

  aboutToAppear(): void { this.reload(); }

  private reload(): void {
    this.history = new ConstructionHistory();
    this.tool = 'moveSelect';
    this.update(copyConstruction(this.original), this.original.points.find((p: ConstructionPoint): boolean => !p.inputs.length)?.label ?? '');
    this.fit();
  }

  private update(model: GeometryConstruction, label: string = ''): void {
    this.model = model;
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
    this.draw();
  }

  private draw(): void {
    if (!this.ready) return;
    const ctx = this.context;
    const state = solveConstruction(this.model);
    this.unresolved = state.unresolved + this.model.skipped;
    ctx.clearRect(0, 0, ctx.width, ctx.height);
    const step = Math.abs(this.placement.M11);
    if (step >= 16 && step < 2000) {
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
    ctx.lineWidth = 2;
    ctx.lineJoin = 'round';
    ctx.lineCap = 'round';
    ctx.strokeStyle = this.dark ? '#C5D7EF' : '#20354F';
    for (const path of constructionPaths(this.model, state)) {
      if (path.length < 2) continue;
      ctx.beginPath();
      for (let i = 0; i < path.length; i++) {
        const p = transformPointByMatrix(this.placement, path[i].X, path[i].Y);
        if (i === 0) ctx.moveTo(p.X, p.Y);
        else ctx.lineTo(p.X, p.Y);
      }
      ctx.stroke();
    }
    ctx.font = 'bold 13vp sans-serif';
    for (const point of this.model.points) {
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

  private appendObject(x: number = 0, y: number = 0): void {
    const model = appendConstruction(this.model, this.tool, this.picked, x, y);
    if (!model) {
      this.picked = [];
      this.warning = t('app.construction.invalid');
      this.draw();
      return;
    }
    this.history.push(this.model);
    const point = model.points[this.model.points.length];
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
    if (this.tool === 'polygon' && this.picked.length >= 3 && this.picked[0] === label) {
      this.appendObject();
      return;
    }
    this.picked = this.picked.includes(label) ? this.picked.filter((item: string): boolean => item !== label) :
      this.picked.concat([label]);
    this.select(label);
    const shape = this.activeShape();
    if (this.picked.length >= constructionInputs(this.tool) ||
      (shape && this.picked.length === 1 && (this.tool === 'midpoint' || this.tool === 'perpendicularBisector'))) this.appendObject();
  }

  private stopGesture(cancel: boolean): void {
    if (this.beforeDrag) {
      if (cancel) this.update(this.beforeDrag, this.drag);
      else if (JSON.stringify(this.beforeDrag) !== JSON.stringify(this.model)) {
        this.history.push(this.beforeDrag);
        this.canUndo = true;
        this.canRedo = false;
      }
    }
    this.beforeDrag = null;
    this.drag = '';
    this.pan = false;
    this.pinch = 0;
  }

  private touch(event: TouchEvent): void {
    if (this.busy) return;
    if (event.type === TouchType.Cancel || event.type === TouchType.Up) {
      this.stopGesture(event.type === TouchType.Cancel);
      return;
    }
    if (!event.touches.length) return;
    const first = event.touches[0];
    if (event.touches.length > 1) {
      if (this.drag) this.stopGesture(true);
      this.pan = false;
      const second = event.touches[1];
      const distance = Math.hypot(second.x - first.x, second.y - first.y);
      const centreX = (first.x + second.x) / 2;
      const centreY = (first.y + second.y) / 2;
      const m = this.placement;
      if (this.pinch > 0 && distance > 0) {
        const factor = Math.max(1e-6 / m.M11, Math.min(10000 / m.M11, distance / this.pinch));
        this.placement = new Matrix3x2(m.M11 * factor, 0, 0, m.M22 * factor,
          centreX + (m.M31 - this.lastX) * factor, centreY + (m.M32 - this.lastY) * factor);
        this.draw();
      }
      this.lastX = centreX;
      this.lastY = centreY;
      this.pinch = distance;
      return;
    }
    if (event.type === TouchType.Down) {
      if (!this.commitCoordinates()) return;
      this.lastX = first.x;
      this.lastY = first.y;
      const label = hitConstructionPoint(this.model, this.placement, first.x, first.y);
      if (label) {
        this.pick(label);
        if (this.tool === 'moveSelect' && this.activePoint()?.inputs.length === 0) {
          this.drag = label;
          this.beforeDrag = copyConstruction(this.model);
        }
      } else if (this.tool === 'point') {
        const value = constructionPosition(this.placement, first.x, first.y);
        this.appendObject(value[0], value[1]);
      } else {
        this.pan = true;
      }
    } else if (this.drag) {
      const p = this.activePoint();
      if (!p) return;
      const value = constructionPosition(this.placement, first.x, first.y);
      if (Math.abs(value[0]) > 1e8 || Math.abs(value[1]) > 1e8) return;
      p.x = value[0];
      p.y = value[1];
      this.xText = p.x.toString();
      this.yText = p.y.toString();
      this.draw();
    } else if (this.pan) {
      this.placement.M31 += first.x - this.lastX;
      this.placement.M32 += first.y - this.lastY;
      this.lastX = first.x;
      this.lastY = first.y;
      this.draw();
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

  @Builder
  private Chip(label: string, action: () => void, active: boolean = false, enabled: boolean = true) {
    Text(label).fontSize(14).height(40).padding({ left: 12, right: 12 })
      .fontColor(active ? Color.White : (this.dark ? '#F0F4FD' : '#202A37'))
      .backgroundColor(active ? '#0765B8' : (this.dark ? '#363C46' : '#EDF1F7')).borderRadius(10)
      .maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
      .enabled(enabled && !this.busy).opacity(enabled && !this.busy ? 1 : 0.46)
      .onClick(() => action())
  }

  @Builder
  private Tools() {
    Scroll() {
      Row({ space: 5 }) {
        ForEach(constructionTools, (tool: string) => {
          this.Chip(t('modules.geometry.tools.' + tool + '.name'), () => {
            if (!this.commitCoordinates()) return;
            this.tool = tool;
            this.picked = [];
            this.warning = '';
            this.select('');
          }, this.tool === tool)
        }, (tool: string) => tool)
      }
    }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off).width('100%').height(42)
  }

  @Builder
  private ObjectList() {
    Scroll() {
      Row({ space: 4 }) {
        ForEach(this.model.points, (point: ConstructionPoint) => {
          this.Chip(point.label.slice(0, 20), () => this.pick(point.label),
            this.active === point.label || this.picked.includes(point.label))
        }, (point: ConstructionPoint) => 'p' + point.label)
        ForEach(this.model.shapes, (shape: ConstructionShape) => {
          this.Chip(shape.label.slice(0, 20), () => this.pick(shape.label),
            this.active === shape.label || this.picked.includes(shape.label))
        }, (shape: ConstructionShape) => 's' + shape.label)
      }
    }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off).width('100%').height(42)
  }

  @Builder
  private Detail() {
    Row({ space: 6 }) {
      if (this.active.length > 0) {
        Checkbox().select(this.activePoint()?.visible ?? this.activeShape()?.visible ?? false)
          .accessibilityText(t('modules.geometry.contextMenu.showObject'))
          .onChange((visible: boolean) => {
            if (visible !== (this.activePoint()?.visible ?? this.activeShape()?.visible)) this.toggleVisibility();
          })
        Text(this.active).constraintSize({ maxWidth: '24%' }).fontSize(15).fontWeight(FontWeight.Medium)
          .maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis }).fontColor(this.dark ? Color.White : Color.Black)
        if (this.activePoint()?.inputs.length === 0) {
          TextInput({ text: this.xText }).layoutWeight(1).height(40).accessibilityText(t('app.construction.xAxisPoint', this.active))
            .onChange((text: string) => { this.xText = text; }).onSubmit(() => { this.commitCoordinates(); })
            .onBlur(() => { this.commitCoordinates(); })
          TextInput({ text: this.yText }).layoutWeight(1).height(40).accessibilityText(t('app.construction.yAxisPoint', this.active))
            .onChange((text: string) => { this.yText = text; }).onSubmit(() => { this.commitCoordinates(); })
            .onBlur(() => { this.commitCoordinates(); })
        } else {
          Text(t('app.construction.dependsOn', (this.activePoint()?.inputs ?? this.activeShape()?.inputs ?? []).join(', ')))
            .fontSize(14).layoutWeight(1).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
            .fontColor(this.dark ? '#E2E8F0' : '#374151')
        }
      }
      if (this.tool === 'polygon' && this.picked.length >= 3) {
        this.Chip(t('modules.geometry.workbench.done'), () => this.appendObject(), true)
      }
    }.width('100%').height(42)
  }

  build() {
    Column({ space: 5 }) {
      Row({ space: 6 }) {
        if (this.viewWidth >= 500) {
          Text(t('app.construction.title')).layoutWeight(1).fontSize(17).fontWeight(FontWeight.Medium)
            .maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis }).fontColor(this.dark ? Color.White : Color.Black)
        }
        Scroll() {
          Row({ space: 4 }) {
            this.Chip(t('app.construction.importGgb'), () => this.onImport())
            this.Chip(t('dialogs.common.export') + ' GGB', () => this.onExport(this.model),
              false, this.model.points.length > 0 && this.unresolved === 0)
            this.Chip(t('modules.geometry.workbench.resetView'), () => this.fit())
            this.Chip(t('modules.geometry.handwriting.clear'), () => {
              this.history.push(this.model);
              this.tool = 'point';
              this.update({ points: [], shapes: [], skipped: 0, placement: this.model.placement });
              this.fit();
            })
          }
        }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off).layoutWeight(3).height(42)
        this.Chip(t('dialogs.common.close'), () => this.onClose())
      }.width('100%')
      this.Tools()
      Canvas(this.context).width('100%').layoutWeight(1)
        .borderRadius(10).backgroundColor(this.dark ? '#1B222D' : '#FCFDFF')
        .accessibilityText(t('app.construction.title'))
        .onReady(() => { this.ready = true; this.fit(); })
        .onAreaChange(() => this.fit())
        .onTouch((event: TouchEvent) => this.touch(event))
      if (this.viewHeight >= 470 || this.warning || this.error || !this.coordinatesValid()) {
        Text(this.message()).fontSize(13).width('100%').maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
          .fontColor(this.error || this.warning || !this.coordinatesValid() ? (this.dark ? '#FFB4AB' : '#9C251F') :
            (this.dark ? '#C4CCD9' : '#3F556F'))
      }
      if (this.viewHeight >= 410 || this.tool === 'intersect' || this.tool === 'parallel' ||
        this.tool === 'perpendicular' || this.tool === 'closestPoint') {
        this.ObjectList()
      }
      if (this.active && (this.viewHeight >= 410 || this.tool === 'moveSelect' || this.tool === 'polygon')) {
        this.Detail()
      }
      Row({ space: 5 }) {
        Scroll() {
          Row({ space: 4 }) {
            this.Chip(t('board.toolbar.undo'), () => { this.update(this.history.undo(this.model)); }, false, this.canUndo)
            this.Chip(t('board.toolbar.redo'), () => { this.update(this.history.redo(this.model)); }, false, this.canRedo)
          }
        }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off).layoutWeight(1).height(42)
        Text(this.editing ? t('app.construction.applyPoints') : t('app.construction.insertBoard'))
          .fontSize(15).height(42).layoutWeight(1.2).fontColor(Color.White).backgroundColor('#0765B8').borderRadius(10)
          .textAlign(TextAlign.Center).maxLines(2).minFontSize(12).maxFontSize(15)
          .enabled(!this.busy && this.coordinatesValid() && this.model.points.length > 0)
          .opacity(!this.busy && this.coordinatesValid() && this.model.points.length > 0 ? 1 : 0.46)
          .onClick(() => { if (this.commitCoordinates()) this.onApply(copyConstruction(this.model)); })
      }.width('100%')
    }.width(this.viewWidth < 600 ? '100%' : '94%').height(this.viewHeight < 580 ? '100%' : '92%')
      .constraintSize({ maxWidth: 880, maxHeight: 780 }).padding(this.viewHeight < 480 ? 6 : 12)
      .backgroundColor(this.dark ? '#262C36' : '#FFFFFF').borderRadius(this.viewWidth < 600 ? 0 : 16)
  }
}
