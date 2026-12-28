import { display } from '@kit.ArkUI';
import { image } from '@kit.ImageKit';
import { hilog } from '@kit.PerformanceAnalysisKit';
import { DEBUG } from 'BuildProfile';
import { compressTargetSize } from '@inkcanvas/core';
import screenCapture from 'libinkcanvas_presentation.so';
import type { PresentationScreenFrame } from 'libinkcanvas_presentation.so';
import { INKCAST_SCREEN_BYTES, validPresentationJpeg } from './InkCastPresentationWire';

let activeScreen: PresentationScreen | null = null;

export class PresentationScreen {
  private timer: number = -1;
  private generation: number = 0;
  private captureVersion: number = 0;
  private latest: ArrayBuffer | null = null;
  private paused: boolean = false;
  private encoding: boolean = false;
  private startedAt: number = 0;
  private lastFrameAt: number = 0;
  private width: number = 0;
  private height: number = 0;
  private ownsCapture: boolean = false;
  private waitingFrame: boolean = false;
  private error: number = 0;

  available(): boolean { return canIUse('SystemCapability.Multimedia.Media.AVScreenCapture'); }

  start(show: (frame: ArrayBuffer) => void, stopped: (code: number) => void): boolean {
    this.stop();
    if (!this.available()) return false;
    try {
      const output = display.getDefaultDisplaySync();
      const size = compressTargetSize(output.width, output.height, 960);
      this.width = Math.max(2, Math.floor(size.width / 2) * 2);
      this.height = Math.max(2, Math.floor(size.height / 2) * 2);
      const result = this.startNative();
      if (result !== 0) { stopped(result); return false; }
      const generation = this.generation;
      this.timer = setInterval(() => { void this.tick(generation, show, stopped); }, 265);
      return true;
    } catch {
      this.stop();
      stopped(-1);
      return false;
    }
  }

  setPaused(paused: boolean): void {
    if (this.timer < 0 || this.paused === paused) return;
    this.paused = paused;
    if (paused) this.stopNative();
    else this.error = this.startNative();
  }

  stop(): void {
    this.generation++;
    clearInterval(this.timer);
    this.timer = -1;
    this.paused = false;
    this.latest = null;
    this.lastFrameAt = 0;
    this.error = 0;
    this.waitingFrame = false;
    this.stopNative();
  }

  private startNative(): number {
    if (activeScreen !== null) return -1;
    this.captureVersion++;
    let result = -1;
    try { result = screenCapture.start(this.width, this.height); } catch {}
    if (DEBUG) hilog.info(0, 'InkScreen', 'capture start width=%{public}d height=%{public}d result=%{public}d',
      this.width, this.height, result);
    this.ownsCapture = result === 0;
    if (this.ownsCapture) activeScreen = this;
    this.startedAt = Date.now();
    this.waitingFrame = this.ownsCapture;
    return result;
  }

  private stopNative(): void {
    if (activeScreen !== this) return;
    this.captureVersion++;
    this.ownsCapture = false;
    activeScreen = null;
    try { screenCapture.stop(); } catch {}
  }

  private async tick(generation: number, show: (frame: ArrayBuffer) => void, stopped: (code: number) => void): Promise<void> {
    if (this.generation !== generation) return;
    const code = this.error || this.captureStatus();
    const now = Date.now();
    if (code !== 0 || (!this.paused && this.waitingFrame && now - this.startedAt > 45000)) {
      if (DEBUG) hilog.info(0, 'InkScreen', 'capture end result=%{public}d framed=%{public}d', code || -1,
        this.latest === null ? 0 : 1);
      this.stop();
      stopped(code || -1);
      return;
    }
    if (this.paused) {
      if (this.latest !== null && now - this.lastFrameAt >= 3800) {
        this.lastFrameAt = now;
        show(this.latest);
      }
      return;
    }
    if (this.encoding || !this.ownsCapture) return;
    let sample: PresentationScreenFrame | null = null;
    try { sample = screenCapture.poll(); } catch { this.error = -1; }
    if (sample === null || sample.rgba.byteLength !== sample.width * sample.height * 4) return;
    const captureVersion = this.captureVersion;
    this.encoding = true;
    let packer: image.ImagePacker | null = null;
    let pixels: image.PixelMap | null = null;
    try {
      packer = image.createImagePacker();
      pixels = await image.createPixelMap(sample.rgba, { size: { width: sample.width, height: sample.height },
        srcPixelFormat: image.PixelMapFormat.RGBA_8888, pixelFormat: image.PixelMapFormat.RGBA_8888 });
      let frame = await packer.packToData(pixels, { format: 'image/jpeg', quality: 65 });
      if (this.captureIsCurrent(generation, captureVersion) && frame.byteLength > INKCAST_SCREEN_BYTES) {
        frame = await packer.packToData(pixels, { format: 'image/jpeg', quality: 45 });
      }
      if (this.captureIsCurrent(generation, captureVersion) && validPresentationJpeg(new Uint8Array(frame))) {
        if (DEBUG && this.waitingFrame) hilog.info(0, 'InkScreen', 'first JPEG width=%{public}d height=%{public}d bytes=%{public}d',
          sample.width, sample.height, frame.byteLength);
        this.latest = frame;
        this.waitingFrame = false;
        this.lastFrameAt = now;
        show(frame);
      }
    } catch { /* Some devices rotate the source mid-frame. Wait for the next surface buffer. */ }
    finally {
      this.encoding = false;
      try { await pixels?.release(); } catch {}
      try { await packer?.release(); } catch {}
    }
  }

  private captureStatus(): number {
    if (!this.ownsCapture) return 0;
    try { return screenCapture.status(); } catch { return -1; }
  }

  private captureIsCurrent(generation: number, version: number): boolean {
    return this.generation === generation && this.captureVersion === version && !this.paused && this.captureStatus() === 0;
  }
}
