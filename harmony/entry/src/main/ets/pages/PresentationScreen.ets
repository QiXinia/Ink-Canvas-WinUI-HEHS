import { display } from '@kit.ArkUI';
import { image } from '@kit.ImageKit';
import { compressTargetSize } from '@inkcanvas/core';
import screenCapture from 'libinkcanvas_presentation.so';
import { validPresentationJpeg } from './InkCastPresentationWire';

export class PresentationScreen {
  private timer: number = -1;
  private generation: number = 0;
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
    let result = -1;
    try { result = screenCapture.start(this.width, this.height); } catch {}
    this.ownsCapture = result === 0;
    this.startedAt = Date.now();
    this.waitingFrame = this.ownsCapture;
    return result;
  }

  private stopNative(): void {
    if (!this.ownsCapture) return;
    this.ownsCapture = false;
    try { screenCapture.stop(); } catch {}
  }

  private async tick(generation: number, show: (frame: ArrayBuffer) => void, stopped: (code: number) => void): Promise<void> {
    if (this.generation !== generation) return;
    const code = this.error || (this.ownsCapture ? screenCapture.status() : 0);
    const now = Date.now();
    if (code !== 0 || (!this.paused && this.waitingFrame && now - this.startedAt > 45000)) {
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
    if (this.encoding) return;
    const sample = screenCapture.poll();
    if (sample === null || sample.rgba.byteLength !== sample.width * sample.height * 4) return;
    this.encoding = true;
    const packer = image.createImagePacker();
    let pixels: image.PixelMap | null = null;
    try {
      pixels = await image.createPixelMap(sample.rgba, { size: { width: sample.width, height: sample.height },
        srcPixelFormat: image.PixelMapFormat.RGBA_8888, pixelFormat: image.PixelMapFormat.RGBA_8888 });
      const frame = await packer.packToData(pixels, { format: 'image/jpeg', quality: 65 });
      if (this.generation === generation && !this.paused && screenCapture.status() === 0 &&
        validPresentationJpeg(new Uint8Array(frame))) {
        this.latest = frame;
        this.waitingFrame = false;
        this.lastFrameAt = now;
        show(frame);
      }
    } catch { /* Some devices rotate the source mid-frame. Wait for the next surface buffer. */ }
    finally {
      this.encoding = false;
      try { await pixels?.release(); } catch {}
      try { await packer.release(); } catch {}
    }
  }
}
