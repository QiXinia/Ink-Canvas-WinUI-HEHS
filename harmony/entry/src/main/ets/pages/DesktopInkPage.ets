import { InkBrush, InkColor, InkDocument, INK_WASH_PEN_STYLE, PenNib, identityMatrix, inkBrushColor,
  matrixToArray, toEraserRadius, toTaperKind } from '@inkcanvas/core';
import type { AppSettings } from '@inkcanvas/core';
import type { InkStroke } from '@inkcanvas/core';
import { InkController, InkTool, InkEraserMode, PointerKind, PointerSample, Invalidation,
  buildSceneFromCommands, CommittedStrokeCommands, LiveStrokeCommands } from '@inkcanvas/ink';
import { CanvasInkRenderer, InkCanvasSurface, pointerKind, StrokePredictor, TouchInkHistory } from '@inkcanvas/platform';
import { desktopToolbar, DESKTOP_DOT_HINT } from '../entryability/DesktopToolbar';
import type { WindowInkPlacement } from '../entryability/DesktopWindowFollow';
import { FrameAnchor, FOLLOW_WIDTH, FOLLOW_HEIGHT } from '../entryability/WindowFrameMatch';

const MOUSE_POINTER = -1;

@Entry
@Component
struct DesktopInkPage {
  private ink: InkController = new InkController();
  private renderer: CanvasInkRenderer | null = null;
  private commands: CommittedStrokeCommands = new CommittedStrokeCommands();
  private liveCommands: LiveStrokeCommands = new LiveStrokeCommands();
  private touchHistory: TouchInkHistory = new TouchInkHistory();
  private widthVp: number = 0;
  private heightVp: number = 0;
  private writing: boolean = false;
  private pointers: Map<number, PointerSample> = new Map<number, PointerSample>();
  private predictor: StrokePredictor = new StrokePredictor();
  private deferRender: boolean = false;
  private renderPending: boolean = false;
  private appliedSettings: AppSettings | null = null;
  private screenInk: InkDocument = this.ink.Document;
  private followedInk: InkDocument = new InkDocument();
  private following: boolean = false;
  private placement: WindowInkPlacement | null = null;
  private recentDots: InkStroke[] = [];
  private lastDotTime: number = 0;
  private lastWritingTime: number = Date.now();
  private lastDotHint: number = 0;
  private dotHintTimer: number = -1;
  private dotHintDocument: InkDocument | null = null;

  aboutToAppear(): void {
    this.ink.CurrentAttributes.Color = InkColor.fromPackedArgb(0xFFDE3038);
    this.ink.CurrentAttributes.BaseWidth = 4;
    this.ink.EraserMode = InkEraserMode.WholeStroke;
    this.ink.Invalidated = () => {
      if (this.deferRender) this.renderPending = true;
      else this.render();
    };
    this.ink.PointerStrokeCommitted = () => this.checkAccidentalDots();
    desktopToolbar.bindInk((id: string) => this.command(id));
    desktopToolbar.bindFollow((active: boolean, placement: WindowInkPlacement | null) => this.follow(active, placement),
      (placement: WindowInkPlacement) => this.frameAnchor(placement));
  }

  aboutToDisappear(): void {
    this.clearDotHint();
    this.cancelPointers();
    this.ink.Dispose();
    this.ink.Invalidated = null;
    desktopToolbar.bindFollow(null);
    this.renderer = null;
  }

  private follow(active: boolean, placement: WindowInkPlacement | null): void {
    this.cancelPointers();
    this.ink.FlushTouchLift();
    if (active !== this.following) {
      this.clearDotHint();
      this.following = active;
      if (active) this.followedInk = new InkDocument();
      this.ink.BindDocument(active ? this.followedInk : this.screenInk);
    }
    if (active && placement?.document !== undefined && this.ink.Document !== placement.document) {
      this.clearDotHint();
      this.ink.BindDocument(placement.document);
    }
    this.placement = placement;
    this.ink.ViewTransform = placement?.view ?? identityMatrix();
    this.render();
  }

  private frameAnchor(placement: WindowInkPlacement): FrameAnchor | null {
    const strokes = this.followedInk.Strokes;
    if (strokes.length === 0) return null;
    const bounds = strokes[strokes.length - 1].bounds();
    const clip = placement.clip;
    const sx = FOLLOW_WIDTH / (clip[2] - clip[0]);
    const sy = FOLLOW_HEIGHT / (clip[3] - clip[1]);
    const view = placement.view;
    const x = ((bounds.Left + bounds.Right) * 0.5 * view.M11 + view.M31 - clip[0]) * sx;
    const y = ((bounds.Top + bounds.Bottom) * 0.5 * view.M22 + view.M32 - clip[1]) * sy;
    if (x < 0 || x >= FOLLOW_WIDTH || y < 0 || y >= FOLLOW_HEIGHT) return null;
    return { x, y, width: (bounds.Right - bounds.Left) * view.M11 * sx };
  }

  private command(id: string): void {
    this.cancelPointers();
    this.ink.FlushTouchLift();
    this.applyInkSettings();
    if (id === 'undoDots' && this.dotHintDocument === this.ink.Document) this.ink.RemoveRecentInk(this.recentDots);
    this.clearDotHint();
    switch (id) {
      case 'mouse': this.writing = false; break;
      case 'pen':
        this.ink.Tool = InkTool.Pen;
        this.writing = true;
        break;
      case 'eraser':
        this.ink.Tool = InkTool.Eraser;
        this.writing = true;
        break;
      case 'laser':
        this.ink.Tool = InkTool.Laser;
        this.writing = true;
        break;
      case 'undo': this.ink.Undo(); break;
      case 'redo': this.ink.Redo(); break;
      case 'clear': this.ink.Clear(); break;
    }
  }

  private clearDotHint(): void {
    if (this.dotHintTimer >= 0) clearTimeout(this.dotHintTimer);
    this.dotHintTimer = -1;
    this.dotHintDocument = null;
    this.recentDots = [];
    AppStorage.setOrCreate(DESKTOP_DOT_HINT, false);
  }

  private checkAccidentalDots(): void {
    if (!desktopToolbar.interactionHints || !this.writing || this.ink.Tool !== InkTool.Pen) return;
    const document = this.ink.Document;
    const stroke = document.Strokes[document.Count - 1];
    if (stroke === undefined || stroke.Count === 0 || stroke.Attributes.IsHighlighter || stroke.IsRecognizedShape) return;
    const now = Date.now();
    const view = this.ink.ViewTransform;
    const scale = Math.sqrt(Math.abs(view.M11 * view.M22 - view.M12 * view.M21));
    const bounds = stroke.bounds();
    let length = 0;
    const points = stroke.Points;
    for (let index = 1; index < points.length && length * scale < 12; index++) {
      length += Math.hypot(points[index].X - points[index - 1].X, points[index].Y - points[index - 1].Y);
    }
    if (length * scale >= 12 || Math.max(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top) * scale >= 28) {
      this.lastWritingTime = now;
      this.clearDotHint();
      return;
    }
    if (this.dotHintDocument !== null || now - this.lastWritingTime < 10000 || now - this.lastDotHint < 10000) return;
    const previous = this.recentDots[this.recentDots.length - 1]?.Points[0];
    if (previous !== undefined && (now - this.lastDotTime > 1700 ||
      Math.hypot(previous.X - points[0].X, previous.Y - points[0].Y) * scale > 32)) this.recentDots = [];
    this.recentDots.push(stroke);
    this.lastDotTime = now;
    if (this.recentDots.length < 3) return;
    this.lastDotHint = now;
    this.dotHintDocument = document;
    AppStorage.setOrCreate(DESKTOP_DOT_HINT, true);
    this.dotHintTimer = setTimeout(() => this.clearDotHint(), 5000);
  }

  private applyInkSettings(): void {
    const settings = desktopToolbar.inkSettings;
    if (settings === null || settings === this.appliedSettings) return;
    this.appliedSettings = settings;
    const canvas = settings.canvas;
    this.ink.InkWashWidth = canvas.InkWashWidth;
    this.ink.InkWash = canvas.InkWash;
    this.ink.ConfigurePenWidths(canvas.inkWidth, canvas.highlighterWidth ?? canvas.inkWidth);
    this.ink.CurrentAttributes.TaperKind = toTaperKind(canvas.inkStyle);
    this.ink.CurrentAttributes.Nib = canvas.penNib === 1 ? PenNib.Ellipse45 : PenNib.Round;
    const brush = canvas.inkStyle === INK_WASH_PEN_STYLE ? InkBrush.InkWash : InkBrush.Pen;
    this.ink.CurrentAttributes.Color = InkColor.fromPackedArgb(inkBrushColor(canvas, brush, false));
    this.ink.EraserRadius = toEraserRadius(canvas.eraserSize);
    this.ink.EraserMode = canvas.eraserType === 1 ? InkEraserMode.Area : InkEraserMode.WholeStroke;
    this.ink.ConfigureShapeRecognition(settings.inkToShape);
    this.ink.Palm.PenHasPriority = settings.gesture.PenHasPriority;
    this.ink.PalmErases = settings.gesture.PalmErases;
    this.ink.PalmMode = settings.gesture.PalmTouchMode ?? null;
    this.ink.ReconnectTouchEnabled = settings.gesture.ReconnectTouch === true;
    this.ink.SpeedEraserEnabled = canvas.SpeedEraser === true;
    this.ink.RepairLiftHook = canvas.RepairLiftHook === true;
  }

  private render(): void {
    const renderer = this.renderer;
    if (renderer === null) return;
    if (this.following && this.placement === null) {
      renderer.render(buildSceneFromCommands([], null, null), Invalidation.full());
      return;
    }
    const committed = this.commands.forDocument(this.ink.Document, false, this.ink.LayerVersion);
    const scene = buildSceneFromCommands(committed, null, null, matrixToArray(this.ink.ViewTransform));
    scene.Clip = this.placement?.clip ?? null;
    scene.LiveInk = this.liveCommands.get(this.ink.ActiveStroke, false);
    scene.Laser = this.ink.LaserTrail;
    renderer.render(scene, Invalidation.full());
  }

  private cancelPointers(): void {
    this.renderer?.clearPrediction();
    this.pointers.forEach((pointer: PointerSample) => {
      this.touchHistory.end(pointer.Id);
      this.ink.onPointerCanceled(pointer);
    });
    this.pointers.clear();
  }

  private draw(sample: PointerSample, type: TouchType): void {
    if (!this.writing || this.following && this.placement === null) return;
    if (type === TouchType.Down && !this.pointers.has(sample.Id)) {
      const clip = this.placement?.clip;
      if (clip !== undefined && (sample.X < clip[0] || sample.X >= clip[2] || sample.Y < clip[1] || sample.Y >= clip[3])) return;
      this.renderer?.clearPrediction();
      this.pointers.set(sample.Id, sample);
      this.ink.onPointerDown(sample);
      if (this.ink.liveStrokeFor(sample.Id) !== null) this.touchHistory.begin(sample);
    } else if (this.pointers.has(sample.Id)) {
      if (type === TouchType.Move) {
        this.pointers.set(sample.Id, sample);
        this.ink.onPointerMove(sample);
      } else if (type === TouchType.Up || type === TouchType.Cancel) {
        this.renderer?.clearPrediction();
        this.pointers.delete(sample.Id);
        this.touchHistory.end(sample.Id);
        this.ink.onPointerUp(sample, type === TouchType.Cancel);
      }
    }
  }

  private touch(event: TouchEvent): void {
    this.deferRender = true;
    try {
      this.processTouch(event);
    } finally {
      this.deferRender = false;
      if (this.renderPending) {
        this.renderPending = false;
        this.render();
      }
    }
  }

  private processTouch(event: TouchEvent): void {
    const kind = pointerKind(event.source, event.sourceTool);
    const usePressure = kind === PointerKind.Pen && this.appliedSettings?.canvas.UseHardwarePressure !== false;
    const useTilt = kind === PointerKind.Pen && this.appliedSettings?.canvas.UsePenTilt !== false;
    for (const point of event.changedTouches) {
      const pressure = (point.pressure ?? 0) > 0 ? Math.min((point.pressure ?? 0) / 65535, 1) : event.pressure;
      const hasPressure = usePressure && pressure > 0;
      const sample = new PointerSample(point.id, point.x, point.y, hasPressure ? pressure : 0.5,
        point.width ?? 0, point.height ?? 0, kind,
        event.timestamp / 1000000, false, false, useTilt ? event.tiltX : 0, useTilt ? event.tiltY : 0, hasPressure);
      if (this.writing && event.type === TouchType.Move && this.pointers.has(sample.Id)) {
        this.pointers.set(sample.Id, sample);
        this.touchHistory.move(event, sample, this.ink, 0, 0, this.widthVp, this.heightVp, usePressure);
        if (kind === PointerKind.Pen && this.ink.Tool === InkTool.Pen) this.updatePrediction(event);
      } else {
        this.draw(sample, event.type);
      }
    }
  }

  private updatePrediction(event: TouchEvent): void {
    const renderer = this.renderer;
    const stroke = this.ink.ActiveStroke;
    if (renderer === null || stroke === null || stroke.Count === 0) return;
    const view = this.ink.ViewTransform;
    const next = this.predictor.tail(event, stroke, Math.sqrt(Math.abs(view.M11 * view.M22 - view.M12 * view.M21)),
      (x: number, y: number) => this.ink.toWorld(x, y));
    if (next === null) {
      renderer.clearPrediction();
      return;
    }
    const last = stroke.Points[stroke.Count - 1];
    renderer.setPrediction([last.X, last.Y, next.X, next.Y],
      stroke.Attributes.effectiveColor().packedArgb(), last.Width > 0 ? last.Width : stroke.Attributes.BaseWidth);
  }

  private mouse(event: MouseEvent): void {
    const sample = new PointerSample(MOUSE_POINTER, event.x, event.y, 0.5, 0, 0, PointerKind.Mouse,
      event.timestamp / 1000000);
    if (event.action === MouseAction.Move) {
      this.draw(sample, TouchType.Move);
    } else if (event.button === MouseButton.Left) {
      if (event.action === MouseAction.Press) this.draw(sample, TouchType.Down);
      if (event.action === MouseAction.Release) this.draw(sample, TouchType.Up);
    }
  }

  private cancelMouse(): void {
    const mouse = this.pointers.get(MOUSE_POINTER);
    if (mouse !== undefined) this.draw(mouse, TouchType.Cancel);
  }

  build() {
    Stack() {
      InkCanvasSurface({
        onRendererReady: (renderer: CanvasInkRenderer) => {
          this.renderer = renderer;
          renderer.resize(this.widthVp, this.heightVp);
          this.render();
        }
      })
    }
    .width('100%').height('100%').backgroundColor(Color.Transparent).hitTestBehavior(HitTestMode.Block)
    .onAreaChange((_, next) => {
      this.widthVp = Number(next.width);
      this.heightVp = Number(next.height);
      this.renderer?.resize(this.widthVp, this.heightVp);
      this.render();
    })
    .onTouch(event => this.touch(event))
    .onMouse(event => this.mouse(event))
    .onHover(hovered => {
      if (!hovered) this.cancelMouse();
    })
  }
}
