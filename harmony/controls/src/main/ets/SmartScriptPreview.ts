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

export class SmartScriptPreviewModel {
  private readonly original: InkStroke[] = [];
  private originalBounds: Rect = Rect.empty();
  private previous: SmartScriptPreviewData | null = null;
  private profile: string = '';

  constructor(rows: number[][], color: number) {
    for (const row of rows) {
      const attributes = new StrokeAttributes();
      attributes.Color = InkColor.fromPackedArgb(color);
      attributes.BaseWidth = 3;
      attributes.TaperKind = TaperKind.None;
      const stroke = new InkStroke(attributes);
      for (let i = 0; i + 1 < row.length; i += 2) stroke.addPoint(row[i], row[i + 1], 0.5, i * 6);
      stroke.complete();
      if (!stroke.Count) continue;
      this.original.push(stroke);
      this.originalBounds = this.originalBounds.union(stroke.bounds());
    }
  }

  evaluate(options: SmartScriptPreviewOptions): SmartScriptPreviewData {
    const profile = options.mode === SmartScriptMode.Off ? 'off' :
      `${options.mode}|${options.characterSpacing}|${options.lineSpacing}|${options.straighten}|${options.align}|${options.optimizeCjk}`;
    if (this.previous !== null && this.profile === profile) return this.previous;
    const script = smartScriptOptions(options.mode, options.characterSpacing, options.lineSpacing, options.straighten,
      options.align, options.optimizeCjk);
    const refined = (options.mode === SmartScriptMode.Off ? null : refineStableSmartScriptBatch(this.original, script)) ?? this.original;
    let bounds = this.originalBounds;
    if (refined !== this.original) {
      for (const stroke of refined) bounds = bounds.union(stroke.bounds());
    }
    const frame: SmartScriptPreviewData = { original: this.original, refined: refined, bounds: bounds };
    this.profile = profile;
    this.previous = frame;
    return frame;
  }
}
