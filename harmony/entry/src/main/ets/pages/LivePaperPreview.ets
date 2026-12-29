// @parity src/InkCanvas.Modules.Visualizer/VisualizerWindow.Camera.cs
import { abilityAccessCtrl, common } from '@kit.AbilityKit';
import { display, LengthMetrics } from '@kit.ArkUI';
import { picker } from '@kit.CoreFileKit';
import { util } from '@kit.ArkTS';
import type { BusinessError } from '@kit.BasicServicesKit';
import { hilog } from '@kit.PerformanceAnalysisKit';
import { image } from '@kit.ImageKit';
import { DEBUG } from 'BuildProfile';
import { t } from '@inkcanvas/core';
import { IconGlyph, WindowsGlyph } from '@inkcanvas/controls';
import { readBoardPhoto, shareVisualizerJpeg } from '@inkcanvas/platform';
import { INKCAST_FRAME_LIMIT } from './InkCastWire';
import { LivePaperCamera } from './LivePaperCamera';
import type { PaperCameraControls, PaperCameraInfo } from './LivePaperCamera';
import { CameraPoint, CameraSize, cameraComparisonIsHorizontal, cameraShutterMode, cameraShutterRowHeight, cameraSideControls,
  cameraSourcePoint, cameraUsesCompactControls, cameraViewportPoint, cameraViewSize, defaultCameraViewport, fitCameraView,
  panCameraViewport, zoomCameraViewport } from './PaperCameraGeometry';
import type { CameraCaptureMode, CameraViewport } from './PaperCameraGeometry';
import { PaperInkStroke, PaperStill, drawCameraViewport, drawPaperInk, drawPaperStill, openPaperStill, paperStillJpeg,
  paperStillPage } from './PaperCameraStill';
import type { PaperComparison } from './PaperCameraStill';
import { PaperReferencePane, PaperZoomControls } from './PaperComparisonPane';
import { ScanPreview } from './PaperScanModel';
import { SCAN_EDGE } from './OfficeContract';
import { DocumentFrame } from './DocumentFrame';
import type { VisualizerPackage } from './VisualizerPackage';

const PEN_COLORS: string[] = ['#F93844', '#FFE057', '#47AFFF', '#FFFFFF'];
const PEN_NAMES: string[] = ['red', 'yellow', 'blue', 'white'];

export class PaperPreviewNavigation {
  private handleBack: (() => boolean) | null = null;

  bind(handler: (() => boolean) | null): void { this.handleBack = handler; }

  back(): boolean { return this.handleBack?.() ?? false; }
}

@Component
export struct LivePaperPreview {
  @StorageProp('inkVisualizerInsets') safeInsets: number[] = [0, 0, 0, 0];
  @Prop viewportWidth: number = 800;
  @Prop viewportHeight: number = 600;
  @Prop streamFrames: boolean = false;
  @Prop @Watch('visibilityChanged') inBackground: boolean = false;
  allowGallery: boolean = false;
  allowInsert: boolean = false;
  allowShare: boolean = false;
  @Prop allowLiveShare: boolean = true;
  visualizerPackage: VisualizerPackage | null = null;
  captureForScan: boolean = false;
  navigation: PaperPreviewNavigation = new PaperPreviewNavigation();
  onStop: () => void = () => {};
  onGallery: () => void = () => {};
  onShare: () => void = () => {};
  onCaptured: (bytes: Uint8Array) => void = () => {};
  onInsert: (page: ScanPreview) => Promise<boolean> = async () => false;
  onLiveFrame: (bytes: ArrayBuffer) => void = () => {};

  @State private ready: boolean = false;
  @State private opening: boolean = true;
  @State private cameraRequested: boolean = true;
  @State private pending: string = '';
  @State private status: string = '';
  @State private info: PaperCameraInfo = { width: 1280, height: 720, index: -1, count: 0,
    minZoom: 1, maxZoom: 1, minExposure: 0, maxExposure: 0, tracking: false };
  @State private controls: PaperCameraControls = { front: false, focus: false, torch: false, capture: false };
  @State private corners: number[] = [];
  @State private zoom: number = 1;
  @State private exposure: number = 0;
  @State private light: boolean = false;
  @State private turns: number = 0;
  @State private mirror: boolean = false;
  @State private still: PaperStill | null = null;
  @State private reference: PaperComparison | null = null;
  @State private stillView: CameraViewport = defaultCameraViewport();
  @State private strokeCount: number = 0;
  @State private color: number = 0;
  @State private penWidth: number = 1;
  @State private annotating: boolean = true;
  @State private focusMark: CameraPoint | null = null;
  @State private stageWidth: number = 1;
  @State private stageHeight: number = 1;
  @State private picking: boolean = false;
  @State private galleryStill: boolean = false;
  @State private frameMissing: boolean = false;
  @State private frameConfirmed: boolean = false;

  private surface: XComponentController = new XComponentController();
  private surfaceId: string = '';
  private camera: LivePaperCamera | null = null;
  private closingCamera: Promise<void> = Promise.resolve();
  private timeout: number = -1;
  private focusTimeout: number = -1;
  private frameTimeout: number = -1;
  private frameSeen: boolean = false;
  private visible: boolean = true;
  private confirmingBack: boolean = false;
  private liveTurns: number = 0;
  private liveMirror: boolean = false;
  private hasLiveView: boolean = false;
  private generation: number = 0;
  private requesting: boolean = false;
  private authorized: boolean = false;
  private reopenAfterPermission: boolean = false;
  private ink: PaperInkStroke[] = [];
  private active: PaperInkStroke | null = null;
  private pointer: number = -1;
  private pinchStart: number = 1;
  private photoCanvas: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private inkCanvas: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private liveInkCanvas: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private inkFramePending: boolean = false;
  private inkFrameVersion: number = 0;
  private fullRedrawPending: boolean = false;
  private stillPinchDistance: number = 0;
  private stillPinchX: number = 0.5;
  private stillPinchY: number = 0.5;
  private stillPanPointer: number = -1;
  private stillPanPoint: CameraPoint | null = null;
  private frameRevision: number = 0;
  private sharedJpeg: ArrayBuffer | null = null;
  private shareTimer: number = -1;
  private photoShareTimer: number = -1;
  private photoShareDeadline: number = -1;
  private takingSharePhoto: boolean = false;
  private packingSharePhoto: boolean = false;
  private orientationChanged = (_id: number): void => { this.camera?.updateOrientation(); };

  aboutToAppear(): void {
    this.cameraRequested = this.visualizerPackage === null;
    this.opening = this.cameraRequested;
    if (this.visualizerPackage !== null) this.penWidth = Math.floor(this.visualizerPackage.strokeWidths.length / 2);
    this.navigation.bind(() => this.requestBack());
    try { display.on('change', this.orientationChanged); } catch {}
  }

  aboutToDisappear(): void {
    this.visible = false;
    this.navigation.bind(null);
    this.generation++;
    try { display.off('change', this.orientationChanged); } catch {}
    this.stopCamera();
    this.clearStill();
    this.closeComparison();
  }

  private visibilityChanged(): void {
    if (this.inBackground) {
      if (!this.requesting) this.generation++;
      this.stopCamera();
      this.active = null;
      this.pointer = -1;
      this.stillPinchDistance = 0;
      this.stillPanPointer = -1;
      this.stillPanPoint = null;
      this.cancelInkFrame();
      this.redrawActiveInk();
      if (this.still === null && this.cameraRequested && !this.requesting) {
        this.opening = false;
        this.status = t('modules.other.visualizer.camera.previewStopped');
      }
    } else if (this.reopenAfterPermission) {
      this.reopenAfterPermission = false;
      if (this.cameraRequested && this.still === null && !this.picking) void this.start(this.info.index, true);
    }
  }

  private stopCamera(): void {
    clearTimeout(this.timeout);
    clearTimeout(this.focusTimeout);
    clearTimeout(this.frameTimeout);
    clearInterval(this.photoShareTimer);
    clearTimeout(this.photoShareDeadline);
    this.takingSharePhoto = false;
    this.ready = false;
    this.light = false;
    this.focusMark = null;
    this.frameMissing = false;
    this.frameConfirmed = false;
    this.frameSeen = false;
    this.corners = [];
    this.pending = '';
    const current = this.camera;
    this.camera = null;
    if (current !== null) this.closingCamera = current.stop();
  }

  private async start(index: number, keepView: boolean = false): Promise<void> {
    if (!this.visible || this.inBackground || !this.surfaceId || this.requesting || this.picking ||
      !this.cameraRequested || this.still !== null) return;
    const generation = ++this.generation;
    this.stopCamera();
    this.opening = true;
    this.status = '';
    try {
      const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
      if (!this.authorized && !this.streamFrames) {
        this.requesting = true;
        try {
          const result = await abilityAccessCtrl.createAtManager().requestPermissionsFromUser(context,
            ['ohos.permission.CAMERA']);
          this.authorized = result.authResults[0] === 0;
        } finally { this.requesting = false; }
        if (!this.authorized) throw new Error(t('app.scan.cameraDenied'));
        if (this.inBackground && generation === this.generation) this.reopenAfterPermission = true;
      }
      await this.closingCamera;
      if (!this.visible || this.inBackground || generation !== this.generation || !this.surfaceId) return;
      const controller = new LivePaperCamera();
      this.camera = controller;
      if (DEBUG) controller.onStage = (stage: string, format: number, width: number, height: number, code: number) => {
        hilog.info(0, 'InkVisualizer', '%{public}s format=%{public}d %{public}dx%{public}d code=%{public}d',
          stage, format, width, height, code);
      };
      if (this.streamFrames) controller.onLiveFrame = (bytes: ArrayBuffer) => {
        if (this.camera === controller && this.still === null && !this.inBackground) this.onLiveFrame(bytes);
      };
      controller.onControls = (controls: PaperCameraControls) => {
        if (this.camera === controller) this.controls = controls;
      };
      controller.onPreviewFrame = () => {
        if (this.camera === controller) {
          this.frameSeen = true;
          this.frameMissing = false;
          clearTimeout(this.frameTimeout);
        }
      };
      controller.onPreviewImage = () => {
        if (this.camera === controller) {
          this.frameConfirmed = true;
          this.frameMissing = false;
        }
      };
      controller.onReady = (info: PaperCameraInfo) => {
        if (this.camera !== controller) return;
        this.info = info;
        if (!keepView) {
          this.turns = 0;
          this.mirror = this.controls.front;
          this.zoom = 1;
          this.exposure = 0;
        }
        this.zoom = Math.min(info.maxZoom, Math.max(info.minZoom, this.zoom));
        this.exposure = Math.min(info.maxExposure, Math.max(info.minExposure, this.exposure));
        controller.zoom(this.zoom);
        if (info.minExposure < info.maxExposure) controller.exposure(this.exposure);
        this.ready = true;
        this.hasLiveView = true;
        controller.setView(this.turns, this.mirror);
        if (!this.frameSeen) this.frameTimeout = setTimeout(() => { this.frameMissing = !this.frameSeen; }, 4300);
        if (this.streamFrames && !info.tracking) {
          this.photoShareTimer = setInterval(() => {
            if (this.controls.capture) void this.shareCameraPhoto(controller);
            else void this.shareSurfaceFrame(controller, generation);
          }, 850);
        }
      };
      controller.onView = (size: CameraSize) => {
        if (this.ready && this.camera === controller) {
          this.info.width = size.width;
          this.info.height = size.height;
          this.info = this.copyInfo();
        }
      };
      controller.onPaper = (points: number[]) => {
        if (this.camera === controller) this.corners = points;
      };
      controller.onError = (message: string) => {
        if (this.camera === controller) this.cameraFailed(message);
      };
      controller.onPhotoError = () => {
        if (this.camera === controller) {
          this.takingSharePhoto = false;
          clearTimeout(this.photoShareDeadline);
          if (this.pending) this.captureFailed(t('modules.other.visualizer.camera.captureFailed'));
        }
      };
      controller.onPhoto = (bytes: Uint8Array) => {
        if (this.camera !== controller) return;
        this.takingSharePhoto = false;
        clearTimeout(this.photoShareDeadline);
        if (this.pending) void this.acceptPhoto(bytes, generation);
        else if (this.streamFrames) void this.publishCameraPhoto(bytes, generation);
      };
      await controller.open(context, this.surfaceId, index);
    } catch (error) {
      if (generation === this.generation && this.visible) {
        const code = (error as BusinessError).code;
        const message = (error as Error).message;
        if (message === t('app.scan.cameraDenied')) this.cameraFailed(message);
        else if (message === t('modules.other.visualizer.camera.noColorStream')) this.cameraFailed(message);
        else this.cameraFailed(Number.isFinite(code) ? t('modules.other.visualizer.camera.previewFailed', code) :
          t('modules.other.visualizer.camera.notDetected'));
      }
    } finally {
      if (generation === this.generation && this.visible) this.opening = false;
    }
  }

  private requestCamera(keepView: boolean): void {
    if (!this.visible || this.inBackground || this.picking || this.pending || this.still !== null) return;
    this.cameraRequested = true;
    this.opening = true;
    this.status = '';
    void this.start(this.info.index, keepView);
  }

  private copyInfo(): PaperCameraInfo {
    return { width: this.info.width, height: this.info.height, index: this.info.index, count: this.info.count,
      minZoom: this.info.minZoom, maxZoom: this.info.maxZoom, minExposure: this.info.minExposure,
      maxExposure: this.info.maxExposure, tracking: this.info.tracking };
  }

  private cameraFailed(message: string): void {
    this.stopCamera();
    this.status = message;
    this.opening = false;
  }

  private notify(message: string): void {
    try { this.getUIContext().getPromptAction().showToast({ message }); } catch {}
  }

  private captureFailed(message: string): void {
    clearTimeout(this.timeout);
    if (this.pending === 'freeze' && !this.frameConfirmed) this.frameMissing = true;
    this.pending = '';
    if (this.visible) this.notify(message);
  }

  private async capture(mode: CameraCaptureMode): Promise<void> {
    if (this.pending || !this.ready || this.camera === null) return;
    const current = this.camera;
    this.pending = mode;
    if (this.takingSharePhoto) return;
    if (mode === 'freeze') {
      const frame = await current.snapshot();
      if (this.camera !== current || !this.visible || this.inBackground) return;
      if (frame !== null) {
        await this.acceptPhoto(frame, this.generation);
        return;
      }
      const surface = await this.readCameraSurface(current);
      if (surface !== null) {
        if (this.camera === current && this.visible && !this.inBackground) this.showFrozen(surface);
        else void surface.bitmap.release().catch(() => {});
        return;
      }
      if (this.camera !== current || !this.visible || this.inBackground) return;
    }
    if (!this.controls.capture) {
      this.captureFailed(t('modules.other.visualizer.camera.noFrame'));
      return;
    }
    this.timeout = setTimeout(() => {
      if (this.camera === current) this.cameraFailed(t('modules.other.visualizer.camera.noFrame'));
    }, 6500);
    try { await current.capture(); }
    catch {
      if (this.camera === current) this.captureFailed(t('modules.other.visualizer.camera.captureFailed'));
    }
  }

  private async readCameraSurface(controller: LivePaperCamera): Promise<PaperStill | null> {
    if (this.camera !== controller || !this.surfaceId || !this.ready || this.inBackground) return null;
    let bitmap: image.PixelMap | null = null;
    try {
      // Only this preview surface belongs to the authorized camera session.
      try { bitmap = await image.createPixelMapFromSurfaceWithTransformation(this.surfaceId, false); }
      catch (error) {
        if (DEBUG) hilog.info(0, 'InkVisualizer', 'Image.createPixelMapFromSurfaceWithTransformation code=%{public}d',
          (error as BusinessError).code ?? -1);
        bitmap = await image.createPixelMapFromSurface(this.surfaceId);
      }
      const rotation = controller.sensorRotation;
      if (rotation !== 0) await bitmap.rotate(rotation);
      const size = bitmap.getImageInfoSync().size;
      if (size.width < 1 || size.height < 1 || size.width * size.height > 8388608) {
        await bitmap.release();
        return null;
      }
      return { bitmap, size };
    } catch (error) {
      if (bitmap !== null) void bitmap.release().catch(() => {});
      if (DEBUG) hilog.info(0, 'InkVisualizer', 'Image.createPixelMapFromSurface code=%{public}d',
        (error as BusinessError).code ?? -1);
      return null;
    }
  }

  private async shareSurfaceFrame(controller: LivePaperCamera, generation: number): Promise<void> {
    if (this.camera !== controller || this.packingSharePhoto || this.pending || this.still !== null) return;
    this.packingSharePhoto = true;
    let sample: PaperStill | null = null;
    try {
      sample = await this.readCameraSurface(controller);
      if (sample === null || this.camera !== controller || this.pending) return;
      const data = await paperStillJpeg(sample, [], this.turns * 90, this.mirror, 640, 67);
      if (generation === this.generation && this.camera === controller && data.byteLength > 0 &&
        data.byteLength <= INKCAST_FRAME_LIMIT && !this.pending) this.onLiveFrame(data);
    } catch { /* The camera surface may disappear while a frame is being encoded. */ }
    finally {
      this.packingSharePhoto = false;
      if (sample !== null) void sample.bitmap.release().catch(() => {});
    }
  }

  private async shareCameraPhoto(controller: LivePaperCamera): Promise<void> {
    if (this.camera !== controller || !this.ready || this.pending || this.takingSharePhoto || this.packingSharePhoto) return;
    this.takingSharePhoto = true;
    this.photoShareDeadline = setTimeout(() => {
      if (this.camera === controller) this.cameraFailed(t('modules.other.visualizer.camera.noFrame'));
    }, 6500);
    try { await controller.capture(true); }
    catch {
      if (this.camera === controller) {
        clearTimeout(this.photoShareDeadline);
        this.takingSharePhoto = false;
        if (this.pending) this.captureFailed(t('modules.other.visualizer.camera.captureFailed'));
      }
    }
  }

  private async publishCameraPhoto(bytes: Uint8Array, generation: number): Promise<void> {
    if (this.packingSharePhoto) return;
    this.packingSharePhoto = true;
    let still: PaperStill | null = null;
    try {
      still = await openPaperStill(bytes);
      if (!this.visible || this.inBackground || generation !== this.generation || this.still !== null || this.pending) return;
      const frame = await paperStillJpeg(still, [], this.turns * 90, this.mirror, 640, 67);
      if (this.visible && generation === this.generation && this.still === null && !this.inBackground && !this.pending &&
        frame.byteLength > 0 && frame.byteLength <= INKCAST_FRAME_LIMIT) this.onLiveFrame(frame);
    } catch { /* Camera capture can pause briefly while the device changes formats. */ }
    finally {
      this.packingSharePhoto = false;
      if (still !== null) void still.bitmap.release().catch(() => {});
    }
  }

  private async chooseGallery(localFile: boolean = false, approved: boolean = false): Promise<void> {
    if (this.picking || this.pending || this.confirmingBack || !this.visible) return;
    if (!approved && this.visualizerPackage !== null && this.hasStillChanges()) {
      await this.confirmExit(() => { void this.chooseGallery(localFile, true); });
      return;
    }
    this.picking = true;
    let next: PaperStill | null = null;
    try {
      const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
      const paths = localFile ? await new picker.DocumentViewPicker(context).select({ maxSelectNumber: 1,
        fileSuffixFilters: [t('app.scan.importPhoto').replace(/\|/g, ' ') + '|.jpg,.jpeg,.png,.heic,.heif,.webp,.bmp,.gif'] }) :
        (await new picker.PhotoViewPicker().select({ MIMEType: picker.PhotoViewMIMETypes.IMAGE_TYPE,
          maxSelectNumber: 1 })).photoUris;
      if (!this.visible || !paths.length) return;
      const photo = await readBoardPhoto(paths[0], SCAN_EDGE, 6 * 1024 * 1024);
      next = await openPaperStill(new util.Base64Helper().decodeSync(photo.data));
      if (!this.visible) return;
      if (this.still === null) this.rememberLiveView();
      this.generation++;
      this.reopenAfterPermission = false;
      this.cameraRequested = false;
      this.stopCamera();
      this.clearStill();
      this.galleryStill = true;
      this.turns = 0;
      this.mirror = false;
      this.still = next;
      this.opening = false;
      next = null;
    } catch (error) {
      if (this.visible) this.notify((error as Error).message || t('dialogs.toast.readPaperPhotoFailed'));
    } finally {
      if (next !== null) void next.bitmap.release().catch(() => {});
      if (this.visible) this.picking = false;
    }
  }

  private async acceptPhoto(bytes: Uint8Array, generation: number): Promise<void> {
    clearTimeout(this.timeout);
    const scan = this.pending === 'scan';
    let still: PaperStill | null = null;
    try {
      still = await openPaperStill(bytes);
      if (!this.visible || this.inBackground || generation !== this.generation || !this.pending) return;
      if (scan) {
        const data = await paperStillJpeg(still, [], this.turns * 90, this.mirror, SCAN_EDGE, 93);
        if (this.visible && generation === this.generation && !this.inBackground) this.onCaptured(new Uint8Array(data));
      } else {
        this.showFrozen(still);
        still = null;
      }
    } catch (error) {
      if (this.visible && generation === this.generation) {
        this.captureFailed((error as Error).message || t('modules.other.visualizer.camera.captureFailed'));
      }
    } finally {
      if (still !== null) void still.bitmap.release().catch(() => {});
      if (this.visible && generation === this.generation) this.pending = '';
    }
  }

  private showFrozen(still: PaperStill): void {
    this.rememberLiveView();
    this.still = still;
    this.stopCamera();
    this.updateSharedStill();
    if (this.streamFrames) {
      this.shareTimer = setInterval(() => {
        if (this.sharedJpeg !== null && !this.inBackground) this.onLiveFrame(this.sharedJpeg);
      }, 1300);
    }
  }

  private clearStill(): void {
    clearInterval(this.shareTimer);
    this.frameRevision++;
    this.sharedJpeg = null;
    const previous = this.still;
    this.still = null;
    this.stillView = defaultCameraViewport();
    this.pointer = -1;
    this.stillPinchDistance = 0;
    this.stillPanPointer = -1;
    this.stillPanPoint = null;
    this.active = null;
    this.ink = [];
    this.strokeCount = 0;
    this.cancelInkFrame();
    if (previous !== null && previous !== this.reference?.still) void previous.bitmap.release().catch(() => {});
  }

  private pinComparison(): void {
    const current = this.still;
    if (current === null || this.reference !== null || this.streamFrames || this.active !== null || this.pending) return;
    this.reference = { still: current, ink: this.ink.slice(), rotation: this.turns * 90, mirror: this.mirror };
  }

  private closeComparison(): void {
    const previous = this.reference;
    this.reference = null;
    if (previous !== null && previous.still !== this.still) void previous.still.bitmap.release().catch(() => {});
  }

  private leaveComparison(): boolean {
    if (this.reference === null) return false;
    this.closeComparison();
    return true;
  }

  private requestBack(): boolean {
    if (this.pending === 'insert' || this.pending === 'share' || this.picking) return true;
    if (this.leaveComparison()) return true;
    if (this.streamFrames || this.still === null || (this.galleryStill && this.ink.length === 0 && this.active === null &&
      this.turns === 0 && !this.mirror)) return false;
    if (!this.confirmingBack) void this.confirmExit();
    return true;
  }

  private async confirmExit(afterDiscard: () => void = this.onStop): Promise<void> {
    const current = this.still;
    this.confirmingBack = true;
    let confirmed = false;
    try {
      const choice = await this.getUIContext().getPromptAction().showDialog({
        title: t('modules.pdf.status.unsaved'),
        buttons: [{ text: t('dialogs.common.cancel'), color: '#0067C0' },
          { text: t('dialogs.common.discardChanges'), color: '#AC2C21' }]
      });
      confirmed = choice.index === 1;
    } catch { /* Dismissing the dialog keeps the current photo. */ }
    finally { this.confirmingBack = false; }
    if (confirmed && this.visible && !this.inBackground && this.still === current) afterDiscard();
  }

  private rememberLiveView(): void {
    this.liveTurns = this.turns;
    this.liveMirror = this.mirror;
  }

  private hasStillChanges(): boolean {
    if (this.still === null) return false;
    return this.ink.length > 0 || this.active !== null ||
      this.turns !== (this.galleryStill ? 0 : this.liveTurns) || this.mirror !== (this.galleryStill ? false : this.liveMirror);
  }

  private resume(): void {
    if (this.pending || this.confirmingBack) return;
    if (this.visualizerPackage !== null && this.hasStillChanges()) void this.confirmExit(() => this.resumeCamera());
    else this.resumeCamera();
  }

  private resumeCamera(): void {
    this.clearStill();
    this.galleryStill = false;
    this.turns = this.liveTurns;
    this.mirror = this.liveMirror;
    this.requestCamera(this.hasLiveView);
  }

  private openScanner(): void {
    if (this.pending || this.picking || this.confirmingBack) return;
    if (this.visualizerPackage !== null && this.hasStillChanges()) {
      void this.confirmExit(this.onGallery);
    } else this.onGallery();
  }

  private async insert(): Promise<void> {
    const still = this.still;
    if (still === null || this.pending || this.active !== null) return;
    this.pending = 'insert';
    try {
      const page = await paperStillPage(still, this.ink, this.turns * 90, this.mirror);
      if (this.visible && !this.inBackground && this.still === still && this.pending === 'insert' &&
        await this.onInsert(page)) this.onStop();
    } catch (error) {
      if (this.visible) this.notify((error as Error).message || t('modules.other.visualizer.export.boardRejected'));
    } finally { if (this.visible) this.pending = ''; }
  }

  private async shareFrozen(): Promise<void> {
    const still = this.still;
    if (still === null || this.pending || this.active !== null) return;
    this.pending = 'share';
    const canShare = (): boolean => this.visible && !this.inBackground && this.still === still && this.pending === 'share';
    try {
      const data = await paperStillJpeg(still, this.ink.slice(), this.turns * 90, this.mirror, 1800, 92);
      if (!canShare()) return;
      const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
      if (!await shareVisualizerJpeg(context, new Uint8Array(data), canShare) && canShare()) {
        this.notify(t('app.mobile.shareFailed'));
      }
    } catch { if (canShare()) this.notify(t('app.mobile.shareFailed')); }
    finally { if (this.visible) this.pending = ''; }
  }

  private visualizerAllows(id: string): boolean {
    const controls = this.visualizerPackage?.controls;
    return controls === undefined || (this.still === null ? controls.live : controls.frozen).includes(id);
  }

  private penColors(): string[] { return this.visualizerPackage?.palette ?? PEN_COLORS; }

  private penColorLabel(value: string, index: number): string {
    if (this.visualizerPackage === null) return t('settings.inkOptions.color.' + PEN_NAMES[index]);
    switch (value) {
      case '#E5484D': return t('settings.inkOptions.color.red');
      case '#FFCC00': return t('settings.inkOptions.color.yellow');
      case '#27AE60': return t('settings.inkOptions.color.green');
      case '#3388FF': return t('settings.inkOptions.color.blue');
      case '#FFFFFF': return t('settings.inkOptions.color.white');
      default: return value;
    }
  }

  private updateSharedStill(): void {
    if (!this.streamFrames || this.still === null) return;
    const revision = ++this.frameRevision;
    void paperStillJpeg(this.still, this.ink, this.turns * 90, this.mirror, 640, 72).then((bytes: ArrayBuffer) => {
      if (!this.visible || this.inBackground || this.frameRevision !== revision || this.still === null ||
        bytes.byteLength === 0 || bytes.byteLength > INKCAST_FRAME_LIMIT) return;
      this.sharedJpeg = bytes;
      this.onLiveFrame(bytes);
    }).catch(() => {});
  }

  private changeView(turns: number, mirror: boolean): void {
    if (this.still !== null) {
      this.active = null;
      this.pointer = -1;
      this.stillPinchDistance = 0;
      this.stillPanPointer = -1;
      this.stillPanPoint = null;
    }
    this.turns = turns;
    this.mirror = mirror;
    this.stillView = defaultCameraViewport();
    this.camera?.setView(turns, mirror);
    this.redrawStill();
    this.updateSharedStill();
  }

  private focusAt(x: number, y: number): void {
    if (!this.ready || !this.controls.focus || this.pending) return;
    const size = this.fit();
    const px = x / size.width;
    const py = y / size.height;
    if (px < 0 || px > 1 || py < 0 || py > 1 || !this.camera?.focus(px, py)) return;
    this.focusMark = { x: px, y: py };
    clearTimeout(this.focusTimeout);
    this.focusTimeout = setTimeout(() => { this.focusMark = null; }, 850);
  }

  private setZoom(value: number): void {
    this.zoom = Math.min(this.info.maxZoom, Math.max(this.info.minZoom, value));
    this.camera?.zoom(this.zoom);
  }

  private fit(): CameraSize {
    const size = this.still === null ? this.info :
      cameraViewSize(this.still.size.width, this.still.size.height, this.turns * 90);
    return fitCameraView(size.width, size.height, this.stageWidth, this.stageHeight);
  }

  private resizeSurface(): void {
    if (!this.surfaceId) return;
    const size = this.fit();
    if (Math.min(size.width, size.height) < 2) return;
    const context = this.getUIContext();
    try {
      this.surface.setXComponentSurfaceRect({ offsetX: 0, offsetY: 0,
        surfaceWidth: Math.round(context.vp2px(size.width)), surfaceHeight: Math.round(context.vp2px(size.height)) });
    } catch { /* The component size is also passed to the camera surface automatically. */ }
  }

  private surfaceAttached(): void {
    this.surfaceId = this.surface.getXComponentSurfaceId();
    this.resizeSurface();
    if (this.cameraRequested && this.still === null) void this.start(this.info.index);
  }

  private redrawStill(): void {
    const still = this.still;
    if (still === null) return;
    const width = this.photoCanvas.width;
    const height = this.photoCanvas.height;
    if (width <= 0 || height <= 0) return;
    this.photoCanvas.clearRect(0, 0, width, height);
    drawCameraViewport(this.photoCanvas, width, height, this.stillView, () => {
      drawPaperStill(this.photoCanvas, still, width, height, this.turns * 90, this.mirror);
    });
    this.redrawInk();
  }

  private redrawInk(): void {
    const width = this.inkCanvas.width;
    const height = this.inkCanvas.height;
    if (width <= 0 || height <= 0) return;
    this.inkCanvas.clearRect(0, 0, width, height);
    this.drawZoomedInk(this.inkCanvas, this.ink);
    this.redrawActiveInk();
  }

  private redrawActiveInk(): void {
    const width = this.liveInkCanvas.width;
    const height = this.liveInkCanvas.height;
    if (width <= 0 || height <= 0) return;
    this.liveInkCanvas.clearRect(0, 0, width, height);
    if (this.active !== null) this.drawZoomedInk(this.liveInkCanvas, [this.active]);
  }

  private drawZoomedInk(canvas: CanvasRenderingContext2D, ink: PaperInkStroke[]): void {
    drawCameraViewport(canvas, canvas.width, canvas.height, this.stillView, () => {
      drawPaperInk(canvas, ink, canvas.width, canvas.height, this.turns * 90, this.mirror);
    });
  }

  private changeStillViewport(view: CameraViewport): void {
    if (this.still === null || this.active !== null) return;
    this.stillView = view;
    this.queueActiveInk(true);
  }

  private queueActiveInk(fullRedraw: boolean = false): void {
    this.fullRedrawPending = fullRedraw || this.fullRedrawPending;
    if (this.inkFramePending) return;
    this.inkFramePending = true;
    const version = this.inkFrameVersion;
    this.getUIContext().postFrameCallback(new DocumentFrame(() => {
      if (version !== this.inkFrameVersion) return;
      this.inkFramePending = false;
      const redrawStill = this.fullRedrawPending;
      this.fullRedrawPending = false;
      if (redrawStill) this.redrawStill();
      else this.redrawActiveInk();
    }));
  }

  private cancelInkFrame(): void {
    this.inkFrameVersion++;
    this.inkFramePending = false;
    this.fullRedrawPending = false;
  }

  private pinchStill(event: TouchEvent, width: number, height: number): void {
    this.active = null;
    this.pointer = -1;
    this.stillPanPointer = -1;
    this.stillPanPoint = null;
    if (event.touches.length !== 2) {
      this.stillPinchDistance = 0;
      this.queueActiveInk();
      return;
    }
    const a = event.touches[0];
    const b = event.touches[1];
    const distance = Math.hypot(a.x - b.x, a.y - b.y);
    const x = (a.x + b.x) / (2 * width);
    const y = (a.y + b.y) / (2 * height);
    if (this.stillPinchDistance >= 4 && distance >= 4) {
      this.changeStillViewport(zoomCameraViewport(this.stillView, distance / this.stillPinchDistance,
        this.stillPinchX, this.stillPinchY, x, y));
    } else this.queueActiveInk();
    this.stillPinchDistance = distance;
    this.stillPinchX = x;
    this.stillPinchY = y;
  }

  private panStill(event: TouchEvent, width: number, height: number): void {
    if (this.stillView.zoom <= 1) return;
    if (event.type === TouchType.Down && event.changedTouches.length > 0) {
      const touch = event.changedTouches[0];
      this.stillPanPointer = touch.id;
      this.stillPanPoint = { x: touch.x, y: touch.y };
    } else if (this.stillPanPointer >= 0) {
      const touch = event.changedTouches.find((point: TouchObject): boolean => point.id === this.stillPanPointer);
      const previous = this.stillPanPoint;
      if (touch !== undefined && previous !== null && (event.type === TouchType.Move || event.type === TouchType.Up)) {
        this.changeStillViewport(panCameraViewport(this.stillView.zoom,
          this.stillView.x + (touch.x - previous.x) / width, this.stillView.y + (touch.y - previous.y) / height));
        this.stillPanPoint = { x: touch.x, y: touch.y };
      }
      if (event.type === TouchType.Up && !event.touches.some((point: TouchObject): boolean => point.id === this.stillPanPointer)) {
        this.stillPanPointer = -1;
        this.stillPanPoint = null;
      }
    }
    event.stopPropagation();
  }

  private toggleStillInk(): void {
    this.annotating = !this.annotating;
    this.stillPanPointer = -1;
    this.stillPanPoint = null;
    this.stillPinchDistance = 0;
  }

  private inkTouch(event: TouchEvent): void {
    if (this.still === null) return;
    if (event.type === TouchType.Cancel) {
      this.active = null;
      this.pointer = -1;
      this.stillPinchDistance = 0;
      this.stillPanPointer = -1;
      this.stillPanPoint = null;
      this.cancelInkFrame();
      this.redrawActiveInk();
      return;
    }
    if (this.pending) return;
    const width = this.liveInkCanvas.width;
    const height = this.liveInkCanvas.height;
    if (width <= 0 || height <= 0) return;
    if (!this.streamFrames && event.type !== TouchType.Up && event.touches.length > 1) {
      this.pinchStill(event, width, height);
      event.stopPropagation();
      return;
    }
    this.stillPinchDistance = 0;
    if (!this.annotating || !this.visualizerAllows('annotate')) {
      this.panStill(event, width, height);
      return;
    }
    for (const touch of event.changedTouches) {
      const visible = cameraViewportPoint(this.stillView, touch.x / width, touch.y / height);
      const point = cameraSourcePoint(Math.min(1, Math.max(0, visible.x)),
        Math.min(1, Math.max(0, visible.y)), this.turns * 90, this.mirror);
      if (event.type === TouchType.Down && this.pointer < 0 && this.ink.length < 120) {
        this.pointer = touch.id;
        const penWidth = this.visualizerPackage?.strokeWidths[this.penWidth] ?? 3.5;
        this.active = { color: this.penColors()[this.color], width: penWidth / (Math.min(width, height) * this.stillView.zoom), points: [point] };
      } else if (touch.id === this.pointer && this.active !== null) {
        const points = this.active.points;
        if (points.length < 1200) {
          const last = points[points.length - 1];
          if (Math.hypot(point.x - last.x, point.y - last.y) > 0.001) points.push(point);
        }
      }
    }
    if (event.type === TouchType.Up && this.active !== null &&
      (event.changedTouches.some((touch: TouchObject) => touch.id === this.pointer) ||
        !event.touches.some((touch: TouchObject) => touch.id === this.pointer))) {
      const stroke = this.active;
      this.ink.push(stroke);
      this.strokeCount = this.ink.length;
      this.active = null;
      this.pointer = -1;
      const redrawStill = this.fullRedrawPending;
      this.cancelInkFrame();
      if (redrawStill) this.redrawStill();
      else {
        if (this.inkCanvas.width > 0 && this.inkCanvas.height > 0) this.drawZoomedInk(this.inkCanvas, [stroke]);
        this.redrawActiveInk();
      }
      this.updateSharedStill();
    } else {
      this.queueActiveInk();
    }
    event.stopPropagation();
  }

  private undo(): void {
    if (this.active !== null) return;
    this.ink.pop();
    this.strokeCount = this.ink.length;
    this.redrawInk();
    this.updateSharedStill();
  }

  @Builder
  private Control(label: string, run: () => void, enabled: boolean = true, prominent: boolean = false, limit: number = 380) {
    Text(label).fontSize(14).fontWeight(prominent ? FontWeight.Medium : FontWeight.Regular).fontColor('#FFFFFF')
      .textAlign(TextAlign.Center).constraintSize({ minHeight: 44, minWidth: 44, maxWidth: limit })
      .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
      .padding({ left: 12, right: 12, top: 8, bottom: 8 }).borderRadius(10)
      .backgroundColor(prominent ? '#0067C0' : '#253143').opacity(enabled ? 1 : 0.42)
      .accessibilityRole(AccessibilityRoleType.BUTTON)
      .accessibilityText(label).enabled(enabled).onClick(() => run())
  }

  @Builder
  private DockIcon(label: string, glyph: number, symbol: string, run: () => void,
    enabled: boolean = true, selected: boolean = false, caption: boolean = false) {
    Column({ space: 3 }) {
      Row() {
        IconGlyph({ symbol, fallback: label, size: 22, color: selected ? '#ABE9FF' : '#F2F6FC', enabled: true,
          fluentCodepoint: glyph, useIconFont: true })
      }.width(44).height(44).justifyContent(FlexAlign.Center).borderRadius(13)
        .backgroundColor(selected ? '#184E78' : '#223149')
      if (caption) {
        Text(label).fontSize(12).fontColor('#D3DDEE').maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
          .width(61).textAlign(TextAlign.Center)
      }
    }.constraintSize({ minWidth: 46, minHeight: 44 }).justifyContent(FlexAlign.Center)
      .accessibilityRole(AccessibilityRoleType.BUTTON).accessibilityText(label).accessibilitySelected(selected)
      .opacity(enabled ? 1 : 0.42).enabled(enabled).onClick(run)
  }

  @Builder
  private Shutter() {
    Column({ space: 3 }) {
      Stack({ alignContent: Alignment.Center }) {
        Circle().width(cameraUsesCompactControls(this.contentHeight()) ? 51 : 62)
          .height(cameraUsesCompactControls(this.contentHeight()) ? 51 : 62)
          .fill(Color.Transparent).stroke('#F7FAFF').strokeWidth(3)
        Circle().width(cameraUsesCompactControls(this.contentHeight()) ? 41 : 49)
          .height(cameraUsesCompactControls(this.contentHeight()) ? 41 : 49).fill('#F7FAFF')
        IconGlyph({ symbol: 'camera', fallback: '', size: 23, color: '#18263A', enabled: true,
          fluentCodepoint: WindowsGlyph.Camera, useIconFont: true })
      }.width(64).height(cameraUsesCompactControls(this.contentHeight()) ? 54 : 64)
      if (!cameraUsesCompactControls(this.contentHeight())) {
        Text(t('modules.other.visualizer.toolbar.capture')).fontSize(11).fontColor('#F2F6FC')
      }
    }.width(76).height('100%').justifyContent(FlexAlign.Center).enabled(!this.pending).opacity(this.pending ? 0.45 : 1)
      .accessibilityRole(AccessibilityRoleType.BUTTON).accessibilityText(t('modules.other.visualizer.toolbar.capture'))
      .onClick(() => { void this.capture(cameraShutterMode(this.controls.capture, this.captureForScan)); })
  }

  @Builder
  private Header() {
    Row({ space: 8 }) {
      Row() {
        IconGlyph({ symbol: 'chevron_left', fallback: '‹', size: 24, color: '#FFFFFF', enabled: true,
          fluentCodepoint: WindowsGlyph.Back, useIconFont: true })
      }.width(44).height(44).justifyContent(FlexAlign.Center).borderRadius(10)
        .accessibilityRole(AccessibilityRoleType.BUTTON).accessibilityText(t('dialogs.common.back'))
        .onClick(() => { if (!this.requestBack()) this.onStop(); })
      Text(t(this.still !== null && this.contentWidth() < 460 ? 'modules.other.visualizer.panes.frozen' :
        'modules.other.visualizer.module.name')).fontSize(19).fontWeight(FontWeight.Medium)
        .fontColor('#F8FAFC').maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis }).layoutWeight(1)
      if (this.opening || this.picking || this.pending.length > 0) {
        LoadingProgress().width(24).height(24).color('#BED9FE')
      } else if (this.reference === null && (this.frameConfirmed || (this.still !== null && this.contentWidth() >= 460))) {
        Text(this.still !== null ? t('modules.other.visualizer.panes.frozen') : t('modules.other.visualizer.window.live'))
          .fontSize(13).fontColor(this.still !== null ? '#FCD68D' : '#9AF6D0')
      }
      if (this.reference !== null) {
        this.Control(t('modules.other.visualizer.toolbar.singleView'), () => this.closeComparison(), true, false, 132)
      } else if (!this.streamFrames && this.still !== null) {
        this.DockIcon(t('modules.other.visualizer.toolbar.pinComparison'), WindowsGlyph.Pin, '', () => this.pinComparison(), !this.pending)
      }
      if (this.allowGallery && this.reference === null) {
        this.Control(t('app.scan.title'), () => this.openScanner(), this.pending.length === 0)
      }
    }.width('100%').height(cameraUsesCompactControls(this.contentHeight()) ? 44 : 52)
  }

  @Builder
  private CurrentView() {
    Column({ space: 4 }) {
      if (this.reference !== null) {
        Text(t('modules.other.visualizer.panes.current')).width('100%').fontSize(13).fontWeight(FontWeight.Medium)
          .fontColor('#ECF3FD').maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis }).textAlign(TextAlign.Center)
      }
      Row() { this.Stage() }.width('100%').layoutWeight(1)
      if (this.reference !== null && this.still !== null) {
        PaperZoomControls({ zoom: this.stillView.zoom,
          onScale: (factor: number) => this.changeStillViewport(zoomCameraViewport(this.stillView, factor)),
          onFit: () => this.changeStillViewport(defaultCameraViewport()) })
      }
    }.flexBasis(0).flexGrow(1)
  }

  @Builder
  private Stage() {
    Stack({ alignContent: Alignment.Center }) {
      Stack({ alignContent: Alignment.TopStart }) {
        XComponent({ type: XComponentType.SURFACE, controller: this.surface })
          .width('100%').height('100%').hitTestBehavior(HitTestMode.None)
          .backgroundColor(Color.Transparent)
          .scale({ x: this.mirror === this.controls.front ? 1 : -1, y: 1 })
          .visibility(this.still === null ? Visibility.Visible : Visibility.Hidden)
          .onLoad(() => this.surfaceAttached())
          .onAreaChange(() => this.resizeSurface())
          .onDestroy(() => {
            this.surfaceId = '';
            this.generation++;
            this.stopCamera();
          })
        if (this.still !== null) {
          Canvas(this.photoCanvas).width('100%').height('100%').hitTestBehavior(HitTestMode.None)
            .onReady(() => this.redrawStill()).onAreaChange(() => this.redrawStill())
          Canvas(this.inkCanvas).width('100%').height('100%').hitTestBehavior(HitTestMode.None)
            .onReady(() => this.redrawInk()).onAreaChange(() => this.redrawInk())
          Canvas(this.liveInkCanvas).width('100%').height('100%')
            .accessibilityText(t('modules.other.visualizer.panes.annotationArea'))
            .onReady(() => this.redrawActiveInk()).onAreaChange(() => this.redrawActiveInk())
            .onTouch((event: TouchEvent) => this.inkTouch(event))
        } else if (this.ready) {
          if (this.corners.length === 8) {
            Polygon().width('100%').height('100%').points([
              [this.corners[0] * this.fit().width, this.corners[1] * this.fit().height],
              [this.corners[2] * this.fit().width, this.corners[3] * this.fit().height],
              [this.corners[4] * this.fit().width, this.corners[5] * this.fit().height],
              [this.corners[6] * this.fit().width, this.corners[7] * this.fit().height]
            ]).fill('#0800FFAC').stroke('#59E7AB').strokeWidth(2).hitTestBehavior(HitTestMode.None)
          }
          Column().width('100%').height('100%')
            .accessibilityText(t(this.controls.focus ? 'app.scan.tapFocus' : 'modules.other.visualizer.window.live'))
            .gesture(GestureGroup(GestureMode.Parallel,
              TapGesture().onAction((event: GestureEvent) => {
                if (event.fingerList.length > 0) this.focusAt(event.fingerList[0].localX, event.fingerList[0].localY);
              }),
              PinchGesture().onActionStart(() => { this.pinchStart = this.zoom; })
                .onActionUpdate((event: GestureEvent) => {
                  if (this.ready && !this.pending) this.setZoom(this.pinchStart * event.scale);
                })))
          if (this.focusMark !== null) {
            Row().width(38).height(38).borderRadius(8).border({ color: '#FEE48D', width: 2 })
              .position({ x: this.focusMark.x * this.fit().width - 19, y: this.focusMark.y * this.fit().height - 19 })
              .hitTestBehavior(HitTestMode.None)
          }
        }
      }.width(this.fit().width).height(this.fit().height).clip(true)
      if (this.still === null && !this.cameraRequested) {
        Column({ space: 10 }) {
          IconGlyph({ symbol: 'camera', fallback: '', size: 31, color: '#BED9FE', enabled: true,
            fluentCodepoint: WindowsGlyph.Camera, useIconFont: true })
          this.Control(t('app.presentation.labCameraStart'), () => this.requestCamera(false), !this.inBackground && !this.picking, true)
          this.Control(t('app.scan.importPhoto'), () => { void this.chooseGallery(true); }, !this.picking && !this.inBackground)
        }.padding(12).constraintSize({ maxWidth: '95%' }).backgroundColor('#EE101825').borderRadius(12)
      } else if (this.still === null && (this.status || this.frameMissing)) {
        Column({ space: 12 }) {
          Text(this.status || t('modules.other.visualizer.camera.noFrame')).fontSize(15).fontColor('#DCE5F2')
            .textAlign(TextAlign.Center)
          this.Control(t('app.scan.cameraRetry'), () => this.requestCamera(true),
            !this.inBackground, true)
        }.padding(16).constraintSize({ maxWidth: 380 }).backgroundColor('#EE101825').borderRadius(12)
      } else if (this.opening && this.still === null) {
        LoadingProgress().width(36).height(36).color('#BED9FE')
      }
    }.layoutWeight(1).height('100%').backgroundColor('#05080D').borderRadius(12).clip(true)
      .onAreaChange((_, area: Area) => {
        this.stageWidth = Math.max(1, Number(area.width));
        this.stageHeight = Math.max(1, Number(area.height));
      })
  }

  @Builder
  private PenColors(side: boolean) {
    Flex({ wrap: side ? FlexWrap.Wrap : FlexWrap.NoWrap, justifyContent: FlexAlign.Center }) {
      ForEach(this.penColors(), (value: string, index: number) => {
        Row() {
          Circle().width(20).height(20).fill(value)
            .stroke(index === this.color ? '#9DCFFF' : '#39485D').strokeWidth(index === this.color ? 3 : 1)
        }.width(44).height(44).justifyContent(FlexAlign.Center).onClick(() => { this.color = index; })
          .accessibilityRole(AccessibilityRoleType.BUTTON)
          .accessibilityText(this.penColorLabel(value, index))
          .accessibilitySelected(index === this.color)
      }, (value: string) => value)
    }.width(side ? this.sideControlWidth() : 44 * this.penColors().length)
  }

  @Builder
  private PenWidthControls(side: boolean) {
    if (this.visualizerPackage !== null) {
      Flex({ wrap: side ? FlexWrap.Wrap : FlexWrap.NoWrap, justifyContent: FlexAlign.Center }) {
        ForEach(this.visualizerPackage.strokeWidths, (value: number, index: number) => {
          Button({ type: ButtonType.Normal }) {
            Column({ space: 4 }) {
              Row().width(22).height(value).borderRadius(12).backgroundColor('#F2F6FC')
              Text(value.toString()).fontSize(11).fontColor('#F2F6FC')
            }.justifyContent(FlexAlign.Center)
          }.width(44).height(44).padding(0).borderRadius(10)
            .backgroundColor(index === this.penWidth ? '#184E78' : '#223149')
            .accessibilityText(t('controls.boardPenPalette.penWidth') + ' ' + value.toString())
            .accessibilitySelected(index === this.penWidth).onClick(() => { this.penWidth = index; })
        }, (value: number) => value.toString())
      }.width(side ? this.sideControlWidth() : 44 * this.visualizerPackage.strokeWidths.length)
    }
  }

  @Builder
  private OrientationControls() {
    if (this.visualizerAllows('rotate')) {
      this.DockIcon(t('modules.other.visualizer.toolbar.rotate'), 0xF13E, 'arrow_clockwise',
        () => this.changeView((this.turns + 1) % 4, this.mirror), !this.pending)
    }
    if (this.visualizerAllows('mirror')) {
      this.DockIcon(t('modules.other.visualizer.toolbar.mirror'), WindowsGlyph.FoldWpf, 'arrow_left_arrow_right',
        () => this.changeView(this.turns, !this.mirror), !this.pending, this.mirror)
    }
  }

  @Builder
  private FrozenInkActions() {
    if (this.visualizerPackage !== null && this.visualizerAllows('annotate')) {
      this.DockIcon(t('board.dock.pen'), WindowsGlyph.PenWpf, 'square_and_pencil',
        () => this.toggleStillInk(), !this.pending && this.active === null, this.annotating)
    }
    if (this.visualizerAllows('undo')) {
      this.DockIcon(t('board.toolbar.undo'), WindowsGlyph.Undo, 'undo', () => this.undo(),
        this.strokeCount > 0 && this.pending.length === 0)
    }
  }

  @Builder
  private ViewControls(side: boolean = false) {
    Row() {
      Scroll() {
        Flex({ direction: side ? FlexDirection.Column : FlexDirection.Row,
          alignItems: ItemAlign.Center, space: { main: LengthMetrics.vp(6) } }) {
          if (this.still !== null) {
            Row({ space: 6 }) { this.OrientationControls() }
            Row({ space: 6 }) { this.FrozenInkActions() }
            if (this.annotating && this.visualizerAllows('annotate')) {
              this.PenColors(side)
              this.PenWidthControls(side)
            }
          } else if (this.ready) {
            if (this.info.count > 1 && this.visualizerAllows('switch')) {
              this.DockIcon(t('app.scan.switchCamera'), WindowsGlyph.LRSwitch, 'arrow_left_arrow_right',
                () => { void this.start(this.info.index + 1); }, !this.pending)
            }
            this.OrientationControls()
          }
          if (this.ready && this.controls.torch && this.visualizerAllows('torch')) {
            this.DockIcon(t('app.scan.torch'), WindowsGlyph.Brightness, '', () => {
              if (this.camera?.torch(!this.light)) this.light = !this.light;
            }, !this.pending, this.light)
          }
          if (this.ready && this.info.maxZoom > this.info.minZoom && this.visualizerPackage !== null) {
            if (this.visualizerAllows('zoomOut')) {
              this.DockIcon(t('modules.other.visualizer.toolbar.zoomOut'), WindowsGlyph.ZoomOut, '',
                () => this.setZoom(this.zoom / 1.15), !this.pending && this.zoom > this.info.minZoom)
            }
            Text(this.zoom.toFixed(1) + '×').fontSize(13).fontColor('#ECF3FD').minFontSize(11).width(48).textAlign(TextAlign.Center)
            if (this.visualizerAllows('zoomIn')) {
              this.DockIcon(t('modules.other.visualizer.toolbar.zoomIn'), WindowsGlyph.ZoomIn, '',
                () => this.setZoom(this.zoom * 1.15), !this.pending && this.zoom < this.info.maxZoom)
            }
          } else if (this.ready && this.info.maxZoom > this.info.minZoom) {
            Flex({ direction: side ? FlexDirection.Column : FlexDirection.Row, alignItems: ItemAlign.Center,
              justifyContent: FlexAlign.Center }) {
              Text(this.zoom.toFixed(1) + '×').fontSize(13).fontColor('#ECF3FD').width(40).textAlign(TextAlign.Center)
              Slider({ value: this.zoom, min: this.info.minZoom, max: this.info.maxZoom, step: 0.1 })
                .width(side ? 112 : 90).enabled(!this.pending).onChange((value: number) => this.setZoom(value))
                .accessibilityText(t('modules.other.visualizer.toolbar.zoom', Math.round(this.zoom * 100)))
            }.width(130).height(side ? 56 : 44)
          }
          if (this.ready && this.info.maxExposure > this.info.minExposure) {
            Flex({ direction: side ? FlexDirection.Column : FlexDirection.Row, alignItems: ItemAlign.Center,
              justifyContent: FlexAlign.Center }) {
              Text(t('modules.other.visualizer.camera.exposure')).fontSize(13).fontColor('#ECF3FD')
                .maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis }).constraintSize({ maxWidth: side ? 122 : 70 })
              Slider({ value: this.exposure, min: this.info.minExposure, max: this.info.maxExposure, step: 0.1 })
                .width(side ? 112 : 90).enabled(!this.pending)
                .onChange((value: number) => { this.exposure = value; this.camera?.exposure(value); })
                .accessibilityText(t('modules.other.visualizer.camera.exposure'))
            }.width(side ? 130 : 164).height(side ? 56 : 44)
          }
        }
      }.scrollable(side ? ScrollDirection.Vertical : ScrollDirection.Horizontal).scrollBar(BarState.Auto)
        .constraintSize({ maxWidth: side ? cameraSideControls(this.contentWidth(), this.contentHeight()) : Math.max(1, this.contentWidth() - 24) })
        .width(side ? cameraSideControls(this.contentWidth(), this.contentHeight()) : '100%')
        .height(side ? '100%' : 46).align(side ? Alignment.Top : Alignment.End)
    }.width(side ? cameraSideControls(this.contentWidth(), this.contentHeight()) : '100%')
      .height(side ? '100%' : 46).justifyContent(FlexAlign.End)
  }

  @Builder
  private PrimaryControls() {
    Row({ space: 4 }) {
      Row({ space: 2 }) {
        if (!this.streamFrames) {
          this.DockIcon(t('modules.other.visualizer.layout.gallery'), WindowsGlyph.Library, '',
            () => { void this.chooseGallery(); }, !this.picking && !this.pending, false, this.primaryCaptions())
          if (this.cameraRequested || this.still !== null) {
            this.DockIcon(t('app.scan.importPhoto'), WindowsGlyph.OpenStrokes, '',
              () => { void this.chooseGallery(true); }, !this.picking && !this.pending, false, this.primaryCaptions())
          }
        }
      }.layoutWeight(1).justifyContent(FlexAlign.End)
      Stack({ alignContent: Alignment.Center }) {
        if (this.still !== null && (!this.galleryStill || this.visualizerPackage !== null) && this.visualizerAllows('resume')) {
          this.DockIcon(t('modules.other.visualizer.toolbar.resumeLive'), 0xF610, 'play', () => this.resume(),
            !this.pending, false, !cameraUsesCompactControls(this.contentHeight()))
        } else if (this.still === null && this.ready && !this.streamFrames && this.visualizerAllows('capture') &&
          (!this.frameMissing || this.controls.capture)) {
          this.Shutter()
        } else if (this.still === null && this.streamFrames && this.ready) {
          this.DockIcon(t('modules.other.visualizer.toolbar.freeze'), 0xF5AC, 'pause', () => { void this.capture('freeze'); },
            !this.pending, false, !cameraUsesCompactControls(this.contentHeight()))
        }
      }.width(76).height('100%')
      Row({ space: 2 }) {
        if (this.still !== null) {
          if (this.allowInsert && this.visualizerAllows('insert')) {
            this.DockIcon(t('modules.other.visualizer.toolbar.insertBoard'), WindowsGlyph.BoardWpf, 'square_and_pencil',
              () => { void this.insert(); }, !this.pending, true, !cameraUsesCompactControls(this.contentHeight()))
          }
          if (this.visualizerPackage !== null && this.allowShare && this.visualizerAllows('share')) {
            this.DockIcon(t('app.mobile.shareImage'), WindowsGlyph.Share, '', () => { void this.shareFrozen(); }, !this.pending)
          }
        } else if (this.ready && !this.streamFrames) {
          if (this.visualizerAllows('freeze') && (!this.frameMissing || this.controls.capture)) {
            this.DockIcon(t('modules.other.visualizer.toolbar.freeze'), 0xF5AC, 'pause',
              () => { void this.capture('freeze'); }, !this.pending, false, this.primaryCaptions())
          }
          if (this.allowShare && this.allowLiveShare && (!this.frameMissing || this.controls.capture)) {
            this.DockIcon(t('app.inkCast.liveStart'), WindowsGlyph.Share, '', this.onShare,
              !this.pending)
          }
        }
      }.layoutWeight(1).justifyContent(FlexAlign.Start)
    }.height(cameraShutterRowHeight(this.contentHeight(), this.still !== null))
      .width('100%').constraintSize({ maxWidth: 610 }).justifyContent(FlexAlign.Center)
  }

  private primaryCaptions(): boolean { return this.contentWidth() >= 352 && !cameraUsesCompactControls(this.contentHeight()); }

  private contentWidth(): number { return Math.max(1, this.viewportWidth - this.safeInsets[1] - this.safeInsets[3]); }

  private contentHeight(): number { return Math.max(1, this.viewportHeight - this.safeInsets[0] - this.safeInsets[2]); }

  private sideControlWidth(): number { return cameraSideControls(this.contentWidth(), this.contentHeight()); }

  private sideViewControls(): boolean {
    return this.reference === null && this.sideControlWidth() > 0;
  }

  build() {
    Column({ space: 6 }) {
      this.Header()
      Flex({ direction: this.reference === null || cameraComparisonIsHorizontal(this.contentWidth(), this.contentHeight()) ?
        FlexDirection.Row : FlexDirection.Column, alignItems: ItemAlign.Stretch, space: { main: LengthMetrics.vp(8) } }) {
        if (this.reference !== null) {
          Column() {
            PaperReferencePane({ reference: this.reference })
          }.flexBasis(0).flexGrow(1)
        }
        this.CurrentView()
        if (this.sideViewControls() && (this.ready || this.still !== null)) {
          this.ViewControls(true)
        }
      }.width('100%').layoutWeight(1)
      if (!this.sideViewControls() && (this.ready || this.still !== null)) {
        this.ViewControls()
      }
      this.PrimaryControls()
    }.width('100%').height('100%')
      .padding({ left: 10 + this.safeInsets[3], right: 10 + this.safeInsets[1],
        top: 4 + this.safeInsets[0], bottom: 8 + this.safeInsets[2] }).backgroundColor('#101825')
  }
}
