import { t } from '@inkcanvas/core';
import { IconGlyph, WindowsGlyph } from '@inkcanvas/controls';
import { cameraViewSize, containCameraViewport, defaultCameraViewport, fitCameraView, panCameraViewport,
  zoomCameraViewport } from './PaperCameraGeometry';
import type { CameraViewport } from './PaperCameraGeometry';
import { drawCameraViewport, drawPaperInk, drawPaperStill } from './PaperCameraStill';
import type { PaperComparison } from './PaperCameraStill';
import { DocumentFrame } from './DocumentFrame';

@Component
export struct PaperZoomControls {
  @Prop zoom: number = 1;
  onScale: (factor: number) => void = () => {};
  onFit: () => void = () => {};

  private label(direction: number): string {
    return t(direction < 0 ? 'modules.other.visualizer.toolbar.zoomOut' :
      direction > 0 ? 'modules.other.visualizer.toolbar.zoomIn' : 'modules.other.visualizer.toolbar.resetZoom');
  }

  private available(direction: number): boolean { return direction > 0 ? this.zoom < 6 : this.zoom > 1; }

  @Builder
  private ZoomButton(direction: number) {
    Button({ type: ButtonType.Normal }) {
      IconGlyph({ symbol: '', fallback: direction < 0 ? '−' : direction > 0 ? '+' : '↔', color: '#ECF3FD', size: 20,
        fluentCodepoint: direction < 0 ? WindowsGlyph.ZoomOut : direction > 0 ? WindowsGlyph.ZoomIn : WindowsGlyph.FitPage,
        useIconFont: true, enabled: true })
    }.width(44).height(44).padding(0).borderRadius(8).backgroundColor('#223149')
      .enabled(this.available(direction)).opacity(this.available(direction) ? 1 : 0.46)
      .accessibilityText(this.label(direction)).bindTips(this.label(direction))
      .onClick(() => { if (direction === 0) this.onFit(); else this.onScale(direction > 0 ? 1.4 : 1 / 1.4); })
  }

  build() {
    Row({ space: 3 }) {
      this.ZoomButton(-1)
      this.ZoomButton(0)
      this.ZoomButton(1)
    }.width('100%').height(44).justifyContent(FlexAlign.Center)
  }
}

@Component
export struct PaperReferencePane {
  @Prop @Watch('referenceChanged') reference: PaperComparison | null = null;
  @State private view: CameraViewport = defaultCameraViewport();
  private canvas: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private ready: boolean = false;
  private scheduled: boolean = false;
  private gestureStart: CameraViewport = defaultCameraViewport();
  private pinchX: number = 0.5;
  private pinchY: number = 0.5;
  private fittedWidth: number = 1;
  private fittedHeight: number = 1;

  aboutToDisappear(): void { this.ready = false; }

  private referenceChanged(): void {
    this.view = defaultCameraViewport();
    this.draw();
  }

  private setView(view: CameraViewport): void {
    this.view = containCameraViewport(view, this.fittedWidth, this.fittedHeight);
    if (!this.ready || this.scheduled) return;
    this.scheduled = true;
    this.getUIContext().postFrameCallback(new DocumentFrame(() => {
      this.scheduled = false;
      this.draw();
    }));
  }

  private draw(): void {
    const source = this.reference;
    const canvas = this.canvas;
    if (!this.ready || source === null || canvas.width <= 0 || canvas.height <= 0) return;
    const turned = cameraViewSize(source.still.size.width, source.still.size.height, source.rotation);
    const size = fitCameraView(turned.width, turned.height, canvas.width, canvas.height);
    this.fittedWidth = size.width / canvas.width;
    this.fittedHeight = size.height / canvas.height;
    const view = containCameraViewport(this.view, this.fittedWidth, this.fittedHeight);
    if (this.view.x !== view.x || this.view.y !== view.y) this.view = view;
    canvas.clearRect(0, 0, canvas.width, canvas.height);
    drawCameraViewport(canvas, canvas.width, canvas.height, view, () => {
      canvas.translate((canvas.width - size.width) / 2, (canvas.height - size.height) / 2);
      drawPaperStill(canvas, source.still, size.width, size.height, source.rotation, source.mirror);
      drawPaperInk(canvas, source.ink, size.width, size.height, source.rotation, source.mirror);
    });
  }

  build() {
    Column({ space: 4 }) {
      Text(t('modules.other.visualizer.panes.reference')).width('100%').fontSize(13).fontWeight(FontWeight.Medium)
        .fontColor('#ECF3FD').maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis }).textAlign(TextAlign.Center)
      Canvas(this.canvas).width('100%').layoutWeight(1).backgroundColor('#05080D').borderRadius(8).clip(true)
        .onReady(() => { this.ready = true; this.draw(); }).onAreaChange(() => this.draw())
        .gesture(GestureGroup(GestureMode.Exclusive,
          PinchGesture().onActionStart((event: GestureEvent) => {
            this.gestureStart = this.view;
            this.pinchX = event.pinchCenterX / Math.max(1, this.canvas.width);
            this.pinchY = event.pinchCenterY / Math.max(1, this.canvas.height);
          }).onActionUpdate((event: GestureEvent) => {
            this.setView(zoomCameraViewport(this.gestureStart, event.scale, this.pinchX, this.pinchY,
              event.pinchCenterX / Math.max(1, this.canvas.width), event.pinchCenterY / Math.max(1, this.canvas.height)));
          }),
          PanGesture({ fingers: 1 }).onActionStart(() => { this.gestureStart = this.view; }).onActionUpdate((event: GestureEvent) => {
            this.setView(panCameraViewport(this.gestureStart.zoom, this.gestureStart.x + event.offsetX / Math.max(1, this.canvas.width),
              this.gestureStart.y + event.offsetY / Math.max(1, this.canvas.height)));
          })))
      PaperZoomControls({ zoom: this.view.zoom, onScale: (factor: number) => this.setView(zoomCameraViewport(this.view, factor)),
        onFit: () => this.setView(defaultCameraViewport()) })
    }.width('100%').height('100%')
  }
}
