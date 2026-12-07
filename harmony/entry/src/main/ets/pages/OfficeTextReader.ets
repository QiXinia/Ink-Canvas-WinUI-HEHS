import { readOfficePackage } from '@inkcanvas/platform';
import { OfficeElement, PRESENTATION_PART, presentationSlides, readOfficePart, readOfficeXml } from './OfficeXml';

export interface OfficeTextBlock {
  text: string;
  style: string;
  pageBreakBefore: boolean;
}

function paragraphText(node: OfficeElement): string {
  if (node.name === 't') return node.text;
  if (node.name === 'tab') return '\t';
  if (node.name === 'br' || node.name === 'cr') return '\n';
  if (node.name === 'pPr' || node.name === 'del' || node.name === 'moveFrom') return '';
  return node.children.map((child: OfficeElement) => paragraphText(child)).join('');
}

export function officeText(root: OfficeElement): OfficeTextBlock[] {
  const blocks: OfficeTextBlock[] = [];
  let length = 0;
  const visit = (node: OfficeElement): void => {
    if (node.name === 'p') {
      const text = paragraphText(node).trimEnd();
      const style = node.child('pPr')?.child('pStyle')?.attribute('val') ?? '';
      const pageBreak = node.child('pPr')?.child('pageBreakBefore');
      const pageBreakBefore = pageBreak !== undefined && !['0', 'false', 'off'].includes(pageBreak.attribute('val'));
      length += text.length;
      if (length > 4 * 1024 * 1024 || blocks.length >= 20000) throw new Error('Office 正文超过读取上限');
      if (text.length > 0) blocks.push({ text, style, pageBreakBefore });
    } else if (node.name !== 'del' && node.name !== 'moveFrom') {
      for (const child of node.children) visit(child);
    }
  };
  visit(root);
  return blocks;
}

export async function readWordText(path: string): Promise<OfficeTextBlock[]> {
  const part = 'word/document.xml';
  const parts = await readOfficePackage(path, part);
  const document = parts.get(part);
  if (document === undefined) throw new Error('DOCX 缺少正文部件');
  return readWordXml(document);
}

export function readWordXml(bytes: Uint8Array): OfficeTextBlock[] {
  const content = readOfficeXml(bytes).child('body');
  if (content === undefined) throw new Error('Word 缺少正文');
  return officeText(content);
}

export async function readPresentationText(path: string, slideIndex: number): Promise<OfficeTextBlock[]> {
  const parts = await readOfficePackage(path, PRESENTATION_PART);
  const slide = presentationSlides(parts, readOfficePart(parts, PRESENTATION_PART))[slideIndex];
  if (slide === undefined) throw new Error('找不到指定的 PowerPoint 幻灯片');
  return officeText(readOfficePart(parts, slide));
}
