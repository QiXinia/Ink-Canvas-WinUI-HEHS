import { fileIo } from '@kit.CoreFileKit';
import { readDocumentBuffer, writeDocumentBytes } from './DocumentIO';
import { zlib } from '@kit.BasicServicesKit';
import { util } from '@kit.ArkTS';
import { BoardArchive, MAX_BOARD_BYTES, readBoardZip } from '@inkcanvas/core';
import type { BoardPdfVerifier } from '@inkcanvas/core';

async function inflateEntry(data: Uint8Array, size: number): Promise<Uint8Array> {
  const api = await zlib.createZip();
  const output = new ArrayBuffer(size + 1);
  const stream: zlib.ZStream = {
    nextIn: data.slice().buffer,
    availableIn: data.length,
    nextOut: output,
    availableOut: output.byteLength
  };
  const initialized = await api.inflateInit2(stream, -15);
  if (initialized !== zlib.ReturnStatus.OK) throw new Error('画板 ZIP 解压初始化失败');
  try {
    const status = await api.inflate(stream, zlib.CompressFlushMode.FINISH);
    // ArkTS supplies the buffers. The native Zip instance owns the stream
    // counters and does not mirror them into the options object on all devices.
    const result = await api.getZStream();
    const produced = result.totalOut ?? stream.totalOut;
    if (status !== zlib.ReturnStatus.STREAM_END || produced !== size) {
      console.warn('[InkCanvas] ZIP stream status=' + status + ', produced=' + produced + ', expected=' + size);
      throw new Error('画板 ZIP 解压失败');
    }
    return new Uint8Array(output, 0, size);
  } finally {
    await api.inflateEnd(stream);
  }
}

export function decodeBoardArchive(bytes: Uint8Array, verifyPdf: BoardPdfVerifier | null = null): Promise<BoardArchive> {
  return BoardArchive.load(bytes, inflateEntry, verifyPdf);
}

export async function readOfficePackage(path: string, requiredPart: string): Promise<Map<string, Uint8Array>> {
  const file = await fileIo.open(path, fileIo.OpenMode.READ_ONLY);
  try {
    const size = (await fileIo.stat(file.fd)).size;
    if (size <= 0 || size > 48 * 1024 * 1024) throw new Error('课件文件大小无效');
    const buffer = await readDocumentBuffer(file.fd, size, '课件读取不完整');
    return await readBoardZip(new Uint8Array(buffer), inflateEntry, requiredPart, 64 * 1024 * 1024);
  } finally {
    await fileIo.close(file);
  }
}

export async function readBoardZipFile(path: string, maxFileBytes: number, maxExpandedBytes: number,
  maxEntries: number): Promise<Map<string, Uint8Array>> {
  const file = await fileIo.open(path, fileIo.OpenMode.READ_ONLY);
  try {
    const size = (await fileIo.stat(file.fd)).size;
    if (size <= 0 || size > maxFileBytes) throw new Error('Board ZIP file size exceeds the limit');
    const bytes = await readDocumentBuffer(file.fd, size, 'Board ZIP file is incomplete');
    return await readBoardZip(new Uint8Array(bytes), inflateEntry, '', maxExpandedBytes, maxEntries);
  } finally {
    await fileIo.close(file);
  }
}

export async function readBoardArchive(uri: string, verifyPdf: BoardPdfVerifier | null = null): Promise<BoardArchive> {
  const file = await fileIo.open(uri, fileIo.OpenMode.READ_ONLY);
  try {
    const size = (await fileIo.stat(file.fd)).size;
    if (size <= 0 || size > MAX_BOARD_BYTES) throw new Error('画板文件大小超出支持范围');
    const bytes = await readDocumentBuffer(file.fd, size, '未能读完整个画板');
    return await decodeBoardArchive(new Uint8Array(bytes), verifyPdf);
  } finally {
    await fileIo.close(file);
  }
}

export async function writeBoardArchive(uri: string, bytes: Uint8Array): Promise<void> {
  await writeDocumentBytes(uri, bytes);
}

export async function saveLibraryBoard(directory: string, name: string, bytes: Uint8Array): Promise<void> {
  if (!fileIo.accessSync(directory)) await fileIo.mkdir(directory, true);
  const destination = directory + '/' + name;
  if (fileIo.accessSync(destination)) throw new Error('同名文稿已存在');
  const temporary = directory + '/' + util.generateRandomUUID() + '.tmp';
  try {
    await writeBoardArchive(temporary, bytes);
    if (fileIo.accessSync(destination)) throw new Error('同名文稿已存在');
    await fileIo.rename(temporary, destination);
  } finally {
    if (fileIo.accessSync(temporary)) await fileIo.unlink(temporary);
  }
}
