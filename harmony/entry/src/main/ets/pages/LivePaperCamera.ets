// @parity src/InkCanvas.Modules.Visualizer/VisualizerWindow.Camera.cs
import { camera } from '@kit.CameraKit';
import { image } from '@kit.ImageKit';
import type { common } from '@kit.AbilityKit';
import type { BusinessError } from '@kit.BasicServicesKit';
import { t } from '@inkcanvas/core';
import { previewCorners, trackPaper } from './PaperTracker';
import { inkCastCameraJpeg } from './InkCastCameraFrame';

export interface PaperCameraInfo {
  width: number;
  height: number;
  count: number;
  index: number;
  minZoom: number;
  maxZoom: number;
  minExposure: number;
  maxExposure: number;
  tracking: boolean;
}

function chooseProfile(profiles: camera.Profile[], format: camera.CameraFormat, target: number,
  ratio: number = 0): camera.Profile | undefined {
  let best: camera.Profile | undefined = undefined;
  let distance = Infinity;
  for (const profile of profiles) {
    const w = profile.size.width;
    const h = profile.size.height;
    if (profile.format !== format || w <= 0 || h <= 0) continue;
    const score = Math.abs(Math.log(Math.max(w, h) / target)) + (ratio ? Math.abs(w / h - ratio) * 4 : 0);
    if (score < distance) { best = profile; distance = score; }
  }
  return best;
}

// One owner per visible preview. stop() also cancels an in-flight open and drains
// pending frame callbacks before the camera surfaces are released.
export class LivePaperCamera {
  private input: camera.CameraInput | null = null;
  private preview: camera.PreviewOutput | null = null;
  private photo: camera.PhotoOutput | null = null;
  private analysis: camera.PreviewOutput | null = null;
  private receiver: image.ImageReceiver | null = null;
  private session: camera.PhotoSession | null = null;
  private opening: Promise<void> | null = null;
  private closing: Promise<void> | null = null;
  private frame: Promise<void> | null = null;
  private shot: Promise<void> | null = null;
  private stopped: boolean = false;
  private running: boolean = false;
  private lastRead: number = 0;
  private lastShare: number = 0;
  private corners: number[] = [];
  private rotation: number = 0;
  private mirrored: boolean = false;
  private cameraIndex: number = 0;
  private cameraCount: number = 0;
  onReady: (info: PaperCameraInfo) => void = () => {};
  onPaper: (corners: number[]) => void = () => {};
  onPhoto: (bytes: Uint8Array) => void = () => {};
  onError: (message: string) => void = () => {};
  onLiveFrame: ((bytes: ArrayBuffer) => void) | null = null;

  async open(context: common.UIAbilityContext, surface: string, index: number): Promise<void> {
    if (this.opening !== null || this.stopped || !surface) throw new Error(t('modules.other.visualizer.camera.notDetected'));
    const pending = this.connect(context, surface, index);
    this.opening = pending;
    try { await pending; }
    catch (e) {
      await this.stop();
      throw e as Error;
    }
  }

  private async connect(context: common.UIAbilityContext, surface: string, index: number): Promise<void> {
    const manager = camera.getCameraManager(context);
    const devices = manager.getSupportedCameras().filter((device: camera.CameraDevice) =>
      device.connectionType !== camera.ConnectionType.CAMERA_CONNECTION_REMOTE &&
      manager.getSupportedSceneModes(device).includes(camera.SceneMode.NORMAL_PHOTO));
    if (devices.length === 0) throw new Error(t('modules.other.visualizer.camera.notDetected'));
    this.cameraCount = devices.length;
    this.cameraIndex = index < 0 ? Math.max(0, devices.findIndex((device: camera.CameraDevice) =>
      device.cameraPosition === camera.CameraPosition.CAMERA_POSITION_BACK)) : index % devices.length;
    const device = devices[this.cameraIndex];
    this.mirrored = device.cameraPosition === camera.CameraPosition.CAMERA_POSITION_FRONT;
    const capabilities = manager.getSupportedOutputCapability(device, camera.SceneMode.NORMAL_PHOTO);
    const profile = chooseProfile(capabilities.previewProfiles, camera.CameraFormat.CAMERA_FORMAT_YUV_420_SP, 1280);
    if (profile === undefined) throw new Error(t('modules.other.visualizer.camera.noColorStream'));
    const ratio = profile.size.width / profile.size.height;
    const jpeg = chooseProfile(capabilities.photoProfiles, camera.CameraFormat.CAMERA_FORMAT_JPEG, 1920, ratio);
    if (jpeg === undefined) throw new Error(t('modules.other.visualizer.export.resolutionUnsupported'));
    const analysis = chooseProfile(capabilities.previewProfiles, camera.CameraFormat.CAMERA_FORMAT_YUV_420_SP, 480, ratio);
    for (const track of [true, false]) {
      if (this.stopped) return;
      try {
        await this.configure(manager, device, surface, profile, jpeg, track ? analysis : undefined);
        return;
      } catch (e) {
        const retry = this.analysis !== null;
        await this.release();
        if (!retry || this.stopped) throw e as Error;
      }
    }
  }

  private async configure(manager: camera.CameraManager, device: camera.CameraDevice, surface: string,
    preview: camera.Profile, jpeg: camera.Profile, analysis: camera.Profile | undefined): Promise<void> {
    this.input = manager.createCameraInput(device);
    this.input.on('error', device, (error: BusinessError) => {
      if (!this.stopped && this.running) this.onError(t('modules.other.visualizer.camera.disconnected', error.code));
    });
    await this.input.open();
    if (this.stopped) return;
    this.preview = manager.createPreviewOutput(preview, surface);
    this.photo = manager.createPhotoOutput(jpeg);
    this.photo.on('photoAvailable', (error: BusinessError, photo: camera.Photo) => {
      this.shot = this.readPhoto(error, photo);
    });
    const session = manager.createSession<camera.PhotoSession>(camera.SceneMode.NORMAL_PHOTO);
    this.session = session;
    session.on('error', (error: BusinessError) => {
      if (!this.stopped && this.running) this.onError(t('modules.other.visualizer.camera.previewFailed', error.code));
    });
    session.beginConfig();
    session.addInput(this.input);
    session.addOutput(this.preview);
    session.addOutput(this.photo);
    if (analysis !== undefined && Math.abs(analysis.size.width / analysis.size.height -
      preview.size.width / preview.size.height) < 0.015) {
      await this.attachAnalysis(manager, session, analysis);
    }
    if (this.stopped) return;
    if (this.onLiveFrame !== null && this.analysis === null) {
      throw new Error(t('modules.other.visualizer.camera.noColorStream'));
    }
    await session.commitConfig();
    if (this.stopped) return;
    try {
      const rotation = this.preview.getPreviewRotation();
      this.preview.setPreviewRotation(rotation, true);
      this.rotation = rotation;
    } catch { this.rotation = 0; }
    await session.start();
    this.running = true;
    if (this.stopped) return;
    this.autofocus();
    let zoom: number[] = [];
    let exposure: number[] = [];
    try { zoom = session.getZoomRatioRange(); } catch {}
    try { exposure = session.getExposureBiasRange(); } catch {}
    const swap = this.rotation % 180 !== 0;
    this.onReady({ width: swap ? preview.size.height : preview.size.width,
      height: swap ? preview.size.width : preview.size.height, count: this.cameraCount, index: this.cameraIndex,
      minZoom: zoom[0] ?? 1, maxZoom: zoom[1] ?? 1, minExposure: exposure[0] ?? 0, maxExposure: exposure[1] ?? 0,
      tracking: this.analysis !== null });
  }

  private async attachAnalysis(manager: camera.CameraManager, session: camera.PhotoSession,
    profile: camera.Profile): Promise<void> {
    // Devices that cannot deliver two previews and a still stream retain the native
    // preview and capture. The full-resolution scan is always detected after shooting.
    try {
      const receiver = image.createImageReceiver({ size: profile.size, capacity: 3 });
      if (receiver === undefined) return;
      this.receiver = receiver;
      const surface = await receiver.getReceivingSurfaceId();
      if (this.stopped) return;
      this.analysis = manager.createPreviewOutput(profile, surface);
      if (session.canAddOutput(this.analysis)) {
        receiver.on('imageArrival', () => {
          if (!this.stopped && this.frame === null) {
            this.frame = this.readFrame(receiver).finally(() => { this.frame = null; });
          }
        });
        session.addOutput(this.analysis);
        return;
      }
    } catch { /* Optional stream unsupported. */ }
    await this.releaseAnalysis();
  }

  private async readFrame(receiver: image.ImageReceiver): Promise<void> {
    let received: image.Image | null = null;
    try {
      received = await receiver.readLatestImage();
      if (!received || !this.running || this.stopped || Date.now() - this.lastRead < 120) return;
      this.lastRead = Date.now();
      const data = received.getBufferData();
      if (data === null) return;
      const points = trackPaper(new Uint8Array(data.byteBuffer), received.size.width, received.size.height,
        data.rowStride[0], data.pixelStride[0] || 1);
      this.corners = previewCorners(points, this.corners, this.rotation, this.mirrored);
      this.onPaper(this.corners);
      if (this.onLiveFrame !== null && Date.now() - this.lastShare >= 220) {
        this.lastShare = Date.now();
        const bytes = await inkCastCameraJpeg(received, this.rotation, this.mirrored);
        if (!this.stopped) this.onLiveFrame(bytes);
      }
    } catch { /* Dropped frames do not stop the display stream. */ }
    finally {
      if (received !== null) {
        try { await received.release(); } catch {}
      }
    }
  }

  private async readPhoto(error: BusinessError, photo: camera.Photo): Promise<void> {
    try {
      if (this.stopped || !this.running) return;
      if (error || !photo) throw new Error(t('modules.other.visualizer.camera.captureFailed'));
      const jpeg = await photo.main.getComponent(image.ComponentType.JPEG);
      if (!jpeg.byteBuffer.byteLength || jpeg.byteBuffer.byteLength > 48 * 1024 * 1024) {
        throw new Error(t('modules.other.visualizer.window.imageTooLarge'));
      }
      // Camera buffers become invalid on release. Keep only the user-requested shot.
      if (!this.stopped) this.onPhoto(new Uint8Array(jpeg.byteBuffer.slice(0)));
    } catch (e) {
      if (!this.stopped) this.onError(t('modules.other.visualizer.camera.captureFailed'));
    } finally {
      if (photo) {
        try { await photo.release(); } catch {}
      }
    }
  }

  async capture(): Promise<void> {
    if (this.stopped || !this.running || this.photo === null) throw new Error(t('modules.other.visualizer.camera.noFrame'));
    let rotation = camera.ImageRotation.ROTATION_0;
    try { rotation = this.photo.getPhotoRotation(); } catch {}
    await this.photo.capture({ quality: camera.QualityLevel.QUALITY_LEVEL_HIGH, rotation });
  }

  autofocus(): boolean {
    const session = this.session;
    if (session === null || this.stopped || !this.running) return false;
    try {
      if (session.isFocusModeSupported(camera.FocusMode.FOCUS_MODE_CONTINUOUS_AUTO)) {
        session.setFocusMode(camera.FocusMode.FOCUS_MODE_CONTINUOUS_AUTO);
        return true;
      }
      if (session.isFocusModeSupported(camera.FocusMode.FOCUS_MODE_AUTO)) {
        session.setFocusMode(camera.FocusMode.FOCUS_MODE_AUTO);
        session.setFocusPoint({ x: 0.5, y: 0.5 });
        return true;
      }
    } catch {}
    return false;
  }

  zoom(value: number): void {
    if (this.stopped || !this.running) return;
    try { this.session?.setZoomRatio(value); } catch {}
  }

  exposure(value: number): void {
    if (this.stopped || !this.running) return;
    try { this.session?.setExposureBias(value); } catch {}
  }

  stop(): Promise<void> {
    this.stopped = true;
    if (this.closing === null) this.closing = this.close();
    return this.closing;
  }

  private async close(): Promise<void> {
    try { await this.opening; } catch {}
    await this.release();
  }

  private async releaseAnalysis(): Promise<void> {
    try { this.receiver?.off('imageArrival'); } catch {}
    try { await this.frame; } catch {}
    try { await this.analysis?.release(); } catch {}
    try { await this.receiver?.release(); } catch {}
    this.analysis = null;
    this.receiver = null;
    this.frame = null;
    this.corners = [];
  }

  private async release(): Promise<void> {
    const started = this.running;
    this.running = false;
    try { this.photo?.off('photoAvailable'); } catch {}
    if (started) {
      try { await this.session?.stop(); } catch {}
    }
    try { await this.shot; } catch {}
    try { await this.input?.close(); } catch {}
    await this.releaseAnalysis();
    try { await this.photo?.release(); } catch {}
    try { await this.preview?.release(); } catch {}
    try { await this.session?.release(); } catch {}
    this.input = null;
    this.preview = null;
    this.photo = null;
    this.session = null;
    this.shot = null;
  }
}
