import { fileIo } from '@kit.CoreFileKit';
import { MAX_PDF_DOCUMENT } from './OfficeContract';

export const PDF_READER_ORIGIN = 'https://pdf.inkcanvas.invalid/';
export const BOARD_PDF_ORIGIN = 'https://board-pdf.inkcanvas.invalid/';
export const MAX_PDF_RANGE = 512 * 1024;
const UUID = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
const PDF_FILE = /^(?:courseware-[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\.pdf(?:\.editable\.pdf)?|annotated-[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\.pdf)$/i;
const RANGE_PATH = /^([0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12})\/(0|[1-9]\d{0,8})\/([1-9]\d{0,5})$/i;

interface PdfRangeFile {
  file: fileIo.File;
  length: number;
  path: string;
}

export interface PdfRangeRequest {
  id: string;
  offset: number;
  length: number;
}

export function parsePdfRangeRequest(path: string): PdfRangeRequest | null {
  const match = RANGE_PATH.exec(path);
  if (match === null) return null;
  return { id: match[1], offset: Number(match[2]), length: Number(match[3]) };
}

export class PdfLocalRanges {
  private files: Map<string, PdfRangeFile> = new Map();
  private readonly endpoint: string;

  constructor(boardOnly: boolean = false) {
    this.endpoint = (boardOnly ? BOARD_PDF_ORIGIN : PDF_READER_ORIGIN) + 'source/';
  }

  register(id: string, path: string, sandboxDirectory: string): number {
    const root = sandboxDirectory.endsWith('/') ? sandboxDirectory : sandboxDirectory + '/';
    if (!sandboxDirectory.startsWith('/') || !path.startsWith(root) || !PDF_FILE.test(path.slice(root.length)) ||
      !UUID.test(id) || this.files.has(id)) {
      throw new Error('Invalid PDF range registration');
    }
    const stat = fileIo.lstatSync(path);
    if (!stat.isFile() || !Number.isSafeInteger(stat.size) || stat.size <= 0 || stat.size > MAX_PDF_DOCUMENT) {
      throw new Error('Invalid PDF range file');
    }
    const file = fileIo.openSync(path, fileIo.OpenMode.READ_ONLY);
    try {
      const opened = fileIo.statSync(file.fd);
      if (!opened.isFile() || opened.ino !== stat.ino || opened.size !== stat.size) {
        throw new Error('PDF range file changed');
      }
      this.files.set(id, { file: file, length: opened.size, path: path });
      return opened.size;
    } catch (error) {
      fileIo.closeSync(file);
      throw error as Error;
    }
  }

  unregister(id: string): void {
    const entry = this.files.get(id);
    if (entry === undefined) return;
    this.files.delete(id);
    try { fileIo.closeSync(entry.file); } catch {}
  }

  async copySource(id: string, path: string, length: number): Promise<void> {
    const entry = this.files.get(id);
    if (entry === undefined || entry.length !== length) throw new Error('Invalid PDF source length');
    // Reopen the staged file for copying. Range reads keep their own file position.
    await fileIo.copyFile(entry.path, path);
    if (fileIo.statSync(path).size !== length) throw new Error('Incomplete PDF source copy');
  }

  resource(url: string, method: string = 'GET'): WebResourceResponse | null {
    if (!url.startsWith(this.endpoint)) return null;
    const range = parsePdfRangeRequest(url.slice(this.endpoint.length));
    if (method !== 'GET' || range === null) return this.response(404, 'Not Found');
    const entry = this.files.get(range.id);
    if (entry === undefined) return this.response(404, 'Not Found');
    if (range.length > MAX_PDF_RANGE || range.offset > entry.length - range.length) {
      return this.response(416, 'Range Not Satisfiable');
    }
    try {
      return this.response(200, 'OK', this.read(entry.file.fd, range.offset, range.length));
    } catch {
      return this.response(500, 'Cannot read PDF range');
    }
  }

  private read(fd: number, offset: number, length: number): ArrayBuffer {
    if (fileIo.lseek(fd, offset, fileIo.WhenceType.SEEK_SET) !== offset) {
      throw new Error('Cannot seek to PDF range');
    }
    const original = new ArrayBuffer(length);
    let received = fileIo.readSync(fd, original);
    if (received === length) return original;
    if (received <= 0 || received > length) throw new Error('Incomplete PDF range');
    const bytes = new Uint8Array(original);
    while (received < length) {
      const rest = new ArrayBuffer(length - received);
      const count = fileIo.readSync(fd, rest);
      if (count <= 0 || count > rest.byteLength) throw new Error('Incomplete PDF range');
      bytes.set(new Uint8Array(rest, 0, count), received);
      received += count;
    }
    return original;
  }

  private response(status: number, reason: string, data?: ArrayBuffer): WebResourceResponse {
    const response = new WebResourceResponse();
    response.setResponseCode(status);
    response.setReasonMessage(reason);
    response.setResponseMimeType(data === undefined ? 'text/plain' : 'application/octet-stream');
    if (data === undefined) response.setResponseData('');
    else response.setResponseData(data);
    response.setResponseHeader([{ headerKey: 'Cache-Control', headerValue: 'no-store' }]);
    response.setResponseIsReady(true);
    return response;
  }
}
