import { socket } from '@kit.NetworkKit';
import { util } from '@kit.ArkTS';
import { hilog } from '@kit.PerformanceAnalysisKit';
import type { BusinessError } from '@kit.BasicServicesKit';
import { DEBUG } from 'BuildProfile';
import { INK_ACTION_LIMIT } from './InkCastAction';
import type { InkAction } from './InkCastAction';
import { InkCastFrames, InkCastMediaFrames, inkCastCertificatePem, inkCastGreeting } from './InkCastWire';
import type { InkCastInvitation, InkCastPageState, InkCastMediaPacket } from './InkCastWire';
import { InkCastPageChannel } from './InkCastPages';
import { INKCAST_FRAME_ACK, INKCAST_SCREEN_BYTES, InkCastProjectedFrames } from './InkCastPresentationWire';

enum InkCastConnectionStage {
  Bind = 'bind', Connect = 'connect', PeerCertificate = 'peer certificate', Greeting = 'greeting',
  MessageReceived = 'message received', FrameParseError = 'frame parse error', Timeout = 'timeout',
  MessageBuffer = 'message buffer rejected', MessageLimit = 'message size rejected',
  CallbackMissing = 'callback payload missing', PayloadBuffer = 'payload array buffer', PayloadView = 'payload byte view',
  RemoteSize = 'remote size rejected',
  NotAuthenticated = 'message before authentication', TicketExpired = 'message after ticket expiry',
  ControlAscii = 'control ASCII rejected', TextDecode = 'text decode rejected', Protocol = 'protocol frame rejected',
  Number = 'number', Ready = 'ready', Closed = 'closed'
}

export interface InkCastBoundRoute {
  open(port: number, lost: () => void): Promise<socket.TLSSocket>;
  verified(): Promise<boolean>;
  close(): void;
}

// An outbound TLS connection, distinct from the legacy InkCast classroom demonstration socket.
// The trust anchor applies only to this socket. Never fall back to plaintext or disable validation.
export class InkCastTransport {
  private tcp: socket.TLSSocket | null = null;
  private easyTier: InkCastBoundRoute | null;
  private onRouteLost: () => void;
  private peer: InkCastInvitation | null;
  private frames: InkCastFrames | null = null;
  private pages: InkCastPageChannel | null = null;
  private presentation: InkCastMediaFrames | null = null;
  private projected: InkCastProjectedFrames | null = null;
  private presentationKind: number = 0;
  private live: boolean = false;
  private onReady: () => void;
  private finished: boolean = false;
  private authenticated: boolean = false;
  private sendingAck: boolean = false;
  private timer: number = -1;
  private expires: number;
  private onNumber: (number: string) => void;
  private onEnd: (ok: boolean, action: InkAction | null) => void;
  private onProjectFrame: (bytes: ArrayBuffer) => Promise<void>;
  private diagnosticStage: InkCastConnectionStage = InkCastConnectionStage.Bind;
  private firstMessageLogged: boolean = false;

  constructor(peer: InkCastInvitation, outgoing: string, onNumber: (number: string) => void,
    onEnd: (ok: boolean, action: InkAction | null) => void,
    onPage: (state: InkCastPageState, enabled: boolean) => void, onReady: () => void = () => {},
    onProjectFrame: (bytes: ArrayBuffer) => Promise<void> = async () => {}, route: InkCastBoundRoute | null = null,
    onRouteLost: () => void = () => {}) {
    if (peer.sends !== (outgoing.length > 0) || (peer.pages && peer.sends) || Date.now() >= peer.expires) {
      throw new Error('Invalid InkCast session');
    }
    this.easyTier = route;
    if (route === null) this.tcp = socket.constructTLSSocketInstance();
    this.onRouteLost = onRouteLost;
    this.peer = peer;
    this.onReady = onReady;
    this.onProjectFrame = onProjectFrame;
    this.live = peer.live === true;
    this.presentationKind = peer.presentation === 'screen' ? 5 : peer.presentation === 'lab' ? 6 : 0;
    if (peer.presentation === 'project') {
      this.projected = new InkCastProjectedFrames();
    } else if (peer.media || peer.live || this.presentationKind > 0) {
      this.presentation = new InkCastMediaFrames();
    } else if (peer.pages) {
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
    this.timer = setTimeout(() => {
      this.trace(InkCastConnectionStage.Timeout);
      this.finish(false);
    }, delay);
  }

  private trace(stage: InkCastConnectionStage, code: number = 0): void {
    if (!DEBUG) return;
    this.diagnosticStage = stage;
    hilog.info(0, 'InkCastConnect', 'stage=%{public}s code=%{public}d', stage, code);
  }

  private errorCode(error: BusinessError): number {
    return DEBUG && Number.isSafeInteger(error?.code) ? error.code : 0;
  }

  private rejectFrame(stage: InkCastConnectionStage, code: number = 0): void {
    if (this.finished) return;
    this.trace(InkCastConnectionStage.FrameParseError);
    this.trace(stage);
    this.finish(false, code);
  }

  private finish(ok: boolean, code: number = 0): void {
    if (this.finished) return;
    this.finished = true;
    if (code !== 0) this.trace(this.diagnosticStage, code);
    this.trace(InkCastConnectionStage.Closed, code);
    if (this.timer !== -1) clearTimeout(this.timer);
    this.timer = -1;
    this.peer = null;
    this.pages?.close();
    this.easyTier?.close();
    void this.shutdown();
    this.onEnd(ok, ok && this.frames !== null ? this.frames.incoming : null);
  }

  private async shutdown(): Promise<void> {
    const tcp = this.tcp;
    this.tcp = null;
    if (tcp === null) return;
    try {
      tcp.off('message');
      tcp.off('close');
      tcp.off('error');
    } catch {}
    try { await tcp.close(); } catch {}
  }

  close(): void {
    this.finish(false);
  }

  move(step: number): void {
    if (!this.finished) this.pages?.move(step);
  }

  async present(packet: InkCastMediaPacket): Promise<void> {
    const presentation = this.presentation;
    const tcp = this.tcp;
    if (this.finished || tcp === null || presentation === null || !presentation.ready || presentation.waiting) return;
    if (this.presentationKind > 0) {
      if (packet.header.byteLength !== 7) { this.finish(false); return; }
      const header = new DataView(packet.header);
      if (header.getUint8(0) !== this.presentationKind || header.getUint16(5) !== 0 ||
        header.getUint32(1) !== packet.bytes.byteLength) { this.finish(false); return; }
    }
    presentation.waiting = true;
    this.deadline(this.live ? 8000 : this.presentationKind > 0 ? 45000 : 65000);
    try {
      await tcp.send(packet.header);
      for (let offset = 0; offset < packet.bytes.byteLength && !this.finished; offset += 65536) {
        await tcp.send(packet.bytes.slice(offset, Math.min(offset + 65536, packet.bytes.byteLength)));
      }
    } catch { this.finish(false); }
  }

  private async sendPage(frame: string): Promise<void> {
    try {
      if (!this.finished) await this.tcp?.send(frame);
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
      this.trace(InkCastConnectionStage.Bind);
      const route = this.easyTier;
      let tcp: socket.TLSSocket;
      if (route !== null) {
        try {
          tcp = await route.open(peer.port, () => { this.finish(false); this.onRouteLost(); });
        } catch (error) {
          if (!this.finished) {
            this.finish(false, this.errorCode(error as BusinessError));
            this.onRouteLost();
          }
          return;
        }
      } else {
        if (this.tcp === null) return;
        tcp = this.tcp;
      }
      if (this.finished) {
        try { await tcp.close(); } catch {}
        return;
      }
      this.tcp = tcp;
      // A native TLS socket requires binding before event subscription. The VPN
      // route already bound and connected its TCP socket before upgrading it.
      if (route === null) await tcp.bind({ address: '0.0.0.0', port: 0 });
      if (this.finished) return;
      tcp.on('error', (error: BusinessError) => this.finish(false, this.errorCode(error)));
      tcp.on('close', () => { if (!this.sendingAck) this.finish(false); });
      tcp.on('message', (event: socket.SocketMessageInfo) => { void this.message(event); });
      if (this.finished) return;
      this.trace(InkCastConnectionStage.Connect);
      await tcp.connect({
        address: { address: peer.address, port: peer.port },
        secureOptions: {
          ca: inkCastCertificatePem(peer),
          protocols: [socket.Protocol.TLSv12, socket.Protocol.TLSv13]
        }
      });
      if (this.finished) return;
      if (route !== null && !await route.verified()) {
        this.finish(false);
        this.onRouteLost();
        return;
      }
      this.trace(InkCastConnectionStage.PeerCertificate);
      const remote = await tcp.getRemoteCertificate();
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
      this.trace(InkCastConnectionStage.Greeting);
      await tcp.send(inkCastGreeting(peer));
    } catch (error) {
      this.finish(false, this.errorCode(error as BusinessError));
    }
  }

  private async message(event: socket.SocketMessageInfo | undefined): Promise<void> {
    const tcp = this.tcp;
    if (this.finished || tcp === null) return;
    const traceShape = DEBUG && !this.firstMessageLogged;
    if (traceShape) {
      this.firstMessageLogged = true;
      this.trace(InkCastConnectionStage.MessageReceived);
    }
    const pages = this.pages;
    const presentation = this.presentation;
    const projected = this.projected;
    if (!this.authenticated) { this.rejectFrame(InkCastConnectionStage.NotAuthenticated); return; }
    if (!pages?.approved && !presentation?.ready && !projected?.ready && Date.now() >= this.expires) {
      this.rejectFrame(InkCastConnectionStage.TicketExpired); return;
    }
    const control = pages !== null || presentation !== null;
    const limit = control ? 256 : projected !== null ? INKCAST_SCREEN_BYTES + 263 : INK_ACTION_LIMIT + 129;
    let bytes: Uint8Array | null;
    try {
      bytes = this.socketBytes(event, limit, traceShape);
    } catch (error) {
      this.rejectFrame(InkCastConnectionStage.MessageBuffer, this.errorCode(error as BusinessError)); return;
    }
    if (bytes === null) return;
    let failure = InkCastConnectionStage.Protocol;
    let parsing = true;
    try {
      if (projected !== null) {
        const hadNumber = projected.number.length > 0;
        const wasReady = projected.ready;
        const frame = projected.accept(bytes);
        parsing = false;
        if (!hadNumber && projected.number) {
          this.trace(InkCastConnectionStage.Number);
          this.deadline(120000);
          this.onNumber(projected.number);
        }
        if (!wasReady && projected.ready) {
          this.trace(InkCastConnectionStage.Ready);
          this.expires = Date.now() + 1800000;
          this.deadline(45000);
          this.onReady();
        }
        if (frame !== null) {
          await this.onProjectFrame(frame);
          if (this.finished || this.tcp !== tcp) return;
          projected.acknowledge();
          this.deadline(45000);
          await tcp.send(INKCAST_FRAME_ACK);
        }
        return;
      }
      let chunk = '';
      if (control) {
        for (const byte of bytes) {
          if (byte !== 10 && (byte < 32 || byte > 126)) {
            this.rejectFrame(InkCastConnectionStage.ControlAscii); return;
          }
          chunk += String.fromCharCode(byte);
        }
      } else {
        failure = InkCastConnectionStage.TextDecode;
        chunk = util.TextDecoder.create('utf-8', { fatal: true }).decodeToString(bytes);
      }
      failure = InkCastConnectionStage.Protocol;
      if (presentation !== null) {
        const hadNumber = presentation.number.length > 0;
        const wasReady = presentation.ready;
        const acknowledged = presentation.accept(chunk);
        parsing = false;
        if (!hadNumber && presentation.number) {
          this.trace(InkCastConnectionStage.Number);
          this.deadline(120000);
          this.onNumber(presentation.number);
        }
        if (!wasReady && presentation.ready) {
          this.trace(InkCastConnectionStage.Ready);
          this.expires = Date.now() + (this.live || this.presentationKind > 0 ? 1800000 : 75000);
          this.deadline(this.live ? 30000 : this.presentationKind > 0 ? 45000 : 65000);
          this.onReady();
        }
        if (acknowledged) {
          if (this.live) this.deadline(12000);
          else if (this.presentationKind > 0) this.deadline(45000);
          else this.finish(true);
        }
        return;
      }
      if (pages !== null) {
        const number = pages.number;
        pages.accept(chunk);
        parsing = false;
        if (this.finished) return;
        if (!number && pages.number) {
          this.trace(InkCastConnectionStage.Number);
          this.deadline(120000);
          this.onNumber(pages.number);
        }
        if (pages.approved && this.timer !== -1) {
          this.trace(InkCastConnectionStage.Ready);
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
      parsing = false;
      if (!prior && frames.number) {
        this.trace(InkCastConnectionStage.Number);
        this.deadline(120000);
        this.onNumber(frames.number);
      }
      if (reply.length > 0) {
        this.deadline(20000);
        this.sendingAck = frames.done;
        await tcp.send(reply);
      }
      if (frames.done) this.finish(true);
    } catch (error) {
      const code = this.errorCode(error as BusinessError);
      if (parsing) this.rejectFrame(failure, code);
      else this.finish(false, code);
    }
  }

  private socketBytes(event: socket.SocketMessageInfo | undefined, limit: number, traceShape: boolean): Uint8Array | null {
    // NetStack TLS monitor.cpp exposes a Uint8Array for SocketMessageInfo.message.
    // The SDK contract also declares ArrayBuffer, which has no view offset.
    const data: Object | undefined = event?.message;
    if (data == null) { this.rejectFrame(InkCastConnectionStage.CallbackMissing); return null; }
    const reported = event?.remoteInfo?.size;
    const array = data as ArrayBuffer;
    const declared = array.byteLength;
    if (!Number.isSafeInteger(declared) || declared < 0) { this.rejectFrame(InkCastConnectionStage.MessageBuffer); return null; }
    if (reported !== undefined && reported !== declared) {
      this.rejectFrame(InkCastConnectionStage.RemoteSize); return null;
    }
    if (declared > limit) { this.rejectFrame(InkCastConnectionStage.MessageLimit); return null; }
    if (ArrayBuffer.isView(data)) {
      if (!new util.types().isUint8Array(data)) {
        this.rejectFrame(InkCastConnectionStage.MessageBuffer); return null;
      }
      const payload = data as Uint8Array;
      if (traceShape) this.trace(InkCastConnectionStage.PayloadView);
      return new Uint8Array(payload.buffer, payload.byteOffset, declared);
    }
    // DataView validates the actual backing storage, even when created in another realm.
    const region = new DataView(array);
    if (region.byteLength !== declared) { this.rejectFrame(InkCastConnectionStage.MessageBuffer); return null; }
    if (traceShape) this.trace(InkCastConnectionStage.PayloadBuffer);
    return new Uint8Array(region.buffer, region.byteOffset, declared);
  }
}
