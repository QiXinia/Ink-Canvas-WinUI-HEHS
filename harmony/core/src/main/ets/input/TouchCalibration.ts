// @parity src/InkCanvas.App/Views/SettingsWindow.cs（触摸大小倍数校准垫数学）
// 校准：采集若干手指接触宽度样本，乘数 = 目标参考宽度 / 平均测量宽度，钳制 [0.1, 5]。
// 空样本或零均值回退 1（不改变现状）。乘数 applied 到 advanced.touchMultiplier。
import { measureContactWidth } from './TouchContactClassifier';

export function calibrationMultiplier(samples: number[], targetWidth: number): number {
  if (samples.length === 0 || !Number.isFinite(targetWidth) || targetWidth <= 0) {
    return 1;
  }
  let sum = 0;
  for (let i = 0; i < samples.length; i++) {
    sum += samples[i];
  }
  const avg = sum / samples.length;
  if (!Number.isFinite(avg) || avg <= 0) {
    return 1;
  }
  const multiplier = targetWidth / avg;
  return Math.min(5, Math.max(0.1, multiplier));
}

export const PEN_OFFSET_LIMIT: number = 50;

export function normalizePenOffset(value: number): number {
  return Number.isFinite(value) ? Math.max(-PEN_OFFSET_LIMIT, Math.min(PEN_OFFSET_LIMIT, value)) : 0;
}

export const PALM_CALIBRATION_SAMPLES: number = 3;

export const MAX_MOBILE_PALM_THRESHOLD: number = 200;

export function matchingPalmThreshold(savedScreen: string, screen: string, threshold: number): number {
  return screen.length > 0 && screen === savedScreen && Number.isFinite(threshold) && threshold > 0 &&
    threshold <= MAX_MOBILE_PALM_THRESHOLD ? threshold : 0;
}

export function measurePalmContact(width: number, height: number, quad: boolean): number {
  const shorter = Math.min(width, height), longer = Math.max(width, height);
  if (!Number.isFinite(longer) || shorter <= 0 || longer > shorter * 3.5) return 0;
  const measured = measureContactWidth(width, height, quad);
  return Number.isFinite(measured) && measured > 0 ? measured : 0;
}

export function findPalmThreshold(fingers: number[], palms: number[]): number {
  if (fingers.length < PALM_CALIBRATION_SAMPLES || palms.length < PALM_CALIBRATION_SAMPLES) return 0;
  let largestFinger = 0, smallestPalm = Infinity;
  for (const point of fingers) {
    if (!Number.isFinite(point) || point <= 0) return 0;
    largestFinger = Math.max(largestFinger, point);
  }
  for (const point of palms) {
    if (!Number.isFinite(point) || point <= 0) return 0;
    smallestPalm = Math.min(smallestPalm, point);
  }
  const gap = smallestPalm - largestFinger;
  return gap >= Math.max(1, largestFinger * 0.15) ? largestFinger + gap * 0.5 : 0;
}

export enum PalmCalibrationSample {
  Waiting,
  Accepted,
  MissingAxes,
  Invalid
}

/** One peak per complete, isolated finger or palm contact. Samples never leave memory. */
export class PalmCalibrationSession {
  private fingers: number[] = [];
  private palms: number[] = [];
  private contact: number | null = null;
  private peak: number = 0;
  private haveAxes: boolean = false;
  private mixed: boolean = false;

  get fingerCount(): number { return this.fingers.length; }
  get palmCount(): number { return this.palms.length; }
  get threshold(): number { return findPalmThreshold(this.fingers, this.palms); }

  begin(id: number, isolated: boolean): void {
    if (this.contact !== null) {
      this.mixed = true;
      return;
    }
    if (this.palmCount >= PALM_CALIBRATION_SAMPLES) return;
    this.contact = id;
    this.peak = 0;
    this.haveAxes = false;
    this.mixed = !isolated;
  }

  sample(id: number, width: number, height: number, isolated: boolean): void {
    if (this.contact === null) return;
    if (!isolated) this.mixed = true;
    if (id !== this.contact || this.mixed) return;
    if (Number.isFinite(width) && Number.isFinite(height) && width > 0 && height > 0) this.haveAxes = true;
    this.peak = Math.max(this.peak, measurePalmContact(width, height, false));
  }

  finish(id: number, isolated: boolean): PalmCalibrationSample {
    if (id !== this.contact) return PalmCalibrationSample.Waiting;
    this.contact = null;
    if (this.mixed || !isolated) return PalmCalibrationSample.Invalid;
    if (!this.haveAxes) return PalmCalibrationSample.MissingAxes;
    if (this.peak <= 0) return PalmCalibrationSample.Invalid;
    if (this.fingerCount < PALM_CALIBRATION_SAMPLES) this.fingers.push(this.peak);
    else if (this.palmCount < PALM_CALIBRATION_SAMPLES) this.palms.push(this.peak);
    return PalmCalibrationSample.Accepted;
  }

  cancel(): void { this.contact = null; }

  reset(): void {
    this.cancel();
    this.fingers = [];
    this.palms = [];
  }
}
