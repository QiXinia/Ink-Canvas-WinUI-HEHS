import { image } from '@kit.ImageKit';
import { util } from '@kit.ArkTS';
import { LengthMetricsUnit } from '@kit.ArkUI';
import { compressTargetSize, t } from '@inkcanvas/core';
import { uprightPhoto } from '@inkcanvas/platform';
import { cameraViewPoint, cameraViewSize } from './PaperCameraGeometry';
import type { CameraPoint, CameraSize, CameraViewport } from './PaperCameraGeometry';
import { fullSheet } from './PaperScanModel';
import type { ScanPreview } from './PaperScanModel';
import { SCAN_EDGE } from './OfficeContract';

export interface PaperStill {
  bitmap: image.PixelMap;
  size: CameraSize;
}

export interface PaperInkStroke {
  points: CameraPoint[];
  color: string;
  width: number;
}

export interface PaperComparison {
  still: PaperStill;
  ink: PaperInkStroke[];
  rotation: number;
  mirror: boolean;
}

export function drawCameraViewport(context: CanvasRenderer, width: number, height: number, view: CameraViewport,
  paint: () => void): void {
  context.save();
  context.translate(width * (0.5 + view.x), height * (0.5 + view.y));
  context.scale(view.zoom, view.zoom);
  context.translate(-width * 0.5, -height * 0.5);
  try { paint(); }
  finally { context.restore(); }
}

export async function openPaperStill(bytes: Uint8Array): Promise<PaperStill> {
  const source = image.createImageSource(bytes.buffer);
  try {
    const info = await source.getImageInfo();
    if (Math.min(info.size.width, info.size.height) < 1) {
      throw new Error(t('dialogs.toast.readPaperPhotoFailed'));
    }
    const target = compressTargetSize(info.size.width, info.size.height, SCAN_EDGE);
    const bitmap = await uprightPhoto(source, target.width, target.height);
    return { bitmap, size: bitmap.getImageInfoSync().size };
  } finally { await source.release(); }
}

export function drawPaperStill(context: CanvasRenderer, still: PaperStill, width: number, height: number,
  rotation: number, mirror: boolean): void {
  const base = cameraViewSize(width, height, rotation);
  context.save();
  context.translate(width / 2, height / 2);
  context.scale(mirror ? -1 : 1, 1);
  context.rotate(rotation * Math.PI / 180);
  context.drawImage(still.bitmap, -base.width / 2, -base.height / 2, base.width, base.height);
  context.restore();
}

export function drawPaperInk(context: CanvasRenderer, strokes: PaperInkStroke[], width: number, height: number,
  rotation: number, mirror: boolean): void {
  context.lineCap = 'round';
  context.lineJoin = 'round';
  for (const stroke of strokes) {
    const points = stroke.points.map((point: CameraPoint) => cameraViewPoint(point.x, point.y, rotation, mirror));
    if (!points.length) continue;
    const weight = Math.max(1, stroke.width * Math.min(width, height));
    context.strokeStyle = stroke.color;
    context.fillStyle = stroke.color;
    context.lineWidth = weight;
    context.beginPath();
    const first = points[0];
    if (points.length === 1) {
      context.arc(first.x * width, first.y * height, weight / 2, 0, Math.PI * 2);
      context.fill();
      continue;
    }
    context.moveTo(first.x * width, first.y * height);
    for (let i = 1; i + 1 < points.length; i++) {
      const current = points[i];
      const next = points[i + 1];
      context.quadraticCurveTo(current.x * width, current.y * height,
        (current.x + next.x) * width / 2, (current.y + next.y) * height / 2);
    }
    const last = points[points.length - 1];
    context.lineTo(last.x * width, last.y * height);
    context.stroke();
  }
}

export async function paperStillJpeg(still: PaperStill, strokes: PaperInkStroke[], rotation: number,
  mirror: boolean, maximum: number, quality: number): Promise<ArrayBuffer> {
  const size = cameraViewSize(still.size.width, still.size.height, rotation);
  const target = compressTargetSize(size.width, size.height, maximum);
  const context = new OffscreenCanvas(target.width, target.height, LengthMetricsUnit.PX).getContext('2d');
  drawPaperStill(context, still, target.width, target.height, rotation, mirror);
  drawPaperInk(context, strokes, target.width, target.height, rotation, mirror);
  const pixels = context.getPixelMap(0, 0, target.width, target.height);
  const packer = image.createImagePacker();
  try {
    return await packer.packToData(pixels, { format: 'image/jpeg', quality });
  } finally {
    await pixels.release();
    await packer.release();
  }
}

export async function paperStillPage(still: PaperStill, strokes: PaperInkStroke[], rotation: number,
  mirror: boolean): Promise<ScanPreview> {
  const size = cameraViewSize(still.size.width, still.size.height, rotation);
  const bytes = await paperStillJpeg(still, strokes, rotation, mirror, SCAN_EDGE, 93);
  const encoded = await new util.Base64Helper().encodeToString(new Uint8Array(bytes));
  return { encoded, width: size.width, height: size.height, corners: fullSheet() };
}
