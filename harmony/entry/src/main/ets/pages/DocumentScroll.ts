/** Distances in vp, timestamps in ms. Use an exponential decay so the same
 * drag travels the same distance on 60 Hz and 120 Hz displays. */
export class DocumentScroll {
  private lastTime: number = 0;
  private velocity: number = 0;
  private distance: number = 0;
  private coasting: boolean = false;
  private blocked: boolean = false;

  begin(time: number): void {
    this.lastTime = time;
    this.distance = 0;
    this.velocity = 0;
    this.coasting = false;
    this.blocked = false;
  }

  drag(dy: number, time: number): void {
    if (this.blocked || !Number.isFinite(time) || !Number.isFinite(dy)) return;
    const dt = time - this.lastTime;
    if (dt <= 0) return;
    const speed = Math.max(-5.4, Math.min(5.4, dy / dt));
    const weight = 1 - Math.exp(-dt / 40);
    this.velocity = dt > 90 || speed * this.velocity < 0 ? speed : this.velocity + weight * (speed - this.velocity);
    this.distance += dy;
    this.lastTime = time;
  }

  release(time: number): boolean {
    this.coasting = !this.blocked && Math.abs(this.distance) >= 10 && Math.abs(this.velocity) > 0.16 &&
      time >= this.lastTime && time - this.lastTime < 80;
    return this.coasting;
  }

  next(elapsed: number): number {
    if (!this.coasting || elapsed <= 0 || elapsed > 120 || !Number.isFinite(elapsed) || Math.abs(this.velocity) < 0.023) {
      this.stop();
      return 0;
    }
    const decay = Math.exp(-elapsed / 228);
    const delta = this.velocity * 228 * (1 - decay);
    this.velocity *= decay;
    return delta;
  }

  stop(): void {
    this.coasting = false;
    this.velocity = 0;
    this.blocked = true;
  }
}
