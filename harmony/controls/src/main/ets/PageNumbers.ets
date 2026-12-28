// Only the visible page cells need a native bitmap, even for a 2,000-page book.
export class PageNumbers implements IDataSource {
  private count: number = 0;
  private listeners: DataChangeListener[] = [];
  totalCount(): number { return this.count; }
  getData(index: number): number { return index; }
  registerDataChangeListener(listener: DataChangeListener): void {
    if (!this.listeners.includes(listener)) this.listeners.push(listener);
  }
  unregisterDataChangeListener(listener: DataChangeListener): void {
    const at = this.listeners.indexOf(listener);
    if (at >= 0) this.listeners.splice(at, 1);
  }
  reset(count: number): void {
    this.count = count;
    for (const listener of this.listeners) listener.onDataReloaded();
  }
  refresh(index: number): void {
    if (index < 0 || index >= this.count) return;
    for (const listener of this.listeners) listener.onDataChange(index);
  }
}
