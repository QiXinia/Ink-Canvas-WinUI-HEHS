import { image } from '@kit.ImageKit';
import { INKCAST_FRAME_LIMIT } from './InkCastWire';

function byte(value: number): number {
  return Math.min(255, Math.max(0, value));
}

export async function inkCastCameraJpeg(frame: image.Image, rotation: number, mirror: boolean,
  maxEdge: number = 640, quality: number = 67): Promise<ArrayBuffer> {
  const width = frame.size.width;
  const height = frame.size.height;
  if (width <= 0 || height <= 0 || width * height > 921600) throw new Error('Unsupported preview size');
  const y = await frame.getComponent(image.ComponentType.YUV_Y);
  const u = await frame.getComponent(image.ComponentType.YUV_U);
  const v = await frame.getComponent(image.ComponentType.YUV_V);
  const luma = new Uint8Array(y.byteBuffer);
  const blue = new Uint8Array(u.byteBuffer);
  const red = new Uint8Array(v.byteBuffer);
  const sx = Math.max(1, Math.ceil(Math.max(width, height) / maxEdge));
  const w = Math.ceil(width / sx);
  const h = Math.ceil(height / sx);
  const swap = rotation === 90 || rotation === 270;
  const outWidth = swap ? h : w;
  const outHeight = swap ? w : h;
  const buffer = new ArrayBuffer(outWidth * outHeight * 4);
  const rgba = new Uint8Array(buffer);
  for (let py = 0; py < h; py++) {
    const sy = py * sx;
    for (let px = 0; px < w; px++) {
      const fx = px * sx;
      const l = luma[sy * y.rowStride + fx * (y.pixelStride || 1)];
      const cb = blue[Math.floor(sy / 2) * u.rowStride + Math.floor(fx / 2) * (u.pixelStride || 1)];
      const cr = red[Math.floor(sy / 2) * v.rowStride + Math.floor(fx / 2) * (v.pixelStride || 1)];
      if (l === undefined || cb === undefined || cr === undefined) throw new Error('Unsupported preview stride');
      let x = rotation === 90 ? h - 1 - py : rotation === 180 ? w - 1 - px : rotation === 270 ? py : px;
      const row = rotation === 90 ? px : rotation === 180 ? h - 1 - py : rotation === 270 ? w - 1 - px : py;
      if (mirror) x = outWidth - 1 - x;
      const at = (row * outWidth + x) * 4;
      const yy = Math.max(0, l - 16);
      rgba[at] = byte((298 * yy + 409 * (cr - 128) + 128) >> 8);
      rgba[at + 1] = byte((298 * yy - 100 * (cb - 128) - 208 * (cr - 128) + 128) >> 8);
      rgba[at + 2] = byte((298 * yy + 516 * (cb - 128) + 128) >> 8);
      rgba[at + 3] = 255;
    }
  }
  const packer = image.createImagePacker();
  let pixels: image.PixelMap | null = null;
  try {
    pixels = await image.createPixelMap(buffer, { size: { width: outWidth, height: outHeight },
      srcPixelFormat: image.PixelMapFormat.RGBA_8888, pixelFormat: image.PixelMapFormat.RGBA_8888 });
    const data = await packer.packToData(pixels, { format: 'image/jpeg', quality });
    if (data.byteLength === 0 || data.byteLength > INKCAST_FRAME_LIMIT) throw new Error('Invalid camera frame');
    return data;
  } finally {
    await pixels?.release();
    await packer.release();
  }
}
