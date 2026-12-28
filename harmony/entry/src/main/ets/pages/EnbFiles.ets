import { util } from '@kit.ArkTS';
import { writeBoardZip } from '@inkcanvas/core';
import type { BoardPackSummary } from '@inkcanvas/core';
import { readBoardZipFile } from '@inkcanvas/platform';
import { readOfficeXml } from './OfficeXml';
import { ENB_ARCHIVE_BYTES, ENB_EXPANDED_BYTES, ENB_MAX_ENTRIES, ENB_XML_BYTES, readEnb, writeEnb } from './EnbModel';
import type { EnbIo } from './EnbModel';

const encoder = util.TextEncoder.create('utf-8');
const base64 = new util.Base64Helper();
const io: EnbIo = {
  parse: (bytes: Uint8Array) => readOfficeXml(bytes, ENB_XML_BYTES, 800000),
  utf8: (text: string) => encoder.encodeInto(text),
  encode: (bytes: Uint8Array) => base64.encodeToStringSync(bytes),
  decode: (text: string) => base64.decodeSync(text),
  uuid: () => util.generateRandomUUID()
};

export async function readEnbFile(uri: string): Promise<BoardPackSummary> {
  return readEnb(await readBoardZipFile(uri, ENB_ARCHIVE_BYTES, ENB_EXPANDED_BYTES, ENB_MAX_ENTRIES), io);
}

export function encodeEnbFile(pack: BoardPackSummary): Uint8Array {
  const bytes = writeBoardZip(writeEnb(pack, io));
  if (bytes.length > ENB_ARCHIVE_BYTES) throw new Error('ENB file size exceeds the limit');
  return bytes;
}
