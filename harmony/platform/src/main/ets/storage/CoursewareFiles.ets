import type { SourceDocument } from './DocumentIO';
import { fileIo, fileUri } from '@kit.CoreFileKit';
import { cryptoFramework } from '@kit.CryptoArchitectureKit';
import { util } from '@kit.ArkTS';

export function coursewareFileName(uri: string): string {
  return new fileUri.FileUri(uri).name.replace(/[\\/:*?"<>|\u0000-\u001F]/g, '_');
}

export async function importCoursewareFile(uri: string, destination: string, fingerprint: boolean,
  maxBytes: number = 0, original: SourceDocument | null = null): Promise<string> {
  const source = await fileIo.open(uri, fileIo.OpenMode.READ_ONLY);
  try {
    const info = await fileIo.stat(source.fd);
    const size = info.size;
    if (original !== null) original.fileId = info.ino.toString();
    if (size <= 0) throw new Error('文件为空');
    if (maxBytes > 0 && size > maxBytes) throw new RangeError('Document exceeds the byte limit');
    await fileIo.copyFile(source.fd, destination);
    if ((await fileIo.stat(destination)).size !== size) throw new Error('文件读取不完整');
    if (!fingerprint) return '';
    return await coursewareFingerprint(destination);
  } finally {
    await fileIo.close(source);
  }
}

// Match the fingerprint of an imported copy even when its provider only grants write access.
export async function coursewareDataFingerprint(bytes: Uint8Array): Promise<string> {
  return encodeKey(await digestDocumentData(bytes));
}

export async function documentDataSha256(bytes: Uint8Array): Promise<string> {
  const digest = await digestDocumentData(bytes);
  let hex = '';
  for (const value of digest) hex += value.toString(16).padStart(2, '0');
  return hex;
}

async function digestDocumentData(bytes: Uint8Array): Promise<Uint8Array> {
  const digest = cryptoFramework.createMd('SHA256');
  for (let offset = 0; offset < bytes.length; offset += 256 * 1024) {
    await digest.update({ data: bytes.subarray(offset, offset + 256 * 1024) });
  }
  return (await digest.digest()).data;
}

function encodeKey(data: Uint8Array): string {
  return new util.Base64Helper().encodeToStringSync(data).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

export async function coursewareFingerprint(path: string): Promise<string> {
  const file = await fileIo.open(path, fileIo.OpenMode.READ_ONLY);
  try {
    const size = (await fileIo.stat(file.fd)).size;
    const digest = cryptoFramework.createMd('SHA256');
    const buffer = new ArrayBuffer(256 * 1024);
    let offset = 0;
    while (offset < size) {
      const count = await fileIo.read(file.fd, buffer, { length: Math.min(buffer.byteLength, size - offset) });
      if (count <= 0) throw new Error('文件读取不完整');
      await digest.update({ data: new Uint8Array(buffer, 0, count) });
      offset += count;
    }
    return encodeKey((await digest.digest()).data);
  } finally {
    await fileIo.close(file);
  }
}
