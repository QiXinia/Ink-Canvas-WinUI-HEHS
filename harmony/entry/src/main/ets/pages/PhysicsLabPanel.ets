import { abilityAccessCtrl, common, Permissions } from '@kit.AbilityKit';
import { util } from '@kit.ArkTS';
import { webview } from '@kit.ArkWeb';
import { systemDateTime } from '@kit.BasicServicesKit';
import { hilog } from '@kit.PerformanceAnalysisKit';
import { DEBUG } from 'BuildProfile';
import { fileIo, picker } from '@kit.CoreFileKit';
import { currentLanguage, t } from '@inkcanvas/core';
import { LabAudio, LabLocation, LabMotion, coursewareFileName, readDocumentBuffer, writeDocumentBytes } from '@inkcanvas/platform';
import type { LabAudioSamples, LabSampleDetails, LabSamples } from '@inkcanvas/platform';
import { IconGlyph, WindowsGlyph, panelBackground } from '@inkcanvas/controls';
import { MAX_LAB_EXPORT, MAX_LAB_TEXT, labBase64Size, labExportName, labImportName,
  labJavaScriptValue, readLabRequest, validLabFrame } from './LabBridgeProtocol';
import type { LabFrame, LabRequest } from './LabBridgeProtocol';
import { LabCameraPreview } from './LabCameraPreview';
import { labCameraAvailable } from './LivePaperCamera';
import { LAB_CAMERA_RATE_LIMIT } from './LabCameraSample';
import type { LabCameraExposure, LabCameraStats } from './LabCameraSample';
import { LAB_SPECTRUM_RATE_LIMIT, labSpectrumEvent } from './LabSpectrumSample';
import type { LabSpectrumSample } from './LabSpectrumSample';
import { LAB_PRESENTATION_APPROVAL_MS, LAB_PRESENTATION_IDLE_MS, LabPresentationGrant } from './LabPresentationGrant';
import { labBluetoothAvailable } from './LabBluetoothNative';
import { LabBluetoothPreview } from './LabBluetoothPreview';
import { LabBluetoothMetric, labBluetoothMetric, labBluetoothSamples } from './LabBluetoothSample';
import { LabBluetoothSession } from './LabBluetoothSession';

const LAB_HOST = 'inkcanvas-lab.invalid';
const LAB_ORIGIN = 'https://' + LAB_HOST + '/';
const LAB_INDEX = LAB_ORIGIN + 'index.html';
const LAB_PROXY = 'InkLabHost';
const LAB_PROXY_PERMISSION = '{"javascriptProxyPermission":{"urlPermissionList":[{"scheme":"https","host":"' +
  LAB_HOST + '","port":"","path":""}]}}';
const LAB_ASSETS: Map<string, string> = new Map<string, string>([
  ['index.html', 'text/html'], ['lab.css', 'text/css'], ['lab.js', 'application/javascript'],
  ['signals.js', 'application/javascript'], ['experiment.js', 'application/javascript'],
  ['format.js', 'application/javascript'], ['analysis.js', 'application/javascript'],
  ['plots.js', 'application/javascript']
]);

function labResource(url: string, method: string): WebResourceResponse {
  const response = new WebResourceResponse();
  const name = method === 'GET' && url.startsWith(LAB_ORIGIN) ? url.slice(LAB_ORIGIN.length) : '';
  const mime = LAB_ASSETS.get(name);
  if (mime === undefined) {
    response.setResponseData('');
    response.setResponseMimeType('text/plain');
    response.setResponseCode(404);
    response.setReasonMessage('Not Found');
  } else {
    response.setResponseData($rawfile('physics/' + name));
    response.setResponseMimeType(mime);
    response.setResponseEncoding('utf-8');
    response.setResponseHeader([
      { headerKey: 'Content-Security-Policy', headerValue: "default-src 'none'; script-src 'self'; " +
        "style-src 'self' 'unsafe-inline'; img-src data: blob: 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'" },
      { headerKey: 'X-Content-Type-Options', headerValue: 'nosniff' }
    ]);
    response.setResponseCode(200);
    response.setReasonMessage('OK');
  }
  response.setResponseIsReady(true);
  return response;
}

export class PhysicsLabNavigation {
  private handler: (() => void) | null = null;
  private stopShareHandler: ((grant: LabPresentationGrant) => void) | null = null;
  bind(handler: (() => void) | null, stopShare: ((grant: LabPresentationGrant) => void) | null = null): void {
    this.handler = handler;
    this.stopShareHandler = stopShare;
  }
  back(): void { this.handler?.(); }
  sharingEnded(grant: LabPresentationGrant): void { this.stopShareHandler?.(grant); }
}

class LabScriptProxy {
  receive: ((text: string) => void) | null = null;
  postMessage(text: string): void { this.receive?.(text); }
}

interface LabConfiguration {
  type: string;
  locale: string;
  dark: boolean;
  sources: string[];
  features: string[];
  frame: LabFrame | null;
  dataset?: LabFrame;
}

@Component
export struct PhysicsLabPanel {
  @Prop dark: boolean = false;
  @Prop @Watch('visibilityChanged') inBackground: boolean = false;
  @Prop @Watch('cameraAvailabilityChanged') cameraAllowed: boolean = true;
  @Prop viewWidth: number = 360;
  @Prop viewHeight: number = 640;
  initialFrame: LabFrame | null = null;
  initialDataset: LabFrame | null = null;
  navigation: PhysicsLabNavigation = new PhysicsLabNavigation();
  @Prop @Watch('sharingAvailabilityChanged') cloudShare: boolean = false;
  @Prop @Watch('sharingAvailabilityChanged') lanShare: boolean = false;
  onClose: () => void = () => {};
  onInsert: (png: string, frame: LabFrame, dataset?: LabFrame) => Promise<boolean> = async () => false;
  onShare: (grant: LabPresentationGrant, frame: LabFrame) => Promise<boolean> = async () => false;
  onShareFrame: (grant: LabPresentationGrant, frame: LabFrame) => void = () => {};
  onStopShare: (grant: LabPresentationGrant) => void = () => {};

  @State private ready: boolean = false;
  @State private failed: boolean = false;
  @State private cameraOpen: boolean = false;
  @State private cameraViewGeneration: number = 0;
  @State private bluetoothOpen: boolean = false;
  @State private bluetoothViewGeneration: number = 0;
  private bluetoothMetric: LabBluetoothMetric = LabBluetoothMetric.Temperature;
  private bluetoothSession: LabBluetoothSession = new LabBluetoothSession({
    now: (): number => systemDateTime.getUptime(systemDateTime.TimeType.STARTUP, true) / 1e6,
    after: (callback: () => void, milliseconds: number): number => setTimeout(callback, milliseconds),
    cancel: (timer: number): void => clearTimeout(timer)
  });
  private cameraSource: string = 'camera';
  private cameraRate: number = LAB_CAMERA_RATE_LIMIT;
  private cameraStarted: number = -1;
  private cameraLast: number = -1;
  private controller: webview.WebviewController = new webview.WebviewController();
  private bridge: LabScriptProxy = new LabScriptProxy();
  private motion: LabMotion = new LabMotion();
  private audio: LabAudio = new LabAudio();
  private location: LabLocation = new LabLocation();
  private sources: string[] = [];
  private captureSources: string[] = [];
  private visible: boolean = true;
  private run: number = 0;
  private generation: number = 0;
  private toneVersion: number = 0;
  private toneOnly: boolean = false;
  private loadingTimeout: number = -1;
  private transferring: boolean = false;
  private sharing: boolean = false;
  private shareGrant: LabPresentationGrant | null = null;
  private shareTimer: number = -1;
  private lastSharedAt: number = 0;
  private lastSharedSeq: number = 0;

  aboutToAppear(): void {
    if (DEBUG) this.motion.onDiagnostic = (source: string, delay: number, count: number) => {
      hilog.info(0, 'InkPhysics', '%{public}s firstArrivalMs=%{public}d count=%{public}d', source, delay, count);
    };
    this.bridge.receive = (text: string): void => {
      setTimeout(() => { if (this.visible) void this.handle(text); }, 0);
    };
    this.navigation.bind(() => this.back(), (grant: LabPresentationGrant) => {
      if (this.shareGrant === grant) this.stopSharing(true);
    });
    this.waitForPage();
  }

  aboutToDisappear(): void {
    this.stopRun();
    this.visible = false;
    this.navigation.bind(null);
    clearTimeout(this.loadingTimeout);
    this.bridge.receive = null;
    this.stopSharing(false);
    try { this.controller.deleteJavaScriptRegister(LAB_PROXY); } catch {}
  }

  private visibilityChanged(): void {
    if (!this.inBackground) {
      if (this.ready) this.configure(false);
      return;
    }
    this.stopSharing(true);
    this.stopRun();
    this.send(JSON.stringify({ type: 'pause' }));
  }

  private cameraAvailabilityChanged(): void {
    if (!this.ready) return;
    if (!this.cameraAllowed && this.cameraOpen) this.endCamera(t('app.presentation.labSourceUnavailable'));
    this.configure(false);
  }

  private sharingAvailabilityChanged(): void {
    if (!this.ready) return;
    const grant = this.shareGrant;
    if (grant !== null && !(grant.target === 'cloud' ? this.cloudShare : this.lanShare)) {
      this.stopSharing(true);
    }
    this.configure(false);
  }

  private waitForPage(): void {
    clearTimeout(this.loadingTimeout);
    this.loadingTimeout = setTimeout(() => {
      if (!this.ready) this.failed = true;
    }, 6000);
  }

  private back(): void {
    if (this.bluetoothOpen) {
      this.endBluetooth('');
      return;
    }
    if (this.cameraOpen) {
      this.endCamera('');
      return;
    }
    if (!this.ready || this.failed) {
      this.onClose();
      return;
    }
    void this.controller.runJavaScript('window.InkLab ? (window.InkLab.back(), true) : false')
      .then((result: string) => { if (result !== 'true' && this.visible) this.onClose(); })
      .catch(() => { if (this.visible) this.onClose(); });
  }

  private send(json: string): void {
    if (!this.visible || !this.ready) return;
    const safe = json.replace(/</g, '\\u003c').replace(/\u2028/g, '\\u2028').replace(/\u2029/g, '\\u2029');
    void this.controller.runJavaScript('window.InkLab && window.InkLab.receive(' + safe + ')').catch(() => {});
  }

  private error(message: string, run?: number): void { this.send(JSON.stringify({ type: 'error', message, run })); }

  private async sendConfiguration(payload: string): Promise<void> {
    const chunkSize = 32768;
    if (payload.length <= chunkSize) {
      this.send(payload);
      return;
    }
    try {
      await this.controller.runJavaScript('window.InkLabNativeConfig = [];');
      for (let start = 0; start < payload.length && this.visible; start += chunkSize) {
        const chunk = labJavaScriptValue(payload.slice(start, start + chunkSize));
        await this.controller.runJavaScript('window.InkLabNativeConfig.push(' + chunk + ');');
      }
      if (!this.visible) return;
      await this.controller.runJavaScript('if (window.InkLab) { const config = window.InkLabNativeConfig.join(\'\');' +
        'delete window.InkLabNativeConfig; window.InkLab.receive(config); }');
    } catch {
      if (this.visible) this.failed = true;
    }
  }

  private configure(restore: boolean = true): void {
    this.sources = this.motion.available();
    if (this.audio.microphoneAvailable()) this.sources.push('audio');
    if (this.location.available()) this.sources.push('location');
    if (labBluetoothAvailable()) this.sources.push('bluetooth');
    if (this.cameraAllowed) {
      const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
      if (labCameraAvailable(context)) this.sources.push('camera');
      if (labCameraAvailable(context, true)) this.sources.push('spectroscopy');
    }
    if (this.shareGrant !== null && !this.shareGrant.availableFrom(this.sources)) this.stopSharing(true);
    const features = ['insert', 'export', 'import'];
    if (this.audio.toneAvailable()) features.push('tone');
    if (this.cloudShare) features.push('cloud');
    if (this.lanShare) features.push('lab');
    const configuration: LabConfiguration = { type: 'configure', locale: currentLanguage(), dark: this.dark,
      sources: this.sources, features, frame: restore ? this.initialFrame : null };
    if (restore && this.initialDataset !== null) configuration.dataset = this.initialDataset;
    void this.sendConfiguration(labJavaScriptValue(configuration));
  }

  private async handle(raw: string): Promise<void> {
    const event = readLabRequest(raw);
    if (event === null) {
      this.error(t('app.presentation.invalid'));
      return;
    }
    if (event.type === 'ready') {
      if (this.ready) {
        this.stopSharing(false);
        this.stopRun();
      }
      clearTimeout(this.loadingTimeout);
      this.ready = true;
      this.failed = false;
      this.configure();
      return;
    }
    if (!this.ready || this.inBackground) return;
    try {
      switch (event.type) {
        case 'start':
          await this.startRun(event.run ?? 0, event.sources ?? [], event.rate ?? 0, labBluetoothMetric(event.bleMetric),
            event.sourceRates);
          break;
        case 'stop': if (event.run === this.run) this.stopRun(); break;
        case 'tone': await this.playTone(event); break;
        case 'insert': await this.insert(event); break;
        case 'import': await this.importFile(); break;
        case 'export': await this.exportFile(event); break;
        case 'share': await this.sharingChanged(event); break;
        case 'frame': if (event.frame !== undefined) this.shareWindow(event.frame); break;
        case 'close': this.stopRun(); this.stopSharing(false); this.onClose(); break;
        default: this.error(t('app.presentation.labSourceUnavailable'), event.run); break;
      }
    } catch {
      if (event.type === 'start' && event.run === this.run) this.stopRun();
      this.error(t('app.presentation.invalid'), event.run);
    }
  }

  private async startRun(run: number, sources: string[], rate: number, metric: LabBluetoothMetric | null,
    sourceRates?: number[]): Promise<void> {
    this.stopRun();
    const mic = sources.includes('audio');
    const gps = sources.includes('location');
    const spectroscopy = sources.includes('spectroscopy');
    const optical = spectroscopy || sources.includes('camera');
    const bluetooth = sources.includes('bluetooth');
    if (!run || rate < (mic ? 8000 : 1) || rate > (mic ? 48000 : 200) ||
      (spectroscopy && rate > LAB_SPECTRUM_RATE_LIMIT) ||
      (optical && (!this.cameraAllowed || sources.length !== 1)) ||
      (bluetooth && (sources.length !== 1 || rate !== 1 || metric === null || !labBluetoothAvailable())) ||
      sources.some((source: string) => !this.sources.includes(source))) {
      this.error(t('app.presentation.labSourceUnavailable'), run);
      if (bluetooth) this.send(JSON.stringify({ type: 'stopped', source: 'bluetooth', run }));
      return;
    }
    if (this.shareGrant !== null) this.stopSharing(true);
    this.run = run;
    this.captureSources = sources.slice();
    if (bluetooth && metric !== null) {
      this.bluetoothMetric = metric;
      this.bluetoothViewGeneration = this.generation;
      this.bluetoothOpen = true;
      return;
    }
    if (optical) {
      this.cameraSource = spectroscopy ? 'spectroscopy' : 'camera';
      this.cameraRate = Math.min(rate, spectroscopy ? LAB_SPECTRUM_RATE_LIMIT : LAB_CAMERA_RATE_LIMIT);
      this.cameraViewGeneration = this.generation;
      this.cameraOpen = true;
      return;
    }
    const generation = this.generation;
    const permissions: Permissions[] = [];
    let precise = false;
    if (sources.includes('steps')) permissions.push('ohos.permission.ACTIVITY_MOTION');
    if (mic) permissions.push('ohos.permission.MICROPHONE');
    if (gps) permissions.push('ohos.permission.APPROXIMATELY_LOCATION', 'ohos.permission.LOCATION');
    if (permissions.length) {
      const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
      const request = await abilityAccessCtrl.createAtManager().requestPermissionsFromUser(context, permissions);
      if (!this.visible || this.generation !== generation || this.inBackground) return;
      if (permissions.some((name: Permissions, index: number) => name !== 'ohos.permission.LOCATION' &&
        request.authResults[index] !== 0)) {
        this.stopRun();
        this.error(t('app.presentation.labPermissionDenied'), run);
        return;
      }
      if (gps) precise = request.authResults[permissions.indexOf('ohos.permission.LOCATION')] === 0;
    }
    if (this.visible && !this.inBackground && this.generation === generation) {
      const started = systemDateTime.getUptime(systemDateTime.TimeType.STARTUP, true);
      const publishSamples = (batch: LabSamples): void => {
        if (this.run === batch.run && !this.inBackground) this.send(JSON.stringify(batch));
      };
      const interrupted = (): void => {
        if (this.generation !== generation) return;
        if (this.shareGrant !== null) this.stopSharing(true);
        this.stopRun();
        this.error(t('app.presentation.labSourceUnavailable'), run);
      };
      this.motion.onNoSamples = interrupted;
      this.motion.start(run, sources, rate, publishSamples, started, sourceRates);
      if (gps) this.location.start(run, started, publishSamples, interrupted, precise);
      if (mic) await this.audio.startCapture(run, started, rate, (batch: LabAudioSamples) => {
        if (this.run === batch.run && !this.inBackground) this.send(JSON.stringify(batch));
      }, interrupted);
    }
  }

  private stopRun(): void {
    const cameraRun = this.cameraOpen ? this.run : 0;
    const cameraSource = this.cameraSource;
    const bluetoothRun = this.bluetoothOpen ? this.run : 0;
    this.generation++;
    this.toneVersion++;
    this.toneOnly = false;
    this.run = 0;
    this.captureSources = [];
    this.cameraOpen = false;
    this.cameraSource = 'camera';
    this.cameraStarted = -1;
    this.cameraLast = -1;
    if (bluetoothRun !== 0) this.bluetoothSession.stop();
    this.bluetoothOpen = false;
    this.motion.stop();
    this.location.stop();
    void this.audio.stopCapture();
    void this.audio.stopTone();
    if (cameraRun !== 0) this.send(JSON.stringify({ type: 'stopped', source: cameraSource, run: cameraRun }));
    if (bluetoothRun !== 0) {
      if (this.shareGrant?.sources.includes('bluetooth')) this.stopSharing(true);
      this.send(JSON.stringify({ type: 'stopped', source: 'bluetooth', run: bluetoothRun }));
    }
  }

  private endBluetooth(message: string): void {
    if (!this.bluetoothOpen) return;
    if (message) this.error(message, this.run);
    this.stopRun();
    if (message && this.ready && !this.inBackground && !labBluetoothAvailable()) this.configure(false);
  }

  private sendBluetoothSample(generation: number, seconds: number, value: number): void {
    if (this.generation !== generation || !this.visible || this.inBackground || !this.bluetoothOpen || !this.run) return;
    this.send(JSON.stringify(labBluetoothSamples(this.run, this.bluetoothMetric, seconds, value)));
  }

  private endCamera(message: string): void {
    if (!this.cameraOpen) return;
    if (message && this.shareGrant !== null) this.stopSharing(true);
    if (message) this.error(message, this.run);
    this.stopRun();
  }

  private opticalTime(source: string, time: number): number {
    if (this.cameraSource !== source || !this.cameraOpen || this.inBackground || !this.visible || this.cameraStarted < 0 || !this.run) return -1;
    const seconds = (time - this.cameraStarted) / 1000;
    if (!Number.isFinite(seconds) || seconds < 0 || seconds <= this.cameraLast) return -1;
    this.cameraLast = seconds;
    return seconds;
  }

  private sendCameraSample(stats: LabCameraStats, exposure: LabCameraExposure, time: number): void {
    const seconds = this.opticalTime('camera', time);
    if (seconds < 0) return;
    const details: LabSampleDetails = {
      iso: exposure.iso, shutterSpeed: exposure.shutterSpeed, aperture: exposure.aperture,
      redLinearMean: stats.redLinearMean, greenLinearMean: stats.greenLinearMean, blueLinearMean: stats.blueLinearMean
    };
    const batch: LabSamples = { type: 'samples', run: this.run, source: 'camera', rows: [[seconds].concat(stats.values)],
      details: [details] };
    this.send(JSON.stringify(batch));
  }

  private sendSpectrum(sample: LabSpectrumSample, exposure: LabCameraExposure, time: number): void {
    const seconds = this.opticalTime('spectroscopy', time);
    if (seconds >= 0) this.send(JSON.stringify(labSpectrumEvent(this.run, seconds, sample, exposure)));
  }

  private async playTone(event: LabRequest): Promise<void> {
    const run = event.run ?? 0;
    if (!this.audio.toneAvailable()) return;
    if (this.bluetoothOpen || this.cameraOpen || (this.run !== 0 && run !== this.run && !this.toneOnly)) {
      this.error(t('app.presentation.labSourceUnavailable'), run);
      return;
    }
    const standalone = this.run === 0 || this.toneOnly;
    if (standalone) {
      if (this.run !== run && this.shareGrant !== null) this.stopSharing(true);
      this.run = run;
      this.toneOnly = true;
    }
    const version = ++this.toneVersion;
    const frequency = event.frequency ?? 0;
    try { await this.audio.playTone(frequency, event.endFrequency ?? frequency, event.duration ?? 0, event.amplitude ?? 0.1); }
    finally {
      if (standalone && version === this.toneVersion && this.run === run) {
        this.run = 0;
        this.toneOnly = false;
      }
    }
  }

  private async insert(event: LabRequest): Promise<void> {
    if (this.transferring || event.png === undefined || event.frame === undefined || !this.frameFits(event.frame)) return;
    this.transferring = true;
    try {
      if (await this.onInsert(event.png, event.frame, event.dataset) && this.visible) {
        this.stopRun();
        this.stopSharing(false);
        this.onClose();
      }
    } finally { this.transferring = false; }
  }

  private async importFile(): Promise<void> {
    if (this.transferring) return;
    this.transferring = true;
    let file: fileIo.File | null = null;
    const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
    try {
      const target = await new picker.DocumentViewPicker(context).select({ maxSelectNumber: 1,
        fileSuffixFilters: [t('app.presentation.labTitle').replace(/\|/g, ' ') + '|.phyphox,.json,.csv,.xml', '*.*|.*'] });
      if (!this.visible || !target.length) return;
      const name = labImportName(coursewareFileName(target[0]));
      if (!name) throw new Error(t('app.presentation.invalid'));
      file = await fileIo.open(target[0], fileIo.OpenMode.READ_ONLY);
      const size = (await fileIo.stat(file.fd)).size;
      if (size < 1 || size > MAX_LAB_TEXT) throw new Error(t('app.presentation.invalid'));
      const bytes = await readDocumentBuffer(file.fd, size, t('app.presentation.invalid'));
      const content = util.TextDecoder.create('utf-8', { fatal: true }).decodeToString(new Uint8Array(bytes));
      this.send(JSON.stringify({ type: 'file', name, content }));
    } finally {
      this.transferring = false;
      if (file !== null) await fileIo.close(file);
    }
  }

  private async exportFile(event: LabRequest): Promise<void> {
    if (this.transferring || typeof event.name !== 'string') return;
    const name = labExportName(event.name);
    if (!name) throw new Error(t('app.presentation.invalid'));
    let data: Uint8Array;
    if (/\.(xlsx|zip)$/i.test(name)) {
      const base64 = event.base64 ?? '';
      const size = labBase64Size(base64);
      if (size < 1 || size > MAX_LAB_EXPORT || !base64.startsWith('UEs')) throw new Error(t('app.presentation.invalid'));
      data = new util.Base64Helper().decodeSync(base64);
    } else {
      if (typeof event.content !== 'string' || event.content.length > MAX_LAB_EXPORT) throw new Error(t('app.presentation.invalid'));
      data = util.TextEncoder.create('utf-8').encodeInto(event.content);
    }
    if (data.length < 1 || data.length > MAX_LAB_EXPORT) throw new Error(t('app.presentation.invalid'));
    this.transferring = true;
    try {
      const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
      const suffix = name.slice(name.lastIndexOf('.'));
      const paths = await new picker.DocumentViewPicker(context).save({ newFileNames: [name], fileSuffixChoices: [suffix] });
      if (this.visible && paths.length) await writeDocumentBytes(paths[0], data);
    } finally { this.transferring = false; }
  }

  private frameFits(frame: LabFrame): boolean {
    return validLabFrame(frame);
  }

  private async sharingChanged(event: LabRequest): Promise<void> {
    this.stopSharing(false);
    const target = event.target ?? '';
    const first = event.frame;
    if (!event.enabled || first === undefined || !this.frameFits(first) ||
      (target === 'cloud' ? !this.cloudShare : !this.lanShare)) {
      this.send(JSON.stringify({ type: 'sharing', enabled: false }));
      return;
    }
    const grant = new LabPresentationGrant(target, first, this.captureSources);
    this.shareGrant = grant;
    this.lastSharedSeq = first.seq;
    this.waitForShareFrame(grant, LAB_PRESENTATION_APPROVAL_MS);
    let accepted = false;
    try { accepted = await this.onShare(grant, first); } catch {}
    if (this.shareGrant !== grant) return;
    if (!accepted || !grant.valid || !this.visible || this.inBackground) {
      this.stopSharing(true);
      return;
    }
    this.sharing = true;
    this.lastSharedAt = systemDateTime.getUptime(systemDateTime.TimeType.STARTUP, true) / 1e6;
    this.waitForShareFrame(grant, LAB_PRESENTATION_IDLE_MS);
    this.send(JSON.stringify({ type: 'sharing', enabled: true }));
  }

  private shareWindow(frame: LabFrame): void {
    const grant = this.shareGrant;
    if (grant === null || frame.seq <= this.lastSharedSeq || !this.frameFits(frame)) return;
    if (!grant.permits(frame) || !grant.availableFrom(this.sources)) {
      this.stopSharing(true);
      return;
    }
    this.lastSharedSeq = frame.seq;
    if (!this.sharing) return;
    this.waitForShareFrame(grant, LAB_PRESENTATION_IDLE_MS);
    const now = systemDateTime.getUptime(systemDateTime.TimeType.STARTUP, true) / 1e6;
    if (now - this.lastSharedAt < 300) return;
    this.lastSharedAt = now;
    this.onShareFrame(grant, frame);
  }

  private waitForShareFrame(grant: LabPresentationGrant, timeout: number): void {
    clearTimeout(this.shareTimer);
    this.shareTimer = setTimeout(() => {
      if (this.shareGrant === grant) this.stopSharing(true);
    }, timeout);
  }

  private stopSharing(report: boolean): void {
    const grant = this.shareGrant;
    this.shareGrant = null;
    clearTimeout(this.shareTimer);
    this.sharing = false;
    this.lastSharedSeq = 0;
    this.lastSharedAt = 0;
    if (grant !== null) {
      grant.revoke();
      this.onStopShare(grant);
    }
    if (report) this.send(JSON.stringify({ type: 'sharing', enabled: false }));
  }

  build() {
    Stack({ alignContent: Alignment.Center }) {
      Web({ src: LAB_INDEX, controller: this.controller })
        .width('100%').height('100%').javaScriptAccess(true).domStorageAccess(false)
        .fileAccess(false).mixedMode(MixedMode.None)
        .javaScriptProxy({ object: this.bridge, name: LAB_PROXY, methodList: ['postMessage'],
          controller: this.controller, permission: LAB_PROXY_PERMISSION })
        .onLoadIntercept((event: OnLoadInterceptEvent) => event.data.getRequestUrl() !== LAB_INDEX)
        .onInterceptRequest((event: OnInterceptRequestEvent) =>
          labResource(event.request.getRequestUrl(), event.request.getRequestMethod()))
        .onErrorReceive((event: OnErrorReceiveEvent) => {
          if (event.request.isMainFrame() && !this.ready) this.failed = true;
        })
      if (!this.ready || this.failed) {
        Column({ space: 12 }) {
          Row() {
            IconGlyph({ symbol: 'chevron_left', fallback: '‹', size: 24, color: this.dark ? Color.White : '#172A40',
              enabled: true, fluentCodepoint: WindowsGlyph.Back, useIconFont: true })
          }.width(46).height(44).justifyContent(FlexAlign.Center).alignSelf(ItemAlign.Start)
            .accessibilityRole(AccessibilityRoleType.BUTTON).accessibilityText(t('dialogs.common.back')).onClick(() => this.onClose())
          if (this.failed) {
            Text(t('app.presentation.labOpenFailed')).fontSize(15).fontColor(this.dark ? Color.White : '#172A40')
          } else {
            LoadingProgress().width(30).height(30).color('#0067C0')
          }
        }.width('100%').height('100%').padding(14).backgroundColor(panelBackground(this.dark, false))
      }
      ForEach(this.cameraOpen ? [this.cameraViewGeneration] : [], (generation: number) => {
        LabCameraPreview({ dark: this.dark, viewWidth: this.viewWidth, viewHeight: this.viewHeight,
          inBackground: this.inBackground, rate: this.cameraRate, spectroscopy: this.cameraSource === 'spectroscopy',
          onStarted: (): void => {
            if (this.generation === generation) this.cameraStarted = systemDateTime.getUptime(systemDateTime.TimeType.STARTUP, true) / 1e6;
          },
          onSample: (stats: LabCameraStats, exposure: LabCameraExposure, time: number): void => {
            if (this.generation === generation) this.sendCameraSample(stats, exposure, time);
          },
          onSpectrum: (sample: LabSpectrumSample, exposure: LabCameraExposure, time: number): void => {
            if (this.generation === generation) this.sendSpectrum(sample, exposure, time);
          },
          onStop: (message: string): void => { if (this.generation === generation) this.endCamera(message); } })
      }, (generation: number) => String(generation))
      ForEach(this.bluetoothOpen ? [this.bluetoothViewGeneration] : [], (generation: number) => {
        LabBluetoothPreview({ dark: this.dark, viewHeight: this.viewHeight, metric: this.bluetoothMetric,
          inBackground: this.inBackground, session: this.bluetoothSession,
          onSample: (seconds: number, value: number): void => this.sendBluetoothSample(generation, seconds, value),
          onStop: (message: string): void => { if (this.generation === generation) this.endBluetooth(message); } })
      }, (generation: number) => String(generation))
    }.width('100%').height('100%')
  }
}
