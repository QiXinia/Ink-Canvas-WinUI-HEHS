import { zlib } from '@kit.BasicServicesKit';
import { t } from '@inkcanvas/core';

export async function compressPdfStream(bytes: Uint8Array): Promise<Uint8Array> {
  const api = await zlib.createZip();
  const output = new ArrayBuffer(await api.compressBound(bytes.length));
  const source = bytes.byteOffset === 0 && bytes.byteLength === bytes.buffer.byteLength ? bytes.buffer as ArrayBuffer :
    bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer;
  const result = await api.compress(output, source);
  if (result.status !== zlib.ReturnStatus.OK || result.destLen <= 0 || result.destLen > output.byteLength) {
    throw new Error(t('app.pdf.writeIncomplete'));
  }
  return new Uint8Array(output, 0, result.destLen);
}
