// @parity src/InkCanvas.Modules.Visualizer/VisualizerWindow.Camera.cs
import { camera } from '@kit.CameraKit';
import { image } from '@kit.ImageKit';
import type { common } from '@kit.AbilityKit';
import type { BusinessError } from '@kit.BasicServicesKit';
import { t } from '@inkcanvas/core';
import { previewCorners, trackPaper } from './PaperTracker';
import { inkCastCameraJpeg } from './InkCastCameraFrame';
import { cameraRotation, cameraSourcePoint, cameraViewSize } from './PaperCameraGeometry';
import type { CameraSize } from './PaperCameraGeometry';
import { LAB_CAMERA_PIXEL_LIMIT } from './LabCameraSample';
import type { LabCameraExposure } from './LabCameraSample';
import { labSpectrumRegion } from './LabSpectrumSample';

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

export interface PaperCameraControls {
  front: boolean;
  focus: boolean;
  torch: boolean;
  capture: boolean;
}

interface PaperCameraConfiguration {
  mode: camera.SceneMode;
  preview?: camera.Profile;
  analysis?: camera.Profile;
  jpeg?: camera.Profile;
  photo: boolean;
}

function chooseProfile(profiles: camera.Profile[], target: number, format?: camera.CameraFormat,
  ratio: number = 0): camera.Profile | undefined {
  let best: camera.Profile | undefined = undefined;
  let distance = Infinity;
  for (const profile of profiles) {
    const w = profile.size.width;
    const h = profile.size.height;
    if ((format !== undefined && profile.format !== format) || w <= 0 || h <= 0) continue;
    const score = Math.abs(Math.log(Math.max(w, h) / target)) + (ratio ? Math.abs(w / h - ratio) * 4 : 0);
    if (score < distance) { best = profile; distance = score; }
  }
  return best;
}

function labCameraProfile(profile: camera.Profile): boolean {
  return (profile.format === camera.CameraFormat.CAMERA_FORMAT_YUV_420_SP ||
    profile.format === camera.CameraFormat.CAMERA_FORMAT_RGBA_8888) &&
    profile.size.width > 0 && profile.size.height > 0 && profile.size.width * profile.size.height <= LAB_CAMERA_PIXEL_LIMIT;
}

function cameraModes(manager: camera.CameraManager, device: camera.CameraDevice): camera.SceneMode[] {
  const modes = manager.getSupportedSceneModes(device);
  return [camera.SceneMode.NORMAL_PHOTO, camera.SceneMode.NORMAL_VIDEO].filter((mode: camera.SceneMode) => modes.includes(mode));
}

function labCameraProfiles(manager: camera.CameraManager, device: camera.CameraDevice, mode: camera.SceneMode): camera.Profile[] {
  try { return (manager.getSupportedFullOutputCapability(device, mode).previewProfiles ?? []).filter(labCameraProfile); }
  catch {
    try { return (manager.getSupportedOutputCapability(device, mode).previewProfiles ?? []).filter(labCameraProfile); }
    catch { return []; }
  }
}

function labCameraDevice(manager: camera.CameraManager, device: camera.CameraDevice, spectroscopy: boolean = false): boolean {
  const modes = cameraModes(manager, device);
  if (!modes.length) return false;
  const supports = (profile: camera.Profile): boolean => labCameraProfile(profile) &&
    (!spectroscopy || labSpectrumRegion(profile.size.width, profile.size.height) !== null);
  if (modes.some((mode: camera.SceneMode): boolean => labCameraProfiles(manager, device, mode).some(supports))) return true;
  try { return (manager.getSupportedOutputCapability(device).previewProfiles ?? []).some(supports); }
  catch { return false; }
}

export function labCameraAvailable(context: common.UIAbilityContext, spectroscopy: boolean = false): boolean {
  try {
    if (!canIUse('SystemCapability.Multimedia.Camera.Core') ||
      (spectroscopy && !canIUse('SystemCapability.Multimedia.Image.ImageReceiver'))) return false;
    const manager = camera.getCameraManager(context);
    return manager.getSupportedCameras().some((device: camera.CameraDevice): boolean =>
      device.connectionType !== camera.ConnectionType.CAMERA_CONNECTION_REMOTE && labCameraDevice(manager, device, spectroscopy));
  } catch { return false; }
}

// One owner per visible preview. stop() also cancels an in-flight open and drains
// pending frame callbacks before the camera surfaces are released.
export class LivePaperCamera {
  private static owner: LivePaperCamera | null = null;
  private readonly measurementOnly: boolean;
  private readonly spectroscopy: boolean;
  private manager: camera.CameraManager | null = null;
  private input: camera.CameraInput | null = null;
  private preview: camera.PreviewOutput | null = null;
  private photo: camera.PhotoOutput | null = null;
  private analysis: camera.PreviewOutput | null = null;
  private receiver: image.ImageReceiver | null = null;
  private session: camera.PhotoSession | null = null;
  private profile: camera.Profile | null = null;
  private opening: Promise<void> | null = null;
  private closing: Promise<void> | null = null;
  private frame: Promise<void> | null = null;
  private shot: Promise<void> | null = null;
  private stopped: boolean = false;
  private running: boolean = false;
  private inputOpened: boolean = false;
  private lastRead: number = 0;
  private lastShare: number = 0;
  private measuredExposure: LabCameraExposure = {};
  private readonly isoChanged = (info: camera.IsoInfo): void => {
    const iso = info.iso;
    this.measuredExposure.iso = iso !== undefined && Number.isFinite(iso) && iso > 0 ? iso : undefined;
  };
  private readonly exposureChanged = (info: camera.ExposureInfo): void => {
    const us = info.exposureTime;
    this.measuredExposure.shutterSpeed = us !== undefined && Number.isFinite(us) && us > 0 ? us / 1e6 : undefined;
    this.readAperture();
  };
  private corners: number[] = [];
  private baseRotation: number = 0;
  private rotation: number = 0;
  private turns: number = 0;
  private mirrored: boolean = false;
  private front: boolean = false;
  private cameraIndex: number = 0;
  private cameraCount: number = 0;
  private snapshotReady: ((bytes: Uint8Array | null) => void) | null = null;
  private snapshotTimeout: number = -1;
  onReady: (info: PaperCameraInfo) => void = () => {};
  onControls: (controls: PaperCameraControls) => void = () => {};
  onView: (size: CameraSize) => void = () => {};
  onPaper: (corners: number[]) => void = () => {};
  onPhoto: (bytes: Uint8Array) => void = () => {};
  onPhotoError: () => void = () => {};
  onError: (message: string) => void = () => {};
  onPreviewFrame: () => void = () => {};
  onPreviewImage: () => void = () => {};
  onLiveFrame: ((bytes: ArrayBuffer) => void) | null = null;
  onLabFrame: ((frame: image.Image) => Promise<void>) | null = null;
  onStage: (stage: string, format: number, width: number, height: number, code: number) => void = () => {};
  private lastStage: string = '';
  private lastFormat: number = 0;
  private lastWidth: number = 0;
  private lastHeight: number = 0;

  constructor(measurementOnly: boolean = false, spectroscopy: boolean = false) {
    this.measurementOnly = measurementOnly || spectroscopy;
    this.spectroscopy = spectroscopy;
  }

  get labExposure(): LabCameraExposure { return this.measuredExposure; }

  get labColorSpace(): number {
    try { return this.session?.getActiveColorSpace() ?? 0; } catch { return 0; }
  }

  isMuted(): boolean {
    try { return this.manager?.isCameraMuted() ?? false; } catch { return false; }
  }

  private readAperture(): void {
    try {
      const aperture = this.session?.getPhysicalAperture();
      this.measuredExposure.aperture = aperture !== undefined && Number.isFinite(aperture) && aperture > 0 ? aperture : undefined;
    } catch { this.measuredExposure.aperture = undefined; }
  }

  private stage(name: string, profile?: camera.Profile): void {
    this.lastStage = name;
    if (profile !== undefined) {
      this.lastFormat = profile.format;
      this.lastWidth = profile.size.width;
      this.lastHeight = profile.size.height;
    }
    this.onStage(name, this.lastFormat, this.lastWidth, this.lastHeight, 0);
  }

  private stageFailed(error: Error): void {
    this.onStage(this.lastStage, this.lastFormat, this.lastWidth, this.lastHeight, (error as BusinessError).code ?? -1);
  }

  get sensorRotation(): number { return this.baseRotation; }

  async open(context: common.UIAbilityContext, surface: string, index: number): Promise<void> {
    if (this.opening !== null || this.stopped || !surface || LivePaperCamera.owner !== null) {
      throw new Error(t('modules.other.visualizer.camera.notDetected'));
    }
    LivePaperCamera.owner = this;
    const pending = this.connect(context, surface, index);
    this.opening = pending;
    try { await pending; }
    catch (e) {
      await this.stop();
      throw e as Error;
    }
  }

  private async connect(context: common.UIAbilityContext, surface: string, index: number): Promise<void> {
    this.stage('getCameraManager');
    const manager = camera.getCameraManager(context);
    this.manager = manager;
    if (this.measurementOnly && this.isMuted()) throw new Error(t('app.presentation.labPermissionDenied'));
    this.stage('getSupportedCameras');
    const devices = manager.getSupportedCameras().filter((device: camera.CameraDevice) =>
      device.connectionType !== camera.ConnectionType.CAMERA_CONNECTION_REMOTE &&
      (this.measurementOnly ? labCameraDevice(manager, device, this.spectroscopy) : cameraModes(manager, device).length > 0));
    if (devices.length === 0) throw new Error(t('modules.other.visualizer.camera.notDetected'));
    this.cameraCount = devices.length;
    this.cameraIndex = index < 0 ? Math.max(0, devices.findIndex((device: camera.CameraDevice) =>
      device.cameraPosition === camera.CameraPosition.CAMERA_POSITION_BACK)) : index % devices.length;
    const device = devices[this.cameraIndex];
    this.front = device.cameraPosition === camera.CameraPosition.CAMERA_POSITION_FRONT;
    this.mirrored = this.front;
    const supported = cameraModes(manager, device);
    const configurations: PaperCameraConfiguration[] = [];
    this.stage('getSupportedOutputCapability/basic');
    let basic: camera.CameraOutputCapability | undefined;
    try { basic = manager.getSupportedOutputCapability(device); }
    catch (error) { this.stageFailed(error as Error); }
    for (const mode of supported) {
      if (this.measurementOnly) {
        this.addLabConfigurations(configurations, mode, labCameraProfiles(manager, device, mode), basic?.previewProfiles ?? []);
        continue;
      }
      this.stage(mode === camera.SceneMode.NORMAL_PHOTO ?
        'getSupportedOutputCapability/photo' : 'getSupportedOutputCapability/video');
      let capability: camera.CameraOutputCapability | undefined;
      try { capability = manager.getSupportedOutputCapability(device, mode); }
      catch (error) { this.stageFailed(error as Error); }
      this.addConfigurations(configurations, mode, capability, basic);
    }
    let failure: Error = new Error(t('modules.other.visualizer.camera.noColorStream'));
    for (const config of configurations) {
      if (this.stopped) return;
      try {
        await this.configure(manager, device, surface, config);
        return;
      } catch (e) {
        failure = e as Error;
        this.stageFailed(failure);
        const retry = this.inputOpened && !this.running;
        await this.release();
        if (!retry || this.stopped) throw failure;
      }
    }
    throw failure;
  }

  private addLabConfigurations(configurations: PaperCameraConfiguration[], mode: camera.SceneMode, declared: camera.Profile[],
    basic: camera.Profile[]): void {
    const profiles = declared.concat(basic.filter(labCameraProfile)).filter((profile: camera.Profile): boolean =>
      !this.spectroscopy || labSpectrumRegion(profile.size.width, profile.size.height) !== null);
    const yuv = chooseProfile(profiles, 960, camera.CameraFormat.CAMERA_FORMAT_YUV_420_SP);
    const rgba = chooseProfile(profiles, 960, camera.CameraFormat.CAMERA_FORMAT_RGBA_8888);
    for (const preview of [yuv, rgba]) {
      if (preview === undefined) continue;
      const ratio = preview.size.width / preview.size.height;
      if (this.spectroscopy) {
        const matching = profiles.filter((profile: camera.Profile): boolean => Math.abs(profile.size.width / profile.size.height - ratio) < 0.015);
        const analysisYuv = chooseProfile(matching, 720, camera.CameraFormat.CAMERA_FORMAT_YUV_420_SP, ratio);
        const analysisRgb = chooseProfile(matching, 720, camera.CameraFormat.CAMERA_FORMAT_RGBA_8888, ratio);
        for (const analysis of [analysisYuv, analysisRgb]) {
          if (analysis !== undefined) configurations.push({ mode, preview, analysis, photo: false });
        }
        continue;
      }
      const analysis = chooseProfile(profiles, 480, camera.CameraFormat.CAMERA_FORMAT_YUV_420_SP, ratio);
      if (analysis !== undefined) configurations.push({ mode, preview, analysis, photo: false });
      configurations.push({ mode, preview, photo: false });
    }
  }

  private addConfigurations(configurations: PaperCameraConfiguration[], mode: camera.SceneMode,
    capability: camera.CameraOutputCapability | undefined, basic: camera.CameraOutputCapability | undefined): void {
    const declared = capability?.previewProfiles ?? [];
    const basicPreviews = basic?.previewProfiles ?? [];
    const basicRgba = chooseProfile(basicPreviews, 1280, camera.CameraFormat.CAMERA_FORMAT_RGBA_8888);
    const basicYuv = chooseProfile(basicPreviews, 1280, camera.CameraFormat.CAMERA_FORMAT_YUV_420_SP);
    const declaredYuv = chooseProfile(declared, 1280, camera.CameraFormat.CAMERA_FORMAT_YUV_420_SP);
    const declaredRgba = chooseProfile(declared, 1280, camera.CameraFormat.CAMERA_FORMAT_RGBA_8888);
    const candidates = [basicYuv === undefined ? basicRgba : undefined, declaredYuv, declaredRgba, basicRgba,
      basicYuv, chooseProfile(declared, 1280), chooseProfile(basicPreviews, 1280)];
    const profiles: camera.Profile[] = [];
    for (const candidate of candidates) {
      if (candidate !== undefined && !profiles.some((profile: camera.Profile) => profile.format === candidate.format &&
        profile.size.width === candidate.size.width && profile.size.height === candidate.size.height)) profiles.push(candidate);
    }
    const photos = (capability?.photoProfiles ?? []).concat(basic?.photoProfiles ?? []);
    for (const preview of profiles) {
      const ratio = preview.size.width / preview.size.height;
      let jpeg = photos.find((profile: camera.Profile) => profile.format === camera.CameraFormat.CAMERA_FORMAT_JPEG &&
        profile.size.width === preview.size.width && profile.size.height === preview.size.height) ??
        chooseProfile(photos, 1920, camera.CameraFormat.CAMERA_FORMAT_JPEG, ratio);
      if (jpeg === undefined && preview.format === camera.CameraFormat.CAMERA_FORMAT_RGBA_8888 &&
        preview.size.width === 1280 && preview.size.height === 720) {
        jpeg = { format: camera.CameraFormat.CAMERA_FORMAT_JPEG, size: preview.size };
      }
      const analysis = preview.format === camera.CameraFormat.CAMERA_FORMAT_YUV_420_SP ?
        chooseProfile(declared.length ? declared : basicPreviews, 640, camera.CameraFormat.CAMERA_FORMAT_YUV_420_SP, ratio) : undefined;
      if (analysis !== undefined) configurations.push({ mode, preview, analysis, jpeg, photo: true });
      if (jpeg !== undefined) configurations.push({ mode, preview, jpeg, photo: true });
    }
    configurations.push({ mode, photo: true });
    for (const preview of profiles) configurations.push({ mode, preview, photo: false });
    configurations.push({ mode, photo: false });
  }

  private async configure(manager: camera.CameraManager, device: camera.CameraDevice, surface: string,
    config: PaperCameraConfiguration): Promise<void> {
    this.stage('createCameraInput', config.preview);
    this.input = manager.createCameraInput(device);
    this.input.on('error', device, (error: BusinessError) => {
      if (!this.stopped && this.running) this.onError(t('modules.other.visualizer.camera.disconnected', error.code));
    });
    this.stage('CameraInput.open');
    await this.input.open();
    this.inputOpened = true;
    if (this.stopped) return;
    this.stage(config.mode === camera.SceneMode.NORMAL_PHOTO ? 'createSession/photo' : 'createSession/video');
    const session = manager.createSession<camera.PhotoSession>(config.mode);
    this.session = session;
    session.on('error', (error: BusinessError) => {
      if (!this.stopped && this.running) this.onError(t('modules.other.visualizer.camera.previewFailed', error.code));
    });
    if (config.preview === undefined) {
      this.stage('Session.canPreconfig');
      const type = camera.PreconfigType.PRECONFIG_720P;
      const ratio = camera.PreconfigRatio.PRECONFIG_RATIO_16_9;
      if (!session.canPreconfig(type, ratio)) throw new Error(t('modules.other.visualizer.camera.noColorStream'));
      this.stage('Session.preconfig');
      session.preconfig(type, ratio);
    }
    this.stage('createPreviewOutput', config.preview);
    this.preview = config.preview === undefined ? manager.createPreviewOutput(surface) :
      manager.createPreviewOutput(config.preview, surface);
    this.profile = config.preview ?? null;
    let initialFrame = false;
    try {
      this.preview.on('frameStart', (error: BusinessError) => {
        if (this.stopped || initialFrame || error) return;
        initialFrame = true;
        this.onStage('PreviewOutput.frameStart', this.lastFormat, this.lastWidth, this.lastHeight, 0);
        this.onPreviewFrame();
      });
    } catch { /* Frame events are optional on some camera implementations. */ }
    if (config.photo) {
      this.stage('createPhotoOutput', config.jpeg);
      this.photo = manager.createPhotoOutput(config.jpeg);
      this.stage('PhotoOutput.on/photoAvailable', config.jpeg);
      this.photo.on('photoAvailable', (error: BusinessError, photo: camera.Photo) => {
        this.shot = this.readPhoto(error, photo);
      });
    }
    this.stage('Session.beginConfig');
    session.beginConfig();
    this.stage('Session.addInput');
    session.addInput(this.input);
    this.stage('Session.addOutput/preview', config.preview);
    session.addOutput(this.preview);
    if (this.photo !== null) {
      this.stage('Session.addOutput/photo', config.jpeg);
      session.addOutput(this.photo);
    }
    if (config.analysis !== undefined && config.preview !== undefined &&
      Math.abs(config.analysis.size.width / config.analysis.size.height -
        config.preview.size.width / config.preview.size.height) < 0.015) {
      await this.attachAnalysis(manager, session, config.analysis);
    }
    if (this.stopped) return;
    if (this.spectroscopy && this.analysis === null) throw new Error(t('app.presentation.labSourceUnavailable'));
    this.stage('Session.commitConfig', config.preview);
    await session.commitConfig();
    if (this.stopped) return;
    if (this.profile === null) {
      try { this.profile = this.preview.getActiveProfile(); } catch {}
    }
    this.updateOrientation();
    if (this.measurementOnly) {
      try { session.onIsoInfoChange(this.isoChanged); } catch {}
      try { session.onExposureInfoChange(this.exposureChanged); } catch {}
    }
    this.stage('Session.start');
    await session.start();
    this.running = true;
    if (this.stopped) return;
    this.autofocus();
    if (this.measurementOnly) this.readAperture();
    let zoom: number[] = [];
    let exposure: number[] = [];
    this.stage('Session.getZoomRatioRange');
    try { zoom = session.getZoomRatioRange() ?? []; } catch (error) { this.stageFailed(error as Error); }
    this.stage('Session.getExposureBiasRange');
    try { exposure = session.getExposureBiasRange() ?? []; } catch (error) { this.stageFailed(error as Error); }
    const size = cameraViewSize(this.profile?.size.width || 1280, this.profile?.size.height || 720, this.rotation);
    this.stage('onControls');
    try {
      this.onControls({ front: this.front, focus: this.supportsFocus(session), torch: this.supportsTorch(session),
        capture: this.photo !== null });
    } catch (error) { this.stageFailed(error as Error); }
    this.stage('onReady');
    try {
      this.onReady({ width: size.width, height: size.height, count: this.cameraCount, index: this.cameraIndex,
        minZoom: zoom[0] ?? 1, maxZoom: zoom[1] ?? 1, minExposure: exposure[0] ?? 0, maxExposure: exposure[1] ?? 0,
        tracking: this.analysis !== null });
    } catch (error) { this.stageFailed(error as Error); }
  }

  updateOrientation(): void {
    if (this.stopped || this.preview === null) return;
    try {
      const base = this.preview.getPreviewRotation();
      if (!Number.isFinite(base)) return;
      const angle = cameraRotation(base + this.turns * 90) as camera.ImageRotation;
      this.preview.setPreviewRotation(angle);
      this.baseRotation = base;
      this.rotation = angle;
      this.clearCorners();
      this.onView(cameraViewSize(this.profile?.size.width || 1280, this.profile?.size.height || 720, angle));
    } catch { /* Some external cameras keep their native orientation. */ }
  }

  setView(turns: number, mirror: boolean): void {
    if (turns !== this.turns) {
      this.turns = turns;
      this.updateOrientation();
    }
    if (mirror !== this.mirrored) {
      this.mirrored = mirror;
      this.clearCorners();
    }
  }

  private clearCorners(): void {
    this.corners = [];
    this.onPaper(this.corners);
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
      if (!received || !this.running || this.stopped) return;
      if (this.measurementOnly) {
        if (this.onLabFrame !== null) await this.onLabFrame(received);
        return;
      }
      if (Date.now() - this.lastRead < 120) return;
      this.lastRead = Date.now();
      try {
        const data = received.getBufferData();
        const luma = data === null ? await received.getComponent(image.ComponentType.YUV_Y) : null;
        if (this.stopped) return;
        const bytes = data?.byteBuffer ?? luma?.byteBuffer;
        if (bytes !== undefined && bytes.byteLength > 0) this.onPreviewImage();
        const points = bytes === undefined ? [] : trackPaper(new Uint8Array(bytes),
          received.size.width, received.size.height, data?.rowStride[0] ?? luma?.rowStride ?? 0,
          data?.pixelStride[0] || luma?.pixelStride || 1);
        this.corners = previewCorners(points, this.corners, this.rotation, this.mirrored);
        this.onPaper(this.corners);
      } catch { /* A luma plane is optional for the local preview. */ }
      if (this.snapshotReady !== null && !this.stopped) {
        try {
          this.completeSnapshot(new Uint8Array(await inkCastCameraJpeg(received, this.baseRotation, false, 960, 91)));
        } catch { this.completeSnapshot(null); }
        return;
      }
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
      if (!this.stopped) this.onPhotoError();
    } finally {
      if (photo) {
        try { await photo.release(); } catch {}
      }
    }
  }

  async capture(forSharing: boolean = false): Promise<void> {
    if (this.stopped || !this.running || this.photo === null) throw new Error(t('modules.other.visualizer.camera.noFrame'));
    let rotation = camera.ImageRotation.ROTATION_0;
    try { rotation = this.photo.getPhotoRotation() ?? camera.ImageRotation.ROTATION_0; } catch {}
    await this.photo.capture({ quality: forSharing ? camera.QualityLevel.QUALITY_LEVEL_LOW :
      camera.QualityLevel.QUALITY_LEVEL_HIGH, rotation });
  }

  snapshot(): Promise<Uint8Array | null> {
    if (!this.running || this.stopped || this.analysis === null || this.snapshotReady !== null) {
      return Promise.resolve(null);
    }
    return new Promise<Uint8Array | null>((resolve) => {
      this.snapshotReady = resolve;
      this.snapshotTimeout = setTimeout(() => this.completeSnapshot(null), 800);
    });
  }

  private completeSnapshot(bytes: Uint8Array | null): void {
    clearTimeout(this.snapshotTimeout);
    const resolve = this.snapshotReady;
    this.snapshotReady = null;
    if (resolve !== null) resolve(bytes);
  }

  private supportsFocus(session: camera.PhotoSession): boolean {
    try { return session.isFocusModeSupported(camera.FocusMode.FOCUS_MODE_AUTO); } catch { return false; }
  }

  private supportsTorch(session: camera.PhotoSession): boolean {
    try { return session.isFlashModeSupported(camera.FlashMode.FLASH_MODE_ALWAYS_OPEN); } catch { return false; }
  }

  focus(x: number, y: number): boolean {
    const session = this.session;
    if (session === null || this.stopped || !this.running || !this.supportsFocus(session)) return false;
    try {
      session.setFocusMode(camera.FocusMode.FOCUS_MODE_AUTO);
      session.setFocusPoint(cameraSourcePoint(x, y, this.rotation, this.mirrored));
      return true;
    } catch { return false; }
  }

  torch(enabled: boolean): boolean {
    const session = this.session;
    if (session === null || this.stopped || !this.running || !this.supportsTorch(session)) return false;
    try {
      session.setFlashMode(enabled ? camera.FlashMode.FLASH_MODE_ALWAYS_OPEN : camera.FlashMode.FLASH_MODE_CLOSE);
      return true;
    } catch { return false; }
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
    this.completeSnapshot(null);
    if (this.closing === null) this.closing = this.close();
    return this.closing;
  }

  private async close(): Promise<void> {
    try {
      try { await this.opening; } catch {}
      await this.release();
    } finally {
      this.manager = null;
      this.onLabFrame = null;
      if (LivePaperCamera.owner === this) LivePaperCamera.owner = null;
    }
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
    try { this.preview?.off('frameStart'); } catch {}
    if (this.measurementOnly) {
      try { this.session?.offIsoInfoChange(this.isoChanged); } catch {}
      try { this.session?.offExposureInfoChange(this.exposureChanged); } catch {}
      this.measuredExposure = {};
    }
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
    this.inputOpened = false;
    this.preview = null;
    this.photo = null;
    this.session = null;
    this.profile = null;
    this.shot = null;
  }
}
