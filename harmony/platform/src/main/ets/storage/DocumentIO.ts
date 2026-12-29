import { fileIo } from '@kit.CoreFileKit';
import { t } from '@inkcanvas/core';

const BUFFER_LIMIT = 1024 * 1024;
const REPLACEMENT_BACKUP_LIMIT = 256 * 1024 * 1024;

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

export interface PickedDocumentTarget {
  uri: string;
  name: string;
  backupPath: string;
  original: SourceDocument | null;
  confirmReplace: (name: string) => Promise<boolean>;
  isCurrent?: () => boolean;
}

export class PickedDocumentRecoveryError extends Error {
  readonly backupPath: string;
  readonly originalName: string;

  constructor(backupPath: string, originalName: string) {
    super(t('dialogs.toast.saveFailed'));
    this.backupPath = backupPath;
    this.originalName = originalName;
  }
}

function sameContents(a: fileIo.Stat, b: fileIo.Stat): boolean {
  return a.ino === b.ino && a.size === b.size && a.mtime === b.mtime && a.ctime === b.ctime &&
    a.mtimeNs === b.mtimeNs && a.ctimeNs === b.ctimeNs;
}

async function backupDocument(target: PickedDocumentTarget, fd: number, before: fileIo.Stat): Promise<boolean> {
  if (!target.name || !target.backupPath || before.ino === 0n || before.size > REPLACEMENT_BACKUP_LIMIT) {
    throw new Error(t('app.office.chooseDifferentTarget'));
  }
  let reader: fileIo.File;
  try {
    reader = await fileIo.open(target.uri, fileIo.OpenMode.READ_ONLY);
  } catch {
    throw new Error(t('app.office.chooseDifferentTarget'));
  }
  try {
    if (!sameContents(before, await fileIo.stat(reader.fd))) throw new Error(t('app.office.chooseDifferentTarget'));
    if (target.isCurrent?.() === false || !await target.confirmReplace(target.name) || target.isCurrent?.() === false) return false;
    if (!sameContents(before, await fileIo.stat(fd))) throw new Error(t('app.office.chooseDifferentTarget'));
    fileIo.lseek(fd, 0, fileIo.WhenceType.SEEK_SET);
    const copy = await fileIo.open(target.backupPath, fileIo.OpenMode.CREATE | fileIo.OpenMode.WRITE_ONLY);
    try {
      const bytes = new ArrayBuffer(Math.min(BUFFER_LIMIT, before.size));
      let remaining = before.size;
      while (remaining > 0) {
        const length = Math.min(remaining, bytes.byteLength);
        const read = await fileIo.read(reader.fd, bytes, { length });
        if (!Number.isInteger(read) || read <= 0 || read > length) {
          throw new Error(t('app.office.chooseDifferentTarget'));
        }
        await writeExact(copy.fd, new Uint8Array(bytes, 0, read));
        remaining -= read;
      }
      await fileIo.fsync(copy.fd);
      if ((await fileIo.stat(copy.fd)).size !== before.size || !sameContents(before, await fileIo.stat(fd))) {
        throw new Error(t('app.office.chooseDifferentTarget'));
      }
    } finally {
      await fileIo.close(copy);
    }
    return true;
  } finally {
    await fileIo.close(reader);
  }
}

async function syncPickedLength(fd: number, length: number): Promise<void> {
  if ((await fileIo.stat(fd)).size > length) await fileIo.truncate(fd, length);
  await fileIo.fsync(fd);
  if ((await fileIo.stat(fd)).size !== length) throw new Error(t('dialogs.toast.saveFailed'));
}

// The picker grants a single target, so an atomic sibling-file rename is unavailable.
// Reuse the validated descriptor and keep a private original for rollback of replacements.
export async function commitPickedDocument(output: Uint8Array | string, target: PickedDocumentTarget): Promise<boolean> {
  const length = typeof output === 'string' ? (await fileIo.stat(output)).size : output.byteLength;
  if (!Number.isSafeInteger(length) || length <= 0) throw new Error(t('dialogs.toast.saveFailed'));
  const original = target.original;
  if (original !== null && documentKey(target.uri) === documentKey(original.uri)) {
    throw new Error(t('app.office.chooseDifferentTarget'));
  }
  if (target.isCurrent?.() === false) return false;
  const file = await fileIo.open(target.uri, fileIo.OpenMode.CREATE | fileIo.OpenMode.WRITE_ONLY);
  let removeBackup = false;
  try {
    const before = await fileIo.stat(file.fd);
    if (!before.isFile() || !Number.isSafeInteger(before.size) || before.size < 0) {
      throw new Error(t('app.office.chooseDifferentTarget'));
    }
    if (original !== null && original.fileId && original.fileId !== '0' && original.fileId === before.ino.toString()) {
      throw new Error(t('app.office.chooseDifferentTarget'));
    }
    if (before.size > 0) {
      removeBackup = !!target.backupPath;
      if (!await backupDocument(target, file.fd, before)) return false;
    }
    if (target.isCurrent?.() === false) return false;
    try {
      if (typeof output === 'string') await fileIo.copyFile(output, file.fd);
      else await writeExact(file.fd, output);
      await syncPickedLength(file.fd, length);
    } catch (error) {
      try {
        if (before.size > 0) {
          fileIo.lseek(file.fd, 0, fileIo.WhenceType.SEEK_SET);
          await fileIo.copyFile(target.backupPath, file.fd);
        }
        await syncPickedLength(file.fd, before.size);
      } catch {
        // A provider that has lost access may also reject rollback. Retain the sandbox copy.
        removeBackup = false;
        if (before.size > 0) throw new PickedDocumentRecoveryError(target.backupPath, target.name);
      }
      throw error as Error;
    }
    return true;
  } finally {
    try { await fileIo.close(file); }
    finally {
      if (removeBackup) {
        try { await fileIo.unlink(target.backupPath); } catch {}
      }
    }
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
async function writeExact(fd: number, bytes: Uint8Array): Promise<void> {
  let offset = 0;
  let chunkSize = BUFFER_LIMIT;
  while (offset < bytes.byteLength) {
    const length = Math.min(bytes.byteLength - offset, chunkSize);
    const data = bytes.byteOffset === 0 && length === bytes.buffer.byteLength ? bytes.buffer :
      bytes.buffer.slice(bytes.byteOffset + offset, bytes.byteOffset + offset + length);
    const count = await fileIo.write(fd, data as ArrayBuffer);
    if (!Number.isInteger(count) || count <= 0 || count > length) throw new Error(t('dialogs.toast.saveFailed'));
    if (count < length) chunkSize = Math.min(BUFFER_LIMIT, count * 2);
    offset += count;
  }
}

export async function writeDocumentBytes(uri: string, bytes: Uint8Array,
  original: SourceDocument | null = null): Promise<void> {
  if (!bytes.byteLength) throw new Error(t('dialogs.toast.saveFailed'));
  const file = await openDestination(uri, original);
  try {
    await writeExact(file.fd, bytes);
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
