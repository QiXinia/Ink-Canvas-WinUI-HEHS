import { image } from '@kit.ImageKit';
import { t } from '@inkcanvas/core';
import { IconGlyph, WindowsGlyph, themeTokens } from '@inkcanvas/controls';
import { BoardCloud, BoardCloudHttpError } from '@inkcanvas/platform';
import type { CloudPresentationEntry } from '@inkcanvas/platform';
import { CloudPresentationLogin } from './CloudPresentationLogin';
import { PresentationBackButton } from './PresentationBackButton';
import { CloudPresentationChart } from './CloudPresentationChart';
import { CloudPresentationWatch, CloudWatchEnd } from './CloudPresentationWatch';
import type { CloudWatchFrame } from './CloudPresentationWatch';
import { chartFocus, containPresentationZoom, presentationScale } from './CloudPresentationViewport';
import type { PresentationZoom } from './CloudPresentationViewport';
import type { LabFrame } from './LabBridgeProtocol';

export class CloudViewerNavigation {
  private closeTop: (() => void) | null = null;
  private disconnect: (() => void) | null = null;
  bind(handler: (() => void) | null, disconnect: (() => void) | null = null): void {
    this.closeTop = handler;
    this.disconnect = disconnect;
  }
  back(): boolean {
    if (this.closeTop === null) return false;
    this.closeTop();
    return true;
  }
  suspend(): void { this.disconnect?.(); }
}

function cloudWatchFailure(error: Object): CloudWatchEnd {
  if (error instanceof BoardCloudHttpError) {
    if (error.status === 401 || error.status === 403) return CloudWatchEnd.Unauthorized;
    if (error.status === 404) return CloudWatchEnd.Ended;
    if (error.status >= 400 && error.status < 500 && error.status !== 408 && error.status !== 429) return CloudWatchEnd.Invalid;
  }
  if (error instanceof SyntaxError || (error instanceof Error && /^Invalid .*presentation/.test(error.message))) {
    return CloudWatchEnd.Invalid;
  }
  return CloudWatchEnd.Connection;
}

@Component
export struct CloudPresentationViewer {
  @Prop dark: boolean = false;
  @Prop viewWidth: number = 0;
  @Prop viewHeight: number = 0;
  @Prop @Watch('visibilityChanged') inBackground: boolean = false;
  @Prop @Watch('visibilityChanged') allowed: boolean = true;
  navigation: CloudViewerNavigation = new CloudViewerNavigation();
  onClose: () => void = () => {};

  @State private signedIn: boolean = false;
  @State private busy: boolean = false;
  @State private status: string = '';
  @State private entries: CloudPresentationEntry[] = [];
  @State private selected: CloudPresentationEntry | null = null;
  @State private chart: LabFrame | null = null;
  @State private pixels: image.PixelMap | null = null;
  @State private zoom: PresentationZoom = { scale: 1, x: 0, y: 0 };
  @State private xFocus: number = 0.5;

  private client = new BoardCloud();
  private watch = new CloudPresentationWatch((id: string, revision: number) => this.client.pullPresentationFrame(id, revision),
    () => this.client.cancelRequest(), cloudWatchFailure);
  private visible: boolean = true;
  private generation: number = 0;
  private imageWidth: number = 0;
  private imageHeight: number = 0;
  private stageWidth: number = 0;
  private stageHeight: number = 0;
  private pinchStart: PresentationZoom = { scale: 1, x: 0, y: 0 };
  private panStart: PresentationZoom = { scale: 1, x: 0, y: 0 };
  private gestureFocus: number = 0.5;
  private previousPixels: image.PixelMap | null = null;

  aboutToAppear(): void {
    this.visible = true;
    this.navigation.bind(() => this.back(), () => this.reset());
  }

  aboutToDisappear(): void {
    this.visible = false;
    this.navigation.bind(null);
    this.reset();
  }

  private visibilityChanged(): void {
    if (!this.inBackground && this.allowed) return;
    this.reset();
    if (!this.allowed && this.visible) this.onClose();
  }

  private canConnect(): boolean { return this.visible && !this.inBackground && this.allowed; }

  private reset(): void {
    this.generation++;
    this.watch.stop();
    this.client.close();
    this.clearFrame();
    this.selected = null;
    this.signedIn = false;
    this.busy = false;
    this.entries = [];
    this.status = '';
  }

  private back(): void {
    if (this.selected !== null) {
      this.leaveSession();
      return;
    }
    this.reset();
    this.onClose();
  }

  private async signIn(endpoint: string, email: string, password: string): Promise<void> {
    if (this.busy || !this.canConnect() || !endpoint.trim() || !email.trim() || !password) return;
    const generation = ++this.generation;
    this.busy = true;
    this.status = '';
    try {
      await this.client.authenticate(endpoint, email, password);
      if (this.generation !== generation || !this.canConnect()) return;
      this.signedIn = true;
      await this.loadEntries(generation);
    } catch (error) {
      if (this.generation === generation) this.showFailure(cloudWatchFailure(error as Object));
    } finally {
      if (this.generation === generation) this.busy = false;
    }
  }

  private async refresh(): Promise<void> {
    if (!this.signedIn || this.busy || this.selected !== null || !this.canConnect()) return;
    const generation = ++this.generation;
    this.status = '';
    this.busy = true;
    try {
      await this.loadEntries(generation);
    } catch (error) {
      if (this.generation === generation) this.showFailure(cloudWatchFailure(error as Object));
    } finally {
      if (this.generation === generation) this.busy = false;
    }
  }

  private async loadEntries(generation: number): Promise<void> {
    const entries = await this.client.listPresentations();
    if (this.generation === generation && this.canConnect()) this.entries = entries;
  }

  private choose(entry: CloudPresentationEntry): void {
    if (!this.signedIn || this.busy || !this.entries.includes(entry) || !this.canConnect()) return;
    this.leaveSession();
    const generation = this.generation;
    this.selected = entry;
    this.watch.start(entry, async (frame: CloudWatchFrame): Promise<void> => {
      await this.showFrame(frame, generation);
    }, (reason: CloudWatchEnd): void => {
      if (this.generation !== generation) return;
      this.leaveSession();
      if (reason === CloudWatchEnd.Ended) this.entries = this.entries.filter((item: CloudPresentationEntry) => item.id !== entry.id);
      this.showFailure(reason);
    });
  }

  private leaveSession(): void {
    this.generation++;
    this.watch.stop();
    this.selected = null;
    this.status = '';
    this.clearFrame();
  }

  private showFailure(reason: CloudWatchEnd): void {
    if (reason === CloudWatchEnd.Unauthorized) {
      this.reset();
      this.status = t('modules.other.cloudSync.service.unauthorized');
    } else if (reason === CloudWatchEnd.Ended) this.status = t('app.presentation.ended');
    else if (reason === CloudWatchEnd.Timeout) this.status = t('app.presentation.cloudWatchTimeout');
    else if (reason === CloudWatchEnd.Invalid) this.status = t('app.presentation.invalid');
    else this.status = t('app.presentation.cloudWatchFailed');
  }

  private clearFrame(): void {
    const last = this.pixels;
    const previous = this.previousPixels;
    this.pixels = null;
    this.previousPixels = null;
    this.chart = null;
    this.imageWidth = 0;
    this.imageHeight = 0;
    this.fit();
    void last?.release().catch(() => {});
    void previous?.release().catch(() => {});
  }

  private async showFrame(frame: CloudWatchFrame, generation: number): Promise<void> {
    if (this.generation !== generation || !this.canConnect()) return;
    if (frame.lab !== undefined) {
      this.chart = frame.lab;
      return;
    }
    if (frame.jpeg === undefined) throw new Error('Missing cloud JPEG');
    const source = image.createImageSource(frame.jpeg);
    let decoded: image.PixelMap | null = null;
    try {
      const size = (await source.getImageInfo()).size;
      if (this.generation !== generation || !this.canConnect()) return;
      if (size.width < 1 || size.height < 1 || size.width > 4096 || size.height > 4096 || size.width * size.height > 8388608) {
        throw new Error('Invalid cloud JPEG geometry');
      }
      const scale = Math.min(1, 1920 / Math.max(size.width, size.height));
      decoded = await source.createPixelMap({ desiredSize: {
        width: Math.max(1, Math.round(size.width * scale)), height: Math.max(1, Math.round(size.height * scale))
      } });
      if (this.generation !== generation || !this.canConnect()) return;
      if (this.imageWidth !== size.width || this.imageHeight !== size.height) {
        this.imageWidth = size.width;
        this.imageHeight = size.height;
        this.fit();
      }
      const obsolete = this.previousPixels;
      this.previousPixels = this.pixels;
      this.pixels = decoded;
      decoded = null;
      try { await obsolete?.release(); } catch {}
    } finally {
      try { await decoded?.release(); } catch {}
      try { await source.release(); } catch {}
    }
  }

  private fit(): void {
    this.zoom = { scale: 1, x: 0, y: 0 };
    this.xFocus = 0.5;
  }

  private zoomTo(base: PresentationZoom, scale: number, centerX: number, centerY: number): void {
    const next = presentationScale(scale);
    if (this.selected?.kind === 'lab') {
      const chartWidth = Math.max(1, this.stageWidth - (this.stageWidth < 360 ? 68 : 78));
      const left = this.stageWidth - chartWidth - 15;
      const fraction = Math.max(0, Math.min(1, (centerX - left) / chartWidth));
      this.xFocus = chartFocus(next, this.gestureFocus + (fraction - 0.5) * (1 / base.scale - 1 / next));
      this.zoom = { scale: next, x: 0, y: 0 };
      return;
    }
    const ratio = next / base.scale;
    this.zoom = containPresentationZoom(this.imageWidth, this.imageHeight, this.stageWidth, this.stageHeight, {
      scale: next, x: base.x * ratio + (centerX - this.stageWidth / 2) * (1 - ratio),
      y: base.y * ratio + (centerY - this.stageHeight / 2) * (1 - ratio)
    });
  }

  private zoomBy(factor: number): void {
    this.gestureFocus = this.xFocus;
    this.zoomTo(this.zoom, this.zoom.scale * factor, this.stageWidth / 2, this.stageHeight / 2);
  }

  private pan(event: GestureEvent): void {
    if (this.selected?.kind === 'lab') {
      const graphWidth = Math.max(1, this.stageWidth - (this.stageWidth < 360 ? 68 : 78));
      this.xFocus = chartFocus(this.zoom.scale, this.gestureFocus - event.offsetX / graphWidth / this.zoom.scale);
    } else {
      this.zoom = containPresentationZoom(this.imageWidth, this.imageHeight, this.stageWidth, this.stageHeight, {
        scale: this.panStart.scale, x: this.panStart.x + event.offsetX, y: this.panStart.y + event.offsetY
      });
    }
  }

  @Builder
  private ZoomButton(direction: number) {
    Button({ type: ButtonType.Normal }) {
      IconGlyph({ symbol: '', fallback: direction < 0 ? '−' : direction > 0 ? '+' : '↔', size: 21,
        color: themeTokens(this.dark).textPrimary, fluentCodepoint: direction < 0 ? WindowsGlyph.ZoomOut :
          direction > 0 ? WindowsGlyph.ZoomIn : WindowsGlyph.FitPage, useIconFont: true, enabled: true })
    }.width(44).height(44).padding(0).borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
      .enabled(this.canZoom(direction)).opacity(this.canZoom(direction) ? 1 : 0.45)
      .accessibilityText(this.zoomLabel(direction)).bindTips(this.zoomLabel(direction))
      .onClick(() => { if (direction === 0) this.fit(); else this.zoomBy(direction > 0 ? 1.3 : 1 / 1.3); })
  }

  private canZoom(direction: number): boolean {
    return (this.pixels !== null || this.chart !== null) && (direction > 0 ? this.zoom.scale < 6 : this.zoom.scale > 1);
  }

  private zoomLabel(direction: number): string {
    return t(direction < 0 ? 'app.courseware.zoomOut' : direction > 0 ? 'app.courseware.zoomIn' : 'modules.infinite.command.fitContent');
  }

  @Builder
  private Controls(vertical: boolean) {
    Flex({ direction: vertical ? FlexDirection.Column : FlexDirection.Row,
      alignItems: ItemAlign.Center, justifyContent: FlexAlign.Center }) {
      this.ZoomButton(-1)
      this.ZoomButton(0)
      this.ZoomButton(1)
    }.width(vertical ? 52 : '100%').height(vertical ? '100%' : 46)
  }

  @Builder
  private Stage() {
    Stack({ alignContent: Alignment.Center }) {
      if (this.pixels !== null) {
        Image(this.pixels).width('100%').height('100%').objectFit(ImageFit.Contain)
          .scale({ x: this.zoom.scale, y: this.zoom.scale }).translate({ x: this.zoom.x, y: this.zoom.y })
          .accessibilityText(this.selected?.title ?? '')
      } else if (this.chart !== null) {
        CloudPresentationChart({ frame: this.chart, dark: this.dark, focus: this.xFocus, chartZoom: this.zoom.scale })
      } else {
        Column({ space: 8 }) {
          LoadingProgress().width(28).height(28).color(themeTokens(this.dark).accent)
          Text(t('app.presentation.noData')).fontSize(14).fontColor(themeTokens(this.dark).textSecondary)
        }
      }
    }.height('100%').layoutWeight(1).borderRadius(8).clip(true)
      .backgroundColor(this.selected?.kind === 'screen' && this.pixels !== null ? '#0D141B' : themeTokens(this.dark).surfaceAlt)
      .onAreaChange((_, area: Area) => {
        this.stageWidth = Number(area.width);
        this.stageHeight = Number(area.height);
        if (this.selected?.kind === 'screen') {
          this.zoom = containPresentationZoom(this.imageWidth, this.imageHeight, this.stageWidth, this.stageHeight, this.zoom);
        }
      })
      .gesture(GestureGroup(GestureMode.Exclusive,
        PinchGesture().onActionStart(() => { this.pinchStart = this.zoom; this.gestureFocus = this.xFocus; })
          .onActionUpdate((event: GestureEvent) => {
            if (this.pixels !== null || this.chart !== null) {
              this.zoomTo(this.pinchStart, this.pinchStart.scale * event.scale, event.pinchCenterX, event.pinchCenterY);
            }
          }),
        PanGesture().onActionStart(() => { this.panStart = this.zoom; this.gestureFocus = this.xFocus; })
          .onActionUpdate((event: GestureEvent) => this.pan(event))))
  }

  @Builder
  private List() {
    Column({ space: 8 }) {
      Text(t('app.presentation.cloudSessions')).fontSize(15).width('100%').fontColor(themeTokens(this.dark).textPrimary)
      if (this.busy) {
        LoadingProgress().width(26).height(26).color(themeTokens(this.dark).accent)
      }
      if (!this.busy && this.entries.length === 0 && !this.status) {
        Text(t('app.presentation.cloudEmpty')).fontSize(14).width('100%').fontColor(themeTokens(this.dark).textSecondary)
      }
      if (this.status) {
        Text(this.status).fontSize(14).width('100%').fontColor(themeTokens(this.dark).textSecondary)
      }
      ForEach(this.entries, (entry: CloudPresentationEntry) => {
        Button({ type: ButtonType.Normal }) {
          Row({ space: 10 }) {
            IconGlyph({ symbol: '', fallback: '', size: 22, color: themeTokens(this.dark).accent,
              fluentCodepoint: entry.kind === 'lab' ? WindowsGlyph.TimerWpf : WindowsGlyph.Video, useIconFont: true, enabled: true })
            Column({ space: 2 }) {
              Text(entry.title).fontSize(16).maxLines(2).width('100%').fontColor(themeTokens(this.dark).textPrimary)
              Text(t(entry.kind === 'lab' ? 'app.presentation.labTitle' : 'app.presentation.screenShare'))
                .fontSize(13).width('100%').fontColor(themeTokens(this.dark).textSecondary)
            }.layoutWeight(1)
          }.width('100%')
        }.width('100%').constraintSize({ minHeight: 54 }).padding(10).borderRadius(8)
          .backgroundColor(themeTokens(this.dark).surfaceAlt).enabled(!this.busy)
          .accessibilityText(entry.title + ' ' + t(entry.kind === 'lab' ? 'app.presentation.labTitle' : 'app.presentation.screenShare'))
          .onClick(() => this.choose(entry))
      }, (entry: CloudPresentationEntry) => entry.id + ':' + entry.title + ':' + entry.kind)
      Row({ space: 8 }) {
        Button(t('modules.library.window.refresh')).constraintSize({ minHeight: 44 }).enabled(!this.busy)
          .onClick(() => { void this.refresh(); })
        Button(t('modules.other.cloudSync.view.logout')).constraintSize({ minHeight: 44 }).onClick(() => this.reset())
      }.width('100%')
    }.width('100%').constraintSize({ maxWidth: 620 }).padding(16)
  }

  build() {
    Column({ space: 5 }) {
      Row({ space: 8 }) {
        PresentationBackButton({ dark: this.dark, onBack: () => this.back() })
        Text(this.selected?.title ?? t('app.presentation.cloudWatch')).fontSize(18).fontWeight(FontWeight.Medium)
          .layoutWeight(1).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis }).fontColor(themeTokens(this.dark).textPrimary)
      }.width('100%')
      if (!this.signedIn) {
        Scroll() {
          Column() {
            CloudPresentationLogin({ dark: this.dark, busy: this.busy, status: this.status, watching: true,
              onStart: (endpoint: string, email: string, password: string) => { void this.signIn(endpoint, email, password); } })
          }.width('100%').padding({ top: 8, bottom: 8 })
        }.width('100%').layoutWeight(1).align(this.viewHeight < 430 ? Alignment.Top : Alignment.Center).scrollBar(BarState.Auto)
      } else if (this.selected === null) {
        Scroll() {
          this.List()
        }.width('100%').layoutWeight(1).align(Alignment.Top).scrollBar(BarState.Auto)
      } else {
        Row({ space: 4 }) {
          this.Stage()
          if (this.viewWidth > 560 && this.viewHeight < 440) {
            this.Controls(true)
          }
        }.width('100%').layoutWeight(1)
        if (this.viewWidth <= 560 || this.viewHeight >= 440) {
          this.Controls(false)
        }
      }
    }.width('100%').height('100%').padding({ left: 8, right: 8, top: 4, bottom: 4 })
      .backgroundColor(themeTokens(this.dark).surface)
  }
}
