// @parity src/InkCanvas.Features/Board/BoardService.cs
import { fileIo } from '@kit.CoreFileKit';
import { image } from '@kit.ImageKit';
import { media } from '@kit.MediaKit';
import { util } from '@kit.ArkTS';
import { compressTargetSize, t } from '@inkcanvas/core';
import { readDocumentBuffer } from '../storage/DocumentIO';

export interface BoardMediaSource {
  data: string;
  type: string;
  extension: string;
  width: number;
  height: number;
  bytes: number;
}

export interface BoardMediaBox {
  left: number;
  top: number;
  width: number;
  height: number;
}

// The center is in board coordinates, the available size in viewport pixels.
export function fitBoardMedia(width: number, height: number, centerX: number, centerY: number,
  viewportWidth: number, viewportHeight: number, scale: number): BoardMediaBox {
  const fit = Math.min(1, Math.max(1, viewportWidth) * 0.7 / width,
    Math.max(1, viewportHeight) * 0.7 / height) / Math.max(0.01, scale);
  return { left: centerX - width * fit / 2, top: centerY - height * fit / 2,
    width: width * fit, height: height * fit };
}

export async function uprightPhoto(source: image.ImageSource, width: number, height: number,
  tag: number = 0): Promise<image.PixelMap> {
  const orientation = tag || await exifOrientation(source);
  const map = await source.createPixelMap({ desiredSize: { width, height }, editable: true });
  try {
    // Normalize EXIF for Windows and ArkUI so a portrait image does not turn sideways
    // or get oriented twice when it is re-encoded without metadata.
    if (orientation === 2 || orientation === 5 || orientation === 7) await map.flip(true, false);
    if (orientation === 4) await map.flip(false, true);
    if (orientation === 3) await map.rotate(180);
    if (orientation === 5 || orientation === 8) await map.rotate(270);
    if (orientation === 6 || orientation === 7) await map.rotate(90);
    return map;
  } catch (error) {
    await map.release();
    throw error as Error;
  }
}

async function packPhoto(source: image.ImageSource, width: number, height: number,
  orientation: number, type: string): Promise<ArrayBuffer> {
  const map = await uprightPhoto(source, width, height, orientation);
  try {
    const packer = image.createImagePacker();
    try {
      return await packer.packing(map, { format: type, quality: type === 'image/jpeg' ? 92 : 100 });
    } finally { await packer.release(); }
  } finally { await map.release(); }
}

async function wrap(bytes: ArrayBuffer, type: string, extension: string,
  width: number, height: number, budget: number): Promise<BoardMediaSource> {
  if (!bytes.byteLength || bytes.byteLength > budget) throw new Error(t('modules.pdf.module.importTooLarge'));
  const data = await new util.Base64Helper().encodeToString(new Uint8Array(bytes));
  return { data, type, extension, width, height, bytes: bytes.byteLength };
}

async function exifOrientation(source: image.ImageSource): Promise<number> {
  // The decoder exposes the EXIF property as text, including name and numeric variants.
  try {
    const value = await source.getImageProperty(image.PropertyKey.ORIENTATION);
    const names = ['top-left', 'top-right', 'bottom-right', 'bottom-left', 'left-top', 'right-top', 'right-bottom', 'left-bottom'];
    const tag = names.indexOf(value.toLowerCase()) + 1;
    if (tag > 0) return tag;
    const numeric = Number(value);
    if (Number.isInteger(numeric) && numeric >= 1 && numeric <= 8) return numeric;
  } catch { /* Images without EXIF are already upright. */ }
  return 1;
}

export async function readBoardPhoto(uri: string, maxDim: number, budget: number): Promise<BoardMediaSource> {
  const input = await fileIo.open(uri, fileIo.OpenMode.READ_ONLY);
  let bytes: ArrayBuffer;
  try {
    const size = (await fileIo.stat(input.fd)).size;
    if (size > 64 * 1024 * 1024) throw new Error(t('modules.other.visualizer.window.imageTooLarge'));
    bytes = await readDocumentBuffer(input.fd, size, t('modules.infinite.window.insertImageFailed'));
  } finally { await fileIo.close(input); }
  const source = image.createImageSource(bytes);
  try {
    const info = await source.getImageInfo();
    const width = info.size.width;
    const height = info.size.height;
    if (width <= 0 || height <= 0) throw new Error(t('modules.infinite.window.insertImageFailed'));
    const target = compressTargetSize(width, height, maxDim > 0 ? maxDim : Math.max(width, height));
    if (target.width * target.height > 64 * 1024 * 1024) throw new Error(t('modules.other.visualizer.window.imageTooLarge'));
    const orientation = await exifOrientation(source);
    let type = info.mimeType.toLowerCase();
    if (type === 'image/jpg') type = 'image/jpeg';
    if (target.scale < 1 || orientation !== 1 || !['image/jpeg', 'image/png', 'image/gif', 'image/bmp'].includes(type)) {
      type = ['image/jpeg', 'image/heic', 'image/heif'].includes(type) ? 'image/jpeg' : 'image/png';
      bytes = await packPhoto(source, target.width, target.height, orientation, type);
    }
    const extension = type === 'image/jpeg' ? 'jpg' : type.slice(6);
    const swap = orientation >= 5 && orientation <= 8;
    return await wrap(bytes, type, extension, swap ? target.height : target.width, swap ? target.width : target.height, budget);
  } finally { await source.release(); }
}

export function videoExtension(type: string): string {
  switch (type.toLowerCase()) {
    case 'video/mp4': return 'mp4';
    case 'video/webm': return 'webm';
    case 'video/quicktime': return 'mov';
    case 'video/x-matroska': return 'mkv';
    case 'video/3gpp': return '3gp';
    case 'video/mp2t': return 'ts';
    case 'video/x-msvideo': return 'avi';
    case 'video/x-ms-wmv': return 'wmv';
    case 'video/mpeg': return 'mpg';
    default: return '';
  }
}

export async function readBoardMovie(uri: string, budget: number): Promise<BoardMediaSource> {
  const input = await fileIo.open(uri, fileIo.OpenMode.READ_ONLY);
  try {
    const size = (await fileIo.stat(input.fd)).size;
    if (size > budget) throw new Error(t('modules.pdf.module.importTooLarge'));
    const bytes = await readDocumentBuffer(input.fd, size, t('dialogs.toast.videoImportFailed'));
    const reader = await media.createAVMetadataExtractor();
    try {
      reader.fdSrc = { fd: input.fd, offset: 0, length: size };
      const metadata = await reader.fetchMetadata();
      const type = (metadata.mimeType ?? '').toLowerCase();
      const extension = videoExtension(type);
      const width = Number(metadata.videoWidth);
      const height = Number(metadata.videoHeight);
      if (!extension || !Number.isSafeInteger(width) || !Number.isSafeInteger(height) || width <= 0 || height <= 0) {
        throw new Error(t('dialogs.toast.videoImportFailed'));
      }
      const swap = Math.abs(Number(metadata.videoOrientation)) % 180 === 90;
      return await wrap(bytes, type, extension, swap ? height : width, swap ? width : height, budget);
    } finally { await reader.release(); }
  } finally { await fileIo.close(input); }
}
