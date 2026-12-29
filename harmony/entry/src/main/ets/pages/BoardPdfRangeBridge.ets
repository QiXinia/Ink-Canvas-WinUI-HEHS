import { webview } from '@kit.ArkWeb';
import { util } from '@kit.ArkTS';
import { pdfResourceType } from './LocalPdfSource';
import { CHUNK, MAX_PDF_DOCUMENT, MAX_PDF_PAGES } from './OfficeContract';
import { MAX_BOARD_PDF_TRANSFER } from './OfficePdf';
import { BOARD_PDF_ORIGIN, PdfLocalRanges } from './PdfLocalRanges';

export const BOARD_PDF_URL = BOARD_PDF_ORIGIN + 'board.html';
const METADATA_LIMIT = 256;
const READY_TIMEOUT = 6500;
const REQUEST_TIMEOUT = 90000;
const TRANSFER_TIMEOUT = 30000;

type SessionActive = () => boolean;

interface BoardRangeSession {
  id: string;
  selected: Set<number>;
  active: SessionActive;
  ready: boolean;
  serial: number;
}

export interface BoardPdfRangePage {
  readonly size: number;
}

interface BoardRangeOpenArgs {
  id: string;
  length: number;
  indices: number[];
}

interface BoardRangePageArgs {
  index: number;
  turns: number;
  limit: number;
}

interface BoardRangeOpenReply {
  status: string;
  count: number;
}

export class BoardPdfRangeBridge {
  readonly controller = new webview.WebviewController();
  private readonly ranges = new PdfLocalRanges(true);
  private readonly base64 = new util.Base64Helper();
  private session: BoardRangeSession | null = null;
  private transfer: BoardPdfRangePage | null = null;
  private busy = false;

  resource(url: string, method: string, main: boolean): WebResourceResponse {
    let path = '';
    let type = '';
    if (method === 'GET' && url.startsWith(BOARD_PDF_ORIGIN)) {
      const name = url.slice(BOARD_PDF_ORIGIN.length);
      if (main && url === BOARD_PDF_URL) {
        path = 'pdf-fallback/board.html';
        type = 'text/html';
      } else if (!main) {
        const session = this.session;
        const range = session !== null && this.current(session) ? this.ranges.resource(url, method) : null;
        if (range !== null) return range;
        if (name === 'pdf-lib.min.js' || name === 'pdf-editable-ink.js') {
          path = 'courseware/' + name;
          type = 'text/javascript';
        } else {
          type = pdfResourceType(name);
          if (type) path = 'pdf-fallback/' + name;
        }
      }
    }
    const response = new WebResourceResponse();
    if (path) {
      response.setResponseData($rawfile(path));
      response.setResponseMimeType(type);
      if (type.startsWith('text/')) response.setResponseEncoding('utf-8');
      response.setResponseCode(200);
      response.setReasonMessage('OK');
    } else {
      response.setResponseData('');
      response.setResponseMimeType('text/plain');
      response.setResponseCode(404);
      response.setReasonMessage('Not Found');
    }
    response.setResponseHeader([{ headerKey: 'X-Content-Type-Options', headerValue: 'nosniff' }]);
    response.setResponseIsReady(true);
    return response;
  }

  async open(path: string, directory: string, indices: number[], count: number, length: number,
    active: SessionActive): Promise<boolean> {
    if (this.session !== null || !active() || !Number.isSafeInteger(length) || length < 1 || length > MAX_PDF_DOCUMENT ||
      !Number.isSafeInteger(count) || count < 1 || count > MAX_PDF_PAGES || !indices.length || indices.length > count ||
      indices.some((index: number): boolean => !Number.isSafeInteger(index) || index < 0 || index >= count)) return false;
    const selected = new Set<number>(indices);
    if (selected.size !== indices.length) return false;
    const id = util.generateRandomUUID();
    const session: BoardRangeSession = { id: id, selected: selected, active: active, ready: false, serial: 0 };
    this.session = session;
    try {
      if (this.ranges.register(id, path, directory) !== length) return false;
      const deadline = Date.now() + READY_TIMEOUT;
      while (this.current(session) && Date.now() < deadline) {
        const ready = await this.evaluate(session,
          '!!window.pdfReader && typeof window.pdfEditableInk?.buildBoardPage === "function"').catch(() => 'false');
        if (ready === 'true') {
          const args: BoardRangeOpenArgs = { id: id, length: length, indices: Array.from(selected) };
          const reply = JSON.parse(await this.request(session, 'openBoardRange', JSON.stringify(args))) as BoardRangeOpenReply;
          session.ready = this.current(session) && reply?.status === 'opened' && reply.count === count;
          return session.ready;
        }
        await this.pause();
      }
      return false;
    } catch {
      return false;
    } finally {
      if (this.session === session) {
        if (!session.ready) this.close();
        else this.clearResult(session);
      }
    }
  }

  async page(index: number, turns: number, limit: number): Promise<BoardPdfRangePage | null> {
    const session = this.session;
    if (session === null || !session.ready || !this.current(session) || this.busy || this.transfer !== null ||
      !session.selected.has(index) || !Number.isSafeInteger(turns) || turns < 0 || turns > 3 ||
      !Number.isSafeInteger(limit) || limit < 1 || limit > MAX_BOARD_PDF_TRANSFER) return null;
    this.busy = true;
    try {
      const args: BoardRangePageArgs = { index: index, turns: turns, limit: limit };
      const reply = JSON.parse(await this.request(session, 'boardPage', JSON.stringify(args))) as BoardPdfRangePage;
      if (!this.current(session) || !Number.isSafeInteger(reply?.size) || reply.size < 1 || reply.size > limit) return null;
      this.transfer = { size: reply.size };
      return this.transfer;
    } catch {
      return null;
    } finally {
      if (this.session === session) {
        this.busy = false;
        if (this.transfer === null) this.clearResult(session);
      }
    }
  }

  async take(page: BoardPdfRangePage): Promise<Uint8Array | null> {
    const session = this.session;
    if (session === null || !this.current(session) || this.transfer !== page || this.busy) return null;
    this.busy = true;
    const serial = session.serial;
    const deadline = Date.now() + TRANSFER_TIMEOUT;
    try {
      const bytes = new Uint8Array(page.size);
      for (let offset = 0; offset < bytes.length; offset += CHUNK) {
        if (!this.current(session) || this.transfer !== page || Date.now() >= deadline) return null;
        const length = Math.min(CHUNK, bytes.length - offset);
        const result = await this.evaluate(session, `pdfReader.takeBytes(${serial},${offset},${length})`);
        const chunk = JSON.parse(result) as string;
        if (typeof chunk !== 'string' || chunk.length !== Math.ceil(length / 3) * 4 ||
          !/^[A-Za-z0-9+/]+={0,2}$/.test(chunk)) return null;
        const decoded = this.base64.decodeSync(chunk);
        if (decoded.byteLength !== length || this.transfer !== page) return null;
        bytes.set(decoded, offset);
      }
      return this.current(session) ? bytes : null;
    } catch {
      return null;
    } finally {
      if (this.session === session) this.busy = false;
      this.release(page);
    }
  }

  release(page: BoardPdfRangePage): void {
    if (this.transfer !== page) return;
    this.transfer = null;
    if (this.session !== null) this.clearResult(this.session);
  }

  close(): void {
    const session = this.session;
    if (session === null) return;
    this.session = null;
    this.transfer = null;
    this.busy = false;
    this.ranges.unregister(session.id);
    const serial = session.serial;
    session.serial = 0;
    const script = `if (window.pdfReader) { pdfReader.clear(${serial}); pdfReader.start('close',${JSON.stringify(session.id)},null); }`;
    this.discard(script);
  }

  private clearResult(session: BoardRangeSession): void {
    const serial = session.serial;
    session.serial = 0;
    if (serial > 0) this.discard(`pdfReader.clear(${serial})`);
  }

  private discard(script: string): void {
    try { void this.controller.runJavaScript(script).catch(() => ''); } catch {}
  }

  private current(session: BoardRangeSession): boolean {
    return this.session === session && session.active();
  }

  private async request(session: BoardRangeSession, operation: string, args: string): Promise<string> {
    const handle = await this.evaluate(session, `pdfReader.start(${JSON.stringify(operation)},${JSON.stringify(session.id)},${args})`);
    const serial = Number(handle);
    if (!/^[1-9]\d{0,15}$/.test(handle) || !Number.isSafeInteger(serial)) throw new Error('PDF board request rejected');
    session.serial = serial;
    const deadline = Date.now() + REQUEST_TIMEOUT;
    while (Date.now() < deadline) {
      const reply = await this.evaluate(session, `pdfReader.status(${serial})`);
      if (reply === '"ok"') {
        const result = await this.evaluate(session, `pdfReader.take(${serial},0,${METADATA_LIMIT + 1})`);
        const metadata = JSON.parse(result) as string;
        if (typeof metadata === 'string' && metadata.length <= METADATA_LIMIT) return metadata;
        break;
      }
      if (reply !== '"pending"') break;
      await this.pause();
    }
    throw new Error('PDF board request incomplete');
  }

  private evaluate(session: BoardRangeSession, script: string): Promise<string> {
    if (!this.current(session)) return Promise.reject(new Error('PDF board request closed'));
    return new Promise<string>((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error('PDF board bridge timeout')), 2000);
      this.controller.runJavaScript(script).then(result => {
        if (this.current(session)) resolve(result);
        else reject(new Error('PDF board request closed'));
      }, (error: Error) => reject(error)).finally(() => clearTimeout(timer));
    });
  }

  private pause(): Promise<void> {
    return new Promise<void>(resolve => { setTimeout(resolve, 60); });
  }
}
