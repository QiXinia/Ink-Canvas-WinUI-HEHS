import { webview } from '@kit.ArkWeb';
import { fileIo } from '@kit.CoreFileKit';
import { image } from '@kit.ImageKit';
import { util } from '@kit.ArkTS';
import { OfficeTextBlock, readWordXml } from './OfficeTextReader';
import { NativePresentation } from './NativePresentation';

const CHUNK = 192 * 1024;
const MAX_DOCUMENT = 48 * 1024 * 1024;
const MAX_FRAME = 8 * 1024 * 1024;

const RENDERER_ORIGIN = 'https://courseware.inkcanvas.invalid/';
export const OFFICE_RENDERER_URL = RENDERER_ORIGIN + 'renderer.html';
const RENDERER_ASSETS: Map<string, string> = new Map([
  ['renderer.html', 'text/html'],
  ['renderer.js', 'text/javascript'],
  ['legacy-office.js', 'text/javascript'],
  ['office-content.js', 'text/javascript'],
  ['jszip.min.js', 'text/javascript'],
  ['pptxgen.bundle.js', 'text/javascript'],
  ['msgpack.min.js', 'text/javascript'],
  ['uink.js', 'text/javascript'],
  ['paper-scan.js', 'text/javascript'],
  ['pdf-lib.min.js', 'text/javascript'],
  ['pdf-editable-ink.js', 'text/javascript'],
  ['ggb-import.js', 'text/javascript'],
  ['chart.umd.js', 'text/javascript'],
  ['pptxviewjs.min.js', 'text/javascript'],
  ['docx-preview.min.js', 'text/javascript'],
  ['html2canvas.min.js', 'text/javascript'],
  ['x2t.js', 'text/javascript'],
  ['x2t.wasm.gz', 'application/gzip']
]);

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

export interface ScanPreview {
  encoded: string;
  width: number;
  height: number;
  corners: number[];
}

export interface PdfInkRecord {
  page: number;
  data: string;
  layers: string;
  contours: string;
}

export class OfficePageSource {
  readonly controller = new webview.WebviewController();
  private base64 = new util.Base64Helper();
  private nativeSlides: NativePresentation | null = null;
  private pendingSlides: NativePresentation | null = null;
  private slideRender: Promise<void> = Promise.resolve();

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
    throw new Error('课件渲染组件未就绪');
  }

  async open(path: string, kind: string, index: number): Promise<OfficeFirstPage> {
    await this.slideRender;
    if (kind === 'pptx' || kind === 'ppsx') {
      try {
        const slides = await NativePresentation.open(path);
        const first = Math.max(0, Math.min(slides.count - 1, index));
        const page = await slides.render(first, 1800);
        this.pendingSlides = slides;
        return { count: slides.count, index: first, page: page };
      } catch {
        // The compatibility renderer handles themes, master graphics, media and animation.
      }
    }
    await this.sendFile(path);
    const request = await this.invoke('courseware.open(' + JSON.stringify(kind) + ',' + index + ')');
    return await this.readFirstPage(request);
  }

  private async sendFile(path: string): Promise<void> {
    await this.waitUntilReady();
    const file = await fileIo.open(path, fileIo.OpenMode.READ_ONLY);
    try {
      const size = (await fileIo.stat(file.fd)).size;
      if (size <= 0 || size > MAX_DOCUMENT) throw new Error('应用内课件大小上限为 48 MB');
      if (await this.invoke('courseware.begin(' + size + ')') !== 'true') throw new Error('无法加载课件');
      const buffer = new ArrayBuffer(CHUNK);
      for (let offset = 0; offset < size;) {
        const count = await fileIo.read(file.fd, buffer, { offset: offset, length: Math.min(CHUNK, size - offset) });
        if (count <= 0) throw new Error('课件读取不完整');
        const chunk = this.base64.encodeToStringSync(new Uint8Array(buffer, 0, count));
        if (await this.invoke('courseware.append(' + JSON.stringify(chunk) + ')') !== 'true') {
          throw new Error('课件传输不完整');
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
    const request = await this.invoke("courseware.pdfInk('read')");
    return JSON.parse(await this.receive(request, 66 * 1024 * 1024)) as PdfInkRecord[];
  }

  async stripPdfInk(indices: number[]): Promise<Uint8Array> {
    const request = await this.invoke('courseware.stripPdfInk(' + JSON.stringify(indices) + ')');
    return this.base64.decodeSync(JSON.parse(await this.receive(request, 72 * 1024 * 1024)) as string);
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
    if (await this.invoke('courseware.begin(' + bytes.length + ')') !== 'true') throw new Error('画板数据过大');
    for (let offset = 0; offset < bytes.length; offset += CHUNK) {
      const base64 = this.base64.encodeToStringSync(bytes.subarray(offset, offset + CHUNK));
      if (await this.invoke('courseware.append(' + JSON.stringify(base64) + ')') !== 'true') throw new Error('画板传输失败');
    }
  }

  async openScan(uri: string): Promise<ScanPreview> {
    await this.sendFile(uri);
    return await this.readScan(await this.invoke('courseware.openScan()'));
  }

  async renderScan(corners: number[], filter: number): Promise<ScanPreview> {
    return await this.readScan(await this.invoke('courseware.renderScan(' + JSON.stringify(corners) + ',' + filter + ')'));
  }

  async closeScan(): Promise<void> {
    await this.invoke('courseware.closeScan()');
  }

  private async readScan(id: string): Promise<ScanPreview> {
    const data = JSON.parse(await this.receive(id)) as Object[];
    return { encoded: data[0] as string, width: data[1] as number, height: data[2] as number, corners: data[3] as number[] };
  }

  async render(index: number, stage: number = 0): Promise<OfficePage> {
    const result = this.slideRender.then(() => this.renderPage(index, stage, 1800));
    this.slideRender = result.then(() => {}, () => {});
    return await result;
  }

  async thumbnail(index: number): Promise<OfficePage> {
    const result = this.slideRender.then(() => this.renderPage(index, 0, 240));
    this.slideRender = result.then(() => {}, () => {});
    return await result;
  }

  async waitForSlideRender(): Promise<void> { await this.slideRender; }

  private async renderPage(index: number, stage: number, resolution: number): Promise<OfficePage> {
    if (this.nativeSlides !== null) return await this.nativeSlides.render(index, resolution);
    const request = await this.invoke('courseware.page(' + index + ',' + stage + ')');
    return await this.readPage(JSON.parse(await this.receive(request)) as Object[]);
  }

  async paragraphs(offset: number): Promise<WordParagraphs> {
    const id = await this.invoke('courseware.paragraphs(' + offset + ')');
    const payload = JSON.parse(await this.receive(id)) as Object[];
    return { count: payload[0] as number, paragraphs: payload[1] as string[] };
  }

  async wordText(): Promise<OfficeTextBlock[]> {
    const id = await this.invoke('courseware.wordXml()');
    const content = JSON.parse(await this.receive(id, 16 * 1024 * 1024)) as string;
    return readWordXml(util.TextEncoder.create('utf-8').encodeInto(content));
  }

  async presentationText(index: number): Promise<OfficeTextBlock[]> {
    if (this.nativeSlides !== null) return this.nativeSlides.text(index);
    const id = await this.invoke('courseware.textPage(' + index + ')');
    const rows = JSON.parse(await this.receive(id)) as string[];
    return rows.map((text: string): OfficeTextBlock => ({ text: text, style: '', pageBreakBefore: false }));
  }

  async editParagraph(index: number, text: string, page: number): Promise<OfficeFirstPage> {
    const id = await this.invoke('courseware.replaceParagraph(' + index + ',' + JSON.stringify(text) + ',' + page + ')');
    return await this.readFirstPage(id);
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

  private async readFirstPage(id: string): Promise<OfficeFirstPage> {
    const payload = JSON.parse(await this.receive(id)) as Object[];
    return { count: payload[0] as number, index: payload[1] as number, page: await this.readPage(payload[2] as Object[]) };
  }

  private async readPage(payload: Object[]): Promise<OfficePage> {
    const media = (payload[6] as Object[][]).map((row: Object[]): OfficeMedia =>
      ({ label: row[0] as string, extension: row[1] as string, audio: row[2] as boolean }));
    return { bitmap: await this.decode(payload[0] as string), notes: payload[1] as string, transition: payload[2] as string,
      direction: payload[3] as string, duration: payload[4] as number, stages: payload[5] as number, media };
  }

  async commit(): Promise<void> {
    if (this.pendingSlides === null) await this.invoke('courseware.commit()');
    else if (this.nativeSlides === null) await this.closeWebDocument();
    this.nativeSlides = this.pendingSlides;
    this.pendingSlides = null;
  }

  async discard(): Promise<void> {
    this.pendingSlides = null;
    try { await this.invoke('courseware.discard()'); } catch {}
  }

  async close(): Promise<void> {
    await this.slideRender;
    this.nativeSlides = null;
    this.pendingSlides = null;
    await this.closeWebDocument();
  }

  private async closeWebDocument(): Promise<void> {
    try { await this.invoke('courseware.close()'); } catch {}
  }

  private async receive(request: string, limit: number = MAX_FRAME): Promise<string> {
    if (!/^\d+$/.test(request)) throw new Error('请求未提交');
    for (let poll = 0; poll < 240; poll++) {
      const state = JSON.parse(await this.invoke('courseware.status(' + request + ')')) as string;
      if (state.startsWith('error')) throw new Error(state.slice(6) || '文件损坏或此格式暂不可渲染');
      if (state === 'ok') {
        let payload = '';
        try {
          for (let offset = 0; offset < limit; offset += CHUNK) {
            const chunk = JSON.parse(await this.invoke('courseware.take(' + request + ',' + offset + ',' + CHUNK + ')')) as string;
            payload += chunk;
            if (chunk.length < CHUNK) return payload;
          }
          throw new Error('页面图像超过大小上限');
        } finally {
          await this.invoke('courseware.clearResult()');
        }
      }
      await new Promise<void>(resolve => { setTimeout(() => resolve(), 100); });
    }
    throw new Error('课件渲染超时');
  }

  private async decode(encoded: string): Promise<image.PixelMap> {
    const bytes = this.base64.decodeSync(encoded);
    const source = image.createImageSource(bytes.buffer as ArrayBuffer);
    try { return await source.createPixelMap(); } finally { await source.release(); }
  }
}
