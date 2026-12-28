// @parity src/InkCanvas.Controls/Controls/PenStyleIcon.cs
// @parity src/InkCanvas.Controls/Controls/PenStrokePreview.cs
import { InkColor, InkStroke, PenNib, PressureCalibration, PressureCurve, StrokeAttributes, StrokePathMode,
  toTaperKind } from '@inkcanvas/core';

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

export interface PenDynamicsPreviewOptions {
  style: number;
  width: number;
  nib: number;
  path: StrokePathMode;
  curve: PressureCurve;
  minimum: number;
  maximum: number;
  sensitivity: number;
  hardware: boolean;
  tilt: boolean;
}

export function penDynamicsPreviewStroke(options: PenDynamicsPreviewOptions, color: number,
  width: number, height: number): InkStroke {
  const attributes = new StrokeAttributes();
  attributes.Color = InkColor.fromPackedArgb(color);
  attributes.BaseWidth = Math.max(1, options.width);
  attributes.Nib = options.nib === 1 ? PenNib.Ellipse45 : PenNib.Round;
  attributes.TaperKind = toTaperKind(options.style);
  attributes.PathMode = options.path;
  attributes.PressureCurve = options.curve;
  attributes.PressureCalibration = new PressureCalibration(options.minimum, options.maximum, options.sensitivity);
  const stroke = new InkStroke(attributes);
  stroke.InkWashSeed = 137;
  const inset = Math.min(width * 0.25, Math.max(12, attributes.BaseWidth * 0.8 + 4));
  const amplitude = Math.max(0, Math.min(18, (height - attributes.BaseWidth * 1.6) / 2 - 6));
  let elapsedMs = 0;
  for (let i = 0; i <= 24; i++) {
    const progress = i / 24;
    const wave = Math.sin(2 * Math.PI * progress);
    const x = inset + (width - 2 * inset) * progress;
    const y = height * 0.5 + amplitude * wave + Math.sin(Math.PI * i * 0.72) * 1.6;
    const pressure = 0.08 + 0.87 * Math.sin(Math.PI * progress);
    const tilt = options.tilt ? 26 * wave : 0;
    elapsedMs += 8 + 18 * (1 - progress);
    stroke.addPoint(x, y, pressure, elapsedMs, tilt, options.tilt ? 12 : 0, options.hardware);
  }
  stroke.complete();
  return stroke;
}
