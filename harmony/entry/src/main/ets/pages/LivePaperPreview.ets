// @parity src/InkCanvas.Modules.Visualizer/VisualizerWindow.Camera.cs
import { common } from '@kit.AbilityKit';
import { t } from '@inkcanvas/core';
import { LivePaperCamera, PaperCameraInfo } from './LivePaperCamera';

@Component
export struct LivePaperPreview {
  @Prop viewportWidth: number = 800;
  @Prop viewportHeight: number = 600;
  @Prop streamFrames: boolean = false;
  onStop: () => void = () => {};
  onCaptured: (bytes: Uint8Array) => void = () => {};
  onLiveFrame: (bytes: ArrayBuffer) => void = () => {};
  @State private ready: boolean = false;
  @State private taking: boolean = false;
  @State private info: PaperCameraInfo = { width: 1280, height: 720, index: 0, count: 0,
    minZoom: 1, maxZoom: 1, minExposure: 0, maxExposure: 0, tracking: false };
  @State private corners: number[] = [];
  @State private zoom: number = 1;
  @State private exposure: number = 0;
  private surface: XComponentController = new XComponentController();
  private camera: LivePaperCamera | null = null;
  private closing: boolean = false;
  private timeout: number = -1;
  private visible: boolean = true;

  aboutToDisappear(): void {
    this.visible = false;
    this.closing = true;
    clearTimeout(this.timeout);
    void this.camera?.stop();
    this.camera = null;
  }

  private async start(index: number): Promise<void> {
    if (!this.visible || this.closing) return;
    this.ready = false;
    this.corners = [];
    const previous = this.camera;
    const controller = new LivePaperCamera();
    if (this.streamFrames) controller.onLiveFrame = (bytes: ArrayBuffer) => {
      if (this.camera === controller && !this.closing) this.onLiveFrame(bytes);
    };
    this.camera = controller;
    await previous?.stop();
    if (!this.visible || this.closing || this.camera !== controller) return;
    controller.onReady = (info: PaperCameraInfo) => {
      if (this.camera !== controller || this.closing) return;
      this.info = info;
      this.zoom = Math.min(info.maxZoom, Math.max(info.minZoom, 1));
      this.exposure = 0;
      this.ready = true;
    };
    controller.onPaper = (points: number[]) => {
      if (this.camera === controller && !this.closing) this.corners = points;
    };
    controller.onError = (message: string) => {
      if (this.camera === controller) void this.finish(null, message);
    };
    controller.onPhoto = (bytes: Uint8Array) => {
      if (this.camera === controller && this.taking) void this.finish(bytes, '');
    };
    try {
      await controller.open(this.getUIContext().getHostContext() as common.UIAbilityContext,
        this.surface.getXComponentSurfaceId(), index);
    } catch (e) {
      if (this.camera === controller) await this.finish(null, (e as Error).message ||
        t('modules.other.visualizer.camera.notDetected'));
    }
  }

  private async finish(bytes: Uint8Array | null, message: string): Promise<void> {
    if (this.closing) return;
    this.closing = true;
    clearTimeout(this.timeout);
    this.ready = false;
    this.taking = false;
    await this.camera?.stop();
    if (!this.visible) return;
    if (message) this.notify(message);
    if (bytes !== null) this.onCaptured(bytes);
    else this.onStop();
  }

  private notify(message: string): void {
    try { this.getUIContext().getPromptAction().showToast({ message }); } catch {}
  }

  private async capture(): Promise<void> {
    if (this.taking || !this.ready || this.camera === null) return;
    this.taking = true;
    this.timeout = setTimeout(() => {
      void this.finish(null, t('modules.other.visualizer.camera.noFrame'));
    }, 12000);
    try { await this.camera.capture(); }
    catch { await this.finish(null, t('modules.other.visualizer.camera.captureFailed')); }
  }

  private previewWidth(): number {
    return Math.max(1, Math.min(this.viewportWidth - 32,
      Math.max(120, this.viewportHeight - 188) * this.info.width / this.info.height));
  }

  private previewHeight(): number {
    return this.previewWidth() * this.info.height / this.info.width;
  }

  build() {
    Column({ space: 8 }) {
      Row({ space: 8 }) {
        Text(t('modules.other.visualizer.window.live')).fontSize(18).fontColor(Color.White)
        if (!this.ready || this.taking) {
          LoadingProgress().width(22).height(22).color(Color.White)
        } else {
          Text(this.info.width + ' × ' + this.info.height).fontSize(13).fontColor('#C8C8C8')
        }
        Blank()
        Button(t('modules.other.visualizer.camera.stopPreview')).onClick(() => { void this.finish(null, ''); })
      }.width('100%')
      Stack({ alignContent: Alignment.Center }) {
        XComponent({ id: 'paperPreview', type: XComponentType.SURFACE, controller: this.surface })
          .width('100%').height('100%')
          .onLoad(() => { void this.start(-1); })
          .onDestroy(() => { void this.finish(null, ''); })
        if (this.corners.length === 8) {
          Polygon().width('100%').height('100%').points([
            [this.corners[0] * this.previewWidth(), this.corners[1] * this.previewHeight()],
            [this.corners[2] * this.previewWidth(), this.corners[3] * this.previewHeight()],
            [this.corners[4] * this.previewWidth(), this.corners[5] * this.previewHeight()],
            [this.corners[6] * this.previewWidth(), this.corners[7] * this.previewHeight()]
          ]).fill('#1000FFAC').stroke('#43E99D').strokeWidth(3).hitTestBehavior(HitTestMode.None)
        }
      }.width(this.previewWidth()).height(this.previewHeight())
      Scroll() {
        Row({ space: 12 }) {
          if (!this.streamFrames) {
            Button(t('modules.other.visualizer.toolbar.capture')).enabled(this.ready && !this.taking)
              .onClick(() => { void this.capture(); })
          }
          if (this.info.count > 1) {
            Button(t('modules.other.visualizer.toolbar.camera') + ' ' + (this.info.index + 1) + '/' + this.info.count)
              .enabled(this.ready && !this.taking).onClick(() => { void this.start(this.info.index + 1); })
          }
          Button(t('modules.other.visualizer.camera.autofocus')).enabled(this.ready && !this.taking)
            .onClick(() => {
              this.notify(t(this.camera?.autofocus() ? 'modules.other.visualizer.camera.autofocusDone' :
                'modules.other.visualizer.camera.autofocusUnsupported'));
            })
          if (this.info.maxZoom > this.info.minZoom) {
            Text(t('modules.other.visualizer.toolbar.zoom', Math.round(this.zoom * 100))).fontColor(Color.White)
            Slider({ value: this.zoom, min: this.info.minZoom, max: this.info.maxZoom, step: 0.1 })
              .width(150).enabled(this.ready && !this.taking)
              .onChange((value: number) => { this.zoom = value; this.camera?.zoom(value); })
          }
          if (this.info.maxExposure > this.info.minExposure) {
            Text(t('modules.other.visualizer.camera.exposure')).fontColor(Color.White)
            Slider({ value: this.exposure, min: this.info.minExposure, max: this.info.maxExposure, step: 0.1 })
              .width(150).enabled(this.ready && !this.taking)
              .onChange((value: number) => { this.exposure = value; this.camera?.exposure(value); })
          }
        }
      }.height(64).width('100%').scrollable(ScrollDirection.Horizontal)
    }.width('100%').height('100%').padding(16).justifyContent(FlexAlign.Center).backgroundColor('#101012')
  }
}
