import { InkColor, InkStroke, Rect, SmartScriptMode, SmartScriptStyle, StrokeAttributes, TaperKind, refineStableSmartScriptBatch,
  smartScriptOptions } from '@inkcanvas/core';
import { HANDWRITING_PREVIEW_HEIGHT, HANDWRITING_PREVIEW_WIDTH } from './HandwritingSample';

export interface SmartScriptPreviewOptions {
  mode: SmartScriptMode;
  characterSpacing: number;
  lineSpacing: number;
  straighten: boolean;
  align: boolean;
  optimizeCjk: boolean;
  style?: SmartScriptStyle;
}

export interface SmartScriptPreviewData {
  original: InkStroke[];
  refined: InkStroke[];
  originalBounds: Rect;
  refinedBounds: Rect;
}

export interface HandwritingPlacement {
  scale: number;
  x: number;
  y: number;
}

export function handwritingPreviewPlacement(bounds: Rect, width: number, height: number): HandwritingPlacement {
  const scale = Math.max(0, Math.min(1, (width - 12) / HANDWRITING_PREVIEW_WIDTH, (height - 8) / HANDWRITING_PREVIEW_HEIGHT));
  return { scale: scale, x: width * 0.5 - bounds.centerX() * scale, y: height * 0.5 - bounds.centerY() * scale };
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
      `${options.mode}|${options.style}|${options.characterSpacing}|${options.lineSpacing}|${options.straighten}|${options.align}|${options.optimizeCjk}`;
    if (this.previous !== null && this.profile === profile) return this.previous;
    const script = smartScriptOptions(options.mode, options.characterSpacing, options.lineSpacing, options.straighten,
      options.align, options.optimizeCjk, options.style);
    const refined = (options.mode === SmartScriptMode.Off ? null : refineStableSmartScriptBatch(this.original, script)) ?? this.original;
    let refinedBounds = this.originalBounds;
    if (refined !== this.original) {
      refinedBounds = Rect.empty();
      for (const stroke of refined) refinedBounds = refinedBounds.union(stroke.bounds());
    }
    const frame: SmartScriptPreviewData = { original: this.original, refined: refined,
      originalBounds: this.originalBounds, refinedBounds: refinedBounds };
    this.profile = profile;
    this.previous = frame;
    return frame;
  }
}
