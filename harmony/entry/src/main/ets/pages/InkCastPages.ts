import { InkCastPageFrames } from './InkCastWire';
import type { InkCastPageState } from './InkCastWire';

export const INKCAST_STOP = 'inkcanvas.inkcast.stop';

// Owned by the host page. It can synchronously stop the current socket even
// when ArkUI keeps the child component alive in the background.
export class InkCastForeground {
  private visible: boolean = true;
  private listener: (() => void) | null = null;

  bind(listener: () => void): void {
    if (!this.visible || this.listener !== null) throw new Error('Inactive InkCast panel');
    this.listener = listener;
  }

  release(listener: () => void): void {
    if (this.listener === listener) this.listener = null;
  }

  stop(): void {
    const listener = this.listener;
    this.listener = null;
    if (listener !== null) listener();
  }

  setVisible(value: boolean): void {
    this.visible = value;
    if (!value) this.stop();
  }
}

// After approval only page numbers cross this channel. Time out an unanswered
// move instead of resending it and possibly skipping a page.
export class InkCastPageChannel {
  private frames: InkCastPageFrames = new InkCastPageFrames();
  private closed: boolean = false;
  private pulse: number = -1;
  private gate: number = -1;
  private lifetime: number = -1;
  private send: (frame: string) => void;
  private report: (state: InkCastPageState, enabled: boolean) => void;
  private expire: () => void;

  constructor(send: (frame: string) => void, report: (state: InkCastPageState, enabled: boolean) => void,
    expire: () => void) {
    this.send = send;
    this.report = report;
    this.expire = expire;
  }

  get approved(): boolean { return this.lifetime !== -1; }
  get number(): string { return this.frames.number; }

  close(): void {
    this.closed = true;
    if (this.pulse !== -1) clearTimeout(this.pulse);
    if (this.gate !== -1) clearTimeout(this.gate);
    if (this.lifetime !== -1) clearTimeout(this.lifetime);
    this.pulse = this.gate = this.lifetime = -1;
  }

  private timeout(): void {
    if (this.closed) return;
    this.close();
    this.expire();
  }

  private publish(): void {
    if (!this.closed && this.frames.state !== null) {
      this.report(this.frames.state, !this.frames.waiting && this.gate === -1);
    }
  }

  private dispatch(frame: string): void {
    if (this.pulse !== -1) clearTimeout(this.pulse);
    this.pulse = setTimeout(() => this.timeout(), 8000);
    this.gate = setTimeout(() => {
      this.gate = -1;
      if (!this.frames.waiting) this.publish();
    }, 250);
    this.publish();
    if (!this.closed) this.send(frame);
  }

  move(step: number): void {
    if (this.closed || this.gate !== -1 || !this.frames.canRequest(step)) return;
    this.dispatch(this.frames.request(step));
  }

  accept(chunk: string): void {
    if (this.closed) return;
    const prior = this.frames.state;
    const reply = this.frames.accept(chunk);
    if (reply.length > 0) {
      this.lifetime = setTimeout(() => this.timeout(), 30 * 60 * 1000);
      this.dispatch(reply);
    } else if (prior !== this.frames.state) {
      clearTimeout(this.pulse);
      this.pulse = setTimeout(() => this.move(0), 12000);
      this.publish();
    }
  }
}
