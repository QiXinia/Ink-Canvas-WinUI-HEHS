import { common } from '@kit.AbilityKit';
import { image } from '@kit.ImageKit';
import { fileIo } from '@kit.CoreFileKit';
import { util } from '@kit.ArkTS';
import { InkPoint, InkStroke, InkColor, Matrix3x2, StrokeAttributes, TaperKind } from '@inkcanvas/core';
import { CoursewareSession } from '@inkcanvas/features';
import { PdfPageSource, PdfOpenResult } from '@inkcanvas/platform';
import { OfficePageSource, OfficePage } from './OfficePageSource';
import { OfficeTextBlock } from './OfficeTextReader';
import { writeOfficePdf } from './OfficeOutput';
import { restorePdfInk, transformPdfInk } from './PdfEditableInk';
import { EDGE, Frame, PageMetrics, frame, layoutF1, measure, passed } from './ProbeMetrics';
import { NAMES } from './ProbeIdentity';

interface ReferencePage {
  image: string;
  text: string;
  aspect: number;
}

export interface ProbeInput {
  name: string;
  token: string;
  pages: ReferencePage[];
}

export class ProbeResult {
  type: string = 'case';
  index: number = 0;
  name: string = '';
  stage: string = 'input';
  expected: number = 0;
  received: number = 0;
  elapsedMs: number = 0;
  legacy: boolean = false;
  arkWeb: boolean = false;
  token: boolean = false;
  search: boolean = false;
  thumbnail: boolean = false;
  returned: boolean = false;
  pdfBytes: number = 0;
  pdfPages: number = 0;
  inkPages: number = 0;
  pages: PageMetrics[] = [];
  passed: boolean = false;
  error?: string;
}

function check(ok: boolean): void {
  if (!ok) throw new Error('probe-check');
}

function toArrayBuffer(data: Uint8Array): ArrayBuffer {
  return data.buffer.slice(data.byteOffset, data.byteOffset + data.byteLength) as ArrayBuffer;
}

function writeInput(path: string, data: Uint8Array): void {
  check(data.length > 0 && data.length < 1024 * 1024);
  const file = fileIo.openSync(path, fileIo.OpenMode.WRITE_ONLY | fileIo.OpenMode.CREATE | fileIo.OpenMode.TRUNC);
  try {
    check(fileIo.writeSync(file.fd, toArrayBuffer(data)) === data.length);
  } finally {
    fileIo.closeSync(file);
  }
}

// Only files created by this run inside the test application's cache are removed.
function removeInput(path: string): void {
  if (fileIo.accessSync(path)) fileIo.unlinkSync(path);
}

async function bitmapFrame(bitmap: image.PixelMap): Promise<Frame> {
  const info = await bitmap.getImageInfo();
  const width = info.size.width;
  const height = info.size.height;
  check(width > 0 && height > 0 && width <= 8192 && height <= 8192);
  const sample = await bitmap.createScaledPixelMap((EDGE + 0.01) / width, (EDGE + 0.01) / height,
    image.AntiAliasingLevel.LOW);
  try {
    const small = await sample.getImageInfo();
    check(small.size.width === EDGE && small.size.height === EDGE);
    let order = '';
    if (small.pixelFormat === image.PixelMapFormat.RGBA_8888) order = 'RGBA';
    if (small.pixelFormat === image.PixelMapFormat.BGRA_8888) order = 'BGRA';
    if (small.pixelFormat === image.PixelMapFormat.ARGB_8888) order = 'ARGB';
    check(order !== '');
    const bytes = new ArrayBuffer(sample.getPixelBytesNumber());
    await sample.readPixelsToBuffer(bytes);
    const stride = bytes.byteLength === EDGE * EDGE * 4 ? EDGE * 4 : sample.getBytesNumberPerRow();
    return frame(width, height, new Uint8Array(bytes), stride, order,
      small.alphaType === image.AlphaType.OPAQUE, small.alphaType === image.AlphaType.PREMUL);
  } finally {
    await sample.release();
  }
}

async function reference(ctx: common.UIAbilityContext, name: string): Promise<Frame> {
  const data = await ctx.resourceManager.getRawFileContent('office-device/' + name);
  const source = image.createImageSource(toArrayBuffer(data));
  try {
    const map = await source.createPixelMap({ desiredPixelFormat: image.PixelMapFormat.RGBA_8888 });
    try { return await bitmapFrame(map); } finally { await map.release(); }
  } finally { await source.release(); }
}

async function finalFrame(source: OfficePageSource, page: OfficePage, index: number): Promise<Frame> {
  const stages = page.stages;
  if (stages === 0) {
    try { return await bitmapFrame(page.bitmap); } finally { await page.bitmap.release(); }
  }
  await page.bitmap.release();
  const last = await source.render(index, stages);
  try { return await bitmapFrame(last.bitmap); } finally { await last.bitmap.release(); }
}

// A native slide fallback cannot satisfy this test. Query the public bridge after commit
// and require a live first page inside ArkWeb before collecting the production metrics.
async function arkWebHasPage(source: OfficePageSource): Promise<boolean> {
  const id = await source.controller.runJavaScript('courseware.textPage(0)');
  if (!/^\d+$/.test(id)) return false;
  try {
    for (let i = 0; i < 100; i++) {
      const status = JSON.parse(await source.controller.runJavaScript('courseware.status(' + id + ')')) as string;
      if (status === 'ok') return true;
      if (status.length > 0) return false;
      await new Promise<void>(resolve => { setTimeout(() => resolve(), 50); });
    }
    return false;
  } finally {
    await source.controller.runJavaScript('courseware.clearResult()');
  }
}

// presentationText forwards to courseware.textPage for Word as well as slides.
async function pageText(source: OfficePageSource, page: number): Promise<string> {
  const blocks = await source.presentationText(page);
  return blocks.map((block: OfficeTextBlock): string => block.text).join(' ');
}

function sample(page: number): InkStroke {
  const y = 74 + 9 * page;
  const style = new StrokeAttributes();
  style.BaseWidth = 6;
  style.TaperKind = TaperKind.None;
  style.Color = InkColor.fromPackedArgb(0xffb32154);
  const stroke = new InkStroke(style);
  stroke.FileId = 'g' + (page + 1).toString(16).padStart(32, '0');
  stroke.InkLayerIndex = 1 + page % 3;
  stroke.LayerOrder = page;
  stroke.restorePoints([
    new InkPoint(160, y, 0.4, 6, 0, 9, -7, true),
    new InkPoint(216, y + 8, 0.8, 6, 9, 12, 5, true),
    new InkPoint(371, y, 0.6, 6, 21, 8, 3, true)
  ]);
  stroke.complete();
  return stroke;
}

function checkStroke(expected: InkStroke, actual: InkStroke): void {
  check(actual.FileId === expected.FileId && actual.LayerOrder === expected.LayerOrder &&
    actual.InkLayerIndex === expected.InkLayerIndex && actual.Attributes.Color.equals(expected.Attributes.Color) &&
    actual.Count === expected.Count && Math.abs(actual.Attributes.BaseWidth - expected.Attributes.BaseWidth) < 0.02);
  for (let i = 0; i < actual.Count; i++) {
    const a = expected.Points[i];
    const b = actual.Points[i];
    check(Math.hypot(a.X - b.X, a.Y - b.Y) < 0.2 && Math.abs(a.Pressure - b.Pressure) < 0.001 &&
      b.HasPressure && a.TimeMs === b.TimeMs && Math.abs(a.TiltX - b.TiltX) < 0.01 &&
      Math.abs(a.TiltY - b.TiltY) < 0.01);
  }
}

function decode(text: string): Uint8Array {
  return text.length > 0 ? new util.Base64Helper().decodeSync(text) : new Uint8Array(0);
}

async function verifyPdf(source: OfficePageSource, path: string, frames: Frame[], row: ProbeResult): Promise<void> {
  row.stage = 'pdf-write';
  const session = new CoursewareSession();
  session.open(frames.length);
  const order: number[] = [];
  for (let page = 0; page < frames.length; page++) {
    session.pageDocument(page).add(sample(page));
    order.push(page);
  }
  check(await writeOfficePdf(path, source, session, order, [], false, (): boolean => true));
  row.pdfBytes = fileIo.statSync(path).size;
  check(row.pdfBytes > 0);
  row.stage = 'pdf-render';
  const pdf = new PdfPageSource();
  const widths: number[] = [];
  try {
    check(pdf.open(path) === PdfOpenResult.Opened && pdf.PageCount === frames.length);
    for (let i = 0; i < frames.length; i++) {
      const bitmap = pdf.renderPage(i);
      if (bitmap === null) throw new Error('pdf-render');
      try {
        const actual = await bitmapFrame(bitmap);
        row.pages[i].pdfLayout = layoutF1(frames[i], actual);
        check(actual.printed > 0);
        widths.push(pdf.pageSize(i)[0]);
        row.pdfPages++;
      } finally { await bitmap.release(); }
    }
  } finally { pdf.close(); }

  row.stage = 'ink-read';
  const records = await source.readPdfInk(path);
  check(records.length === frames.length);
  const seen = new Set<number>();
  for (const item of records) {
    check(Number.isInteger(item.page) && item.page >= 0 && item.page < frames.length &&
      !seen.has(item.page) && widths[item.page] > 0);
    const restored = restorePdfInk(decode(item.data), decode(item.layers), decode(item.contours));
    check(restored.length === 1);
    // PdfPageSource.pageSize returns PDF points. Use the editor's 1000-unit paper width.
    const scale = 1000 / (widths[item.page] * 96 / 72);
    checkStroke(sample(item.page), transformPdfInk(restored[0], new Matrix3x2(scale, 0, 0, scale, 0, 0)));
    seen.add(item.page);
    row.inkPages++;
  }
}

export async function runCase(ctx: common.UIAbilityContext, source: OfficePageSource, item: ProbeInput,
  index: number, run: string): Promise<ProbeResult> {
  const row = new ProbeResult();
  row.index = index;
  row.name = item.name;
  row.expected = item.pages.length;
  const start = Date.now();
  const document = ctx.cacheDir + '/probe-' + run + '-' + index + '.bin';
  const pdf = ctx.cacheDir + '/probe-' + run + '-' + index + '.pdf';
  try {
    check(item.name === NAMES[index] && item.pages.length >= 1 && item.pages.length <= 4);
    const kind = item.name.slice(item.name.lastIndexOf('.') + 1);
    row.legacy = kind === 'doc' || kind === 'ppt';
    writeInput(document, await ctx.resourceManager.getRawFileContent('office-device/' + item.name));
    row.stage = 'open';
    const first = await source.open(document, kind, 0);
    row.received = first.count;
    let handedOff = false;
    const frames: Frame[] = [];
    try {
      check(first.index === 0 && first.count === row.expected);
      row.stage = 'commit';
      await source.commit();
      row.stage = 'arkweb';
      row.arkWeb = await arkWebHasPage(source);
      check(row.arkWeb);
      for (let page = 0; page < first.count; page++) {
        row.stage = 'page-' + page;
        const rendered = page === 0 ? first.page : await source.render(page);
        handedOff = true;
        const actual = await finalFrame(source, rendered, page);
        frames.push(actual);
        const expected = item.pages[page];
        check(expected.image === item.name + '-' + page + '.png');
        const benchmark = await reference(ctx, expected.image);
        row.stage = 'text-' + page;
        const text = await pageText(source, page);
        row.token = row.token || text.includes(item.token);
        row.pages.push(measure(benchmark, actual, expected.text, text, expected.aspect));
      }
    } finally {
      if (!handedOff) await first.page.bitmap.release();
    }
    row.stage = 'search';
    row.search = (await source.findText(item.token, 0, row.expected)).length > 0;
    row.stage = 'thumbnail';
    const thumb = await source.thumbnail(row.expected - 1);
    try { row.thumbnail = (await bitmapFrame(thumb.bitmap)).printed > 0; } finally { await thumb.bitmap.release(); }
    row.stage = 'return';
    if (row.expected > 1) {
      const home = await source.render(0);
      await home.bitmap.release();
    }
    row.returned = (await pageText(source, 0)).includes(item.token);
    await verifyPdf(source, pdf, frames, row);
    row.stage = 'complete';
    row.passed = row.arkWeb && row.returned && row.token && row.search && row.thumbnail &&
      row.pdfPages === row.expected && row.inkPages === row.expected && row.pages.every(passed);
  } catch {
    row.error = 'probe-check';
  } finally {
    try {
      await source.close();
      removeInput(document);
      removeInput(pdf);
    } catch {
      row.error = 'cleanup';
      row.passed = false;
    }
    row.elapsedMs = Date.now() - start;
  }
  return row;
}
