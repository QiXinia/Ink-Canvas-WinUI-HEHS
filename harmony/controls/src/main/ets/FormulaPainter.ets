import { FormulaMarkKind } from '@inkcanvas/core';
import type { FormulaLayout, FormulaMark } from '@inkcanvas/core';

function linear(channel: number): number {
  const x = channel / 255;
  return x <= 0.04045 ? x / 12.92 : Math.pow((x + 0.055) / 1.055, 2.4);
}

function luminance(value: string): number {
  const rgb = Number.parseInt(value.slice(-6), 16);
  return 0.2126 * linear(rgb >> 16) + 0.7152 * linear((rgb >> 8) & 255) + 0.0722 * linear(rgb & 255);
}

// Paper colours vary by platform. Keep imported ink unchanged and draw a fine
// outline only on a known, solid background with very little contrast.
export function formulaOutline(ink: string, paper: string): string {
  const solid = /^#(?:ff)?[a-f\d]{6}$/i;
  if (!solid.test(ink) || !solid.test(paper)) return '';
  const a = luminance(ink);
  const b = luminance(paper);
  if ((Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05) >= 2.2) return '';
  return b > 0.18 ? '#FF101828' : '#FFFFFFFF';
}

export function paintFormula(context: CanvasRenderingContext2D, layout: FormulaLayout, ink: string, fontSize: number,
  outline: string = ''): void {
  const width = context.width;
  const height = context.height;
  context.clearRect(0, 0, width, height);
  paintFormulaBox(context, layout, ink, fontSize, width, height, outline);
}

export function paintFormulaBox(context: CanvasRenderer, layout: FormulaLayout, ink: string, fontSize: number,
  width: number, height: number, outline: string = ''): void {
  if (layout.Mode !== 'layout' || width <= 0 || height <= 0) return;
  const size = Math.min(fontSize, width * 0.96 / layout.Width, height * 0.94 / layout.Height);
  if (!Number.isFinite(size) || size <= 0) return;
  context.save();
  context.lineJoin = 'round';
  context.textBaseline = 'middle';
  context.textAlign = 'center';
  context.translate((width - layout.Width * size) / 2, (height - layout.Height * size) / 2);
  if (outline) {
    context.fillStyle = outline;
    context.strokeStyle = outline;
    for (const mark of layout.Marks) paintMark(context, mark, size, true);
  }
  context.fillStyle = ink;
  context.strokeStyle = ink;
  for (const mark of layout.Marks) paintMark(context, mark, size, false);
  context.restore();
}

function paintMark(c: CanvasRenderer, mark: FormulaMark, unit: number, outline: boolean): void {
  const x = mark.X * unit;
  const y = mark.Y * unit;
  const width = mark.Width * unit;
  const height = mark.Height * unit;
  const font = Math.max(1, unit * mark.Size);
  const edge = outline ? Math.max(0.65, Math.min(2.5, font * 0.05)) : 0;
  if (mark.Kind === FormulaMarkKind.Rule) {
    c.fillRect(x - edge, y - edge, width + 2 * edge, Math.max(0.75, height) + 2 * edge);
  } else if (mark.Kind === FormulaMarkKind.Root) {
    const stroke = Math.max(0.75, font * 0.055);
    c.lineWidth = stroke + 2 * edge;
    c.beginPath();
    c.moveTo(x, y + height * 0.57);
    c.lineTo(x + width * 0.16, y + height * 0.47);
    c.lineTo(x + width * 0.41, y + height);
    c.lineTo(x + width, y + stroke / 2);
    c.stroke();
  } else if (mark.Text.length > 0 && width > 0) {
    c.font = (mark.Kind === FormulaMarkKind.Glyph && /^[a-zA-Z]$/.test(mark.Text) ? 'italic ' : '') +
      font.toFixed(2) + 'vp serif';
    if (outline) c.lineWidth = edge * 2;
    if (mark.Kind === FormulaMarkKind.Fence) {
      c.save();
      c.translate(x + width / 2, y + height / 2);
      c.scale(1, height / font);
      if (outline) c.strokeText(mark.Text, 0, 0, width);
      else c.fillText(mark.Text, 0, 0, width);
      c.restore();
    } else if (outline) c.strokeText(mark.Text, x + width / 2, y + height / 2, width);
    else c.fillText(mark.Text, x + width / 2, y + height / 2, width);
  }
}
