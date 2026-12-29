import { webview } from '@kit.ArkWeb';
import { fileIo } from '@kit.CoreFileKit';
import { image } from '@kit.ImageKit';
import { util } from '@kit.ArkTS';
import { t } from '@inkcanvas/core';
import { coursewareDataFingerprint } from '@inkcanvas/platform';
import { OfficeMatch, OFFICE_SEARCH_BATCH, nativeSlideExcerpt, parseOfficeMatches } from './OfficeSearch';
import { OfficeTextBlock, readWordXml } from './OfficeTextReader';
import { NativePresentation } from './NativePresentation';
import { PdfPlanSize } from './PdfPlanOutput';
import { PdfInkRecord } from './PdfEditableInk';
import { CoursewareJpeg, readCoursewareJpeg } from './OfficePdf';
import { ScanPreview, scanPagesFit } from './PaperScanModel';

import { CHUNK, MAX_DOCUMENT, MAX_FRAME, RENDERER_ORIGIN, RENDERER_ASSETS } from './OfficeContract';
export { OFFICE_RENDERER_URL } from './OfficeContract';

export function officeRendererResource(url: string): WebResourceResponse {
  const response = new WebResourceResponse();
  const name = url.startsWith(RENDERER_ORIGIN) ? url.slice(RENDERER_ORIGIN.length) : '';
  const mime = RENDERER_ASSETS.get(name);
  if (mime !== undefined) {
    response.setResponseData($rawfile('courseware/' + name));
    response.setResponseMimeType(mime);
    if (mime !== 'application/gzip') response.setResponseEncoding('utf-8');
    response.setResponseCode(200);
    response.setReasonMessage('OK');
  } else {
    response.setResponseData('');
    response.setResponseMimeType('text/plain');
    response.setResponseCode(404);
    response.setReasonMessage('Not Found');
  }
  response.setResponseIsReady(true);
  return response;
}

export interface OfficeMedia {
  label: string;
  extension: string;
  audio: boolean;
}

export interface OfficePage {
  bitmap: image.PixelMap;
  notes: string;
  transition: string;
  direction: string;
  duration: number;
  stages: number;
  media: OfficeMedia[];
  layoutDigest?: string;
}

export interface OfficeFirstPage {
  count: number;
  index: number;
  page: OfficePage;
}

export interface WordParagraphs {
  count: number;
  paragraphs: string[];
}

export const MAX_BOARD_PDF_TRANSFER: number = 24 * 1024 * 1024;

interface BoardPdfReply {
  ok?: boolean;
  count?: number;
  base64?: string;
  length?: number;
}

// The static decoder is a last resort for an unavailable WebView/viewer only.
class SlideViewerUnavailable extends Error {
  constructor(message: string) { super(message); }
}

export class OfficePageSource {
  readonly controller = new webview.WebviewController();
  private base64 = new util.Base64Helper();
  private nativeSlides: NativePresentation | null = null;
  private pendingSlides: NativePresentation | null = null;
  private slideRender: Promise<void> = Promise.resolve();
  private revision: number = 0;
  private awaitingCommit: boolean = false;
  private pendingWordPages: number = 0;
  private wordPages: number = 0;

  private async invoke(command: string): Promise<string> {
    return await this.controller.runJavaScript(command);
  }

  private async waitUntilReady(): Promise<void> {
    await this.slideRender;
    for (let attempt = 0; attempt < 100; attempt++) {
      try {
        if (await this.invoke('!!window.courseware') === 'true') return;
      } catch {
        // The ArkWeb component is attached after the surrounding ArkUI state update.
      }
      await new Promise<void>(resolve => { setTimeout(() => resolve(), 65); });
    }
    throw new SlideViewerUnavailable(t('app.office.rendererNotReady'));
  }

  async open(path: string, kind: string, index: number): Promise<OfficeFirstPage> {
    const version = ++this.revision;
    this.awaitingCommit = false;
    this.pendingSlides = null;
    this.pendingWordPages = 0;
    let first: OfficeFirstPage;
    try {
      await this.sendFile(path, version);
      this.requireCurrent(version);
      const request = await this.invoke('courseware.open(' + JSON.stringify(kind) + ',' + index + ')');
      // First open may include inflating and initializing the offline x2t WebAssembly runtime.
      const legacy = kind === 'doc' || kind === 'ppt' || kind === 'pps';
      first = await this.readFirstPage(request, legacy ? 90000 : 60000, kind === 'doc' || kind === 'docx');
    } catch (error) {
      this.requireCurrent(version);
      if (!(error instanceof SlideViewerUnavailable) || (kind !== 'pptx' && kind !== 'ppsx')) throw error as Error;
      // NativePresentation uses readOfficePackage, retaining the 48 MiB file limit and stricter
      // expanded-size checks. Unsupported content, user cancellation and transfer errors never retry.
      const slides = await NativePresentation.open(path);
      this.requireCurrent(version);
      const current = Math.max(0, Math.min(slides.count - 1, index));
      const page = await slides.render(current, 1800);
      first = { count: slides.count, index: current, page: page };
      if (version === this.revision) this.pendingSlides = slides;
    }
    if (version !== this.revision) {
      await first.page.bitmap.release();
      throw new Error(t('app.office.requestNotSubmitted'));
    }
    this.awaitingCommit = true;
    this.pendingWordPages = kind === 'doc' || kind === 'docx' ? first.count : 0;
    return first;
  }

  private requireCurrent(version: number): void {
    if (version >= 0 && version !== this.revision) throw new Error(t('app.office.requestNotSubmitted'));
  }

  private async sendFile(path: string, version: number = -1): Promise<void> {
    await this.waitUntilReady();
    this.requireCurrent(version);
    const file = await fileIo.open(path, fileIo.OpenMode.READ_ONLY);
    try {
      const size = (await fileIo.stat(file.fd)).size;
      if (size <= 0 || size > MAX_DOCUMENT) throw new Error(t('app.office.fileTooLarge'));
      this.requireCurrent(version);
      if (await this.invoke('courseware.begin(' + size + ')') !== 'true') throw new Error(t('dialogs.toast.coursewareOpenFailed'));
      const buffer = new ArrayBuffer(CHUNK);
      for (let offset = 0; offset < size;) {
        const requested = Math.min(CHUNK, size - offset);
        const count = await fileIo.read(file.fd, buffer, { length: requested });
        if (count <= 0 || count > requested) throw new Error(t('app.office.readIncomplete'));
        this.requireCurrent(version);
        const chunk = this.base64.encodeToStringSync(new Uint8Array(buffer, 0, count));
        if (await this.invoke('courseware.append(' + JSON.stringify(chunk) + ')') !== 'true') {
          throw new Error(t('app.office.transferIncomplete'));
        }
        offset += count;
      }
    } finally {
      await fileIo.close(file);
    }
  }

  async readUink(path: string, companion: string = ''): Promise<string> {
    if (companion.length > 0) {
      await this.sendFile(companion);
      await this.receive(await this.invoke('courseware.stageUinkResources()'));
    }
    await this.sendFile(path);
    const request = await this.invoke('courseware.readUink(' + (companion.length > 0) + ')');
    return await this.receive(request, MAX_DOCUMENT);
  }

  async attachmentText(path: string, kind: string): Promise<string> {
    const version = this.revision;
    await this.sendFile(path, version);
    this.requireCurrent(version);
    const id = await this.invoke('courseware.attachmentText(' + JSON.stringify(kind) + ')');
    try {
      const payload = await this.receive(id, 640000, 90000);
      this.requireCurrent(version);
      return JSON.parse(payload) as string;
    } catch (error) {
      if ((error as Error).message === 'Attachment text limit') throw new Error(t('modules.ai.attachments.textLong'));
      throw new Error(t('dialogs.toast.attachmentReadFailed'));
    }
  }

  async writeGgb(model: string): Promise<Uint8Array> {
    await this.waitUntilReady();
    if (!model || model.length > 16000) throw new Error(t('dialogs.toast.saveFailed'));
    const id = await this.invoke('courseware.writeGgb(' + JSON.stringify(model) + ')');
    const bytes = this.base64.decodeSync(JSON.parse(await this.receive(id, 2 * 1024 * 1024)) as string);
    if (bytes.length < 4 || bytes[0] !== 80 || bytes[1] !== 75) throw new Error(t('dialogs.toast.saveFailed'));
    return bytes;
  }

  async readGgb(path: string): Promise<string> {
    await this.sendFile(path);
    return await this.receive(await this.invoke('courseware.readGgb()'));
  }

  async writeUink(text: string): Promise<Uint8Array[]> {
    await this.sendText(text);
    const request = await this.invoke('courseware.writeUink()');
    const payload = JSON.parse(await this.receive(request, 132 * 1024 * 1024)) as string[];
    const files = [this.base64.decodeSync(payload[0])];
    if (payload[1].length > 0) files.push(this.base64.decodeSync(payload[1]));
    return files;
  }

  async readPdfInk(path: string): Promise<PdfInkRecord[]> {
    await this.sendFile(path);
    const request = await this.invoke("courseware.pdfInk('readPages')");
    return JSON.parse(await this.receive(request, 66 * 1024 * 1024)) as PdfInkRecord[];
  }

  async stripPdfInk(indices: number[]): Promise<Uint8Array> {
    const request = await this.invoke('courseware.stripPdfInk(' + JSON.stringify(indices) + ')');
    return this.base64.decodeSync(JSON.parse(await this.receive(request, 72 * 1024 * 1024)) as string);
  }

  async preparePdfPlan(path: string, plan: number[]): Promise<PdfPlanSize[]> {
    await this.sendFile(path);
    const request = await this.invoke("courseware.pdfInk('preparePlanMargins'," + JSON.stringify(plan) + ')');
    return JSON.parse(await this.receive(request)) as PdfPlanSize[];
  }

  async finishPdfPlan(records: string): Promise<Uint8Array> {
    await this.sendFile(records);
    const request = await this.invoke("courseware.pdfInk('stamp')");
    return this.base64.decodeSync(JSON.parse(await this.receive(request, 64 * 1024 * 1024 + 8)) as string);
  }

  async prepareBoardPdfPages(path: string, indices: number[]): Promise<boolean> {
    const version = this.revision;
    await this.sendFile(path, version);
    this.requireCurrent(version);
    const request = await this.invoke("courseware.pdfInk('prepareBoardPages'," + JSON.stringify(indices) + ')');
    const reply = JSON.parse(await this.receive(request, 4096, 60000)) as BoardPdfReply;
    this.requireCurrent(version);
    return reply.ok === true && Number.isInteger(reply.count) && (reply.count ?? 0) > 0;
  }

  async takeBoardPdfPage(index: number, limit: number): Promise<Uint8Array | null> {
    const version = this.revision;
    const cap = Math.min(MAX_BOARD_PDF_TRANSFER, Math.floor(limit));
    if (!Number.isInteger(index) || index < 0 || !Number.isFinite(cap) || cap <= 0) return null;
    const request = await this.invoke('courseware.takeBoardPdfPage(' + index + ',' + cap + ')');
    const output = JSON.parse(await this.receive(request, Math.ceil(cap / 3) * 4 + 4096, 60000)) as BoardPdfReply;
    this.requireCurrent(version);
    const length = output.length ?? 0;
    const encoded = output.base64;
    if (output.ok !== true || !Number.isInteger(length) || length <= 0 || length > cap ||
      typeof encoded !== 'string' || encoded.length !== Math.ceil(length / 3) * 4) return null;
    const bytes = this.base64.decodeSync(encoded);
    return bytes.length === length ? bytes : null;
  }

  async validateBoardPdfPage(bytes: Uint8Array): Promise<boolean> {
    if (bytes.length === 0 || bytes.length > MAX_BOARD_PDF_TRANSFER) return false;
    const version = this.revision;
    await this.waitUntilReady();
    this.requireCurrent(version);
    await this.sendBytes(bytes);
    this.requireCurrent(version);
    const request = await this.invoke("courseware.pdfInk('validateBoardPage',[])");
    const reply = JSON.parse(await this.receive(request, 4096, 60000)) as BoardPdfReply;
    this.requireCurrent(version);
    return reply.ok === true;
  }

  async writePdfInk(path: string, metadata: string): Promise<Uint8Array> {
    await this.sendText(metadata);
    await this.receive(await this.invoke("courseware.pdfInk('stage')"));
    await this.sendFile(path);
    const request = await this.invoke("courseware.pdfInk('write')");
    return this.base64.decodeSync(JSON.parse(await this.receive(request, 72 * 1024 * 1024)) as string);
  }

  private async sendText(text: string): Promise<void> {
    await this.waitUntilReady();
    const bytes = util.TextEncoder.create('utf-8').encodeInto(text);
    await this.sendBytes(bytes);
  }

  private async sendBytes(bytes: Uint8Array): Promise<void> {
    if (await this.invoke('courseware.begin(' + bytes.length + ')') !== 'true') throw new Error(t('app.office.boardDataTooLarge'));
    for (let offset = 0; offset < bytes.length; offset += CHUNK) {
      const base64 = this.base64.encodeToStringSync(bytes.subarray(offset, offset + CHUNK));
      if (await this.invoke('courseware.append(' + JSON.stringify(base64) + ')') !== 'true') throw new Error(t('app.office.boardTransferFailed'));
    }
  }

  async openScan(uri: string): Promise<ScanPreview> {
    await this.sendFile(uri);
    return await this.readScan(await this.invoke('courseware.openScan()'));
  }

  async openScanBytes(bytes: Uint8Array): Promise<ScanPreview> {
    await this.waitUntilReady();
    await this.sendBytes(bytes);
    return await this.readScan(await this.invoke('courseware.openScan()'));
  }

  async renderScan(corners: number[], filter: number, turns: number = 0, mirror: boolean = false): Promise<ScanPreview> {
    const parameters = JSON.stringify(corners) + ',' + filter + ',' + turns + ',' + (mirror ? 'true' : 'false');
    return await this.readScan(await this.invoke('courseware.renderScan(' + parameters + ')'));
  }

  private async sendScanPages(pages: ScanPreview[]): Promise<void> {
    if (!scanPagesFit(pages)) throw new Error(t('modules.other.visualizer.window.imageTooLarge'));
    await this.sendText(JSON.stringify(pages.map((page: ScanPreview) => page.encoded)));
  }

  async compareScans(pages: ScanPreview[]): Promise<ScanPreview> {
    await this.sendScanPages(pages);
    return await this.readScan(await this.invoke('courseware.scanImage(false)'));
  }

  async scanPng(pages: ScanPreview[]): Promise<Uint8Array> {
    await this.sendScanPages(pages);
    const data = JSON.parse(await this.receive(await this.invoke('courseware.scanImage(true)'), 24 * 1024 * 1024)) as Object[];
    return this.base64.decodeSync(data[0] as string);
  }

  async scanPdf(pages: ScanPreview[]): Promise<Uint8Array> {
    await this.sendScanPages(pages);
    const payload = await this.receive(await this.invoke('courseware.scanPdf()'), MAX_DOCUMENT);
    return this.base64.decodeSync(JSON.parse(payload) as string);
  }

  async closeScan(): Promise<void> {
    await this.invoke('courseware.closeScan()');
  }

  private async readScan(id: string): Promise<ScanPreview> {
    const data = JSON.parse(await this.receive(id)) as Object[];
    return { encoded: data[0] as string, width: data[1] as number, height: data[2] as number, corners: data[3] as number[] };
  }

  render(index: number, stage: number = 0): Promise<OfficePage> {
    return this.renderQueuedPage(index, stage, 1800);
  }

  thumbnail(index: number): Promise<OfficePage> {
    return this.renderQueuedPage(index, 2147483647, 240);
  }

  private renderQueuedPage(index: number, stage: number, resolution: number): Promise<OfficePage> {
    const version = this.revision;
    const result = this.slideRender.then(async (): Promise<OfficePage> => {
      this.requireCurrent(version);
      const page = await this.renderPage(index, stage, resolution);
      if (version !== this.revision) {
        await page.bitmap.release();
        throw new Error(t('app.office.requestNotSubmitted'));
      }
      return page;
    });
    this.slideRender = result.then(() => {}, () => {});
    return result;
  }

  /** Lock exports to the last animation stage without replacing the slide on screen. */
  async jpeg(index: number): Promise<CoursewareJpeg> {
    const version = this.revision;
    const result = this.slideRender.then(async (): Promise<CoursewareJpeg> => {
      this.requireCurrent(version);
      let data: Uint8Array;
      if (this.nativeSlides === null) {
        const id = await this.invoke('courseware.page(' + index + ',2147483647,1800)');
        const frame = JSON.parse(await this.receive(id)) as Object[];
        data = this.base64.decodeSync(frame[0] as string);
      } else {
        const page = await this.nativeSlides.render(index, 1800);
        const packer = image.createImagePacker();
        try {
          data = new Uint8Array(await packer.packToData(page.bitmap, { format: 'image/jpeg', quality: 94 }));
        } finally {
          await packer.release();
          await page.bitmap.release();
        }
      }
      this.requireCurrent(version);
      return readCoursewareJpeg(data);
    });
    this.slideRender = result.then(() => {}, () => {});
    return await result;
  }

  async findText(term: string, first: number, count: number): Promise<OfficeMatch[]> {
    if (!term.trim() || term.length > 512 || first < 0 || count < 1 || count > OFFICE_SEARCH_BATCH) {
      throw new Error(t('dialogs.toast.officeTextReadFailed'));
    }
    const version = this.revision;
    const result = this.slideRender.then(async (): Promise<OfficeMatch[]> => {
      this.requireCurrent(version);
      const slides = this.nativeSlides;
      if (slides !== null) {
        const matches: OfficeMatch[] = [];
        for (let page = first; page < first + count; page++) {
          const rows = slides.text(page);
          const excerpt = nativeSlideExcerpt(rows.map((row: OfficeTextBlock) => row.text), term);
          if (excerpt) matches.push({ page: page, excerpt: excerpt });
        }
        return matches;
      }
      const id = await this.invoke('courseware.findText(' + JSON.stringify(term) + ',' + first + ',' + count + ')');
      const payload = await this.receive(id, 48000);
      this.requireCurrent(version);
      return parseOfficeMatches(payload, first, count);
    });
    this.slideRender = result.then(() => {}, () => {});
    return await result;
  }

  async waitForSlideRender(): Promise<void> { await this.slideRender; }

  private async renderPage(index: number, stage: number, resolution: number): Promise<OfficePage> {
    if (this.nativeSlides !== null) return await this.nativeSlides.render(index, resolution);
    const request = await this.invoke('courseware.page(' + index + ',' + stage + ',' + resolution + ')');
    return await this.readPage(JSON.parse(await this.receive(request)) as Object[], this.wordPages > 0 && resolution === 1800);
  }

  async paragraphs(offset: number): Promise<WordParagraphs> {
    const id = await this.invoke('courseware.paragraphs(' + offset + ')');
    const payload = JSON.parse(await this.receive(id)) as Object[];
    return { count: payload[0] as number, paragraphs: payload[1] as string[] };
  }

  private async renderedText(index: number): Promise<string[]> {
    const id = await this.invoke('courseware.textPage(' + index + ')');
    return JSON.parse(await this.receive(id)) as string[];
  }

  async wordText(): Promise<OfficeTextBlock[]> {
    const version = this.revision;
    const pages = this.wordPages;
    let body: OfficeTextBlock[] = [];
    try {
      const id = await this.invoke('courseware.wordXml()');
      const content = JSON.parse(await this.receive(id, 16 * 1024 * 1024)) as string;
      this.requireCurrent(version);
      body = readWordXml(util.TextEncoder.create('utf-8').encodeInto(content));
      // Direct body extraction preserves paragraph styles and manual breaks, but the references
      // to headers, notes and separate drawing parts do not include their displayed text.
      if (body.length > 0 &&
        !/:(txbxContent|pict|drawing|oMath|oMathPara|headerReference|footerReference|footnoteReference|endnoteReference)\b/.test(content)) {
        return body;
      }
    } catch {
      this.requireCurrent(version);
    }
    const styles = new Map<string, OfficeTextBlock>();
    for (const block of body) {
      if (block.style.length > 0 || block.pageBreakBefore) styles.set(block.text.trim(), block);
    }
    const rendered: OfficeTextBlock[] = [];
    let length = 0;
    for (let index = 0; index < pages; index++) {
      let rows: string[] = [];
      try {
        rows = await this.renderedText(index);
      } catch (error) {
        this.requireCurrent(version);
        if (body.length > 0) return body;
        throw error as Error;
      }
      this.requireCurrent(version);
      for (let line = 0; line < rows.length; line++) {
        const text = rows[line];
        length += text.length;
        if (length > 4 * 1024 * 1024 || rendered.length >= 20000) throw new Error('Office 正文超过读取上限');
        const original = styles.get(text.trim());
        rendered.push({ text: text, style: original?.style ?? '',
          pageBreakBefore: (line === 0 && index > 0) || (original?.pageBreakBefore ?? false) });
      }
    }
    return rendered.length > 0 ? rendered : body;
  }

  async presentationText(index: number): Promise<OfficeTextBlock[]> {
    if (this.nativeSlides !== null) return this.nativeSlides.text(index);
    const rows = await this.renderedText(index);
    return rows.map((text: string): OfficeTextBlock => ({ text: text, style: '', pageBreakBefore: false }));
  }

  async editParagraph(index: number, text: string, page: number): Promise<OfficeFirstPage> {
    const id = await this.invoke('courseware.replaceParagraph(' + index + ',' + JSON.stringify(text) + ',' + page + ')');
    const edited = await this.readFirstPage(id, 60000, true);
    this.wordPages = edited.count;
    return edited;
  }

  async media(index: number, choice: number): Promise<Uint8Array> {
    const id = await this.invoke('courseware.media(' + index + ',' + choice + ')');
    return this.base64.decodeSync(JSON.parse(await this.receive(id, 46 * 1024 * 1024)) as string);
  }

  async wordFile(): Promise<Uint8Array> {
    const id = await this.invoke('courseware.wordFile()');
    return this.base64.decodeSync(JSON.parse(await this.receive(id, 66 * 1024 * 1024)) as string);
  }

  async createSlides(text: string): Promise<Uint8Array> {
    await this.waitUntilReady();
    const id = await this.invoke('courseware.createSlides(' + JSON.stringify(text) + ')');
    return this.base64.decodeSync(JSON.parse(await this.receive(id, 12 * 1024 * 1024)) as string);
  }

  async fingerprints(count: number): Promise<Uint8Array[]> {
    const output: Uint8Array[] = [];
    if (this.nativeSlides !== null) {
      for (let index = 0; index < count; index++) output.push(await this.nativeSlides.fingerprint(index));
      return output;
    }
    for (let first = 0; first < count; first += 10) {
      const id = await this.invoke('courseware.fingerprints(' + first + ',10)');
      const rows = JSON.parse(await this.receive(id)) as string[];
      for (const row of rows) output.push(this.base64.decodeSync(row));
    }
    return output;
  }

  private async readFirstPage(id: string, timeoutMs: number, word: boolean): Promise<OfficeFirstPage> {
    const payload = JSON.parse(await this.receive(id, MAX_FRAME, timeoutMs)) as Object[];
    return { count: payload[0] as number, index: payload[1] as number, page: await this.readPage(payload[2] as Object[], word) };
  }

  private async readPage(payload: Object[], word: boolean): Promise<OfficePage> {
    const media = (payload[6] as Object[][]).map((row: Object[]): OfficeMedia =>
      ({ label: row[0] as string, extension: row[1] as string, audio: row[2] as boolean }));
    const bytes = this.base64.decodeSync(payload[0] as string);
    let digest = '';
    // Hash only the rendered Word page. A renamed font or a different line break can move
    // the text under a pen stroke without changing either document bytes or total pages.
    if (word) {
      try { digest = await coursewareDataFingerprint(bytes); } catch {}
    }
    return { bitmap: await this.decode(bytes), layoutDigest: digest, notes: payload[1] as string, transition: payload[2] as string,
      direction: payload[3] as string, duration: payload[4] as number, stages: payload[5] as number, media };
  }

  async commit(): Promise<void> {
    if (!this.awaitingCommit) throw new Error(t('app.office.requestNotSubmitted'));
    const version = this.revision;
    if (this.pendingSlides === null) await this.invoke('courseware.commit()');
    else if (this.nativeSlides === null) await this.closeWebDocument();
    this.requireCurrent(version);
    this.nativeSlides = this.pendingSlides;
    this.wordPages = this.pendingWordPages;
    this.pendingSlides = null;
    this.pendingWordPages = 0;
    this.awaitingCommit = false;
  }

  async discard(): Promise<void> {
    this.revision++;
    this.awaitingCommit = false;
    this.pendingWordPages = 0;
    this.pendingSlides = null;
    try { await this.invoke('courseware.discard()'); } catch {}
  }

  async close(): Promise<void> {
    this.revision++;
    this.awaitingCommit = false;
    this.pendingWordPages = 0;
    this.wordPages = 0;
    await this.slideRender;
    this.nativeSlides = null;
    this.pendingSlides = null;
    await this.closeWebDocument();
  }

  private async closeWebDocument(): Promise<void> {
    try { await this.invoke('courseware.close()'); } catch {}
  }

  private async receive(request: string, limit: number = MAX_FRAME, timeoutMs: number = 24000): Promise<string> {
    if (!/^\d+$/.test(request)) throw new Error(t('app.office.requestNotSubmitted'));
    const deadline = Date.now() + timeoutMs;
    while (Date.now() < deadline) {
      const state = JSON.parse(await this.invoke('courseware.status(' + request + ')')) as string;
      if (state.startsWith('error:viewer:')) throw new SlideViewerUnavailable(state.slice(13) || t('app.office.rendererNotReady'));
      if (state.startsWith('error')) throw new Error(state.slice(6) || t('app.office.corruptOrUnsupported'));
      if (state === 'ok') {
        let payload = '';
        try {
          for (let offset = 0; offset <= limit; offset += CHUNK) {
            // One extra character distinguishes an exact-size result from a truncated oversized result.
            const amount = Math.min(CHUNK, limit + 1 - offset);
            const chunk = JSON.parse(await this.invoke('courseware.take(' + request + ',' + offset + ',' + amount + ')')) as string;
            if (offset + chunk.length > limit) throw new Error(t('app.office.pageImageTooLarge'));
            payload += chunk;
            if (chunk.length < amount) return payload;
          }
          throw new Error(t('app.office.pageImageTooLarge'));
        } finally {
          await this.invoke('courseware.clearResult()');
        }
      }
      await new Promise<void>(resolve => { setTimeout(() => resolve(), 100); });
    }
    throw new Error(t('app.office.renderTimeout'));
  }

  private async decode(bytes: Uint8Array): Promise<image.PixelMap> {
    const source = image.createImageSource(bytes.buffer as ArrayBuffer);
    try { return await source.createPixelMap(); } finally { await source.release(); }
  }
}
