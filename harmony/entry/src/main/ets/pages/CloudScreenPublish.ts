import { validPresentationJpeg } from './InkCastPresentationWire';

export enum CloudScreenPhase { Idle, SigningIn, Ready, Waiting, Live, Closed }
export enum CloudScreenEnd { None, Capture, Network, Unauthorized, Timeout, Ended }

export interface CloudScreenCapture {
  start: (frame: (jpeg: ArrayBuffer) => void, stopped: (code: number) => void) => boolean;
  stop: () => void;
}

export interface CloudScreenConnection {
  signIn: (address: string, account: string, password: string) => Promise<void>;
  create: (title: string) => Promise<string>;
  upload: (id: string, sequence: number, frame: ArrayBuffer) => Promise<number>;
  stop: (id: string) => Promise<void>;
  cancel: () => void;
  close: () => void;
  failure: (error: Object) => CloudScreenEnd;
}

const FRAME_SPACING_MS = 370;
const FRAME_TIMEOUT_MS = 45000;
const SESSION_LIMIT_MS = 30 * 60 * 1000;

export class CloudScreenPublish {
  private phase: CloudScreenPhase = CloudScreenPhase.Idle;
  private connection: CloudScreenConnection;
  private capture: CloudScreenCapture;
  private changed: (phase: CloudScreenPhase, reason: CloudScreenEnd) => void;
  private title: string = '';
  private id: string = '';
  private creating: Promise<void> | null = null;
  private closing: Promise<void> | null = null;
  private captureStarted: boolean = false;
  private uploading: boolean = false;
  private nextFrameAt: number = 0;
  private revision: number = 0;
  private sequence: number = 0;
  private pending: ArrayBuffer | null = null;
  private sendTimer: number = -1;
  private frameDeadline: number = -1;
  private sessionDeadline: number = -1;

  constructor(connection: CloudScreenConnection, capture: CloudScreenCapture,
    changed: (phase: CloudScreenPhase, reason: CloudScreenEnd) => void) {
    this.connection = connection;
    this.capture = capture;
    this.changed = changed;
  }

  async signIn(address: string, account: string, password: string): Promise<void> {
    if (this.phase !== CloudScreenPhase.Idle) return;
    this.update(CloudScreenPhase.SigningIn);
    if (this.closed()) return;
    try {
      await this.connection.signIn(address, account, password);
      if (!this.closed()) this.update(CloudScreenPhase.Ready);
    } catch (error) {
      this.fail(error as Object);
    }
  }

  choose(title: string): void {
    if (this.phase !== CloudScreenPhase.Ready) return;
    this.title = title;
    this.update(CloudScreenPhase.Waiting);
    if (this.closed()) return;
    this.armFrameTimeout();
    this.sessionDeadline = setTimeout(() => { void this.stop(CloudScreenEnd.Ended); }, SESSION_LIMIT_MS);
    this.captureStarted = true;
    try {
      if (this.capture.start((frame: ArrayBuffer) => this.offer(frame), () => { void this.stop(CloudScreenEnd.Capture); })) return;
    } catch { /* Stop and report through the same path as system cancellation. */ }
    void this.stop(CloudScreenEnd.Capture);
  }

  stop(reason: CloudScreenEnd = CloudScreenEnd.None): Promise<void> {
    if (this.closing !== null) return this.closing;
    if (this.phase === CloudScreenPhase.Closed) return Promise.resolve();
    this.phase = CloudScreenPhase.Closed;
    this.pending = null;
    clearTimeout(this.sendTimer);
    clearTimeout(this.frameDeadline);
    clearTimeout(this.sessionDeadline);
    if (this.captureStarted) this.capture.stop();
    const creating = this.creating;
    // Wait for an in-flight creation to disclose its ID so we can close it. No frames are sent after this point.
    if (creating === null) this.connection.cancel();
    this.closing = this.release(creating);
    this.changed(this.phase, reason);
    return this.closing;
  }

  private armFrameTimeout(): void {
    clearTimeout(this.frameDeadline);
    this.frameDeadline = setTimeout(() => { void this.stop(CloudScreenEnd.Timeout); }, FRAME_TIMEOUT_MS);
  }

  private update(phase: CloudScreenPhase): void {
    this.phase = phase;
    this.changed(phase, CloudScreenEnd.None);
  }

  private fail(error: Object): void {
    if (!this.closed()) void this.stop(this.connection.failure(error));
  }

  private closed(): boolean { return this.phase === CloudScreenPhase.Closed; }

  private offer(frame: ArrayBuffer): void {
    if (this.phase !== CloudScreenPhase.Waiting && this.phase !== CloudScreenPhase.Live) return;
    const jpeg = new Uint8Array(frame);
    if (!validPresentationJpeg(jpeg) || jpeg[jpeg.length - 2] !== 255 || jpeg[jpeg.length - 1] !== 217) return;
    this.pending = frame;
    if (this.id) this.schedule();
    else if (this.creating === null) {
      this.armFrameTimeout();
      this.creating = this.open();
    }
  }

  private async open(): Promise<void> {
    try {
      this.id = await this.connection.create(this.title);
    } catch (error) {
      this.fail(error as Object);
    } finally {
      this.creating = null;
    }
    this.schedule();
  }

  private schedule(): void {
    if (this.phase === CloudScreenPhase.Closed || this.pending === null || !this.id || this.uploading || this.sendTimer >= 0) return;
    const delay = Math.max(0, Math.min(FRAME_SPACING_MS, this.nextFrameAt - Date.now()));
    if (delay === 0) {
      void this.send();
      return;
    }
    this.sendTimer = setTimeout(() => {
      this.sendTimer = -1;
      void this.send();
    }, delay);
  }

  private async send(): Promise<void> {
    const frame = this.pending;
    if (this.phase === CloudScreenPhase.Closed || frame === null) return;
    this.pending = null;
    this.uploading = true;
    this.nextFrameAt = Date.now() + FRAME_SPACING_MS;
    try {
      const revision = await this.connection.upload(this.id, ++this.sequence, frame);
      if (this.closed()) return;
      if (!Number.isSafeInteger(revision) || revision <= this.revision) throw new Error('Invalid cloud screen revision');
      this.revision = revision;
      this.armFrameTimeout();
      if (this.phase === CloudScreenPhase.Waiting) this.update(CloudScreenPhase.Live);
    } catch (error) {
      this.fail(error as Object);
    } finally {
      this.uploading = false;
      this.schedule();
    }
  }

  private async release(creating: Promise<void> | null): Promise<void> {
    try {
      if (creating !== null) await creating;
      if (this.id) await this.connection.stop(this.id);
    } catch { /* The server expires a disconnected presentation. */ }
    finally { this.connection.close(); }
  }
}
