import { MAX_LAB_FRAME } from './LabBridgeProtocol';

export const INKCAST_SCREEN_BYTES: number = 512 * 1024;
const SCREEN_EDGE = 4096;
const SCREEN_PIXELS = 8388608;
const HEADER_BYTES = 7;
const READY = '{"Version":2,"Type":"ready"}';
const CHECK = '{"Version":2,"Type":"check","Number":"';
export const INKCAST_FRAME_ACK = '{"Version":2,"Type":"received"}\n';

interface PresentationPacket {
  header: ArrayBuffer;
  bytes: ArrayBuffer;
}

function requirePresentation(value: boolean): void {
  if (!value) throw new Error('Invalid InkCast presentation frame');
}

export function validPresentationJpeg(bytes: Uint8Array): boolean {
  if (bytes.length < 12 || bytes.length > INKCAST_SCREEN_BYTES || bytes[0] !== 255 || bytes[1] !== 216) return false;
  let at = 2;
  while (at + 3 < bytes.length && bytes[at++] === 255) {
    while (at < bytes.length && bytes[at] === 255) at++;
    const marker = bytes[at++];
    if (marker === 0 || marker === 0xD9 || marker === 0xDA || at + 2 >= bytes.length) return false;
    const length = (bytes[at] << 8) | bytes[at + 1];
    if (length < 2 || at + length > bytes.length) return false;
    if (marker >= 0xC0 && marker <= 0xCF && marker !== 0xC4 && marker !== 0xC8 && marker !== 0xCC) {
      if (length < 8) return false;
      const height = (bytes[at + 3] << 8) | bytes[at + 4];
      const width = (bytes[at + 5] << 8) | bytes[at + 6];
      return width > 0 && height > 0 && width <= SCREEN_EDGE && height <= SCREEN_EDGE && width * height <= SCREEN_PIXELS;
    }
    at += length;
  }
  return false;
}

export function inkCastPresentationPacket(kind: number, bytes: ArrayBuffer): PresentationPacket {
  requirePresentation(kind === 5 ? validPresentationJpeg(new Uint8Array(bytes)) :
    kind === 6 && bytes.byteLength > 0 && bytes.byteLength <= MAX_LAB_FRAME);
  const header = new ArrayBuffer(HEADER_BYTES);
  const fields = new DataView(header);
  fields.setUint8(0, kind);
  fields.setUint32(1, bytes.byteLength);
  return { header, bytes };
}

export class InkCastProjectedFrames {
  number: string = '';
  ready: boolean = false;
  private line: string = '';
  private header: Uint8Array = new Uint8Array(HEADER_BYTES);
  private headerLength: number = 0;
  private payload: Uint8Array | null = null;
  private received: number = 0;
  private awaitingAck: boolean = false;

  acknowledge(): void { this.awaitingAck = false; }

  accept(data: Uint8Array): ArrayBuffer | null {
    requirePresentation(!this.awaitingAck && data.length > 0 && data.length <= INKCAST_SCREEN_BYTES + 263);
    let offset = 0;
    while (offset < data.length && !this.ready) {
      const value = data[offset++];
      if (value !== 10) {
        requirePresentation(value >= 32 && value <= 126 && this.line.length < 128);
        this.line += String.fromCharCode(value);
        continue;
      }
      if (!this.number) {
        requirePresentation(this.line.startsWith(CHECK) && this.line.endsWith('"}'));
        const number = this.line.slice(CHECK.length, -2);
        requirePresentation(/^\d{6}$/.test(number));
        this.number = number;
      } else {
        requirePresentation(this.line === READY);
        this.ready = true;
      }
      this.line = '';
    }
    while (offset < data.length && this.headerLength < HEADER_BYTES) {
      this.header[this.headerLength++] = data[offset++];
    }
    if (this.headerLength < HEADER_BYTES) return null;
    if (this.payload === null) {
      const header = new DataView(this.header.buffer);
      const length = header.getUint32(1);
      requirePresentation(header.getUint8(0) === 5 && header.getUint16(5) === 0 && length >= 12 && length <= INKCAST_SCREEN_BYTES);
      this.payload = new Uint8Array(length);
    }
    const remaining = data.length - offset;
    requirePresentation(remaining <= this.payload.length - this.received);
    this.payload.set(data.subarray(offset), this.received);
    this.received += remaining;
    if (this.received < this.payload.length) return null;
    requirePresentation(validPresentationJpeg(this.payload));
    const frame = this.payload.buffer;
    this.received = 0;
    this.headerLength = 0;
    this.payload = null;
    this.awaitingAck = true;
    return frame;
  }
}
