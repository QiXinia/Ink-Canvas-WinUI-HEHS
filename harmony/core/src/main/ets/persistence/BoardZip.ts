// @parity src/InkCanvas.Features/Board/BoardService.Persistence.cs
import { util } from '@kit.ArkTS';

export type InflateEntry = (compressed: Uint8Array, size: number) => Promise<Uint8Array>;

export const MAX_BOARD_BYTES: number = 256 * 1024 * 1024;
const utf8 = util.TextEncoder.create('utf-8');
const decoder = util.TextDecoder.create('utf-8');

const crcTable: Uint32Array = makeCrcTable();

function makeCrcTable(): Uint32Array {
  const table = new Uint32Array(256);
  for (let i = 0; i < table.length; i++) {
    let value = i;
    for (let bit = 0; bit < 8; bit++) {
      value = (value >>> 1) ^ ((value & 1) !== 0 ? 0xedb88320 : 0);
    }
    table[i] = value;
  }
  return table;
}

function crc32(bytes: Uint8Array): number {
  let value = 0xffffffff;
  for (let i = 0; i < bytes.length; i++) {
    value = crcTable[(value ^ bytes[i]) & 255] ^ (value >>> 8);
  }
  return (value ^ 0xffffffff) >>> 0;
}

export function isBoardZip(bytes: Uint8Array): boolean {
  return bytes.length >= 4 && bytes[0] === 0x50 && bytes[1] === 0x4b;
}

export async function readBoardZip(bytes: Uint8Array, inflate: InflateEntry, requiredPart: string = 'board.json',
  maxBytes: number = MAX_BOARD_BYTES, maxEntries: number = 10000,
  optionalEntry: ((name: string) => boolean) | null = null): Promise<Map<string, Uint8Array>> {
  if (bytes.length > maxBytes || bytes.length < 22) {
    throw new Error('画板包大小无效');
  }
  const zip = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  let end = bytes.length - 22;
  const earliest = Math.max(0, end - 65535);
  while (end >= earliest && (zip.getUint32(end, true) !== 0x06054b50 ||
    end + 22 + zip.getUint16(end + 20, true) !== bytes.length)) {
    end--;
  }
  if (end < earliest || zip.getUint32(end + 4, true) !== 0) {
    throw new Error('画板包目录损坏');
  }
  const count = zip.getUint16(end + 10, true);
  const directory = zip.getUint32(end + 16, true);
  if (count !== zip.getUint16(end + 8, true) || directory + zip.getUint32(end + 12, true) !== end ||
    count === 0 || count > maxEntries) {
    throw new Error('画板包目录无效');
  }
  const entries = new Map<string, Uint8Array>();
  const names = new Set<string>();
  let cursor = directory;
  let total = 0;
  for (let i = 0; i < count; i++) {
    if (cursor + 46 > end || zip.getUint32(cursor, true) !== 0x02014b50) {
      throw new Error('画板包条目损坏');
    }
    const flags = zip.getUint16(cursor + 8, true);
    const method = zip.getUint16(cursor + 10, true);
    const crc = zip.getUint32(cursor + 16, true);
    const packed = zip.getUint32(cursor + 20, true);
    const size = zip.getUint32(cursor + 24, true);
    const nameLength = zip.getUint16(cursor + 28, true);
    const nameStart = cursor + 46;
    const nameEnd = nameStart + nameLength;
    const local = zip.getUint32(cursor + 42, true);
    cursor = nameEnd + zip.getUint16(cursor + 30, true) + zip.getUint16(cursor + 32, true);
    total += size;
    if (cursor > end || local + 30 > directory || zip.getUint32(local, true) !== 0x04034b50 || total > maxBytes) {
      throw new Error('画板包含无效或不支持的 ZIP 条目');
    }
    const name = decoder.decodeToString(bytes.subarray(nameStart, nameEnd));
    const dataStart = local + 30 + zip.getUint16(local + 26, true) + zip.getUint16(local + 28, true);
    if (name.length === 0 || names.has(name) || dataStart + packed > directory) {
      throw new Error('画板包条目重复或长度无效');
    }
    names.add(name);
    const data = bytes.subarray(dataStart, dataStart + packed);
    try {
      if ((flags & 1) !== 0 || (method !== 0 && method !== 8) || (method === 0 && packed !== size)) {
        throw new Error('画板包含无效或不支持的 ZIP 条目');
      }
      const plain = method === 0 ? data : await inflate(data, size);
      if (plain.length !== size || crc32(plain) !== crc) throw new Error('画板包校验失败');
      entries.set(name, plain);
    } catch (error) {
      if (optionalEntry?.(name) !== true) throw error;
    }
  }
  if (cursor !== end || (requiredPart.length > 0 && !entries.has(requiredPart))) {
    throw new Error('ZIP 包缺少有效的 ' + requiredPart);
  }
  return entries;
}

class BoardZipEntry {
  Name: Uint8Array;
  Data: Uint8Array;
  Crc: number;
  Offset: number;

  constructor(name: Uint8Array, data: Uint8Array, offset: number) {
    this.Name = name;
    this.Data = data;
    this.Crc = crc32(data);
    this.Offset = offset;
  }
}

export function writeBoardZip(entries: Map<string, Uint8Array>): Uint8Array {
  const records: BoardZipEntry[] = [];
  let localSize = 0;
  let directorySize = 0;
  entries.forEach((data: Uint8Array, path: string): void => {
    const name = utf8.encodeInto(path);
    records.push(new BoardZipEntry(name, data, localSize));
    localSize += 30 + name.length + data.length;
    directorySize += 46 + name.length;
  });
  const size = localSize + directorySize + 22;
  if (size > MAX_BOARD_BYTES || records.length > 10000) {
    throw new Error('画板包超过保存上限');
  }
  const bytes = new Uint8Array(size);
  const zip = new DataView(bytes.buffer);
  let central = localSize;
  for (const record of records) {
    const offset = record.Offset;
    zip.setUint32(offset, 0x04034b50, true);
    zip.setUint16(offset + 4, 20, true);
    zip.setUint16(offset + 6, 0x0800, true);
    zip.setUint16(offset + 12, 33, true);
    zip.setUint32(offset + 14, record.Crc, true);
    zip.setUint32(offset + 18, record.Data.length, true);
    zip.setUint32(offset + 22, record.Data.length, true);
    zip.setUint16(offset + 26, record.Name.length, true);
    bytes.set(record.Name, offset + 30);
    bytes.set(record.Data, offset + 30 + record.Name.length);
    zip.setUint32(central, 0x02014b50, true);
    zip.setUint16(central + 4, 20, true);
    zip.setUint16(central + 6, 20, true);
    bytes.set(bytes.subarray(offset + 6, offset + 28), central + 8);
    zip.setUint32(central + 42, offset, true);
    bytes.set(record.Name, central + 46);
    central += 46 + record.Name.length;
  }
  zip.setUint32(central, 0x06054b50, true);
  zip.setUint16(central + 8, records.length, true);
  zip.setUint16(central + 10, records.length, true);
  zip.setUint32(central + 12, directorySize, true);
  zip.setUint32(central + 16, localSize, true);
  return bytes;
}
