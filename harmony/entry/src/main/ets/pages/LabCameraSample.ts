export const LAB_CAMERA_PIXEL_LIMIT = 1280 * 720;
export const LAB_CAMERA_RATE_LIMIT = 10;
const GRID_EDGE = 16;
const GRAY_SATURATION = 1 / 255;

export interface LabCameraStats {
  values: number[];
  redLinearMean: number;
  greenLinearMean: number;
  blueLinearMean: number;
}

export interface LabCameraExposure {
  iso?: number;
  shutterSpeed?: number;
  aperture?: number;
}

export interface LabCameraRegion {
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface LabCameraPlane {
  bytes: Uint8Array;
  rowStride: number;
  pixelStride: number;
}

export function labCameraRegion(width: number, height: number): LabCameraRegion {
  const x = Math.min(width - 1, Math.ceil(width * 0.4));
  const y = Math.min(height - 1, Math.ceil(height * 0.4));
  return { x, y, width: Math.max(1, Math.ceil(width * 0.6) - x), height: Math.max(1, Math.ceil(height * 0.6) - y) };
}

function channel(byte: number): number { return Math.max(0, Math.min(255, byte)) / 255; }

function linear(value: number): number {
  return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
}

class LabCameraAccumulator {
  private count: number = 0;
  private red: number = 0;
  private green: number = 0;
  private blue: number = 0;
  private redLinear: number = 0;
  private greenLinear: number = 0;
  private blueLinear: number = 0;
  private hueX: number = 0;
  private hueY: number = 0;
  private saturation: number = 0;
  private value: number = 0;

  add(red: number, green: number, blue: number): void {
    const r = channel(red);
    const g = channel(green);
    const b = channel(blue);
    const maximum = Math.max(r, g, b);
    const delta = maximum - Math.min(r, g, b);
    const saturation = maximum > 0 ? delta / maximum : 0;
    this.count++;
    this.red += r;
    this.green += g;
    this.blue += b;
    this.redLinear += linear(r);
    this.greenLinear += linear(g);
    this.blueLinear += linear(b);
    this.saturation += saturation;
    this.value += maximum;
    if (saturation < GRAY_SATURATION) return;
    const sector = maximum === r ? (g - b) / delta : maximum === g ? 2 + (b - r) / delta : 4 + (r - g) / delta;
    const angle = sector * Math.PI / 3;
    this.hueX += Math.cos(angle);
    this.hueY += Math.sin(angle);
  }

  stats(): LabCameraStats {
    const r = this.red / this.count;
    const g = this.green / this.count;
    const b = this.blue / this.count;
    const saturation = this.saturation / this.count;
    const hasHue = saturation >= GRAY_SATURATION && Math.hypot(this.hueX, this.hueY) > 1e-8;
    const hue = hasHue ? (Math.atan2(this.hueY, this.hueX) * 180 / Math.PI + 360) % 360 : 0;
    return {
      values: [0.2126 * r + 0.7152 * g + 0.0722 * b, r, g, b, hue, saturation, this.value / this.count],
      redLinearMean: this.redLinear / this.count, greenLinearMean: this.greenLinear / this.count,
      blueLinearMean: this.blueLinear / this.count
    };
  }
}

function validPlane(p: LabCameraPlane, width: number, height: number): boolean {
  return Number.isSafeInteger(p.rowStride) && Number.isSafeInteger(p.pixelStride) && p.pixelStride >= 1 &&
    p.rowStride > (width - 1) * p.pixelStride && (height - 1) * p.rowStride + (width - 1) * p.pixelStride < p.bytes.length;
}

export function measureLabCameraYuv(width: number, height: number, y: LabCameraPlane, u: LabCameraPlane,
  v: LabCameraPlane): LabCameraStats | null {
  if (!Number.isInteger(width) || !Number.isInteger(height) || width < 1 || height < 1 || width * height > LAB_CAMERA_PIXEL_LIMIT ||
    !validPlane(y, width, height) || !validPlane(u, Math.ceil(width / 2), Math.ceil(height / 2)) ||
    !validPlane(v, Math.ceil(width / 2), Math.ceil(height / 2))) return null;
  const region = labCameraRegion(width, height);
  const columns = Math.min(GRID_EDGE, region.width);
  const rows = Math.min(GRID_EDGE, region.height);
  const result = new LabCameraAccumulator();
  for (let iy = 0; iy < rows; iy++) {
    const py = region.y + Math.floor((iy + 0.5) * region.height / rows);
    const cy = Math.floor(py / 2);
    for (let ix = 0; ix < columns; ix++) {
      const px = region.x + Math.floor((ix + 0.5) * region.width / columns);
      const cx = Math.floor(px / 2);
      const luma = Math.max(0, y.bytes[py * y.rowStride + px * y.pixelStride] - 16);
      const cb = u.bytes[cy * u.rowStride + cx * u.pixelStride] - 128;
      const cr = v.bytes[cy * v.rowStride + cx * v.pixelStride] - 128;
      result.add((298 * luma + 409 * cr + 128) >> 8, (298 * luma - 100 * cb - 208 * cr + 128) >> 8,
        (298 * luma + 516 * cb + 128) >> 8);
    }
  }
  return result.stats();
}

export function measureLabCameraBgra(width: number, height: number, bytes: Uint8Array): LabCameraStats | null {
  if (!Number.isInteger(width) || !Number.isInteger(height) || width < 1 || height < 1 || width * height > LAB_CAMERA_PIXEL_LIMIT ||
    bytes.length !== width * height * 4) return null;
  const result = new LabCameraAccumulator();
  const columns = Math.min(GRID_EDGE, width);
  const rows = Math.min(GRID_EDGE, height);
  for (let iy = 0; iy < rows; iy++) {
    const py = Math.floor((iy + 0.5) * height / rows);
    for (let ix = 0; ix < columns; ix++) {
      const px = Math.floor((ix + 0.5) * width / columns);
      const i = (py * width + px) * 4;
      result.add(bytes[i + 2], bytes[i + 1], bytes[i]);
    }
  }
  return result.stats();
}
