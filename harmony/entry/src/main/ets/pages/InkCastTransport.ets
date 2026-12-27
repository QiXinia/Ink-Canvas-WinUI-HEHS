import { socket } from '@kit.NetworkKit';
import { util } from '@kit.ArkTS';
import type { InkAction } from './InkCastAction';
import { InkCastFrames, inkCastCertificatePem, inkCastGreeting } from './InkCastWire';
import type { InkCastInvitation, InkCastPageState } from './InkCastWire';
import { InkCastPageChannel } from './InkCastPages';

// An outbound TLS connection, distinct from the legacy InkCast classroom demonstration socket.
// The trust anchor applies only to this socket. Never fall back to plaintext or disable validation.
export class InkCastTransport {
  private tcp: socket.TLSSocket;
  private peer: InkCastInvitation | null;
  private frames: InkCastFrames | null = null;
  private pages: InkCastPageChannel | null = null;
  private finished: boolean = false;
  private authenticated: boolean = false;
  private sendingAck: boolean = false;
  private timer: number = -1;
  private expires: number;
  private onNumber: (number: string) => void;
  private onEnd: (ok: boolean, action: InkAction | null) => void;

  constructor(peer: InkCastInvitation, outgoing: string, onNumber: (number: string) => void,
    onEnd: (ok: boolean, action: InkAction | null) => void,
    onPage: (state: InkCastPageState, enabled: boolean) => void) {
    if (peer.sends !== (outgoing.length > 0) || (peer.pages && peer.sends) || Date.now() >= peer.expires) {
      throw new Error('Invalid InkCast session');
    }
    this.tcp = socket.constructTLSSocketInstance();
    this.peer = peer;
    if (peer.pages) {
      this.pages = new InkCastPageChannel((frame: string) => {
        void this.sendPage(frame);
      }, onPage, () => this.finish(false));
    } else {
      this.frames = new InkCastFrames(outgoing);
    }
    this.expires = peer.expires;
    this.onNumber = onNumber;
    this.onEnd = onEnd;
  }

  private deadline(milliseconds: number): void {
    if (this.timer !== -1) clearTimeout(this.timer);
    const delay = Math.max(1, Math.min(milliseconds, this.expires - Date.now()));
    this.timer = setTimeout(() => this.finish(false), delay);
  }

  private finish(ok: boolean): void {
    if (this.finished) return;
    this.finished = true;
    if (this.timer !== -1) clearTimeout(this.timer);
    this.timer = -1;
    this.peer = null;
    this.pages?.close();
    void this.shutdown();
    this.onEnd(ok, ok && this.frames !== null ? this.frames.incoming : null);
  }

  private async shutdown(): Promise<void> {
    try {
      this.tcp.off('message');
      this.tcp.off('close');
      this.tcp.off('error');
    } catch {}
    try { await this.tcp.close(); } catch {}
  }

  close(): void {
    this.finish(false);
  }

  move(step: number): void {
    if (!this.finished) this.pages?.move(step);
  }

  private async sendPage(frame: string): Promise<void> {
    try {
      if (!this.finished) await this.tcp.send(frame);
    } catch {
      this.finish(false);
    }
  }

  async connect(): Promise<void> {
    const peer = this.peer;
    this.peer = null;
    if (this.finished || peer === null) return;
    try {
      this.deadline(8000);
      this.tcp.on('error', () => this.finish(false));
      this.tcp.on('close', () => { if (!this.sendingAck) this.finish(false); });
      this.tcp.on('message', (event: socket.SocketMessageInfo) => { void this.message(event.message); });
      await this.tcp.bind({ address: '0.0.0.0', port: 0 });
      if (this.finished) return;
      await this.tcp.connect({
        address: { address: peer.address, port: peer.port },
        secureOptions: {
          ca: inkCastCertificatePem(peer),
          protocols: [socket.Protocol.TLSv12, socket.Protocol.TLSv13]
        }
      });
      if (this.finished) return;
      const remote = await this.tcp.getRemoteCertificate();
      if (this.finished) return;
      if (remote.encodingFormat !== 0 && remote.encodingFormat !== 1) {
        this.finish(false);
        return;
      }
      const encoded = remote.encodingFormat === 0 ? new util.Base64Helper().encodeToStringSync(remote.data) :
        new util.TextDecoder('utf-8').decodeToString(remote.data).replace(/-----BEGIN CERTIFICATE-----|-----END CERTIFICATE-----|\s/g, '');
      if (this.finished) return;
      if (encoded !== peer.certificate || Date.now() >= this.expires) {
        this.finish(false);
        return;
      }
      this.authenticated = true;
      await this.tcp.send(inkCastGreeting(peer));
    } catch {
      this.finish(false);
    }
  }

  private async message(data: ArrayBuffer): Promise<void> {
    if (this.finished) return;
    const pages = this.pages;
    if (!this.authenticated || (!pages?.approved && Date.now() >= this.expires) ||
      (pages !== null && data.byteLength > 256)) {
      this.finish(false);
      return;
    }
    try {
      const bytes = new Uint8Array(data);
      if (pages !== null && bytes.some((value: number): boolean => value > 127)) {
        this.finish(false);
        return;
      }
      const chunk = util.TextDecoder.create('utf-8', { fatal: true }).decodeToString(bytes);
      if (pages !== null) {
        const number = pages.number;
        pages.accept(chunk);
        if (this.finished) return;
        if (!number && pages.number) {
          this.deadline(120000);
          this.onNumber(pages.number);
        }
        if (pages.approved && this.timer !== -1) {
          // The ticket expires separately from the already approved page link.
          clearTimeout(this.timer);
          this.timer = -1;
        }
        return;
      }
      const frames = this.frames;
      if (frames === null) throw new Error('Missing InkCast channel');
      const prior = frames.number;
      const reply = frames.accept(chunk);
      if (!prior && frames.number) {
        this.deadline(120000);
        this.onNumber(frames.number);
      }
      if (reply.length > 0) {
        this.deadline(20000);
        this.sendingAck = frames.done;
        await this.tcp.send(reply);
      }
      if (frames.done) this.finish(true);
    } catch {
      this.finish(false);
    }
  }
}
