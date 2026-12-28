import { util } from '@kit.ArkTS';
import type { CloudPresentationEntry, CloudPresentationFrame } from '@inkcanvas/platform';
import { INKCAST_SCREEN_BYTES, validPresentationJpeg } from './InkCastPresentationWire';
import { labBase64Size, validLabFrame } from './LabBridgeProtocol';
import type { LabFrame } from './LabBridgeProtocol';

export enum CloudWatchEnd { Ended, Unauthorized, Connection, Timeout, Invalid }

export interface CloudWatchFrame {
  lab?: LabFrame;
  jpeg?: ArrayBuffer;
}

const FIRST_FRAME_MS = 20000;
const IDLE_FRAME_MS = 45000;
const POLL_MS = 420;

export class CloudPresentationWatch {
  private read: (id: string, after: number) => Promise<CloudPresentationFrame>;
  private cancelRead: () => void;
  private classify: (error: Object) => CloudWatchEnd;
  private pollTimer: number = -1;
  private timeoutTimer: number = -1;
  private reading: boolean = false;
  private lifetime: number = 0;
  private revision: number = 0;
  private sequence: number = 0;
  private failures: number = 0;

  constructor(read: (id: string, after: number) => Promise<CloudPresentationFrame>,
    cancelRead: () => void, classify: (error: Object) => CloudWatchEnd) {
    this.read = read;
    this.cancelRead = cancelRead;
    this.classify = classify;
  }

  start(entry: CloudPresentationEntry, present: (frame: CloudWatchFrame) => Promise<void>,
    ended: (reason: CloudWatchEnd) => void): void {
    this.stop();
    if (!/^[a-f0-9]{32}$/.test(entry.id) || (entry.kind !== 'lab' && entry.kind !== 'screen')) {
      ended(CloudWatchEnd.Invalid);
      return;
    }
    const lifetime = this.lifetime;
    this.revision = 0;
    this.sequence = 0;
    this.failures = 0;
    this.armTimeout(lifetime, FIRST_FRAME_MS, ended);
    void this.poll(lifetime, entry, present, ended);
  }

  stop(): void {
    this.lifetime++;
    clearTimeout(this.pollTimer);
    clearTimeout(this.timeoutTimer);
    this.pollTimer = -1;
    this.timeoutTimer = -1;
    if (this.reading) {
      this.reading = false;
      this.cancelRead();
    }
  }

  private finish(lifetime: number, reason: CloudWatchEnd, ended: (reason: CloudWatchEnd) => void): void {
    if (this.lifetime !== lifetime) return;
    this.stop();
    ended(reason);
  }

  private armTimeout(lifetime: number, delay: number, ended: (reason: CloudWatchEnd) => void): void {
    clearTimeout(this.timeoutTimer);
    this.timeoutTimer = setTimeout(() => this.finish(lifetime, CloudWatchEnd.Timeout, ended), delay);
  }

  private next(lifetime: number, entry: CloudPresentationEntry, present: (frame: CloudWatchFrame) => Promise<void>,
    ended: (reason: CloudWatchEnd) => void, delay: number): void {
    if (this.lifetime !== lifetime) return;
    this.pollTimer = setTimeout(() => { void this.poll(lifetime, entry, present, ended); }, delay);
  }

  private parse(entry: CloudPresentationEntry, frame: CloudPresentationFrame): CloudWatchFrame | null {
    if (!Number.isSafeInteger(frame.revision) || frame.revision < this.revision) throw new Error('Invalid presentation revision');
    if (frame.data === null) {
      if (frame.revision !== this.revision) throw new Error('Missing newer presentation frame');
      return null;
    }
    if (frame.revision === this.revision) throw new Error('Repeated presentation frame');
    if (entry.kind === 'lab') {
      const lab = frame.data as LabFrame;
      if (!validLabFrame(lab) || lab.seq <= this.sequence) throw new Error('Invalid presentation series');
      this.sequence = lab.seq;
      return { lab: lab };
    }
    if (typeof frame.data !== 'string') throw new Error('Invalid JPEG encoding');
    const encoded = frame.data as string;
    const size = labBase64Size(encoded);
    if (size < 12 || size > INKCAST_SCREEN_BYTES) throw new Error('Invalid JPEG size');
    const bytes = new util.Base64Helper().decodeSync(encoded);
    if (bytes.length !== size || !validPresentationJpeg(bytes)) throw new Error('Invalid JPEG content');
    return { jpeg: bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer };
  }

  private async poll(lifetime: number, entry: CloudPresentationEntry, present: (frame: CloudWatchFrame) => Promise<void>,
    ended: (reason: CloudWatchEnd) => void): Promise<void> {
    if (this.lifetime !== lifetime) return;
    let frame: CloudPresentationFrame;
    this.reading = true;
    try {
      frame = await this.read(entry.id, this.revision);
    } catch (error) {
      if (this.lifetime !== lifetime) return;
      this.reading = false;
      const reason = this.classify(error as Object);
      if (reason === CloudWatchEnd.Connection && ++this.failures < 3) {
        this.next(lifetime, entry, present, ended, this.failures * 850);
      } else {
        this.finish(lifetime, reason, ended);
      }
      return;
    }
    if (this.lifetime !== lifetime) return;
    this.reading = false;
    this.failures = 0;
    try {
      const update = this.parse(entry, frame);
      if (update !== null) {
        await present(update);
        if (this.lifetime !== lifetime) return;
        this.revision = frame.revision;
        this.armTimeout(lifetime, IDLE_FRAME_MS, ended);
      }
    } catch {
      this.finish(lifetime, CloudWatchEnd.Invalid, ended);
      return;
    }
    this.next(lifetime, entry, present, ended, POLL_MS);
  }
}
