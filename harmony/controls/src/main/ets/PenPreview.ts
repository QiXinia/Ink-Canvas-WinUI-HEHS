// @parity src/InkCanvas.Controls/Controls/PenStyleIcon.cs
// @parity src/InkCanvas.Controls/Controls/PenStrokePreview.cs
import { InkColor, InkStroke, PenNib, StrokeAttributes, toTaperKind } from '@inkcanvas/core';

export function penPreviewStroke(style: number, color: number, icon: boolean, width: number, height: number,
  baseWidth: number = 8, nib: number = 0, marker: boolean = false, alpha: number = 140): InkStroke {
  const attributes = new StrokeAttributes();
  attributes.Color = InkColor.fromPackedArgb(color);
  attributes.TaperKind = toTaperKind(style);
  attributes.BaseWidth = icon ? 8 : baseWidth;
  attributes.Nib = !icon && nib === 1 ? PenNib.Ellipse45 : PenNib.Round;
  attributes.IsHighlighter = marker;
  attributes.HighlighterAlpha = alpha;
  const stroke = new InkStroke(attributes);
  stroke.InkWashSeed = 137;
  const inset = icon ? 6 : Math.max(8, baseWidth / 2 + 4);
  const amplitude = icon ? 6 : Math.max(0, Math.min(12, (height - baseWidth) / 2 - 8));
  const samples = icon ? 32 : 40;
  let time = 0;
  let lastX = 0;
  let lastY = 0;
  for (let i = 0; i <= samples; i++) {
    const u = i / samples;
    const x = inset + (width - inset * 2) * u;
    const y = height / 2 + Math.sin(2 * Math.PI * u) * amplitude;
    if (icon) time += 20 - 17 * u;
    else if (i > 0) time += Math.hypot(x - lastX, y - lastY) / (0.08 + 2.5 * u * u);
    stroke.addPoint(x, y, 0.5, time);
    lastX = x;
    lastY = y;
  }
  stroke.complete();
  return stroke;
}
