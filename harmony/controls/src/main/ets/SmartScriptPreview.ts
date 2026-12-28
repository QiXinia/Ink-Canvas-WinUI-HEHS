import { InkColor, InkStroke, Rect, SmartScriptMode, StrokeAttributes, TaperKind, refineStableSmartScriptBatch,
  smartScriptOptions } from '@inkcanvas/core';

export interface SmartScriptPreviewOptions {
  mode: SmartScriptMode;
  characterSpacing: number;
  lineSpacing: number;
  straighten: boolean;
  align: boolean;
  optimizeCjk: boolean;
}

export interface SmartScriptPreviewData {
  original: InkStroke[];
  refined: InkStroke[];
  bounds: Rect;
}

export function smartScriptPreview(rows: number[][], color: number, options: SmartScriptPreviewOptions): SmartScriptPreviewData {
  const original: InkStroke[] = [];
  let bounds = Rect.empty();
  for (const row of rows) {
    const attributes = new StrokeAttributes();
    attributes.Color = InkColor.fromPackedArgb(color);
    attributes.BaseWidth = 3;
    attributes.TaperKind = TaperKind.None;
    const stroke = new InkStroke(attributes);
    for (let i = 0; i + 1 < row.length; i += 2) stroke.addPoint(row[i], row[i + 1], 0.5, i * 6);
    stroke.complete();
    if (!stroke.Count) continue;
    original.push(stroke);
    bounds = bounds.union(stroke.bounds());
  }
  const script = smartScriptOptions(options.mode, options.characterSpacing, options.lineSpacing, options.straighten,
    options.align, options.optimizeCjk);
  const refined = (options.mode === SmartScriptMode.Off ? null : refineStableSmartScriptBatch(original, script)) ?? original;
  for (const stroke of refined) bounds = bounds.union(stroke.bounds());
  return { original: original, refined: refined, bounds: bounds };
}
