import { INK_ACTION_LIMIT, parseInkAction } from './InkCastAction';
import type { InkAction } from './InkCastAction';

export interface InkCastInvitation {
  address: string;
  port: number;
  sends: boolean;
  pages: boolean;
  expires: number;
  certificate: string;
  token: string;
}

function guard(valid: boolean): void {
  if (!valid) throw new Error('Invalid InkCast transfer');
}

export function parseInkCastInvitation(text: string, now: number = Date.now()): InkCastInvitation {
  guard(text.length >= 64 && text.length <= 2048);
  const parts = text.trim().split('|');
  guard(parts.length === 7 && parts[0] === 'INKCAST2' &&
    (parts[1] === 'push' || parts[1] === 'pull' || parts[1] === 'pages'));
  const address = parts[2];
  const octets = address.split('.');
  guard(octets.length === 4);
  for (const value of octets) {
    const n = Number(value);
    guard(Number.isInteger(n) && n >= 0 && n <= 255 && n.toString() === value);
  }
  guard(address === '127.0.0.1' || octets[0] === '10' || (octets[0] === '192' && octets[1] === '168') ||
    (octets[0] === '172' && Number(octets[1]) >= 16 && Number(octets[1]) <= 31));
  const port = Number(parts[3]);
  guard(Number.isInteger(port) && port.toString() === parts[3] && port >= 1024 && port <= 65535);
  const expires = Number(parts[4]);
  guard(Number.isSafeInteger(expires) && expires.toString() === parts[4] && expires > now && expires <= now + 150000);
  guard(/^[A-Za-z0-9_-]{32}$/.test(parts[5]) && /^[A-Za-z0-9_-]{256,1536}$/.test(parts[6]));
  const certificate = parts[6].replace(/-/g, '+').replace(/_/g, '/');
  guard(certificate.length % 4 !== 1);
  return {
    address, port, sends: parts[1] === 'push', pages: parts[1] === 'pages', expires,
    certificate: certificate + '='.repeat((4 - certificate.length % 4) % 4), token: parts[5]
  };
}

export function inkCastCertificatePem(peer: InkCastInvitation): string {
  let pem = '-----BEGIN CERTIFICATE-----\n';
  for (let i = 0; i < peer.certificate.length; i += 64) pem += peer.certificate.slice(i, i + 64) + '\n';
  return pem + '-----END CERTIFICATE-----\n';
}

export function inkCastGreeting(peer: InkCastInvitation): string {
  guard(!(peer.pages && peer.sends));
  const mode = peer.pages ? 'pages' : peer.sends ? 'push' : 'pull';
  return JSON.stringify({ Version: 2, Type: 'pair', Mode: mode, Token: peer.token }) + '\n';
}

const READY = '{"Version":2,"Type":"ready"}';
const RECEIVED = '{"Version":2,"Type":"received"}';

function checkNumber(line: string): string {
  const prefix = '{"Version":2,"Type":"check","Number":"';
  guard(line.startsWith(prefix) && line.endsWith('"}'));
  const number = line.slice(prefix.length, -2);
  guard(/^\d{6}$/.test(number));
  return number;
}

// Run the same bounded NDJSON state machine with the system TLS socket and in headless interop tests.
export class InkCastFrames {
  number: string = '';
  incoming: InkAction | null = null;
  done: boolean = false;
  private outgoing: string;
  private phase: number = 0;
  private fragments: string[] = [];
  private size: number = 0;

  constructor(outgoing: string) {
    this.outgoing = outgoing;
    guard(outgoing.length <= INK_ACTION_LIMIT);
  }

  private frame(line: string): string {
    if (this.phase === 0) {
      this.number = checkNumber(line);
      this.phase = 1;
      return '';
    }
    if (this.phase === 1) {
      guard(line === READY);
      this.phase = 2;
      return this.outgoing.length > 0 ? this.outgoing + '\n' : '';
    }
    guard(this.phase === 2);
    this.done = true;
    this.phase = 3;
    if (this.outgoing.length > 0) {
      guard(line === RECEIVED);
      return '';
    }
    this.incoming = parseInkAction(line);
    return RECEIVED + '\n';
  }

  accept(chunk: string): string {
    guard(!this.done && !/[^\x00-\x7F]/.test(chunk));
    let response = '';
    let start = 0;
    while (start < chunk.length) {
      const end = chunk.indexOf('\n', start);
      const limit = this.phase === 2 && this.outgoing.length === 0 ? INK_ACTION_LIMIT : 128;
      const length = (end < 0 ? chunk.length : end) - start;
      this.size += length;
      guard(this.size <= limit && this.fragments.length < 65536);
      this.fragments.push(chunk.slice(start, start + length));
      if (end < 0) break;
      response = this.frame(this.fragments.join(''));
      this.size = 0;
      this.fragments = [];
      start = end + 1;
      guard(start === chunk.length || (!this.done && response.length === 0));
    }
    return response;
  }
}

export interface InkCastPageState {
  index: number;
  count: number;
  busy: boolean;
}

function pageRequest(step: number): string {
  return '{"Version":2,"Type":"page","Step":' + step.toString() + '}\n';
}

// The page channel only handles a six-digit check, ready and one reply per
// request. Keep each frame bounded and never dispatch arbitrary JSON or ink.
export class InkCastPageFrames {
  number: string = '';
  state: InkCastPageState | null = null;
  waiting: boolean = false;
  private ready: boolean = false;
  private fragment: string = '';

  canRequest(step: number): boolean {
    const status = this.state;
    return status !== null && !this.waiting && (step === 0 || (!status.busy &&
      ((step === -1 && status.index > 1) || (step === 1 && status.index < status.count))));
  }

  request(step: number): string {
    guard(this.canRequest(step));
    this.waiting = true;
    return pageRequest(step);
  }

  private frame(line: string): string {
    if (!this.number) {
      this.number = checkNumber(line);
      return '';
    }
    if (!this.ready) {
      guard(line === READY);
      this.ready = true;
      this.waiting = true;
      return pageRequest(0);
    }
    guard(this.waiting);
    const fields = /^\{"Version":2,"Type":"pages","Index":([1-9]\d{0,9}),"Count":([1-9]\d{0,9}),"Busy":(true|false)\}$/.exec(line);
    if (fields === null) throw new Error('Invalid InkCast page state');
    const index = Number(fields[1]);
    const count = Number(fields[2]);
    guard(index <= count && count <= 2147483647);
    this.state = { index, count, busy: fields[3] === 'true' };
    this.waiting = false;
    return '';
  }

  accept(chunk: string): string {
    guard(chunk.length <= 256 && !/[^\x20-\x7e\n]/.test(chunk) && (!this.ready || this.waiting));
    let response = '';
    let start = 0;
    while (start < chunk.length) {
      const end = chunk.indexOf('\n', start);
      this.fragment += chunk.slice(start, end < 0 ? chunk.length : end);
      guard(this.fragment.length <= 128);
      if (end < 0) break;
      response = this.frame(this.fragment);
      this.fragment = '';
      start = end + 1;
      // The check and ready may share a TLS record. A status needs a query first.
      guard(start === chunk.length || !this.ready);
    }
    return response;
  }
}
