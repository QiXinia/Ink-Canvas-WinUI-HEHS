// @parity src/InkCanvas.App/App.xaml.cs
import { OFFICE_TYPES, OPEN_DOCUMENT_TYPES } from './OfficeContract';

export interface IncomingCourseware {
  uri: string;
  format: string;
}

export const VIEW_DOCUMENT = 'ohos.want.action.viewData';
export const SHARE_DOCUMENT = 'ohos.want.action.sendData';
const ENB_UTD = 'hehs.inkcanvas.qiqi.enb';
const ENB_VIEW_TYPES: string[] = [ENB_UTD, 'application/vnd.inkcanvas.enb', 'application/x-enb'];

export interface IncomingDialogSize {
  width: number;
  labelHeight: number;
}

// Leave the title and both 44 vp actions in the frame. Only the filename scrolls
// when the split window is short or the user increases the system text size.
export function incomingDialogSize(width: number, height: number): IncomingDialogSize {
  return {
    width: Math.max(1, Math.min(440, width - 24)),
    labelHeight: Math.max(44, Math.min(110, height - 144))
  };
}

// Display only the last path segment. Preserve the actual read grant separately, even when
// a provider sends an opaque document ID or a filename containing bidirectional controls.
export function incomingFileLabel(payload: string): string {
  try {
    const item = JSON.parse(payload) as IncomingCourseware | null;
    if (item === null || (item.format !== 'enb' && item.format !== 'pdf' && !OFFICE_TYPES.includes(item.format))) return '';
    const last = item.uri.substring(item.uri.lastIndexOf('/') + 1);
    const name = decodeURIComponent(last).replace(/[\u0000-\u001f\u007f-\u009f\u061c\u200e\u200f\u2028-\u202e\u2066-\u2069]/g, '').trim();
    if (!name || /[\\/]/.test(name)) return '';
    const shown = name.toLowerCase().endsWith('.' + item.format) ? name : name + '.' + item.format;
    if (shown.length <= 96) return shown;
    const start = shown.substring(0, 68).replace(/[\uD800-\uDBFF]$/, '');
    const end = shown.substring(shown.length - 25).replace(/^[\uDC00-\uDFFF]/, '');
    return start + '…' + end;
  } catch { return ''; }
}

// Only accept a local, granted file. Do not turn an incoming string into a filesystem path.
// CoreFileKit must open the unmodified URI using the caller's read grant.
export function parseIncomingFile(action: string, uri: string, type: string, flags: number,
  ownBundle: string): IncomingCourseware | null {
  if (action !== VIEW_DOCUMENT || (flags & 1) === 0 || type.length > 256) return null;
  const declared = type.split(';')[0].trim().toLowerCase();
  const isEnb = ENB_VIEW_TYPES.includes(declared);
  const file = localDocument(uri, isEnb ? 'enb' : OPEN_DOCUMENT_TYPES.get(declared) ?? '', ownBundle);
  if (isEnb || file?.format === 'enb') return file?.format === 'enb' && (isEnb || type.trim() === '') ? file : null;
  return file;
}

// ShareKit supplies a typed file record, never an arbitrary Want parameter or link text.
export function parseSharedFile(uri: string, utd: string, flags: number, ownBundle: string): IncomingCourseware | null {
  if ((flags & 1) === 0 || utd.length > 256) return null;
  const declared = utd.toLowerCase();
  const format = declared === ENB_UTD ? 'enb' : OPEN_DOCUMENT_TYPES.get(declared);
  if (!format) return null;
  const file = localDocument(uri, format, ownBundle);
  return file !== null && (file.format === format || (file.format === 'pps' && format === 'ppt')) ? file : null;
}

// Only EntryAbility stores validated grants here. Recheck the path and format before
// consuming one in case a stale or malformed in-memory value survived a window rebuild.
export function pendingDocument(payload: string, ownBundle: string): IncomingCourseware | null {
  if (!payload || payload.length > 16384) return null;
  try {
    const file = JSON.parse(payload) as IncomingCourseware | null;
    if (file === null || typeof file.uri !== 'string' || typeof file.format !== 'string') return null;
    const checked = localDocument(file.uri, file.format, ownBundle);
    return checked !== null && checked.format === file.format ? checked : null;
  } catch { return null; }
}

function localDocument(uri: string, hint: string, ownBundle: string): IncomingCourseware | null {
  if (uri.length > 8192 || !uri.startsWith('file://') || /[\\?#\u0000-\u001F\u007F]/.test(uri)) return null;
  const parts = uri.substring(7).split('/');
  const authority = parts[0].toLowerCase();
  if (parts.length < 2 || !/^[a-z0-9_][a-z0-9_.-]*$/.test(authority) ||
    authority.includes('..') || authority === ownBundle.toLowerCase()) return null;
  let name = '';
  for (let i = 1; i < parts.length; i++) {
    try {
      name = decodeURIComponent(parts[i]);
    } catch { return null; }
    if (!name || name === '.' || name === '..' || /[\\/\u0000-\u001F\u007F]/.test(name)) return null;
  }
  const dot = name.lastIndexOf('.');
  const ext = dot >= 0 ? name.substring(dot + 1).toLowerCase() : hint;
  if (dot === 0 || (ext !== 'enb' && ext !== 'pdf' && !OFFICE_TYPES.includes(ext))) return null;
  return { uri: uri, format: ext };
}
