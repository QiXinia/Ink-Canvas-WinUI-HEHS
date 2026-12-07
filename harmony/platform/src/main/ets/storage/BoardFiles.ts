import { fileIo } from '@kit.CoreFileKit';
import { zlib } from '@kit.BasicServicesKit';
import { util } from '@kit.ArkTS';
import { BoardArchive, MAX_BOARD_BYTES, readBoardZip } from '@inkcanvas/core';

async function inflateEntry(data: Uint8Array, size: number): Promise<Uint8Array> {
  const api = await zlib.createZip();
  const output = new ArrayBuffer(size + 1);
  const stream: zlib.ZStream = {
    nextIn: data.slice().buffer,
    availableIn: data.length,
    nextOut: output,
    availableOut: output.byteLength
  };
  await api.inflateInit2(stream, -15);
  try {
    const status = await api.inflate(stream, zlib.CompressFlushMode.FINISH);
    if (status !== zlib.ReturnStatus.STREAM_END || stream.totalOut !== size) {
      throw new Error('画板 ZIP 解压失败');
    }
    return new Uint8Array(stream.nextOut ?? output, 0, size);
  } finally {
    await api.inflateEnd(stream);
  }
}

export function decodeBoardArchive(bytes: Uint8Array): Promise<BoardArchive> {
  return BoardArchive.load(bytes, inflateEntry);
}

export async function readOfficePackage(path: string, requiredPart: string): Promise<Map<string, Uint8Array>> {
  const file = await fileIo.open(path, fileIo.OpenMode.READ_ONLY);
  try {
    const size = (await fileIo.stat(file.fd)).size;
    if (size <= 0 || size > 48 * 1024 * 1024) throw new Error('课件文件大小无效');
    const buffer = new ArrayBuffer(size);
    if (await fileIo.read(file.fd, buffer) !== size) throw new Error('课件读取不完整');
    return await readBoardZip(new Uint8Array(buffer), inflateEntry, requiredPart, 64 * 1024 * 1024);
  } finally {
    await fileIo.close(file);
  }
}

export async function readBoardArchive(uri: string): Promise<BoardArchive> {
  const file = await fileIo.open(uri, fileIo.OpenMode.READ_ONLY);
  try {
    const size = (await fileIo.stat(file.fd)).size;
    if (size <= 0 || size > MAX_BOARD_BYTES) throw new Error('画板文件大小超出支持范围');
    const bytes = new ArrayBuffer(size);
    const read = await fileIo.read(file.fd, bytes);
    if (read !== size) throw new Error('未能读完整个画板');
    return await decodeBoardArchive(new Uint8Array(bytes));
  } finally {
    await fileIo.close(file);
  }
}

export async function writeBoardArchive(uri: string, bytes: Uint8Array): Promise<void> {
  const file = await fileIo.open(uri, fileIo.OpenMode.CREATE | fileIo.OpenMode.READ_WRITE | fileIo.OpenMode.TRUNC);
  try {
    if (await fileIo.write(file.fd, bytes.buffer) !== bytes.byteLength) {
      throw new Error('未能写完整个画板');
    }
  } finally {
    await fileIo.close(file);
  }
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
