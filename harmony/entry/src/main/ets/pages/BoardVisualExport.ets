import { image } from '@kit.ImageKit';
import { LengthMetricsUnit } from '@kit.ArkUI';
import { util } from '@kit.ArkTS';
import { fileIo } from '@kit.CoreFileKit';
import { AI_CARD_CONTENT_TYPE, formulaPreview, layoutFormula, t } from '@inkcanvas/core';
import { paintFormulaBox } from '@inkcanvas/controls';
import { BoardBackground, boardPageDrawItems, boardPageRaster, editableBoardPdfLayers } from '@inkcanvas/features';
import type { BoardAsset, BoardNativeText, BoardPage, BoardPageDrawItem, BoardPageRaster, BoardSelectionPngPlan } from '@inkcanvas/features';
import { sceneCommandForStroke } from '@inkcanvas/ink';
import { CanvasInkRenderer } from '@inkcanvas/platform';
import { boardPdfInkTransform, boardPdfPageSize, buildPdfInkSnapshotCooperatively, buildPdfStamp, OfficePdfWriter, readCoursewareJpeg } from './OfficePdf';
import type { PdfStamp } from './OfficePdf';
import { transformPdfInk } from './PdfEditableInk';
import { compressPdfStream } from './PdfCompression';
import { prepareBoardPdfInk } from './BoardPdfStampTask';

const MAX_DOCUMENT_OUTPUT = 96 * 1024 * 1024;
const RASTER_EDGE = 2048;
const PDF_TASK_STROKES = 128;
const PDF_TASK_POINTS = 2048;
const base64 = new util.Base64Helper();

export interface BoardVisualPage {
  page: BoardPage;
  paper: string;
  pattern: BoardBackground;
  spacing: number;
}

function paintPaper(context: CanvasRenderer, plan: BoardPageRaster, model: BoardVisualPage): void {
  const left = plan.Bounds[0];
  const top = plan.Bounds[1];
  const right = plan.Bounds[2];
  const bottom = plan.Bounds[3];
  const pattern = model.pattern;
  if (pattern !== BoardBackground.Grid && pattern !== BoardBackground.Dotted &&
    pattern !== BoardBackground.Lined && pattern !== BoardBackground.Coordinate) return;
  const spacing = Math.max(12, model.spacing);
  const dx = spacing * Math.max(1, Math.ceil((right - left) / (spacing * 96)), Math.ceil(5 / (plan.Scale * spacing)));
  const dy = spacing * Math.max(1, Math.ceil((bottom - top) / (spacing * 96)), Math.ceil(5 / (plan.Scale * spacing)));
  const startX = Math.ceil(left / dx) * dx;
  const startY = Math.ceil(top / dy) * dy;
  const pixel = 1 / plan.Scale;
  context.fillStyle = '#FFB9CDD9';
  for (let row = 0; row <= 96 && startY + row * dy <= bottom; row++) {
    const y = startY + row * dy;
    if (pattern === BoardBackground.Dotted) {
      for (let column = 0; column <= 96 && startX + column * dx <= right; column++) {
        context.fillRect(startX + column * dx - pixel / 2, y - pixel / 2, pixel, pixel);
      }
    } else context.fillRect(left, y, right - left, pixel);
  }
  if (pattern === BoardBackground.Grid || pattern === BoardBackground.Coordinate) {
    for (let column = 0; column <= 96 && startX + column * dx <= right; column++) {
      context.fillRect(startX + column * dx, top, pixel, bottom - top);
    }
  }
  if (pattern === BoardBackground.Coordinate) {
    context.fillStyle = '#FF52677E';
    if (top <= 0 && bottom >= 0) context.fillRect(left, 0, right - left, 1.5 * pixel);
    if (left <= 0 && right >= 0) context.fillRect(0, top, 1.5 * pixel, bottom - top);
  }
}

function place(context: CanvasRenderer, left: number, top: number, matrix: number[] | null): void {
  if (matrix !== null) context.transform(matrix[0], matrix[1], matrix[2], matrix[3], matrix[4], matrix[5]);
  context.translate(left, top);
}

function paintText(context: CanvasRenderer, item: BoardNativeText, defaultInk: string): void {
  const ink = item.Color || defaultInk;
  const layout = item.Latex ? layoutFormula(item.Latex) : undefined;
  if (layout?.Mode === 'layout') {
    paintFormulaBox(context, layout, ink, item.FontSize, item.Width, item.Height);
  } else {
    const content = layout === undefined ? item.Content : formulaPreview(item.Latex);
    context.font = item.FontSize + 'px sans-serif';
    context.fillStyle = ink;
    context.textBaseline = 'top';
    const lines = content.split('\n');
    const step = item.FontSize * 1.22;
    for (let row = 0; row < lines.length && row < 256 && row * step + item.FontSize <= item.Height; row++) {
      context.fillText(lines[row], 0, row * step, item.Width);
    }
  }
}

async function paintAsset(context: CanvasRenderer, asset: BoardAsset, isVideo: boolean): Promise<void> {
  if (!(asset.Width > 0 && asset.Height > 0)) return;
  if (asset.ContentType === AI_CARD_CONTENT_TYPE && !isVideo) {
    const payload = JSON.parse(asset.Data) as Record<string, Object>;
    context.fillStyle = '#FFFFFFFF';
    context.fillRect(0, 0, asset.Width, asset.Height);
    const text: BoardNativeText = { Key: asset.Id, Index: 0, Latex: typeof payload['Latex'] === 'string' ? payload['Latex'] as string : '',
      Content: typeof payload['Text'] === 'string' ? payload['Text'] as string : '', Color: '', FontSize: 16,
      Left: 0, Top: 0, Width: asset.Width, Height: asset.Height, Transform: null };
    paintText(context, text, '#FF172A40');
    return;
  }
  const data = isVideo ? asset.PosterData : asset.Data;
  if (!data && isVideo) {
    context.fillStyle = '#FF46525F';
    context.fillRect(0, 0, asset.Width, asset.Height);
    return;
  }
  if (!data || data.length > 48 * 1024 * 1024) throw new Error(t('dialogs.toast.saveFailed'));
  const bytes = base64.decodeSync(data);
  const source = image.createImageSource(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer);
  try {
    const size = (await source.getImageInfo()).size;
    if (size.width < 1 || size.height < 1) throw new Error(t('dialogs.toast.saveFailed'));
    const scale = Math.min(1, RASTER_EDGE / Math.max(size.width, size.height));
    const bitmap = await source.createPixelMap({ desiredSize: { width: Math.max(1, Math.round(size.width * scale)),
      height: Math.max(1, Math.round(size.height * scale)) } });
    try { context.drawImage(bitmap, 0, 0, asset.Width, asset.Height); }
    finally { await bitmap.release(); }
  } finally { await source.release(); }
}

async function renderPage(model: BoardVisualPage | null, plan: BoardPageRaster, items: BoardPageDrawItem[], smooth: boolean, pdf: boolean,
  active: () => boolean): Promise<Uint8Array | null> {
  const canvas = new OffscreenCanvas(plan.Width, plan.Height, LengthMetricsUnit.PX);
  try {
    const context = canvas.getContext('2d');
    if (model !== null) {
      context.fillStyle = model.pattern === BoardBackground.White ? '#FFFFFFFF' : model.paper;
      context.fillRect(0, 0, plan.Width, plan.Height);
    }
    context.scale(plan.Scale, plan.Scale);
    context.translate(-plan.Bounds[0], -plan.Bounds[1]);
    if (model !== null) paintPaper(context, plan, model);
    const ink = model?.pattern === BoardBackground.Black || model?.pattern === BoardBackground.Green ? '#FFFFFFFF' : '#FF172A40';
    let completed = 0;
    for (const item of items) {
      if (!active()) return null;
      if (item.Stroke !== undefined) {
        CanvasInkRenderer.drawCommands(context, [sceneCommandForStroke(item.Stroke, smooth)]);
      } else {
        context.save();
        try {
          const asset = item.Asset;
          const text = item.Text;
          if (asset !== undefined && (asset.Opacity ?? 1) > 0) {
            place(context, asset.Left, asset.Top, asset.Transform);
            context.globalAlpha = asset.Opacity ?? 1;
            await paintAsset(context, asset, item.Video === true);
          } else if (text !== undefined) {
            place(context, text.Left, text.Top, text.Transform);
            context.beginPath();
            context.rect(0, 0, text.Width, text.Height);
            context.clip();
            paintText(context, text, ink);
          }
        } finally { context.restore(); }
      }
      if (++completed % 128 === 0) await new Promise<void>((resolve) => setTimeout(resolve, 0));
    }
    if (!active()) return null;
    const pixels = context.getPixelMap(0, 0, plan.Width, plan.Height);
    try {
      const packer = image.createImagePacker();
      try {
        const bytes = await packer.packToData(pixels, { format: pdf ? 'image/jpeg' : 'image/png', quality: pdf ? 95 : 100 });
        return active() ? new Uint8Array(bytes) : null;
      } finally { await packer.release(); }
    } finally { await pixels.release(); }
  } finally {
    canvas.width = 1;
    canvas.height = 1;
  }
}

export function renderBoardPagePng(model: BoardVisualPage, smooth: boolean, active: () => boolean): Promise<Uint8Array | null> {
  return renderPage(model, boardPageRaster(model.page, RASTER_EDGE), boardPageDrawItems(model.page), smooth, false, active);
}

export function renderBoardSelectionPng(selection: BoardSelectionPngPlan, smooth: boolean,
  active: () => boolean): Promise<Uint8Array | null> {
  return renderPage(null, selection.raster, selection.items, smooth, false, active);
}

export async function writeBoardDocumentPdf(path: string, pages: BoardVisualPage[], smooth: boolean,
  active: () => boolean, reportFlattened: () => void = () => {}): Promise<boolean> {
  const file = fileIo.openSync(path, fileIo.OpenMode.CREATE | fileIo.OpenMode.WRITE_ONLY | fileIo.OpenMode.TRUNC);
  try {
    let length = 0;
    let flattened = false;
    const writer = new OfficePdfWriter(pages.length, (part: Uint8Array): void => {
      if (length + part.byteLength > MAX_DOCUMENT_OUTPUT) throw new Error(t('dialogs.toast.saveFailed'));
      const bytes = part.buffer.slice(part.byteOffset, part.byteOffset + part.byteLength) as ArrayBuffer;
      if (fileIo.writeSync(file.fd, bytes) !== part.byteLength) throw new Error(t('dialogs.toast.saveFailed'));
      length += part.byteLength;
    }, compressPdfStream);
    for (const page of pages) {
      if (!active()) return false;
      const plan = boardPageRaster(page.page, RASTER_EDGE);
      const paper = boardPdfPageSize(plan.Bounds);
      const items = boardPageDrawItems(page.page);
      const layers = editableBoardPdfLayers(items, plan);
      let stamp: PdfStamp | undefined;
      let compressed = false;
      if (layers.Strokes.length > 0) {
        const transform = boardPdfInkTransform(plan.Bounds, paper);
        // A PDF imposes a one-point minimum extent. At extreme aspect ratios the
        // raster and stamp would have different stroke widths, so keep those marks together.
        if (Math.abs(transform.M11 - transform.M22) <= Math.max(transform.M11, transform.M22) * 1e-6) {
          try {
            const points = layers.Strokes.reduce((count, stroke) => count + stroke.Count, 0);
            if (layers.Strokes.length >= PDF_TASK_STROKES || points >= PDF_TASK_POINTS) {
              const snapshot = await buildPdfInkSnapshotCooperatively(layers.Strokes, active);
              if (snapshot === null) return false;
              stamp = await prepareBoardPdfInk(snapshot, plan.Bounds, paper, smooth, active);
              compressed = stamp !== undefined;
            } else {
              stamp = buildPdfStamp(layers.Strokes.map(stroke => transformPdfInk(stroke, transform)), paper, smooth);
            }
          } catch { /* An oversized or unsupported stamp falls back to the full visual page. */ }
        }
        if (stamp === undefined) flattened = true;
      }
      if (!active()) return false;
      if (layers.Flattened) flattened = true;
      const data = await renderPage(page, plan, stamp === undefined ? items : layers.Raster, smooth, true, active);
      if (data === null || !active()) return false;
      await writer.addBoardPage(readCoursewareJpeg(data), paper, stamp, compressed);
      await new Promise<void>((resolve) => setTimeout(resolve, 0));
    }
    if (!active()) return false;
    writer.finish();
    fileIo.fsyncSync(file.fd);
    if (flattened) reportFlattened();
    return true;
  } finally { fileIo.closeSync(file); }
}
