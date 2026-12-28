import { InkPoint, InkStroke, Rect } from '@inkcanvas/core';

interface PdfReadingRow {
  first: number;
  end: number;
  top: number;
  bottom: number;
}

export interface PdfStrokePart {
  index: number;
  stroke: InkStroke;
}

export class PdfReadingLayout {
  readonly pages: Rect[] = [];
  readonly width: number;
  readonly height: number;
  private readonly rows: PdfReadingRow[] = [];

  constructor(sizes: number[][], columns: number, cover: boolean, gutter: number) {
    const gap = 28;
    let totalWidth = 0;
    let y = gap;
    const widths: number[] = [];
    for (let i = 0; i < sizes.length;) {
      const end = Math.min(sizes.length, i + (i === 0 && cover ? 1 : columns));
      let width = (end - i - 1) * gutter;
      let height = 0;
      for (let page = i; page < end; page++) {
        width += sizes[page][0];
        height = Math.max(height, sizes[page][1]);
      }
      widths.push(width);
      this.rows.push({ first: i, end, top: y, bottom: y + height });
      totalWidth = Math.max(totalWidth, width);
      y += height + gap;
      i = end;
    }
    this.width = totalWidth + gap * 2;
    this.height = y;
    for (let i = 0; i < this.rows.length; i++) {
      const row = this.rows[i];
      let x = (this.width - widths[i]) / 2;
      for (let page = row.first; page < row.end; page++) {
        const size = sizes[page];
        this.pages.push(new Rect(x, row.top, x + size[0], row.top + size[1]));
        x += size[0] + gutter;
      }
    }
  }

  private nearestRow(y: number): number {
    let first = 0;
    let last = this.rows.length - 1;
    while (first < last) {
      const middle = Math.floor((first + last) / 2);
      if (y > (this.rows[middle].bottom + this.rows[middle + 1].top) / 2) first = middle + 1;
      else last = middle;
    }
    return first;
  }

  nearest(x: number, y: number): number {
    const row = this.rows[this.nearestRow(y)];
    if (row.end - row.first === 1) return row.first;
    return x <= (this.pages[row.first].Right + this.pages[row.first + 1].Left) / 2 ? row.first : row.first + 1;
  }

  visible(top: number, bottom: number): number[] {
    const result: number[] = [];
    if (top > bottom || this.rows.length === 0) return result;
    for (let i = this.nearestRow(top); i < this.rows.length; i++) {
      const row = this.rows[i];
      if (row.top > bottom) break;
      if (row.bottom < top) continue;
      for (let p = row.first; p < row.end; p++) result.push(p);
    }
    return result;
  }

  // Keep a full adjacent row (both halves of a spread) on either side. The
  // current page and visible sheets are rendered before speculative pages.
  renderOrder(top: number, bottom: number, focus: number, towardEnd: boolean): number[] {
    if (!this.rows.length || bottom < top) return [];
    const shown = this.visible(top, bottom);
    const first = this.nearestRow(shown.length ? this.pages[shown[0]].Top : top);
    const last = this.nearestRow(shown.length ? this.pages[shown[shown.length - 1]].Top : bottom);
    const order = shown.slice().sort((a: number, b: number) => Math.abs(a - focus) - Math.abs(b - focus));
    for (const row of (towardEnd ? [last + 1, first - 1] : [first - 1, last + 1])) {
      if (row >= 0 && row < this.rows.length) {
        for (let i = this.rows[row].first; i < this.rows[row].end; i++) order.push(i);
      }
    }
    return order;
  }

  split(stroke: InkStroke, active: number): PdfStrokePart[] {
    if (stroke.Count === 0 || !this.pages[active]) return [];
    const origin = this.pages[active];
    const bounds = stroke.bounds();
    if (bounds.Left >= 0 && bounds.Top >= 0 && bounds.Right <= origin.width() &&
      bounds.Bottom <= origin.height()) return [];
    const parts: PdfStrokePart[] = [];
    const first = stroke.Points[0];
    let page = this.nearest(first.X + origin.Left, first.Y + origin.Top);
    let points: InkPoint[] = [];
    const append = (point: InkPoint): void => {
      const destination = this.pages[page];
      const copy = point.clone();
      copy.X += origin.Left - destination.Left;
      copy.Y += origin.Top - destination.Top;
      points.push(copy);
    };
    const finish = (): void => {
      const fragment = new InkStroke(stroke.Attributes.clone());
      fragment.restorePoints(points);
      fragment.complete();
      parts.push({ index: page, stroke: fragment });
      points = [];
    };
    append(first);
    for (let i = 1; i < stroke.Count; i++) {
      const a = stroke.Points[i - 1];
      const b = stroke.Points[i];
      const next = this.nearest(b.X + origin.Left, b.Y + origin.Top);
      const at = (t: number): number =>
        this.nearest(origin.Left + a.X + (b.X - a.X) * t, origin.Top + a.Y + (b.Y - a.Y) * t);
      let previous = 0;
      while (next !== page && previous < 1) {
        let low = previous;
        let high = 1;
        for (let step = 0; step < 24; step++) {
          const t = (low + high) / 2;
          if (at(t) === page) {
            low = t;
          } else {
            high = t;
          }
        }
        const mid = new InkPoint(a.X + (b.X - a.X) * high, a.Y + (b.Y - a.Y) * high,
          a.Pressure + (b.Pressure - a.Pressure) * high, a.Width + (b.Width - a.Width) * high,
          a.TimeMs + (b.TimeMs - a.TimeMs) * high, a.TiltX, a.TiltY, a.HasPressure || b.HasPressure);
        append(mid);
        finish();
        previous = Math.min(1, high + 0.0000001);
        page = at(previous);
        append(mid);
      }
      append(b);
    }
    if (parts.length === 0) {
      if (page === active) return [];
      const local = stroke.clone();
      local.restorePoints(points);
      local.complete();
      return [{ index: page, stroke: local }];
    }
    finish();
    return parts;
  }
}
