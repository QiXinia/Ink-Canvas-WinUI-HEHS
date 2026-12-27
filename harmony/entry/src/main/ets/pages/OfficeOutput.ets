import { zlib } from '@kit.BasicServicesKit';
import { fileIo } from '@kit.CoreFileKit';
import { util } from '@kit.ArkTS';
import { InkStroke, t } from '@inkcanvas/core';
import { CoursewareSession } from '@inkcanvas/features';
import { OfficePageSource } from './OfficePageSource';
import { OfficePdfWriter } from './OfficePdf';
import { pdfPlanArguments, writePdfPlanRecords, PdfPlanResult } from './PdfPlanOutput';

async function compressStream(bytes: Uint8Array): Promise<Uint8Array> {
  const api = await zlib.createZip();
  const output = new ArrayBuffer(await api.compressBound(bytes.length));
  const source = bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer;
  const result = await api.compress(output, source);
  if (result.status !== zlib.ReturnStatus.OK || result.destLen <= 0 || result.destLen > output.byteLength) {
    throw new Error(t('app.pdf.writeIncomplete'));
  }
  return new Uint8Array(output, 0, result.destLen);
}

export interface OrganizedPdf {
  bytes: Uint8Array;
  result: PdfPlanResult;
}

// The temporary path is in the app sandbox. Reordering and stamping operate on the same
// page objects in the shared renderer, so links and widgets keep their original targets.
export async function organizePdf(source: OfficePageSource, input: string, temporary: string,
  count: number, order: number[], rotations: number[], ink: Map<number, InkStroke[]>,
  smooth: boolean): Promise<OrganizedPdf> {
  const triples = pdfPlanArguments(count, order, rotations, ink);
  const base64 = new util.Base64Helper();
  try {
    const sizes = await source.preparePdfPlan(input, triples);
    const file = fileIo.openSync(temporary, fileIo.OpenMode.CREATE | fileIo.OpenMode.WRITE_ONLY | fileIo.OpenMode.TRUNC);
    let result: PdfPlanResult;
    try {
      result = await writePdfPlanRecords(triples, sizes, ink, smooth, compressStream,
        (bytes: Uint8Array): string => base64.encodeToStringSync(bytes),
        (text: string): void => {
          if (fileIo.writeSync(file.fd, text) !== text.length) throw new Error(t('app.pdf.writeIncomplete'));
        });
    } finally {
      fileIo.closeSync(file);
    }
    const bytes = await source.finishPdfPlan(temporary);
    return { bytes, result };
  } catch (error) {
    await source.discard();
    throw error as Error;
  }
}

// Stage the complete document in the app sandbox. The caller copies it to the chosen URI
// only after every source page has finished, then removes it even if the picker was cancelled.
export async function writeOfficePdf(path: string, source: OfficePageSource, session: CoursewareSession,
  order: number[], rotations: number[], smooth: boolean, progress: (done: number) => boolean): Promise<boolean> {
  const file = fileIo.openSync(path, fileIo.OpenMode.CREATE | fileIo.OpenMode.WRITE_ONLY | fileIo.OpenMode.TRUNC);
  try {
    const writer = new OfficePdfWriter(order.length, (part: Uint8Array): void => {
      const bytes = part.byteLength === part.buffer.byteLength ? part.buffer as ArrayBuffer :
        part.buffer.slice(part.byteOffset, part.byteOffset + part.byteLength) as ArrayBuffer;
      if (fileIo.writeSync(file.fd, bytes) !== part.length) throw new Error(t('app.pdf.writeIncomplete'));
    }, compressStream);
    let completed = 0;
    for (const page of order) {
      if (page < 0 || !Number.isInteger(page) || page >= session.PageCount) throw new Error(t('modules.pdf.pageRange.invalid'));
      if (!progress(completed)) return false;
      const image = await source.jpeg(page);
      if (!progress(completed)) return false;
      await writer.add(image, session.pageDocument(page).Strokes, smooth, rotations[page] ?? 0);
      completed++;
      await new Promise<void>(resolve => setTimeout(resolve, 0));
    }
    if (!progress(completed)) return false;
    writer.finish();
    return true;
  } finally { fileIo.closeSync(file); }
}
