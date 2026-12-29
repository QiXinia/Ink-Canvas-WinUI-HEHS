import { LengthMetrics, promptAction } from '@kit.ArkUI';
import { webview } from '@kit.ArkWeb';
import { url } from '@kit.ArkTS';
import { pasteboard } from '@kit.BasicServicesKit';
import { picker, fileIo } from '@kit.CoreFileKit';
import { hilog } from '@kit.PerformanceAnalysisKit';
import { Matrix3x2, matrixToArray, stringifyIcink, t } from '@inkcanvas/core';
import { ToolbarGlyph, WindowsGlyph, themeTokens } from '@inkcanvas/controls';
import { InkCanvasSurface, CanvasInkRenderer, PointerKind, pointerKind } from '@inkcanvas/platform';
import { InkController, InkTool, InkEraserMode, PointerSample, buildSceneFromCommands,
  LiveStrokeCommands, Invalidation, CommittedStrokeCommands } from '@inkcanvas/ink';

const MOUSE_POINTER_ID = -1;
const READ_VIEWPORT = `(() => {
  const viewport = window.visualViewport;
  const pageLeft = viewport?.pageLeft ?? window.scrollX;
  const pageTop = viewport?.pageTop ?? window.scrollY;
  const scale = (viewport?.scale ?? 1) * window.devicePixelRatio;
  const pane = window.__inkCanvasScrollPane;
  if (!pane) return [pageLeft, pageTop, scale].join(',');
  if (!pane.isConnected) return '';
  const rect = pane.getBoundingClientRect();
  const left = rect.left + pane.clientLeft - (viewport?.offsetLeft ?? 0);
  const top = rect.top + pane.clientTop - (viewport?.offsetTop ?? 0);
  return [pane.scrollLeft - left, pane.scrollTop - top, scale,
    left, top, left + pane.clientWidth, top + pane.clientHeight].join(',');
})()`;
const FIND_SCROLL_PANE = `((x, y) => {
  const view = window.visualViewport;
  let element = document.elementFromPoint((view?.offsetLeft ?? 0) + (view?.width ?? innerWidth) * x,
    (view?.offsetTop ?? 0) + (view?.height ?? innerHeight) * y);
  while (element && element !== document.body && element !== document.documentElement) {
    const style = getComputedStyle(element);
    if ((element.scrollHeight > element.clientHeight && /auto|scroll/.test(style.overflowY)) ||
        (element.scrollWidth > element.clientWidth && /auto|scroll/.test(style.overflowX))) {
      window.__inkCanvasScrollPane = element;
      const identities = window.__inkCanvasPaneIds ||= new WeakMap();
      if (!identities.has(element)) {
        window.__inkCanvasPaneSequence = (window.__inkCanvasPaneSequence || 0) + 1;
        identities.set(element, window.__inkCanvasPaneSequence);
      }
      return identities.get(element);
    }
    element = element.parentElement;
  }
  return 0;
})`;

function secureAddress(value: string): string {
  try {
    const address = url.URL.parseURL(value.trim());
    return address.protocol === 'https:' && address.hostname.length > 0 &&
      address.username.length === 0 && address.password.length === 0 ? address.href : '';
  } catch {
    return '';
  }
}

@Component
export struct WebAnnotationPanel {
  onClose: () => void = () => {};
  @State private address: string = '';
  @State private source: string = '';
  @State private ready: boolean = false;
  @State private mode: number = 0;
  @State private status: string = '';
  private web: webview.WebviewController = new webview.WebviewController();
  private pages: Map<string, InkController> = new Map<string, InkController>();
  private ink: InkController | null = null;
  private renderer: CanvasInkRenderer | null = null;
  private commands: CommittedStrokeCommands = new CommittedStrokeCommands();
  private liveCommands: LiveStrokeCommands = new LiveStrokeCommands();
  private pageInk: InkController | null = null;
  private paneDocuments: Map<number, InkController> = new Map<number, InkController>();
  private paneClip: number[] | null = null;
  private paneTimer: number = -1;
  @State private followingPane: boolean = false;
  @State private selectingPane: boolean = false;
  private widthVp: number = 0;
  private heightVp: number = 0;
  @State private viewportReady: boolean = false;
  private navigation: number = 0;
  private followTimer: number = -1;
  private followInProgress: boolean = false;
  private followPending: boolean = false;
  private loadingAddress: string = '';
  private loadFailed: boolean = false;
  private activePointer: PointerSample | null = null;
  private saving: boolean = false;

  private openPage(): void {
    const next = secureAddress(this.address);
    if (next.length === 0) {
      this.status = t('app.webAnnotation.invalidAddress');
      return;
    }
    this.status = '';
    if (this.source.length === 0) this.source = next;
    else this.web.loadUrl(next);
  }

  private async pasteAddress(result: PasteButtonOnClickResult): Promise<void> {
    if (result !== PasteButtonOnClickResult.SUCCESS) return;
    try {
      const data = await pasteboard.getSystemPasteboard().getData();
      const address = secureAddress(data.getPrimaryText());
      if (address.length === 0) {
        this.status = t('app.webAnnotation.clipboardInvalid');
        return;
      }
      this.address = address;
      this.status = '';
    } catch {
      this.status = t('app.webAnnotation.clipboardUnavailable');
    }
  }

  private beginPage(address: string): void {
    this.finishPointer();
    this.stopFollowingPane();
    this.paneDocuments.clear();
    this.ready = false;
    this.navigation++;
    this.viewportReady = false;
    this.loadingAddress = secureAddress(address);
    this.loadFailed = false;
    this.status = '';
    const key = this.loadingAddress.split('#')[0];
    if (key.length === 0) {
      this.ink = null;
      this.pageInk = null;
    } else {
      let page = this.pages.get(key);
      if (page === undefined) {
        page = new InkController();
        page.Invalidated = () => this.redraw();
        this.pages.set(key, page);
      }
      this.pageInk = page;
      this.ink = page;
      this.setMode(0);
    }
    this.redraw();
  }

  private stopFollowingPane(): void {
    if (this.paneTimer >= 0) clearInterval(this.paneTimer);
    this.paneTimer = -1;
    this.followingPane = false;
    this.selectingPane = false;
    this.paneClip = null;
  }

  private async toggleFollowingPane(): Promise<void> {
    if (!this.ready || this.pageInk === null) return;
    this.finishPointer();
    const navigation = this.navigation;
    if (this.followingPane) {
      await this.web.runJavaScript('delete window.__inkCanvasScrollPane');
      if (navigation !== this.navigation) return;
      this.stopFollowingPane();
      this.ink = this.pageInk;
    } else {
      this.setMode(0);
      this.selectingPane = !this.selectingPane;
      this.status = this.selectingPane ? t('app.webAnnotation.pickScrollArea') : '';
      return;
    }
    this.setMode(0);
    this.status = '';
    this.viewportReady = false;
    this.redraw();
    this.follow();
  }

  private async selectPane(x: number, y: number): Promise<void> {
    if (!this.selectingPane || this.widthVp <= 0 || this.heightVp <= 0 ||
      !Number.isFinite(x) || !Number.isFinite(y)) return;
    this.selectingPane = false;
    const navigation = this.navigation;
    try {
      const id = Number(await this.web.runJavaScript(`${FIND_SCROLL_PANE}(${x / this.widthVp},${y / this.heightVp})`));
      if (navigation !== this.navigation) return;
      if (!Number.isInteger(id) || id <= 0) {
        this.status = t('app.webAnnotation.noScrollArea');
        return;
      }
      let pane = this.paneDocuments.get(id);
      if (pane === undefined) {
        pane = new InkController();
        pane.Invalidated = () => this.redraw();
        this.paneDocuments.set(id, pane);
      }
      this.ink = pane;
      this.followingPane = true;
      this.paneTimer = setInterval(() => this.follow(), 100);
      this.status = '';
      this.viewportReady = false;
      this.redraw();
      this.follow();
    } catch {
      if (navigation === this.navigation) this.status = t('app.webAnnotation.switchFollowAreaFailed');
    }
  }

  private setMode(mode: number): void {
    this.finishPointer();
    this.mode = mode;
    if (this.ink !== null) {
      this.ink.Tool = mode === 2 ? InkTool.Eraser : InkTool.Pen;
      this.ink.EraserMode = InkEraserMode.WholeStroke;
    }
  }

  private follow(): void {
    if (!this.ready || this.ink === null) return;
    this.followPending = true;
    if (this.followTimer >= 0 || this.followInProgress) return;
    this.followTimer = setTimeout(() => {
      this.followTimer = -1;
      this.readViewport();
    }, 16);
  }

  private async readViewport(): Promise<void> {
    const ink = this.ink;
    if (!this.ready || ink === null) return;
    this.followPending = false;
    this.followInProgress = true;
    const navigation = this.navigation;
    try {
      const result = await this.web.runJavaScript(READ_VIEWPORT);
      if (this.navigation !== navigation || !this.ready || this.ink !== ink) return;
      const serialized = result.startsWith('"') ? JSON.parse(result) as string : result;
      const parts = serialized.split(',').map(value => Number(value));
      if ((parts.length !== 3 && parts.length !== 7) || !parts.every(value => Number.isFinite(value))) {
        throw new Error('Invalid visual viewport');
      }
      // The visible document origin is in CSS pixels. Convert to the ink surface's vp.
      const scale = parts[2] * this.getUIContext().px2vp(1);
      const x = -parts[0] * scale;
      const y = -parts[1] * scale;
      if (!Number.isFinite(x) || !Number.isFinite(y) || scale <= 0) throw new Error('Invalid viewport scale');
      const current = ink.ViewTransform;
      const clip = parts.length === 7 ? parts.slice(3).map(value => value * scale) : null;
      const oldClip = this.paneClip;
      const clipMatches = oldClip === clip ||
        (oldClip !== null && clip !== null && oldClip.every((value, index) => value === clip[index]));
      if (this.viewportReady && current.M11 === scale && current.M31 === x && current.M32 === y && clipMatches) return;
      this.finishPointer();
      ink.ViewTransform = new Matrix3x2(scale, 0, 0, scale, x, y);
      this.paneClip = clip;
      this.viewportReady = true;
      if (this.status === t('app.webAnnotation.viewportUnavailable')) this.status = '';
      this.redraw();
    } catch (error) {
      if (this.navigation === navigation && this.ready) {
        this.finishPointer();
        this.viewportReady = false;
        this.setMode(0);
        if (this.status.length === 0) {
          this.status = t('app.webAnnotation.viewportUnavailable');
          hilog.warn(0, 'InkWeb', 'Viewport read failed: %{public}s', (error as Error).message);
        }
        this.redraw();
      }
    } finally {
      this.followInProgress = false;
      if (this.followPending) this.follow();
    }
  }

  private zoom(factor: number): void {
    if (!this.ready) return;
    try {
      this.web.zoom(factor);
      this.status = '';
      this.follow();
    } catch {
      this.status = t('app.webAnnotation.zoomUnavailable');
    }
  }

  private finishPointer(): void {
    const pointer = this.activePointer;
    this.activePointer = null;
    if (pointer !== null) this.ink?.onPointerCanceled(pointer);
  }

  private draw(event: TouchEvent): void {
    const kind = pointerKind(event.source, event.sourceTool);
    if (kind === PointerKind.Mouse) return;
    for (const point of event.changedTouches) {
      const sample = new PointerSample(point.id, point.x, point.y, event.pressure > 0 ? event.pressure : 0.5,
        0, 0, kind, event.timestamp / 1000000, false, false,
        event.tiltX, event.tiltY, kind === PointerKind.Pen && event.pressure > 0);
      this.drawSample(sample, event.type);
    }
  }

  private drawMouse(event: MouseEvent): void {
    const sample = new PointerSample(MOUSE_POINTER_ID, event.x, event.y, 0.5,
      0, 0, PointerKind.Mouse, event.timestamp / 1000000);
    if (event.action === MouseAction.Move) {
      this.drawSample(sample, TouchType.Move);
    } else if (event.button === MouseButton.Left) {
      if (event.action === MouseAction.Press) this.drawSample(sample, TouchType.Down);
      if (event.action === MouseAction.Release) this.drawSample(sample, TouchType.Up);
    }
  }

  private drawSample(sample: PointerSample, type: TouchType): void {
    if (this.selectingPane) {
      if (type === TouchType.Up) void this.selectPane(sample.X, sample.Y);
      return;
    }
    const ink = this.ink;
    if (ink === null || !this.viewportReady || this.mode === 0) return;
    if (type === TouchType.Down) {
      const clip = this.paneClip;
      if (clip !== null && (sample.X < clip[0] || sample.X >= clip[2] || sample.Y < clip[1] || sample.Y >= clip[3])) return;
      if (this.activePointer === null) {
        this.activePointer = sample;
        ink.onPointerDown(sample);
      }
    } else if (this.activePointer?.Id === sample.Id) {
      if (type === TouchType.Move) {
        this.activePointer = sample;
        ink.onPointerMove(sample);
      } else if (type === TouchType.Up || type === TouchType.Cancel) {
        this.activePointer = null;
        if (type === TouchType.Up) ink.onPointerUp(sample);
        else ink.onPointerCanceled(sample);
      }
    }
  }

  private redraw(): void {
    const renderer = this.renderer;
    if (renderer === null) return;
    const ink = this.ink;
    if (!this.ready || ink === null || !this.viewportReady) {
      renderer.render(buildSceneFromCommands([], null, null), Invalidation.full());
      return;
    }
    const committed = this.commands.forDocument(ink.Document, false, ink.LayerVersion);
    const scene = buildSceneFromCommands(committed, null, null, matrixToArray(ink.ViewTransform));
    scene.LiveInk = this.liveCommands.get(ink.ActiveStroke, false);
    scene.Clip = this.paneClip;
    renderer.render(scene, Invalidation.full());
  }

  private async exportInk(): Promise<void> {
    const ink = this.ink;
    if (ink === null || ink.Document.Count === 0 || this.saving) return;
    this.saving = true;
    const data = stringifyIcink(ink.Document.Strokes);
    try {
      const targets = await new picker.DocumentViewPicker().save({ newFileNames: [t('app.webAnnotation.exportFileName') + '.icink'] });
      if (targets.length === 0) return;
      const file = await fileIo.open(targets[0], fileIo.OpenMode.CREATE | fileIo.OpenMode.WRITE_ONLY | fileIo.OpenMode.TRUNC);
      try {
        await fileIo.write(file.fd, data);
      } finally {
        await fileIo.close(file);
      }
      promptAction.showToast({ message: t('app.webAnnotation.exported') });
    } catch {
      this.status = t('app.webAnnotation.exportFailed');
    } finally {
      this.saving = false;
    }
  }

  aboutToDisappear(): void {
    this.ready = false;
    this.stopFollowingPane();
    this.navigation++;
    if (this.followTimer >= 0) clearTimeout(this.followTimer);
    this.finishPointer();
    this.pages.clear();
    this.ink = null;
    this.renderer = null;
  }

  build() {
    Column({ space: 8 }) {
      Row({ space: 8 }) {
        TextInput({ text: this.address, placeholder: t('app.webAnnotation.addressPlaceholder') }).layoutWeight(1)
          .onChange((value: string) => { this.address = value; })
          .onSubmit(() => this.openPage())
        PasteButton().onClick((_, result: PasteButtonOnClickResult) => this.pasteAddress(result))
        Button(t('dialogs.common.open')).onClick(() => this.openPage())
        Button(t('dialogs.common.close')).onClick(() => this.onClose())
      }.padding({ top: 8, left: 10, right: 10 }).width('100%')
      Flex({ wrap: FlexWrap.Wrap, space: { main: LengthMetrics.vp(6), cross: LengthMetrics.vp(6) } }) {
        Button(t('controls.pdfOrganizer.browse')).enabled(this.ready).backgroundColor(this.mode === 0 ? '#0067C0' : '#505D73')
          .onClick(() => this.setMode(0))
        Button(t('app.webAnnotation.annotate')).enabled(this.viewportReady && !this.selectingPane).backgroundColor(this.mode === 1 ? '#0067C0' : '#505D73')
          .onClick(() => this.setMode(1))
        Button(t('app.webAnnotation.erase')).enabled(this.viewportReady && !this.selectingPane).backgroundColor(this.mode === 2 ? '#0067C0' : '#505D73')
          .onClick(() => this.setMode(2))
        Button(t('board.toolbar.undo')).enabled(this.ready).onClick(() => this.ink?.Undo())
        Button(t('app.webAnnotation.exportInk')).enabled(this.ready).onClick(() => this.exportInk())
        Button(this.followingPane ? t('app.webAnnotation.followWholePage') : this.selectingPane ? t('app.webAnnotation.cancelSelection') : t('app.webAnnotation.selectScrollArea')).enabled(this.ready)
          .onClick(() => { void this.toggleFollowingPane().catch(() => { this.status = t('app.webAnnotation.switchFollowAreaFailed'); }); })
        Button({ type: ButtonType.Normal }) {
          ToolbarGlyph({ codepoint: WindowsGlyph.ZoomOut, symbol: 'minus', iconSize: 20, color: themeTokens(false).textPrimary })
        }.width(44).height(44).padding(0).backgroundColor(themeTokens(false).surfaceAlt)
          .accessibilityText(t('app.webAnnotation.zoomOut')).enabled(this.ready).onClick(() => this.zoom(0.8))
        Button({ type: ButtonType.Normal }) {
          ToolbarGlyph({ codepoint: WindowsGlyph.ZoomIn, symbol: 'plus', iconSize: 20, color: themeTokens(false).textPrimary })
        }.width(44).height(44).padding(0).backgroundColor(themeTokens(false).surfaceAlt)
          .accessibilityText(t('app.webAnnotation.zoomIn')).enabled(this.ready).onClick(() => this.zoom(1.25))
      }.padding({ left: 10, right: 10 }).width('100%')
      if (this.status.length > 0) {
        Text(this.status).fontSize(13).fontColor('#A3291C').padding({ left: 10 }).width('100%')
      }
      if (this.source.length > 0) {
        Stack() {
          Web({ src: this.source, controller: this.web }).width('100%').height('100%')
            .fileAccess(false).mixedMode(MixedMode.None).zoomAccess(true)
            .onLoadIntercept(e => e.data.isMainFrame() && secureAddress(e.data.getRequestUrl()).length === 0)
            .onPageBegin(e => this.beginPage(e.url))
            .onPageEnd(e => {
              const address = secureAddress(e.url);
              if (address.length === 0 || address !== this.loadingAddress || this.loadFailed || this.ink === null) return;
              this.address = address;
              this.ready = true;
              this.follow();
            })
            .onScroll(() => this.follow())
            .onScaleChange(() => this.follow())
            .onErrorReceive(e => {
              if (e.request.isMainFrame() && secureAddress(e.request.getRequestUrl()) === this.loadingAddress) {
                this.finishPointer();
                this.loadFailed = true;
                this.ready = false;
                this.viewportReady = false;
                this.status = t('app.webAnnotation.loadFailed');
                this.redraw();
              }
            })
          Stack() {
            InkCanvasSurface({
              onRendererReady: (renderer: CanvasInkRenderer) => {
                this.renderer = renderer;
                renderer.resize(this.widthVp, this.heightVp);
                this.redraw();
              }
            })
          }.width('100%').height('100%')
            .hitTestBehavior(this.ready && (this.mode !== 0 || this.selectingPane) ? HitTestMode.Block : HitTestMode.BLOCK_DESCENDANTS)
            .onTouch(e => this.draw(e))
            .onMouse(e => this.drawMouse(e))
            .onHover(hovered => {
              if (!hovered && this.activePointer?.Id === MOUSE_POINTER_ID) this.finishPointer();
            })
        }.layoutWeight(1).width('100%').clip(true)
          .onAreaChange((_, next) => {
            this.widthVp = Number(next.width);
            this.heightVp = Number(next.height);
            this.renderer?.resize(this.widthVp, this.heightVp);
            this.redraw();
            this.follow();
          })
      } else {
        Blank()
      }
    }.width('100%').height('100%').backgroundColor('#F7F8FA')
  }
}
