import { util } from '@kit.ArkTS';
import { fileIo } from '@kit.CoreFileKit';
import { image } from '@kit.ImageKit';
import { pdfService } from '@kit.PDFKit';
import { t } from '@inkcanvas/core';
import type { AssistantAttachment } from '@inkcanvas/core';
import { coursewareFileName, readDocumentBuffer, uprightPhoto } from '@inkcanvas/platform';

const TEXT = ['txt', 'md', 'csv', 'tsv', 'json', 'xml', 'html', 'htm', 'log', 'cs', 'py', 'js', 'ts', 'yaml', 'yml', 'tex'];
const IMAGES = ['jpg', 'jpeg', 'png', 'webp', 'bmp', 'gif', 'heic'];
const OFFICE = ['doc', 'docx', 'ppt', 'pptx', 'pps', 'ppsx', 'xlsx'];
export const ASSISTANT_SUFFIXES: string = '.' + TEXT.concat(IMAGES, OFFICE, ['pdf']).join(',.');
const MAX_TEXT = 100000;

class AttachmentText {
  private rows: string[] = [];
  private length: number = 0;

  add(value: string): void {
    this.length += value.length + 1;
    if (this.length > MAX_TEXT) throw new Error(t('modules.ai.attachments.textLong'));
    this.rows.push(value);
  }

  result(): string {
    const text = this.rows.join('\n').trimEnd();
    if (!text.trim()) throw new Error(t('controls.ai.ocr.noTextTitle'));
    return text;
  }
}

async function pdfAttachment(fd: number, cacheDir: string): Promise<string> {
  if (!canIUse('SystemCapability.OfficeService.PDFService.Core')) throw new Error(t('app.pdf.renderServiceUnavailable'));
  const path = cacheDir + '/assistant-' + util.generateRandomUUID() + '.pdf';
  const doc = new pdfService.PdfDocument();
  const output = new AttachmentText();
  try {
    await fileIo.copyFile(fd, path);
    if (doc.loadDocument(path, '') !== pdfService.ParseResult.PARSE_SUCCESS) throw new Error(t('app.pdf.openInvalid'));
    const count = doc.getPageCount();
    if (count > 500) throw new Error(t('modules.ai.attachments.textLong'));
    for (let i = 0; i < count; i++) {
      const page = doc.getPage(i);
      try {
        const text = page.getTextContent();
        if (text.trim()) output.add(t('modules.pdf.view.pageLabel', i + 1) + '\n' + text);
      } finally { page.release(); }
      if (i % 8 === 7) await new Promise<void>(resolve => setTimeout(resolve, 0));
    }
    return output.result();
  } finally {
    try { doc.releaseDocument(); } finally {
      if (fileIo.accessSync(path)) await fileIo.unlink(path);
    }
  }
}

async function imageAttachment(buffer: ArrayBuffer): Promise<string> {
  const source = image.createImageSource(buffer);
  try {
    const size = (await source.getImageInfo()).size;
    if (size.width <= 0 || size.height <= 0) throw new Error(t('dialogs.toast.attachmentReadFailed'));
    const scale = Math.min(1, 1600 / Math.max(size.width, size.height));
    const pixels = await uprightPhoto(source,
      Math.max(1, Math.round(size.width * scale)), Math.max(1, Math.round(size.height * scale)));
    try {
      const packer = image.createImagePacker();
      try {
        const jpeg = await packer.packToData(pixels, { format: 'image/jpeg', quality: 82 });
        if (jpeg.byteLength > 2 * 1024 * 1024) throw new Error(t('modules.ai.agent.materialOverBudget'));
        return new util.Base64Helper().encodeToStringSync(new Uint8Array(jpeg));
      } finally { await packer.release(); }
    } finally { await pixels.release(); }
  } finally { await source.release(); }
}

export async function readAssistantFile(uri: string, cacheDir: string,
  readOffice?: (path: string, kind: string) => Promise<string>): Promise<AssistantAttachment> {
  const name = coursewareFileName(uri);
  const ext = name.split('.').pop()?.toLowerCase() ?? '';
  const file = await fileIo.open(uri, fileIo.OpenMode.READ_ONLY);
  try {
    const size = (await fileIo.stat(file.fd)).size;
    if (size < 1) throw new Error(t('dialogs.toast.attachmentReadFailed'));
    if (size > 20 * 1024 * 1024) throw new Error(t('modules.ai.attachments.fileTooLarge'));
    if (ext === 'pdf') return { Name: name, Text: await pdfAttachment(file.fd, cacheDir) };
    if (OFFICE.includes(ext)) {
      if (!readOffice) throw new Error(t('dialogs.toast.attachmentReadFailed'));
      const content = await readOffice(uri, ext);
      if (!content.trim()) throw new Error(t('controls.ai.ocr.noTextTitle'));
      if (content.length > MAX_TEXT) throw new Error(t('modules.ai.attachments.textLong'));
      return { Name: name, Text: content };
    }
    const visual = IMAGES.includes(ext);
    if (!visual && !TEXT.includes(ext)) throw new Error(t('dialogs.toast.attachmentReadFailed'));
    if (!visual && size > 128 * 1024) throw new Error(t('app.assistant.attachmentTooLarge'));
    const buffer = await readDocumentBuffer(file.fd, size, t('app.assistant.attachmentIncomplete'));
    if (visual) return { Name: name, Text: '', ImageBase64: await imageAttachment(buffer) };
    const decoder = util.TextDecoder.create('utf-8', { fatal: true });
    let text = '';
    try {
      text = decoder.decodeToString(new Uint8Array(buffer)).replace(/^\uFEFF/, '');
    } catch {
      throw new Error(t('dialogs.toast.attachmentReadFailed'));
    }
    if (!text.trim() || text.indexOf('\u0000') >= 0) throw new Error(t('dialogs.toast.attachmentReadFailed'));
    if (text.length > MAX_TEXT) throw new Error(t('modules.ai.attachments.textLong'));
    return { Name: name, Text: text };
  } finally {
    await fileIo.close(file);
  }
}
