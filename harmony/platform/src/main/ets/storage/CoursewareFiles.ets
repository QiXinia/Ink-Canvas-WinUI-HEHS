import { fileIo, fileUri } from '@kit.CoreFileKit';
import { cryptoFramework } from '@kit.CryptoArchitectureKit';
import { util } from '@kit.ArkTS';

export function coursewareFileName(uri: string): string {
  return new fileUri.FileUri(uri).name.replace(/[\\/:*?"<>|\u0000-\u001F]/g, '_');
}

export async function importCoursewareFile(uri: string, destination: string, fingerprint: boolean): Promise<string> {
  const source = await fileIo.open(uri, fileIo.OpenMode.READ_ONLY);
  try {
    const size = (await fileIo.stat(source.fd)).size;
    if (size <= 0) throw new Error('文件为空');
    await fileIo.copyFile(source.fd, destination);
    if (!fingerprint) return '';
    return await coursewareFingerprint(destination);
  } finally {
    await fileIo.close(source);
  }
}

export async function coursewareFingerprint(path: string): Promise<string> {
  const file = await fileIo.open(path, fileIo.OpenMode.READ_ONLY);
  try {
    const size = (await fileIo.stat(file.fd)).size;
    const digest = cryptoFramework.createMd('SHA256');
    const buffer = new ArrayBuffer(256 * 1024);
    let offset = 0;
    while (offset < size) {
      const count = await fileIo.read(file.fd, buffer, { offset: offset, length: Math.min(buffer.byteLength, size - offset) });
      if (count <= 0) throw new Error('文件读取不完整');
      await digest.update({ data: new Uint8Array(buffer, 0, count) });
      offset += count;
    }
    const result = await digest.digest();
    return new util.Base64Helper().encodeToStringSync(result.data).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  } finally {
    await fileIo.close(file);
  }
}
