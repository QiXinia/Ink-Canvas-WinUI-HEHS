export interface LabChannel {
  name: string;
  unit: string;
  values: number[];
}

export interface LabFrame {
  v: number;
  seq: number;
  title: string;
  running: boolean;
  xName: string;
  xUnit: string;
  x: number[];
  channels: LabChannel[];
}

export interface LabRequest {
  type: string;
  run?: number;
  sources?: string[];
  rate?: number;
  frame?: LabFrame;
  png?: string;
  name?: string;
  content?: string;
  base64?: string;
  enabled?: boolean;
  target?: string;
  frequency?: number;
  endFrequency?: number;
  duration?: number;
  amplitude?: number;
  action?: string;
}

const MAX_LAB_MESSAGE = 12 * 1024 * 1024;
export const MAX_LAB_TEXT = 4 * 1024 * 1024;
export const MAX_LAB_EXPORT = 8 * 1024 * 1024;
export const MAX_LAB_PNG = 2 * 1024 * 1024;
export const MAX_LAB_FRAME = 64 * 1024;

const REQUESTS: string[] = ['ready', 'start', 'stop', 'tone', 'insert', 'export', 'import', 'share', 'frame', 'close', 'external'];
const FRAME_FIELDS: string[] = ['v', 'seq', 'title', 'running', 'xName', 'xUnit', 'x', 'channels'];
const CHANNEL_FIELDS: string[] = ['name', 'unit', 'values'];

function textField(value: string, min: number, max: number): boolean {
  if (typeof value !== 'string' || /[\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/.test(value)) return false;
  const length = Array.from(value).length;
  return length >= min && length <= max && (min === 0 || value.trim().length !== 0);
}

function numericSeries(values: number[], expected: number): boolean {
  return Array.isArray(values) && values.length === expected &&
    values.every((value: number) => Number.isFinite(value) && Math.abs(value) <= 1e12);
}

export function validLabFrame(frame: LabFrame): boolean {
  if (frame === null || typeof frame !== 'object' || Array.isArray(frame) ||
    Object.keys(frame).length !== FRAME_FIELDS.length || Object.keys(frame).some((field: string) => !FRAME_FIELDS.includes(field)) ||
    frame.v !== 1 || !Number.isInteger(frame.seq) || frame.seq < 1 || frame.seq > 2147483647 ||
    typeof frame.running !== 'boolean' || !textField(frame.title, 1, 80) || !textField(frame.xName, 1, 32) ||
    !textField(frame.xUnit, 0, 16) || !Array.isArray(frame.x) || frame.x.length < 1 || frame.x.length > 256 ||
    !numericSeries(frame.x, frame.x.length) || !Array.isArray(frame.channels) ||
    frame.channels.length < 1 || frame.channels.length > 6) return false;
  return frame.channels.every((channel: LabChannel) => channel !== null && typeof channel === 'object' &&
    !Array.isArray(channel) && Object.keys(channel).length === CHANNEL_FIELDS.length &&
    Object.keys(channel).every((field: string) => CHANNEL_FIELDS.includes(field)) &&
    textField(channel.name, 1, 32) && textField(channel.unit, 0, 16) && numericSeries(channel.values, frame.x.length));
}

export function labBase64Size(data: string): number {
  if (typeof data !== 'string' || !data.length || data.length % 4 || /[^A-Za-z0-9+/=]/.test(data)) return -1;
  const end = data.indexOf('=');
  const padding = end < 0 ? 0 : data.length - end;
  if (padding > 2 || (padding === 2 && !data.endsWith('=='))) return -1;
  return data.length / 4 * 3 - padding;
}

export function readLabRequest(raw: string): LabRequest | null {
  if (typeof raw !== 'string' || !raw.length || raw.length > MAX_LAB_MESSAGE) return null;
  try {
    const event = JSON.parse(raw) as LabRequest;
    if (event === null || typeof event !== 'object' || Array.isArray(event) || !REQUESTS.includes(event.type)) return null;
    if (event.type === 'start') {
      const sources = event.sources;
      if (!validLabRun(event.run) || !Array.isArray(sources) || !sources.length || sources.length > 6 ||
        new Set<string>(sources).size !== sources.length || sources.some((source: string) =>
          typeof source !== 'string' || !/^[a-z]+$/.test(source)) ||
        !Number.isInteger(event.rate) || (event.rate ?? 0) < 1 || (event.rate ?? 0) > 48000) return null;
    } else if (event.type === 'stop' || event.type === 'tone') {
      if (!validLabRun(event.run)) return null;
    }
    if ((event.type === 'insert' || event.type === 'frame' || (event.type === 'share' && event.enabled === true)) &&
      (event.frame === undefined || !validLabFrame(event.frame))) return null;
    if (event.type === 'insert') {
      const bytes = event.png === undefined ? -1 : labBase64Size(event.png);
      if (!event.png?.startsWith('iVBORw0KGgo') || bytes <= 0 || bytes > MAX_LAB_PNG) return null;
    }
    if (event.type === 'share' && (typeof event.enabled !== 'boolean' ||
      (event.enabled && event.target !== 'cloud' && event.target !== 'lab'))) return null;
    return event;
  } catch { return null; }
}

function validLabRun(run: number | undefined): boolean {
  return run !== undefined && Number.isInteger(run) && run > 0 && run <= 2147483647;
}

export function labJavaScriptValue(data: Object): string {
  return JSON.stringify(data).replace(/</g, '\\u003c').replace(/\u2028/g, '\\u2028').replace(/\u2029/g, '\\u2029');
}

export function labExportName(name: string): string {
  const clean = name.replace(/[\\/:*?"<>|\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/g, '_').trim().slice(0, 110);
  if (!/^[^.].*\.(csv|json|phyphox|zip|xlsx)$/i.test(clean)) return '';
  return clean;
}
