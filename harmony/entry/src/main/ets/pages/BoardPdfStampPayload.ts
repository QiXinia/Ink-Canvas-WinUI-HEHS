import type { PdfStamp } from './OfficePdf';

const STREAM_LIMIT = 32 * 1024 * 1024;
const HEADER_BYTES = 20;

function validSizes(sizes: number[]): boolean {
  return sizes[0] > 0 && sizes[0] <= STREAM_LIMIT && sizes[1] > 0 && sizes[1] <= 4096 &&
    sizes[2] <= STREAM_LIMIT && sizes[3] > 0 && sizes[3] <= STREAM_LIMIT && sizes[4] <= 256;
}

// Only the three Flate streams, small layer array and alpha identifiers cross back to the UI task.
export function writeCompressedBoardStamp(stamp: PdfStamp): ArrayBuffer {
  const parts = [stamp.data, stamp.layers, stamp.contours, stamp.appearance, Uint8Array.from(stamp.alphas)];
  const sizes = parts.map((part: Uint8Array): number => part.length);
  if (!validSizes(sizes)) throw new Error('Invalid compressed PDF ink length');
  const result = new Uint8Array(HEADER_BYTES + sizes.reduce((total: number, size: number): number => total + size, 0));
  const header = new DataView(result.buffer);
  let at = HEADER_BYTES;
  for (let i = 0; i < parts.length; i++) {
    header.setUint32(i * 4, sizes[i], true);
    result.set(parts[i], at);
    at += sizes[i];
  }
  return result.buffer as ArrayBuffer;
}

export function readCompressedBoardStamp(buffer: ArrayBuffer): PdfStamp | undefined {
  if (buffer.byteLength < HEADER_BYTES || buffer.byteLength > HEADER_BYTES + 3 * STREAM_LIMIT + 4096 + 256) return undefined;
  const header = new DataView(buffer);
  const sizes: number[] = [];
  for (let i = 0; i < 5; i++) sizes.push(header.getUint32(i * 4, true));
  if (!validSizes(sizes) || HEADER_BYTES + sizes.reduce((total: number, size: number): number => total + size, 0) !== buffer.byteLength) {
    return undefined;
  }
  const parts: Uint8Array[] = [];
  let at = HEADER_BYTES;
  for (const size of sizes) {
    parts.push(new Uint8Array(buffer, at, size));
    at += size;
  }
  return { data: parts[0], layers: parts[1], contours: parts[2], appearance: parts[3], alphas: Array.from(parts[4]) };
}
