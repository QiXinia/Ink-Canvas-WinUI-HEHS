import { abilityAccessCtrl, common, Permissions } from '@kit.AbilityKit';
import { systemDateTime } from '@kit.BasicServicesKit';
import { image } from '@kit.ImageKit';
import { display } from '@kit.ArkUI';
import { colorSpaceManager } from '@kit.ArkGraphics2D';
import { t } from '@inkcanvas/core';
import { panelBackground, themeTokens } from '@inkcanvas/controls';
import { LivePaperCamera } from './LivePaperCamera';
import { fitCameraView } from './PaperCameraGeometry';
import type { CameraSize } from './PaperCameraGeometry';
import { LAB_CAMERA_PIXEL_LIMIT, LAB_CAMERA_RATE_LIMIT, labCameraRegion, measureLabCameraBgra, measureLabCameraYuv }
  from './LabCameraSample';
import type { LabCameraExposure, LabCameraPlane, LabCameraStats } from './LabCameraSample';
import { LAB_SPECTRUM_RATE_LIMIT, LabSpectrumEncoding, LabSpectrumFormat, labSpectrumRegion,
  measureLabSpectrumInterleaved420, measureLabSpectrumRgb, measureLabSpectrumYuv } from './LabSpectrumSample';
import type { LabSpectrumSample } from './LabSpectrumSample';

const LAB_CAMERA_PERMISSIONS: Permissions[] = ['ohos.permission.CAMERA'];
const FRAME_DEADLINE_MS = 5500;
const FALLBACK_DELAY_MS = 700;
const SURFACE_PERIOD_MS = 250;

enum LabCameraPath { Unset, Analysis, Surface }

function monotonicMs(): number {
  return systemDateTime.getUptime(systemDateTime.TimeType.STARTUP, true) / 1e6;
}

function plane(component: image.Component): LabCameraPlane {
  return { bytes: new Uint8Array(component.byteBuffer), rowStride: component.rowStride, pixelStride: component.pixelStride || 1 };
}

function spectrumEncoding(color: number): LabSpectrumEncoding | null {
  switch (color) {
    case colorSpaceManager.ColorSpace.SRGB: return LabSpectrumEncoding.SrgbFull;
    case colorSpaceManager.ColorSpace.SRGB_LIMIT: return LabSpectrumEncoding.SrgbLimited;
    case colorSpaceManager.ColorSpace.BT601_EBU:
    case colorSpaceManager.ColorSpace.BT601_SMPTE_C: return LabSpectrumEncoding.Bt601Full;
    case colorSpaceManager.ColorSpace.BT601_EBU_LIMIT:
    case colorSpaceManager.ColorSpace.BT601_SMPTE_C_LIMIT: return LabSpectrumEncoding.Bt601Limited;
    case colorSpaceManager.ColorSpace.BT709: return LabSpectrumEncoding.Bt709Full;
    case colorSpaceManager.ColorSpace.BT709_LIMIT: return LabSpectrumEncoding.Bt709Limited;
    default: return null;
  }
}

@Component
export struct LabCameraPreview {
  @Prop dark: boolean = false;
  @Prop viewWidth: number = 360;
  @Prop viewHeight: number = 640;
  @Prop rate: number = LAB_CAMERA_RATE_LIMIT;
  @Prop spectroscopy: boolean = false;
  @Prop @Watch('visibilityChanged') inBackground: boolean = false;
  onStarted: () => void = () => {};
  onSample: (value: LabCameraStats, exposure: LabCameraExposure, time: number) => void = () => {};
  onSpectrum: (value: LabSpectrumSample, exposure: LabCameraExposure, time: number) => void = () => {};
  onStop: (message: string) => void = () => {};

  @State private authorized: boolean = false;
  @State private requesting: boolean = false;
  @State private receiving: boolean = false;
  @State private view: CameraSize = { width: 16, height: 9 };
  private surface: XComponentController = new XComponentController();
  private surfaceId: string = '';
  private current: LivePaperCamera | null = null;
  private permissions: abilityAccessCtrl.AtManager | null = null;
  private visible: boolean = false;
  private closed: boolean = false;
  private startedAt: number = 0;
  private lastSampleAt: number = -Infinity;
  private nextRead: number = 0;
  private nextSurfaceRead: number = 0;
  private polling: number = -1;
  private openingDeadline: number = -1;
  private reading: boolean = false;
  private path: LabCameraPath = LabCameraPath.Unset;
  private readonly rotationChanged = (_id: number): void => { this.current?.updateOrientation(); };
  private readonly permissionChanged = (event: abilityAccessCtrl.PermissionStateChangeInfo): void => {
    if (event.change === abilityAccessCtrl.PermissionStateChangeType.PERMISSION_REVOKED_OPER) {
      this.finish(t('app.presentation.labPermissionDenied'));
    }
  };

  aboutToAppear(): void {
    this.visible = true;
    try { display.on('change', this.rotationChanged); } catch {}
  }

  aboutToDisappear(): void {
    this.visible = false;
    this.release();
    try { display.off('change', this.rotationChanged); } catch {}
  }

  private visibilityChanged(): void {
    if (this.inBackground) this.finish('');
  }

  private async requestPermission(): Promise<void> {
    if (!this.visible || this.closed || this.authorized || this.requesting || this.inBackground) return;
    this.requesting = true;
    try {
      const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
      const manager = abilityAccessCtrl.createAtManager();
      const request = await manager.requestPermissionsFromUser(context, LAB_CAMERA_PERMISSIONS);
      if (!this.visible || this.closed || this.inBackground) return;
      if (request.authResults[0] !== 0) {
        this.finish(t('app.presentation.labPermissionDenied'));
        return;
      }
      try {
        manager.on('selfPermissionStateChange', LAB_CAMERA_PERMISSIONS, this.permissionChanged);
        this.permissions = manager;
      } catch { /* Camera session failure also ends the run if the OS revokes access. */ }
      this.authorized = true;
    } catch {
      if (this.visible && !this.closed) this.finish(t('app.presentation.labPermissionDenied'));
    } finally {
      this.requesting = false;
    }
  }

  private async openCamera(): Promise<void> {
    if (!this.visible || this.closed || this.inBackground || !this.authorized || !this.surfaceId || this.current !== null) return;
    const controller = new LivePaperCamera(true, this.spectroscopy);
    this.current = controller;
    controller.onView = (size: CameraSize): void => { if (this.current === controller) this.view = size; };
    controller.onError = (): void => { if (this.current === controller) this.finish(t('app.presentation.labSourceUnavailable')); };
    controller.onLabFrame = (frame: image.Image): Promise<void> => this.readAnalysis(controller, frame);
    this.onStarted();
    this.openingDeadline = setTimeout(() => this.finish(t('app.presentation.labSourceUnavailable')), FRAME_DEADLINE_MS);
    try {
      await controller.open(this.getUIContext().getHostContext() as common.UIAbilityContext, this.surfaceId, -1);
      if (!this.accepts(controller)) return;
      this.startedAt = monotonicMs();
      this.polling = setInterval(() => this.poll(controller), 100);
    } catch {
      if (this.current === controller) this.finish(t('app.presentation.labSourceUnavailable'));
    }
  }

  private accepts(controller: LivePaperCamera): boolean {
    return this.visible && !this.closed && !this.inBackground && this.current === controller;
  }

  private beginRead(controller: LivePaperCamera, path: LabCameraPath, now: number): boolean {
    if (!this.accepts(controller) || this.reading || now < this.nextRead ||
      (this.path !== LabCameraPath.Unset && this.path !== path)) return false;
    this.reading = true;
    const limit = this.spectroscopy ? LAB_SPECTRUM_RATE_LIMIT : LAB_CAMERA_RATE_LIMIT;
    this.nextRead = now + 1000 / Math.min(limit, Math.max(1, this.rate));
    return true;
  }

  private acceptReading(controller: LivePaperCamera, path: LabCameraPath, now: number): boolean {
    if (!this.accepts(controller)) return false;
    clearTimeout(this.openingDeadline);
    this.path = path;
    this.lastSampleAt = now;
    if (!this.receiving) this.receiving = true;
    return true;
  }

  private acceptSample(controller: LivePaperCamera, stats: LabCameraStats | null, path: LabCameraPath, now: number): void {
    if (stats !== null && this.acceptReading(controller, path, now)) this.onSample(stats, controller.labExposure, now);
  }

  private async spectrumFromFrame(controller: LivePaperCamera, frame: image.Image): Promise<LabSpectrumSample | null> {
    const size = frame.size;
    if (labSpectrumRegion(size.width, size.height) === null) return null;
    let color = 0;
    try { color = frame.colorSpace || 0; } catch {}
    const encoding = spectrumEncoding(color || controller.labColorSpace);
    if (encoding === null) return null;
    const format = frame.format as LabSpectrumFormat;
    if (format === LabSpectrumFormat.Rgba8888 || format === LabSpectrumFormat.Bgra8888) {
      const buffer = frame.getBufferData();
      if (buffer === null) return null;
      return measureLabSpectrumRgb(size.width, size.height, {
        bytes: new Uint8Array(buffer.byteBuffer), rowStride: buffer.rowStride[0], pixelStride: buffer.pixelStride[0]
      }, format, encoding);
    }
    if (format === LabSpectrumFormat.Nv12 || format === LabSpectrumFormat.Nv21) {
      try {
        const buffer = frame.getBufferData();
        if (buffer !== null) {
          const sample = measureLabSpectrumInterleaved420(size.width, size.height, new Uint8Array(buffer.byteBuffer),
            buffer.rowStride[0], buffer.rowStride[1], format, encoding);
          if (sample !== null) return sample;
        }
      } catch {}
    } else if (format !== LabSpectrumFormat.Yuv420 && format !== LabSpectrumFormat.Yvu420) {
      return null;
    }
    const y = plane(await frame.getComponent(image.ComponentType.YUV_Y));
    const u = plane(await frame.getComponent(image.ComponentType.YUV_U));
    const v = plane(await frame.getComponent(image.ComponentType.YUV_V));
    return measureLabSpectrumYuv(size.width, size.height, y, u, v, encoding);
  }

  private async readAnalysis(controller: LivePaperCamera, frame: image.Image): Promise<void> {
    const now = monotonicMs();
    if (!this.spectroscopy && this.path === LabCameraPath.Unset && this.startedAt > 0 && now - this.startedAt >= FALLBACK_DELAY_MS &&
      now >= this.nextSurfaceRead) return;
    if (!this.beginRead(controller, LabCameraPath.Analysis, now)) return;
    try {
      if (this.spectroscopy) {
        const sample = await this.spectrumFromFrame(controller, frame);
        if (sample !== null && this.acceptReading(controller, LabCameraPath.Analysis, now)) {
          this.onSpectrum(sample, controller.labExposure, now);
        }
        return;
      }
      const y = plane(await frame.getComponent(image.ComponentType.YUV_Y));
      const u = plane(await frame.getComponent(image.ComponentType.YUV_U));
      const v = plane(await frame.getComponent(image.ComponentType.YUV_V));
      this.acceptSample(controller, measureLabCameraYuv(frame.size.width, frame.size.height, y, u, v), LabCameraPath.Analysis, now);
    } catch { /* Some devices support the preview surface without readable analysis planes. */ }
    finally { this.reading = false; }
  }

  private poll(controller: LivePaperCamera): void {
    if (!this.accepts(controller)) return;
    if (controller.isMuted()) {
      this.finish(t('app.presentation.labPermissionDenied'));
      return;
    }
    const now = monotonicMs();
    if (now - Math.max(this.startedAt, this.lastSampleAt) >= FRAME_DEADLINE_MS) {
      this.finish(t('app.presentation.labSourceUnavailable'));
    } else if (!this.spectroscopy && now - this.startedAt >= FALLBACK_DELAY_MS && now >= this.nextSurfaceRead &&
      this.beginRead(controller, LabCameraPath.Surface, now)) {
      this.nextSurfaceRead = now + SURFACE_PERIOD_MS;
      void this.readSurface(controller, now);
    }
  }

  private async readSurface(controller: LivePaperCamera, now: number): Promise<void> {
    let map: image.PixelMap | null = null;
    try {
      const fit = this.previewSize();
      const context = this.getUIContext();
      const width = Math.round(context.vp2px(fit.width));
      const height = Math.round(context.vp2px(fit.height));
      if (width < 2 || height < 2 || width * height > LAB_CAMERA_PIXEL_LIMIT || !this.surfaceId) return;
      const box = labCameraRegion(width, height);
      // Read only the requested subregion of this session's own surface. Secure surfaces may refuse readback.
      map = await image.createPixelMapFromSurface(this.surfaceId, { x: box.x, y: box.y, size: {
        width: box.width, height: box.height
      } });
      if (!this.accepts(controller)) return;
      const size = map.getImageInfoSync().size;
      if (size.width !== box.width || size.height !== box.height) return;
      const buffer = new ArrayBuffer(size.width * size.height * 4);
      await map.readPixels({ pixels: buffer, offset: 0, stride: size.width * 4,
        region: { x: 0, y: 0, size: size } });
      this.acceptSample(controller, measureLabCameraBgra(size.width, size.height, new Uint8Array(buffer)), LabCameraPath.Surface, now);
    } catch { /* Unreadable surfaces expire through the normal no-sample path. */ }
    finally {
      if (map !== null) await map.release().catch(() => {});
      this.reading = false;
    }
  }

  private finish(message: string): void {
    if (this.closed) return;
    this.release();
    this.onStop(message);
  }

  private release(): void {
    if (this.closed) return;
    this.closed = true;
    clearTimeout(this.openingDeadline);
    clearInterval(this.polling);
    const controller = this.current;
    this.current = null;
    if (controller !== null) void controller.stop();
    if (this.permissions !== null) {
      try { this.permissions.off('selfPermissionStateChange', LAB_CAMERA_PERMISSIONS, this.permissionChanged); } catch {}
      this.permissions = null;
    }
  }

  private previewSize(): CameraSize {
    const width = Math.min(this.viewHeight < 420 ? 232 : 294, Math.max(104, this.viewWidth - 48));
    const height = Math.min(190, Math.max(84, this.viewHeight * 0.42));
    return fitCameraView(this.view.width, this.view.height, width, height);
  }

  private resizeSurface(): void {
    if (!this.surfaceId) return;
    const fit = this.previewSize();
    const context = this.getUIContext();
    try { this.surface.setXComponentSurfaceRect({ offsetX: 0, offsetY: 0, surfaceWidth: Math.round(context.vp2px(fit.width)),
      surfaceHeight: Math.round(context.vp2px(fit.height)) }); }
    catch { /* The component layout also supplies the active surface size. */ }
  }

  build() {
    if (!this.authorized) {
      Stack({ alignContent: Alignment.Center }) {
        Scroll() {
          Column({ space: 10 }) {
            Text(t(this.spectroscopy ? 'app.presentation.labSpectrumTitle' : 'app.presentation.labCameraTitle'))
              .fontSize(18).fontWeight(FontWeight.Medium).width('100%').fontColor(themeTokens(this.dark).textPrimary)
            Text(t(this.spectroscopy ? 'app.presentation.labSpectrumHint' : 'app.presentation.labCameraHint'))
              .fontSize(14).width('100%').fontColor(themeTokens(this.dark).textSecondary)
            Row({ space: 8 }) {
              Button({ type: ButtonType.Normal }) {
                Text(t('dialogs.common.cancel')).fontSize(14).textAlign(TextAlign.Center)
                  .fontColor(themeTokens(this.dark).textPrimary)
              }.layoutWeight(1).constraintSize({ minHeight: 44 }).padding({ top: 8, bottom: 8, left: 8, right: 8 })
                .borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
                .border({ width: 1, color: themeTokens(this.dark).stroke })
                .accessibilityText(t('dialogs.common.cancel')).onClick(() => this.finish(''))
              Button({ type: ButtonType.Normal }) {
                Text(t('app.presentation.labCameraStart')).fontSize(14).fontWeight(FontWeight.Medium)
                  .textAlign(TextAlign.Center).fontColor(this.dark ? Color.Black : Color.White)
              }.layoutWeight(1).constraintSize({ minHeight: 44 }).padding({ top: 8, bottom: 8, left: 8, right: 8 })
                .borderRadius(8).backgroundColor(themeTokens(this.dark).accent)
                .accessibilityText(t('app.presentation.labCameraStart')).enabled(!this.requesting)
                .onClick(() => { void this.requestPermission(); })
            }.width('100%')
          }.width('100%').padding(14)
        }.width('90%').constraintSize({ maxWidth: 420, maxHeight: Math.max(64, this.viewHeight - 16) })
          .scrollBar(BarState.Auto).borderRadius(14)
          .backgroundColor(panelBackground(this.dark, false))
      }.width('100%').height('100%').backgroundColor('#70091420').onClick(() => {})
    } else {
      Stack({ alignContent: Alignment.BottomEnd }) {
        Column({ space: 4 }) {
          Stack({ alignContent: Alignment.Center }) {
            XComponent({ type: XComponentType.SURFACE, controller: this.surface }).enableSecure(true)
              .width('100%').height('100%').hitTestBehavior(HitTestMode.None)
              .onLoad(() => {
                this.surfaceId = this.surface.getXComponentSurfaceId();
                this.resizeSurface();
                void this.openCamera();
              }).onAreaChange(() => this.resizeSurface()).onDestroy(() => { this.surfaceId = ''; this.release(); })
            Rect().width('20%').height('20%').fill(Color.Transparent).stroke('#F8FCFF').strokeWidth(2)
              .hitTestBehavior(HitTestMode.None)
            if (!this.receiving) {
              LoadingProgress().width(24).height(24).color(Color.White).hitTestBehavior(HitTestMode.None)
            }
          }.width(this.previewSize().width).height(this.previewSize().height).backgroundColor(Color.Black).borderRadius(8).clip(true)
          Button(t('app.presentation.labCameraStop'), { type: ButtonType.Normal }).constraintSize({ minHeight: 44 })
            .width('100%').fontColor(Color.White).backgroundColor('#A62131').borderRadius(8)
            .onClick(() => this.finish(''))
        }.width(Math.max(164, this.previewSize().width + 12)).padding(6).margin({ right: 8, bottom: 8 }).borderRadius(12)
          .backgroundColor(panelBackground(this.dark, false))
      }.width('100%').height('100%').hitTestBehavior(HitTestMode.Transparent)
    }
  }
}
