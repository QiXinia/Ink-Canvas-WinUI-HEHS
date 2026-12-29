import { util, xml } from '@kit.ArkTS';
import type { EnbElement } from './EnbModel';

export class OfficeElement implements EnbElement {
  readonly attributes: Map<string, string> = new Map();
  readonly children: OfficeElement[] = [];
  readonly name: string;
  readonly parent: OfficeElement | null;
  text: string = '';

  constructor(name: string, parent: OfficeElement | null) {
    this.name = name;
    this.parent = parent;
  }

  child(name: string): OfficeElement | undefined {
    return this.children.find((element: OfficeElement) => element.name === name);
  }

  attribute(name: string): string {
    for (const key of this.attributes.keys()) {
      if (localName(key) === name) return this.attributes.get(key) ?? '';
    }
    return '';
  }

  relationship(name: string): string {
    for (const key of this.attributes.keys()) {
      const colon = key.indexOf(':');
      if (colon < 1 || key.substring(colon + 1) !== name) continue;
      const namespace = 'xmlns:' + key.substring(0, colon);
      let node: OfficeElement | null = this;
      while (node !== null) {
        const uri = node.attributes.get(namespace);
        if (uri !== undefined) {
          if (uri === 'http://schemas.openxmlformats.org/officeDocument/2006/relationships' ||
            uri === 'http://purl.oclc.org/ooxml/officeDocument/relationships') return this.attributes.get(key) ?? '';
          break;
        }
        node = node.parent;
      }
    }
    return '';
  }
}

function localName(name: string): string {
  return name.substring(name.lastIndexOf(':') + 1);
}

function officeXmlUtf8(bytes: Uint8Array, maxBytes: number): Uint8Array {
  const littleEndian = bytes.length >= 2 && bytes[0] === 0xff && bytes[1] === 0xfe;
  const bigEndian = bytes.length >= 2 && bytes[0] === 0xfe && bytes[1] === 0xff;
  if (!littleEndian && !bigEndian) {
    if (bytes.includes(0)) throw new Error('Office XML 无效');
    return bytes;
  }

  if (bytes.length % 2 !== 0) throw new Error('Office XML 无效');
  const encoding = littleEndian ? 'utf-16le' : 'utf-16be';
  const input = new Uint8Array(bytes.subarray(2));
  let decoded = util.TextDecoder.create(encoding, { fatal: true }).decodeToString(input);
  if (decoded.includes('\u0000')) throw new Error('Office XML 无效');
  const header = /^<\?xml[ \t\r\n]+[^?]*\?>/.exec(decoded);
  if (header !== null) {
    const declaration = /\bencoding\s*=\s*(['"])([\w.-]+)\1/.exec(header[0]);
    if (declaration !== null) {
      const declared = declaration[2].toLowerCase();
      if (declared !== 'utf-16' && declared !== encoding) throw new Error('Office XML 无效');
      decoded = header[0].replace(declaration[0], 'encoding="utf-8"') + decoded.substring(header[0].length);
    }
  }
  let size = 0;
  for (let i = 0; i < decoded.length; i++) {
    const code = decoded.charCodeAt(i);
    if (code >= 0xd800 && code <= 0xdbff) {
      size += 4;
      i++;
    } else size += code < 0x80 ? 1 : code < 0x800 ? 2 : 3;
    if (size > maxBytes) throw new Error('Office XML 超过读取上限');
  }
  return util.TextEncoder.create('utf-8').encodeInto(decoded);
}

export function readOfficeXml(bytes: Uint8Array, maxBytes: number = 8 * 1024 * 1024,
  maxNodes: number = 100000): OfficeElement {
  if (bytes.length > maxBytes) throw new Error('Office XML 超过读取上限');
  const document = new OfficeElement('', null);
  let current = document;
  let count = 0;
  let complete = false;
  // The native parser also needs a trailing NUL. Keep it outside the declared XML range.
  const utf8 = officeXmlUtf8(bytes, maxBytes);
  const payload = new Uint8Array(utf8.byteLength + 1);
  payload.set(utf8);
  const parser = new xml.XmlPullParser(new DataView(payload.buffer, 0, utf8.byteLength), 'utf-8');
  parser.parseXml({
    supportDoctype: false,
    // Keep qualified attributes. In presentation.xml, id and r:id are distinct.
    ignoreNameSpace: true,
    tokenValueCallbackFunction: (event: xml.EventType, info: xml.ParseInfo): boolean => {
      if (event === xml.EventType.START_TAG) {
        if (++count > maxNodes || info.getDepth() > 96) return false;
        const child = new OfficeElement(localName(info.getName()), current);
        current.children.push(child);
        current = child;
      } else if (event === xml.EventType.END_TAG && current.parent !== null) {
        current = current.parent;
      } else if (event === xml.EventType.TEXT || event === xml.EventType.CDSECT) {
        current.text += info.getText();
      } else if (event === xml.EventType.END_DOCUMENT) {
        complete = true;
      }
      return true;
    },
    attributeWithTagCallbackFunction: (_tag: string, key: string, value: string): boolean => {
      current.attributes.set(key, value);
      return true;
    }
  });
  if (!complete || current !== document || document.children.length !== 1) throw new Error('Office XML 无效');
  return document.children[0];
}

export function resolveOfficePart(base: string, target: string): string {
  if (target.length === 0 || target.startsWith('//') || /[:?#\\]/.test(target)) return '';
  const segments = target.startsWith('/') ? [] : base.split('/').slice(0, -1);
  for (const piece of target.split('/')) {
    const segment = decodeURIComponent(piece);
    if (segment === '' || segment === '.') continue;
    if (/[:?#/\\\x00-\x1f]/.test(segment)) return '';
    if (segment === '..') {
      if (segments.length === 0) return '';
      segments.pop();
    } else {
      segments.push(segment);
    }
  }
  return segments.join('/');
}

export function readOfficePart(parts: Map<string, Uint8Array>, path: string): OfficeElement {
  const bytes = parts.get(path);
  if (bytes === undefined) throw new Error('Office 缺少文档部件');
  return readOfficeXml(bytes);
}

export function officeRelationships(parts: Map<string, Uint8Array>, base: string, type: string): Map<string, string> {
  const separator = base.lastIndexOf('/') + 1;
  const path = base.substring(0, separator) + '_rels/' + base.substring(separator) + '.rels';
  const output = new Map<string, string>();
  if (!parts.has(path)) return output;
  for (const entry of readOfficePart(parts, path).children) {
    if (entry.name !== 'Relationship' || entry.attribute('TargetMode').toLowerCase() === 'external' ||
      !entry.attribute('Type').endsWith('/' + type)) continue;
    const target = resolveOfficePart(base, entry.attribute('Target'));
    const id = entry.attribute('Id');
    if (target.length > 0 && id.length > 0) output.set(id, target);
  }
  return output;
}

export const PRESENTATION_PART = 'ppt/presentation.xml';

export function presentationSlides(parts: Map<string, Uint8Array>, presentation: OfficeElement): string[] {
  const targets = officeRelationships(parts, PRESENTATION_PART, 'slide');
  const entries = presentation.child('sldIdLst')?.children ?? [];
  return entries.filter((entry: OfficeElement) => entry.name === 'sldId').map((entry: OfficeElement): string => {
    const path = targets.get(entry.relationship('id'));
    if (path === undefined || !parts.has(path)) throw new Error('PPTX 幻灯片关系无效');
    return path;
  });
}
