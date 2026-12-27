import { fileIo } from '@kit.CoreFileKit';
import { t } from '@inkcanvas/core';

const BUFFER_LIMIT = 1024 * 1024;

// The provider may return an alias for an existing file. Compare the opened descriptor before
// truncation, also checking the URI for providers that do not expose a unique file identifier.
export interface SourceDocument {
  uri: string;
  fileId: string;
}

function documentKey(uri: string): string {
  const base = uri.split(/[?#]/)[0];
  let decoded = base;
  try { decoded = decodeURIComponent(base); } catch { return base; }
  const path: string[] = [];
  for (const part of decoded.split('/')) {
    if (!part || part === '.') continue;
    if (part === '..') path.pop();
    else path.push(part);
  }
  return path.join('/');
}

async function openDestination(uri: string, original: SourceDocument | null): Promise<fileIo.File> {
  const mode = fileIo.OpenMode.CREATE | fileIo.OpenMode.WRITE_ONLY;
  if (original === null) return await fileIo.open(uri, mode | fileIo.OpenMode.TRUNC);
  if (documentKey(uri) === documentKey(original.uri)) throw new Error(t('app.office.chooseDifferentTarget'));
  const destination = await fileIo.open(uri, mode);
  try {
    const stat = await fileIo.stat(destination.fd);
    if (original.fileId && original.fileId !== '0' && original.fileId === stat.ino.toString()) {
      throw new Error(t('app.office.chooseDifferentTarget'));
    }
    if (stat.size > 0) await fileIo.truncate(destination.fd, 0);
    return destination;
  } catch (error) {
    await fileIo.close(destination);
    throw new Error((error as Error).message || t('dialogs.toast.saveFailed'));
  }
}

// Callers check their own size limit before allocating. Providers may split a single file over
// several reads. Rely on the descriptor's cursor so providers with sequential access also work.
export async function readDocumentBuffer(fd: number, size: number, incomplete: string): Promise<ArrayBuffer> {
  if (!Number.isSafeInteger(size) || size <= 0) throw new Error(incomplete);
  const output = new ArrayBuffer(size);
  const bytes = new Uint8Array(output);
  const part = new ArrayBuffer(Math.min(size, BUFFER_LIMIT));
  let offset = 0;
  while (offset < size) {
    const length = Math.min(part.byteLength, size - offset);
    const count = await fileIo.read(fd, part, { length: length });
    if (!Number.isInteger(count) || count <= 0 || count > length) throw new Error(incomplete);
    bytes.set(new Uint8Array(part, 0, count), offset);
    offset += count;
  }
  return output;
}

// File pickers can return providers that accept only part of a write. Always send the exact view
// (a decoded Uint8Array may share a larger buffer) and verify the stored length before reporting success.
export async function writeDocumentBytes(uri: string, bytes: Uint8Array,
  original: SourceDocument | null = null): Promise<void> {
  if (!bytes.byteLength) throw new Error(t('dialogs.toast.saveFailed'));
  const file = await openDestination(uri, original);
  try {
    let offset = 0;
    let chunkSize = BUFFER_LIMIT;
    while (offset < bytes.byteLength) {
      const length = Math.min(bytes.byteLength - offset, chunkSize);
      const data = bytes.byteOffset === 0 && length === bytes.buffer.byteLength ? bytes.buffer :
        bytes.buffer.slice(bytes.byteOffset + offset, bytes.byteOffset + offset + length);
      const count = await fileIo.write(file.fd, data as ArrayBuffer);
      if (!Number.isInteger(count) || count <= 0 || count > length) throw new Error(t('dialogs.toast.saveFailed'));
      if (count < length) chunkSize = Math.min(BUFFER_LIMIT, count * 2);
      offset += count;
    }
    await fileIo.fsync(file.fd);
    if ((await fileIo.stat(file.fd)).size !== bytes.byteLength) throw new Error(t('dialogs.toast.saveFailed'));
  } finally {
    await fileIo.close(file);
  }
}

export async function copyDocumentFile(source: string, uri: string,
  original: SourceDocument | null = null): Promise<void> {
  const length = (await fileIo.stat(source)).size;
  if (length <= 0) throw new Error(t('dialogs.toast.saveFailed'));
  const file = await openDestination(uri, original);
  try {
    await fileIo.copyFile(source, file.fd);
    await fileIo.fsync(file.fd);
    if ((await fileIo.stat(file.fd)).size !== length) throw new Error(t('dialogs.toast.saveFailed'));
  } finally {
    await fileIo.close(file);
  }
}
