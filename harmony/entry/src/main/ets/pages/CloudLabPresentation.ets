import { BoardCloud } from '@inkcanvas/platform';
import { validLabFrame } from './LabBridgeProtocol';
import type { LabFrame } from './LabBridgeProtocol';
import { LabPresentationGrant } from './LabPresentationGrant';

export class CloudLabPresentation {
  private readonly client: BoardCloud = new BoardCloud();
  private id: string = '';
  private starting: boolean = false;
  private creating: Promise<void> | null = null;
  private waiting: Promise<void> | null = null;
  private pending: LabFrame | null = null;
  private grant: LabPresentationGrant | null = null;
  private sent: number = 0;
  private ended: boolean = false;
  private closeTask: Promise<void> | null = null;
  onClosed: () => void = () => {};

  async start(endpoint: string, email: string, password: string, frame: LabFrame,
    grant: LabPresentationGrant = new LabPresentationGrant('cloud', frame)): Promise<boolean> {
    if (this.ended || this.starting || !validLabFrame(frame) || grant.target !== 'cloud' || !grant.permits(frame)) return false;
    this.grant = grant;
    this.starting = true;
    try {
      await this.client.authenticate(endpoint, email, password);
      if (this.ended || !grant.valid) { await this.stop(); return false; }
      this.creating = this.create(frame.title);
      try { await this.creating; }
      finally { this.creating = null; }
      if (this.ended || !grant.valid) { await this.stop(); return false; }
      await this.client.pushPresentationFrame(this.id, frame.seq, frame);
      if (this.ended || !grant.valid) { await this.stop(); return false; }
      this.sent = frame.seq;
      return true;
    } catch {
      await this.stop();
      return false;
    }
  }

  private async create(title: string): Promise<void> {
    this.id = (await this.client.createPresentation('lab', title)).id;
  }

  present(frame: LabFrame): void {
    if (this.ended || !this.id || this.sent === 0 || !validLabFrame(frame) || frame.seq <= this.sent ||
      frame.seq <= (this.pending?.seq ?? 0)) return;
    if (this.grant === null || !this.grant.permits(frame)) {
      this.disconnect();
      return;
    }
    this.pending = frame;
    if (this.waiting === null) {
      this.waiting = this.flush().catch(() => this.disconnect()).finally(() => {
        this.waiting = null;
        const next = this.pending;
        this.pending = null;
        if (next !== null) this.present(next);
      });
    }
  }

  private disconnect(): void {
    if (this.ended) return;
    const closed = this.onClosed;
    void this.stop();
    closed();
  }

  stop(): Promise<void> {
    if (this.closeTask !== null) return this.closeTask;
    this.ended = true;
    this.pending = null;
    this.onClosed = () => {};
    const creating = this.creating;
    // A bounded creation may already have reached the service. Keep the original client until it returns the ID.
    if (creating === null) this.client.cancelRequest();
    this.closeTask = this.close(creating);
    return this.closeTask;
  }

  private async flush(): Promise<void> {
    while (!this.ended && this.pending !== null) {
      const next = this.pending;
      this.pending = null;
      if (this.grant === null || !this.grant.permits(next)) { this.disconnect(); return; }
      this.sent = next.seq;
      await this.client.pushPresentationFrame(this.id, next.seq, next);
    }
  }

  private async close(creating: Promise<void> | null): Promise<void> {
    try {
      if (creating !== null) await creating;
      if (this.id) await this.client.stopPresentation(this.id);
    } catch { /* A disconnected session expires on the service. */ }
    finally {
      this.id = '';
      this.client.close();
    }
  }
}
