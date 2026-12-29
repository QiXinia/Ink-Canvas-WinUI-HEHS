import { LAB_CAMERA_PIXEL_LIMIT, labCameraRegion } from './LabCameraSample';
import type { LabCameraExposure, LabCameraPlane, LabCameraRegion } from './LabCameraSample';

export const LAB_SPECTRUM_RATE_LIMIT = 5;
export const LAB_SPECTRUM_BUCKET_LIMIT = 256;
export const LAB_SPECTRUM_PIXEL_LIMIT = 4096;
const MIN_COLUMN_SAMPLES = 4;
const MAX_COLUMN_SAMPLES = 16;

export enum LabSpectrumEncoding {
  SrgbFull, SrgbLimited, Bt601Full, Bt601Limited, Bt709Full, Bt709Limited
}

// Values of OH_NativeBuffer_Format returned by Image.format.
export enum LabSpectrumFormat {
  Rgba8888 = 12, Bgra8888 = 20, Nv12 = 24, Nv21 = 25, Yuv420 = 28, Yvu420 = 29
}

export interface LabSpectrumSample {
  positions: number[];
  redLinear: number[];
  greenLinear: number[];
  blueLinear: number[];
}

export interface LabSpectrumEvent extends LabSpectrumSample, LabCameraExposure {
  type: string;
  run: number;
  t: number;
}

interface SpectrumPixel { red: number; green: number; blue: number; }

export function labSpectrumRegion(width: number, height: number): LabCameraRegion | null {
  if (!Number.isSafeInteger(width) || !Number.isSafeInteger(height) || width < 2 || height < 2 ||
    width * height > LAB_CAMERA_PIXEL_LIMIT) return null;
  const region = labCameraRegion(width, height);
  return region.width >= 2 && region.height >= MIN_COLUMN_SAMPLES &&
    region.width * MIN_COLUMN_SAMPLES <= LAB_SPECTRUM_PIXEL_LIMIT ? region : null;
}

function inverseTransfer(encoded: number, srgb: boolean): number {
  const value = Math.max(0, Math.min(1, encoded));
  if (srgb) return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
  return value < 0.081 ? value / 4.5 : ((value + 0.099) / 1.099) ** (1 / 0.45);
}

function verifyPlane(plane: LabCameraPlane, width: number, height: number, pixelBytes: number): boolean {
  const used = (width - 1) * plane.pixelStride + pixelBytes;
  return Number.isSafeInteger(plane.rowStride) && Number.isSafeInteger(plane.pixelStride) && plane.pixelStride >= pixelBytes &&
    plane.rowStride >= used && (height - 1) * plane.rowStride + used <= plane.bytes.length;
}

function spectrum(region: LabCameraRegion, read: (x: number, y: number, pixel: SpectrumPixel) => boolean): LabSpectrumSample | null {
  const count = Math.min(LAB_SPECTRUM_BUCKET_LIMIT, region.width);
  const rows = Math.min(MAX_COLUMN_SAMPLES, region.height, Math.floor(LAB_SPECTRUM_PIXEL_LIMIT / region.width));
  const pixel: SpectrumPixel = { red: 0, green: 0, blue: 0 };
  const result: LabSpectrumSample = { positions: [], redLinear: [], greenLinear: [], blueLinear: [] };
  for (let bucket = 0; bucket < count; bucket++) {
    const left = region.x + Math.floor(bucket * region.width / count);
    const right = region.x + Math.floor((bucket + 1) * region.width / count);
    let red = 0;
    let green = 0;
    let blue = 0;
    for (let x = left; x < right; x++) {
      let valid = 0;
      let columnRed = 0;
      let columnGreen = 0;
      let columnBlue = 0;
      for (let row = 0; row < rows; row++) {
        const y = region.y + Math.floor((row + 0.5) * region.height / rows);
        if (!read(x, y, pixel)) continue;
        valid++;
        columnRed += pixel.red;
        columnGreen += pixel.green;
        columnBlue += pixel.blue;
      }
      if (valid < MIN_COLUMN_SAMPLES) return null;
      red += columnRed / valid;
      green += columnGreen / valid;
      blue += columnBlue / valid;
    }
    result.positions.push(left + Math.floor((right - left - 1) / 2));
    result.redLinear.push(red / (right - left));
    result.greenLinear.push(green / (right - left));
    result.blueLinear.push(blue / (right - left));
  }
  return result;
}

function limited(encoding: LabSpectrumEncoding): boolean {
  return encoding === LabSpectrumEncoding.SrgbLimited || encoding === LabSpectrumEncoding.Bt601Limited ||
    encoding === LabSpectrumEncoding.Bt709Limited;
}

function srgbTransfer(encoding: LabSpectrumEncoding): boolean {
  return encoding === LabSpectrumEncoding.SrgbFull || encoding === LabSpectrumEncoding.SrgbLimited;
}

export function measureLabSpectrumYuv(width: number, height: number, y: LabCameraPlane, u: LabCameraPlane,
  v: LabCameraPlane, encoding: LabSpectrumEncoding): LabSpectrumSample | null {
  const region = labSpectrumRegion(width, height);
  const chromaWidth = Math.ceil(width / 2);
  const chromaHeight = Math.ceil(height / 2);
  if (region === null || !verifyPlane(y, width, height, 1) ||
    !verifyPlane(u, chromaWidth, chromaHeight, 1) || !verifyPlane(v, chromaWidth, chromaHeight, 1)) return null;
  const narrow = limited(encoding);
  const srgb = srgbTransfer(encoding);
  const bt709 = encoding === LabSpectrumEncoding.Bt709Full || encoding === LabSpectrumEncoding.Bt709Limited;
  const kr = bt709 ? 0.2126 : 0.299;
  const kb = bt709 ? 0.0722 : 0.114;
  const kg = 1 - kr - kb;
  const offset = narrow ? 16 : 0;
  const yRange = narrow ? 219 : 255;
  const uvRange = narrow ? 224 : 255;
  return spectrum(region, (x: number, row: number, pixel: SpectrumPixel): boolean => {
    const uvX = Math.floor(x / 2);
    const uvY = Math.floor(row / 2);
    const luma = (y.bytes[row * y.rowStride + x * y.pixelStride] - offset) / yRange;
    const cb = (u.bytes[uvY * u.rowStride + uvX * u.pixelStride] - 128) / uvRange;
    const cr = (v.bytes[uvY * v.rowStride + uvX * v.pixelStride] - 128) / uvRange;
    pixel.red = inverseTransfer(luma + 2 * (1 - kr) * cr, srgb);
    pixel.green = inverseTransfer(luma - 2 * (kb * (1 - kb) * cb + kr * (1 - kr) * cr) / kg, srgb);
    pixel.blue = inverseTransfer(luma + 2 * (1 - kb) * cb, srgb);
    return true;
  });
}

export function measureLabSpectrumInterleaved420(width: number, height: number, bytes: Uint8Array,
  yStride: number, uvStride: number, format: LabSpectrumFormat, encoding: LabSpectrumEncoding): LabSpectrumSample | null {
  if (labSpectrumRegion(width, height) === null || (format !== LabSpectrumFormat.Nv12 && format !== LabSpectrumFormat.Nv21) ||
    !Number.isSafeInteger(yStride) || !Number.isSafeInteger(uvStride) || yStride < width || uvStride < Math.ceil(width / 2) * 2) return null;
  const yEnd = height * yStride;
  if (yEnd + Math.ceil(height / 2) * uvStride !== bytes.length) return null;
  // Exact length and declared strides are required. Undeclared vertical padding cannot be located safely.
  const first: LabCameraPlane = { bytes: bytes.subarray(yEnd), rowStride: uvStride, pixelStride: 2 };
  const second: LabCameraPlane = { bytes: bytes.subarray(yEnd + 1), rowStride: uvStride, pixelStride: 2 };
  const y: LabCameraPlane = { bytes: bytes.subarray(0, yEnd), rowStride: yStride, pixelStride: 1 };
  return format === LabSpectrumFormat.Nv12 ? measureLabSpectrumYuv(width, height, y, first, second, encoding) :
    measureLabSpectrumYuv(width, height, y, second, first, encoding);
}

export function measureLabSpectrumRgb(width: number, height: number, plane: LabCameraPlane,
  format: LabSpectrumFormat, encoding: LabSpectrumEncoding): LabSpectrumSample | null {
  const region = labSpectrumRegion(width, height);
  if (region === null || (format !== LabSpectrumFormat.Bgra8888 && format !== LabSpectrumFormat.Rgba8888) ||
    plane.pixelStride !== 4 || !verifyPlane(plane, width, height, 4)) return null;
  const red = format === LabSpectrumFormat.Bgra8888 ? 2 : 0;
  const blue = 2 - red;
  const offset = limited(encoding) ? 16 : 0;
  const range = limited(encoding) ? 219 : 255;
  const srgb = srgbTransfer(encoding);
  return spectrum(region, (x: number, y: number, pixel: SpectrumPixel): boolean => {
    const at = y * plane.rowStride + x * 4;
    if (plane.bytes[at + 3] !== 255) return false;
    pixel.red = inverseTransfer((plane.bytes[at + red] - offset) / range, srgb);
    pixel.green = inverseTransfer((plane.bytes[at + 1] - offset) / range, srgb);
    pixel.blue = inverseTransfer((plane.bytes[at + blue] - offset) / range, srgb);
    return true;
  });
}

export function labSpectrumEvent(run: number, time: number, sample: LabSpectrumSample, exposure: LabCameraExposure): LabSpectrumEvent {
  const event: LabSpectrumEvent = { type: 'spectrum', run, t: time, positions: sample.positions, redLinear: sample.redLinear,
    greenLinear: sample.greenLinear, blueLinear: sample.blueLinear };
  if (exposure.iso !== undefined && Number.isFinite(exposure.iso) && exposure.iso > 0) event.iso = exposure.iso;
  if (exposure.aperture !== undefined && Number.isFinite(exposure.aperture) && exposure.aperture > 0) event.aperture = exposure.aperture;
  if (exposure.shutterSpeed !== undefined && Number.isFinite(exposure.shutterSpeed) && exposure.shutterSpeed > 0) {
    event.shutterSpeed = exposure.shutterSpeed;
  }
  return event;
}
