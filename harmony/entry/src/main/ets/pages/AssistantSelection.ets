import { image } from '@kit.ImageKit';
import { LengthMetricsUnit } from '@kit.ArkUI';
import { util } from '@kit.ArkTS';
import { AI_CARD_CONTENT_TYPE, layoutFormula, formulaPreview } from '@inkcanvas/core';
import { sceneCommandForStroke } from '@inkcanvas/ink';
import type { BoardAsset, BoardCapturePlan } from '@inkcanvas/features';
import { CanvasInkRenderer, CAPTURE_MAX_EDGE, encodeCaptureBase64 } from '@inkcanvas/platform';
import { paintFormulaBox } from '@inkcanvas/controls';

function drawCard(context: CanvasRenderer, item: BoardAsset): void {
  const card = JSON.parse(item.Data) as Record<string, Object>;
  const latex = typeof card['Latex'] === 'string' ? card['Latex'] as string : '';
  const text = typeof card['Text'] === 'string' ? card['Text'] as string : '';
  if (!latex && !text) throw new Error('empty card');
  context.fillStyle = '#FFFFFF';
  context.fillRect(0, 0, item.Width, item.Height);
  const layout = layoutFormula(latex);
  if (layout.Mode === 'layout') {
    paintFormulaBox(context, layout, '#FF14263F', 20, item.Width, item.Height);
  } else {
    context.fillStyle = '#14263F';
    context.font = '14px sans-serif';
    context.textBaseline = 'middle';
    context.fillText(formulaPreview(latex || text), 0, item.Height / 2, item.Width);
  }
}

function drawPicture(context: CanvasRenderer, item: BoardAsset, media: boolean): void {
  // Never resolve a file path, start a video, or fetch a frame. Only the
  // embedded static poster of an explicitly selected video may be included.
  const data = media ? item.PosterData : item.Data;
  if (!data) throw new Error('missing image');
  const bytes = new util.Base64Helper().decodeSync(data);
  const source = image.createImageSource(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer);
  try {
    const size = source.getImageInfoSync().size;
    if (size.width < 1 || size.height < 1) throw new Error('empty image');
    const scale = Math.min(1, CAPTURE_MAX_EDGE / Math.max(size.width, size.height));
    const pixel = source.createPixelMapSync({ desiredSize: {
      width: Math.max(1, Math.round(size.width * scale)), height: Math.max(1, Math.round(size.height * scale))
    } });
    try {
      context.drawImage(pixel, 0, 0, item.Width, item.Height);
    } finally {
      void pixel.release();
    }
  } finally {
    void source.release();
  }
}

// The isolated canvas is built synchronously before the first await. There is
// no fallback to the full document, view rectangle or current app screenshot.
export async function captureSelection(plan: BoardCapturePlan, media: BoardAsset[], paper: string,
  smooth: boolean): Promise<string> {
  const context = new OffscreenCanvas(plan.Width, plan.Height, LengthMetricsUnit.PX).getContext('2d');
  context.fillStyle = paper;
  context.fillRect(0, 0, plan.Width, plan.Height);
  context.scale(plan.Scale, plan.Scale);
  context.translate(-plan.Left, -plan.Top);
  for (const item of plan.Images) {
    context.save();
    const m = item.Transform;
    if (m !== null) context.transform(m[0], m[1], m[2], m[3], m[4], m[5]);
    context.translate(item.Left, item.Top);
    context.globalAlpha = item.Opacity ?? 1;
    if (item.ContentType === AI_CARD_CONTENT_TYPE && !media.includes(item)) drawCard(context, item);
    else drawPicture(context, item, media.includes(item));
    context.restore();
  }
  CanvasInkRenderer.drawCommands(context, plan.Strokes.map(stroke => sceneCommandForStroke(stroke, smooth)));
  const pixels = context.getPixelMap(0, 0, plan.Width, plan.Height);
  try {
    return await encodeCaptureBase64(pixels);
  } finally {
    await pixels.release();
  }
}
