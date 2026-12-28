import { BoardCloud } from '@inkcanvas/platform';
import { validLabFrame } from './LabBridgeProtocol';
import type { LabFrame } from './LabBridgeProtocol';

export class CloudLabPresentation {
  private client: BoardCloud = new BoardCloud();
  private id: string = '';
  private waiting: Promise<void> | null = null;
  private pending: LabFrame | null = null;
  private sent: number = 0;
  private ended: boolean = false;
  private closeTask: Promise<void> | null = null;
  onClosed: () => void = () => {};

  async start(endpoint: string, email: string, password: string, frame: LabFrame): Promise<boolean> {
    if (this.ended || this.id || !validLabFrame(frame)) return false;
    try {
      await this.client.authenticate(endpoint, email, password);
      if (this.ended) return false;
      const entry = await this.client.createPresentation('lab', frame.title);
      if (this.ended) return false;
      this.id = entry.id;
      await this.client.pushPresentationFrame(this.id, frame.seq, frame);
      this.sent = frame.seq;
      return !this.ended;
    } catch {
      await this.stop();
      return false;
    }
  }

  present(frame: LabFrame): void {
    if (this.ended || !this.id || !validLabFrame(frame) || frame.seq <= this.sent || frame.seq <= (this.pending?.seq ?? 0)) return;
    this.pending = frame;
    if (this.waiting === null) {
      this.waiting = this.flush().catch(() => {
        void this.stop();
        this.onClosed();
      }).finally(() => {
        this.waiting = null;
        const next = this.pending;
        this.pending = null;
        if (next !== null) this.present(next);
      });
    }
  }

  stop(): Promise<void> {
    if (this.closeTask !== null) return this.closeTask;
    this.ended = true;
    this.pending = null;
    this.closeTask = this.close();
    return this.closeTask;
  }

  private async flush(): Promise<void> {
    while (!this.ended && this.pending !== null) {
      const next = this.pending;
      this.pending = null;
      this.sent = next.seq;
      await this.client.pushPresentationFrame(this.id, next.seq, next);
    }
  }

  private async close(): Promise<void> {
    if (!this.id) {
      this.client.close();
      return;
    }
    try {
      await this.waiting;
      await this.client.stopPresentation(this.id);
    } catch { /* A disconnected session expires on the service. */ }
    finally { this.client.close(); }
  }
}
