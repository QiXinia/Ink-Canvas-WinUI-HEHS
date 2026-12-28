// PDF page gallery and range selection both use rows of equal-height cells.
export class PageGallery {
  width: number;
  height: number;
  padding: number;
  gap: number;
  columns: number;
  cell: number;
  preview: number;

  constructor(width: number, height: number) {
    const compact = width < 650 || height < 480;
    this.width = Math.max(1, compact ? width : Math.min(920, width - 48));
    this.height = Math.max(1, compact ? height : Math.min(900, height - 48));
    this.padding = this.width < 420 ? 8 : this.width < 700 ? 12 : 18;
    this.gap = this.width < 420 || height < 480 ? 8 : 12;
    const inner = this.width - this.padding * 2;
    this.columns = Math.min(5, Math.max(width >= 285 ? 2 : 1,
      Math.floor((inner + this.gap) / ((height < 480 ? 128 : 158) + this.gap))));
    this.cell = Math.max(1, Math.floor((inner + this.gap) / this.columns) - this.gap);
    this.preview = Math.max(52, Math.min(height < 480 ? 105 : 186, Math.floor(this.cell * 1.1)));
  }

  row(position: number): number {
    return Math.max(0, Math.floor(position / this.columns));
  }

  // Pointer offsets remain relative to the cell on which selection began.
  dragPosition(anchor: number, x: number, y: number, count: number): number {
    if (count <= 0) return -1;
    const col = Math.max(0, Math.min(this.columns - 1, anchor % this.columns +
      Math.floor(x / (this.cell + this.gap))));
    const row = Math.max(0, this.row(anchor) + Math.floor(y / (this.preview + 32 + this.gap)));
    return Math.min(count - 1, row * this.columns + col);
  }
}
