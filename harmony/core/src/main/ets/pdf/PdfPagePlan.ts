// @parity src/InkCanvas.Modules.Pdf/PdfWindow.PageOrganizer.cs
import { parsePdfPageRange } from './PdfLayout';

interface PageEdit {
  order: number[];
  rotations: number[];
  selected: number[];
}

// All identities are original page indices. The visible order alone translates range input.
// Snapshot arrays are replaced on change, so undo never observes an in-place checkbox edit.
export class PdfPagePlan {
  order: number[] = [];
  selected: number[] = [];
  rotations: number[] = [];
  private previous: PageEdit[] = [];
  private next: PageEdit[] = [];
  private readonly count: number;

  constructor(count: number, current: number = -1) {
    this.count = count;
    for (let i = 0; i < count; i++) {
      this.order.push(i);
      this.rotations.push(0);
    }
    if (current >= 0 && current < count) this.selected = [current];
  }

  get canUndo(): boolean { return this.previous.length > 0; }
  get canRedo(): boolean { return this.next.length > 0; }
  get canRemove(): boolean { return this.selected.length > 0 && this.selected.length < this.order.length; }
  get changed(): boolean {
    return this.order.length !== this.count || this.order.some((page: number, index: number) =>
      page !== index || this.rotations[page] !== 0);
  }

  invertSelection(): void {
    const previous = new Set<number>(this.selected);
    this.selected = this.order.filter((page: number) => !previous.has(page));
  }

  // Drag ranges are positions in the displayed order, never source page numbers.
  selectSpan(anchor: number, end: number, before: number[], remove: boolean): void {
    if (anchor < 0 || anchor >= this.order.length || end < 0 || end >= this.order.length) return;
    const startAt = Math.min(anchor, end);
    const stopAt = Math.max(anchor, end);
    const original = new Set<number>(before);
    this.selected = this.order.filter((page: number, i: number) =>
      i >= startAt && i <= stopAt ? !remove : original.has(page));
  }

  toggle(page: number): void {
    if (!this.order.includes(page)) return;
    const pages = new Set<number>(this.selected);
    if (pages.has(page)) pages.delete(page);
    else pages.add(page);
    this.selected = this.order.filter((index: number) => pages.has(index));
  }

  selectRange(range: string): boolean {
    try {
      const positions = parsePdfPageRange(range, this.order.length, this.order.length);
      this.selected = positions.map((position: number) => this.order[position]);
      return true;
    } catch {
      return false;
    }
  }

  selectAllOrNone(): void {
    this.selected = this.selected.length === this.order.length ? [] : this.order.slice();
  }

  canMove(delta: number): boolean {
    if (this.selected.length === 0 || (delta !== -1 && delta !== 1)) return false;
    return !this.selected.includes(this.order[delta < 0 ? 0 : this.order.length - 1]);
  }

  move(delta: number): void {
    if (!this.canMove(delta)) return;
    const order = this.order.slice();
    const selected = new Set<number>(this.selected);
    for (let i = delta < 0 ? 1 : order.length - 2; i >= 0 && i < order.length; i -= delta) {
      if (!selected.has(order[i])) continue;
      const item = order[i];
      order[i] = order[i + delta];
      order[i + delta] = item;
    }
    this.commit(order, this.rotations, this.selected);
  }

  rotate(delta: number): void {
    if (!this.selected.length || (delta !== 90 && delta !== -90)) return;
    const rotations = this.rotations.slice();
    for (const page of this.selected) rotations[page] = (rotations[page] + delta + 360) % 360;
    this.commit(this.order, rotations, this.selected);
  }

  remove(): void {
    if (!this.canRemove) return;
    const removed = new Set<number>(this.selected);
    const first = this.order.indexOf(this.selected[0]);
    const order = this.order.filter((page: number) => !removed.has(page));
    this.commit(order, this.rotations, [order[Math.min(first, order.length - 1)]]);
  }

  reset(): void {
    if (!this.changed) return;
    const initial = new PdfPagePlan(this.count);
    this.commit(initial.order, initial.rotations, this.selected.slice().sort((a: number, b: number) => a - b));
  }

  undo(): void {
    if (!this.previous.length) return;
    this.next = this.next.concat([this.snapshot()]);
    this.restore(this.previous[this.previous.length - 1]);
    this.previous = this.previous.slice(0, -1);
  }

  redo(): void {
    if (!this.next.length) return;
    this.previous = this.previous.concat([this.snapshot()]);
    this.restore(this.next[this.next.length - 1]);
    this.next = this.next.slice(0, -1);
  }

  private commit(order: number[], rotations: number[], selected: number[]): void {
    this.previous = this.previous.slice(-31).concat([this.snapshot()]);
    this.next = [];
    this.restore({ order, rotations, selected });
  }

  private snapshot(): PageEdit {
    return { order: this.order, rotations: this.rotations, selected: this.selected };
  }

  private restore(snapshot: PageEdit): void {
    this.order = snapshot.order;
    this.rotations = snapshot.rotations;
    this.selected = snapshot.selected;
  }
}
