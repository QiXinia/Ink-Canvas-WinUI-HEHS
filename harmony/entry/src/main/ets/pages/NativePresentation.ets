import { LengthMetricsUnit } from '@kit.ArkUI';
import { image } from '@kit.ImageKit';
import { readOfficePackage } from '@inkcanvas/platform';
import type { OfficePage } from './OfficePageSource';
import { officeText, OfficeTextBlock } from './OfficeTextReader';
import { OfficeElement, officeRelationships, PRESENTATION_PART, presentationSlides, readOfficePart } from './OfficeXml';

interface SlideShape {
  bounds: number[];
  geometry: string;
  fill: string;
  stroke: string;
  strokeWidth: number;
  body: OfficeElement | undefined;
  picture?: Uint8Array;
}

interface StaticSlide {
  background: string;
  shapes: SlideShape[];
  notes: string;
  text: OfficeTextBlock[];
}

function supported(value: boolean): void {
  if (!value) throw new Error('课件使用了其他版式特性');
}

function enabled(value: string): boolean {
  return value === '1' || value === 'true' || value === 'on';
}

function color(node: OfficeElement): string {
  const hex = node.child('srgbClr')?.attribute('val') ?? '';
  supported(/^[\da-f]{6}$/i.test(hex) && node.child('srgbClr')?.children.length === 0);
  return '#' + hex;
}

function number(node: OfficeElement, name: string, fallback: number = 0): number {
  const value = node.attribute(name);
  if (value.length === 0) return fallback;
  const result = Number(value);
  supported(Number.isFinite(result) && Math.abs(result) <= 100000000);
  return result;
}

function only(node: OfficeElement, names: string[]): void {
  supported(node.children.every((child: OfficeElement) => names.includes(child.name)));
}

function shapeBounds(shape: OfficeElement): number[] {
  const property = shape.child('spPr');
  const transform = property?.child('xfrm');
  const at = transform?.child('off');
  const extent = transform?.child('ext');
  if (property === undefined || transform === undefined || at === undefined || extent === undefined) {
    throw new Error('幻灯片对象缺少位置');
  }
  supported(transform.attributes.size === 0);
  const width = number(extent, 'cx');
  const height = number(extent, 'cy');
  supported(width > 0 && height > 0);
  return [number(at, 'x'), number(at, 'y'), width, height];
}

function readShape(shape: OfficeElement): SlideShape {
  only(shape, ['nvSpPr', 'spPr', 'txBody']);
  const bounds = shapeBounds(shape);
  const property = shape.child('spPr') as OfficeElement;
  supported(shape.child('nvSpPr')?.child('nvPr')?.children.length === 0);
  only(property, ['xfrm', 'prstGeom', 'noFill', 'solidFill', 'ln']);
  const preset = property.child('prstGeom');
  const geometry = preset?.attribute('prst') ?? 'rect';
  supported(['rect', 'ellipse'].includes(geometry) && (preset?.child('avLst')?.children.length ?? 0) === 0);
  const background = property.child('solidFill');
  const line = property.child('ln');
  const lineColor = line?.child('solidFill');
  if (line !== undefined) only(line, ['solidFill', 'noFill']);
  const body = shape.child('txBody');
  if (body !== undefined) validateTextBody(body);
  return {
    bounds: bounds, geometry: geometry,
    fill: background === undefined ? '' : color(background),
    stroke: lineColor === undefined ? '' : color(lineColor),
    strokeWidth: line === undefined ? 0 : number(line, 'w', 12700), body: body
  };
}

function readPicture(shape: OfficeElement, targets: Map<string, string>, parts: Map<string, Uint8Array>): SlideShape {
  only(shape, ['nvPicPr', 'blipFill', 'spPr']);
  // A video poster or an inherited placeholder must never be mistaken for a static image.
  supported(shape.child('nvPicPr')?.child('nvPr')?.children.length === 0);
  const bounds = shapeBounds(shape);
  const property = shape.child('spPr') as OfficeElement;
  only(property, ['xfrm', 'prstGeom']);
  supported(property.child('prstGeom')?.attribute('prst') === 'rect');
  const fill = shape.child('blipFill');
  const blip = fill?.child('blip');
  const stretch = fill?.child('stretch');
  if (fill === undefined || blip === undefined || stretch === undefined) throw new Error('图片填充方式不受支持');
  only(fill, ['blip', 'srcRect', 'stretch']);
  supported((fill.child('srcRect')?.attributes.size ?? 0) === 0 &&
    (stretch.child('fillRect')?.attributes.size ?? 0) === 0 && blip.children.length === 0);
  const target = targets.get(blip.relationship('embed')) ?? '';
  const picture = parts.get(target);
  if (picture === undefined || !/\.(png|jpe?g)$/i.test(target)) throw new Error('图片格式不受支持');
  return { bounds: bounds, geometry: 'rect', fill: '', stroke: '', strokeWidth: 0, body: undefined, picture: picture };
}

function validateTextBody(body: OfficeElement): void {
  only(body, ['bodyPr', 'lstStyle', 'p']);
  supported((body.child('lstStyle')?.children.length ?? 0) === 0);
  const options = body.child('bodyPr');
  if (options !== undefined) {
    only(options, ['noAutofit', 'spAutoFit']);
    for (const key of options.attributes.keys()) {
      supported(['wrap', 'anchor', 'lIns', 'tIns', 'rIns', 'bIns', 'rtlCol'].includes(key));
    }
    supported(!enabled(options.attribute('rtlCol')));
    for (const key of ['lIns', 'tIns', 'rIns', 'bIns']) supported(number(options, key) >= 0);
  }
  for (const paragraph of body.children) {
    if (paragraph.name !== 'p') continue;
    only(paragraph, ['pPr', 'r', 'endParaRPr']);
    const properties = paragraph.child('pPr');
    if (properties !== undefined) {
      only(properties, ['buNone']);
      for (const key of properties.attributes.keys()) supported(key === 'algn');
      supported(['', 'l', 'ctr', 'r'].includes(properties.attribute('algn')));
    }
    const runs = paragraph.children.filter((node: OfficeElement) => node.name === 'r');
    supported(runs.length <= 1);
    for (const run of runs) {
      only(run, ['rPr', 't']);
      const style = run.child('rPr');
      if (style === undefined) throw new Error('文本依赖幻灯片主题');
      only(style, ['solidFill', 'latin', 'ea', 'cs']);
      for (const key of style.attributes.keys()) {
        supported(['lang', 'altLang', 'sz', 'b', 'i', 'dirty', 'smtClean'].includes(key));
      }
      supported(number(style, 'sz') >= 100 && number(style, 'sz') <= 40000);
      const fill = style.child('solidFill');
      if (fill === undefined) throw new Error('文本颜色依赖幻灯片主题');
      color(fill);
      supported((run.child('t')?.text.length ?? 0) <= 8192);
    }
  }
}

function backgroundOf(node: OfficeElement): string | undefined {
  const background = node.child('bg');
  if (background === undefined) return undefined;
  const fill = background.child('bgPr')?.child('solidFill');
  if (fill === undefined) throw new Error('幻灯片使用了主题背景');
  return color(fill);
}

function inheritedPage(parts: Map<string, Uint8Array>, path: string, type: string): string | undefined {
  const targets = Array.from(officeRelationships(parts, path, type).values());
  supported(targets.length <= 1);
  return targets[0];
}

function inheritedBackground(parts: Map<string, Uint8Array>, layoutPath: string, hasLocalBackground: boolean): string {
  if (layoutPath.length === 0) return '#ffffff';
  const layout = readOfficePart(parts, layoutPath).child('cSld');
  if (layout === undefined) throw new Error('幻灯片版式无效');
  verifyInheritedShapes(layout);
  const masterPath = inheritedPage(parts, layoutPath, 'slideMaster');
  if (masterPath === undefined) return hasLocalBackground ? '' : backgroundOf(layout) ?? '#ffffff';
  const master = readOfficePart(parts, masterPath).child('cSld');
  if (master === undefined) throw new Error('幻灯片母版无效');
  verifyInheritedShapes(master);
  if (hasLocalBackground) return '';
  return backgroundOf(layout) ?? backgroundOf(master) ?? '#ffffff';
}

function verifyInheritedShapes(container: OfficeElement): void {
  for (const node of container.child('spTree')?.children ?? []) {
    supported(['nvGrpSpPr', 'grpSpPr'].includes(node.name) ||
      (node.name === 'sp' && node.child('nvSpPr')?.child('nvPr')?.child('ph') !== undefined));
  }
}

function slideData(parts: Map<string, Uint8Array>, path: string, backgrounds: Map<string, string>): StaticSlide {
  const slide = readOfficePart(parts, path);
  only(slide, ['cSld', 'clrMapOvr']);
  const content = slide.child('cSld');
  const tree = content?.child('spTree');
  if (content === undefined || tree === undefined) throw new Error('幻灯片内容无效');
  only(content, ['spTree', 'bg']);
  only(tree, ['nvGrpSpPr', 'grpSpPr', 'sp', 'pic']);
  const layout = inheritedPage(parts, path, 'slideLayout') ?? '';
  const local = backgroundOf(content);
  const backgroundKey = layout + (local === undefined ? '' : '#local');
  let inherited = backgrounds.get(backgroundKey);
  if (inherited === undefined) {
    inherited = inheritedBackground(parts, layout, local !== undefined);
    backgrounds.set(backgroundKey, inherited);
  }
  const notesPath = inheritedPage(parts, path, 'notesSlide');
  const noteShapes = notesPath === undefined ? [] :
    readOfficePart(parts, notesPath).child('cSld')?.child('spTree')?.children ?? [];
  const notes = noteShapes.filter((shape: OfficeElement) =>
    shape.child('nvSpPr')?.child('nvPr')?.child('ph')?.attribute('type') === 'body')
    .map((shape: OfficeElement) => officeText(shape).map((block: OfficeTextBlock) => block.text).join('\n')).join('\n');
  const pictures = officeRelationships(parts, path, 'image');
  const shapes: SlideShape[] = [];
  const text: OfficeTextBlock[] = [];
  for (const node of tree.children) {
    if (node.name !== 'sp' && node.name !== 'pic') continue;
    const nv = node.child(node.name === 'sp' ? 'nvSpPr' : 'nvPicPr');
    if (enabled(nv?.child('cNvPr')?.attribute('hidden') ?? '')) continue;
    if (node.name === 'sp') {
      shapes.push(readShape(node));
      for (const block of officeText(node)) text.push(block);
    } else {
      shapes.push(readPicture(node, pictures, parts));
    }
  }
  return { background: local ?? inherited, notes: notes, text: text, shapes };
}

export class NativePresentation {
  private readonly slides: StaticSlide[];
  private readonly width: number;
  private readonly height: number;

  private constructor(slides: StaticSlide[], width: number, height: number) {
    this.slides = slides;
    this.width = width;
    this.height = height;
  }

  get count(): number { return this.slides.length; }

  static async open(path: string): Promise<NativePresentation> {
    const parts = await readOfficePackage(path, PRESENTATION_PART);
    const presentation = readOfficePart(parts, PRESENTATION_PART);
    const paths = presentationSlides(parts, presentation);
    const size = presentation.child('sldSz');
    if (size === undefined) throw new Error('演示文稿缺少页面尺寸');
    const width = number(size, 'cx');
    const height = number(size, 'cy');
    supported(width > 0 && height > 0 && width / height >= 0.25 && width / height <= 4 &&
      paths.length > 0 && paths.length <= 1000);
    const backgrounds = new Map<string, string>();
    return new NativePresentation(paths.map((slide: string) => slideData(parts, slide, backgrounds)), width, height);
  }

  text(index: number): OfficeTextBlock[] { return this.slides[index].text; }

  async render(index: number, maximum: number): Promise<OfficePage> {
    const scale = maximum / Math.max(this.width, this.height);
    const width = Math.round(this.width * scale);
    const height = Math.round(this.height * scale);
    const context = new OffscreenCanvas(width, height, LengthMetricsUnit.PX).getContext('2d');
    await this.draw(context, index, width, height);
    return { bitmap: context.getPixelMap(0, 0, width, height), notes: this.slides[index].notes,
      transition: '', direction: '', duration: 0, stages: 0, media: [] };
  }

  async fingerprint(index: number): Promise<Uint8Array> {
    const context = new OffscreenCanvas(32, 24, LengthMetricsUnit.PX).getContext('2d');
    await this.draw(context, index, 32, 24);
    const rgba = context.getImageData(0, 0, 32, 24).data;
    const result = new Uint8Array(32 * 24);
    for (let i = 0; i < result.length; i++) {
      result[i] = (rgba[i * 4] * 77 + rgba[i * 4 + 1] * 150 + rgba[i * 4 + 2] * 29) >> 8;
    }
    return result;
  }

  private async draw(context: OffscreenCanvasRenderingContext2D, index: number, width: number, height: number): Promise<void> {
    const slide = this.slides[index];
    context.fillStyle = slide.background;
    context.fillRect(0, 0, width, height);
    const scale = 1200 / this.width;
    context.scale(width / 1200, height / (this.height * scale));
    for (const shape of slide.shapes) {
      const x = shape.bounds[0] * scale;
      const y = shape.bounds[1] * scale;
      const w = shape.bounds[2] * scale;
      const h = shape.bounds[3] * scale;
      if (shape.picture !== undefined) {
        const source = image.createImageSource(shape.picture.slice().buffer);
        try {
          const dimensions = (await source.getImageInfo()).size;
          const ratio = Math.min(1, Math.max(width, height) / Math.max(dimensions.width, dimensions.height));
          const bitmap = await source.createPixelMap({ desiredSize: {
            width: Math.max(1, Math.round(dimensions.width * ratio)),
            height: Math.max(1, Math.round(dimensions.height * ratio))
          } });
          try { context.drawImage(bitmap, x, y, w, h); } finally { await bitmap.release(); }
        } finally {
          await source.release();
        }
        continue;
      }
      context.beginPath();
      if (shape.geometry === 'ellipse') context.ellipse(x + w / 2, y + h / 2, w / 2, h / 2, 0, 0, Math.PI * 2);
      else context.rect(x, y, w, h);
      if (shape.fill !== '') {
        context.fillStyle = shape.fill;
        context.fill();
      }
      if (shape.stroke !== '' && shape.strokeWidth > 0) {
        context.strokeStyle = shape.stroke;
        context.lineWidth = shape.strokeWidth * scale;
        context.stroke();
      }
      if (shape.body !== undefined) this.drawText(context, shape.body, x, y, w, h, scale);
    }
  }

  private drawText(context: OffscreenCanvasRenderingContext2D, body: OfficeElement, x: number, y: number,
    width: number, height: number, scale: number): void {
    const options = body.child('bodyPr');
    const left = (options === undefined ? 91440 : number(options, 'lIns', 91440)) * scale;
    const right = (options === undefined ? 91440 : number(options, 'rIns', 91440)) * scale;
    const top = (options === undefined ? 45720 : number(options, 'tIns', 45720)) * scale;
    const bottom = (options === undefined ? 45720 : number(options, 'bIns', 45720)) * scale;
    const available = width - left - right;
    if (available <= 0 || height <= top + bottom) return;
    const lines: SlideLine[] = [];
    for (const paragraph of body.children) {
      if (paragraph.name !== 'p') continue;
      const run = paragraph.child('r');
      const style = run?.child('rPr');
      const fill = style?.child('solidFill');
      const value = run?.child('t')?.text ?? '';
      if (style === undefined || fill === undefined || value.length === 0) continue;
      const size = number(style, 'sz') * 127 * scale;
      const latin = style.child('latin')?.attribute('typeface') ?? '';
      const eastAsian = style.child('ea')?.attribute('typeface') ?? '';
      const family = [latin, eastAsian].filter((name: string) => /^[\w \u3000-\u9fff-]{1,80}$/.test(name))
        .map((name: string) => '"' + name + '", ').join('');
      const font = (enabled(style.attribute('i')) ? 'italic ' : '') +
        (enabled(style.attribute('b')) ? 'bold ' : '') + size + 'px ' + family + 'sans-serif';
      const align = paragraph.child('pPr')?.attribute('algn') ?? '';
      context.font = font;
      const wrap = options?.attribute('wrap') !== 'none';
      for (const line of value.split('\n')) {
        const rows = wrap ? wrapLine(context, line, available) : [line];
        for (const text of rows) lines.push({ text, font, align, color: color(fill), height: size * 1.2 });
      }
    }
    const usedHeight = lines.reduce((total: number, line: SlideLine) => total + line.height, 0);
    const textHeight = options?.child('spAutoFit') === undefined ? height : Math.max(height, top + usedHeight + bottom);
    const slack = Math.max(0, textHeight - top - bottom - usedHeight);
    const anchor = options?.attribute('anchor') ?? '';
    let baseline = y + top + (anchor === 'ctr' ? slack / 2 : anchor === 'b' ? slack : 0);
    context.save();
    context.beginPath();
    context.rect(x, y, width, textHeight);
    context.clip();
    context.textBaseline = 'top';
    for (const line of lines) {
      context.font = line.font;
      context.fillStyle = line.color;
      context.textAlign = line.align === 'ctr' ? 'center' : line.align === 'r' ? 'right' : 'left';
      const origin = x + left + (line.align === 'ctr' ? available / 2 : line.align === 'r' ? available : 0);
      context.fillText(line.text, origin, baseline);
      baseline += line.height;
    }
    context.restore();
  }
}

interface SlideLine {
  text: string;
  font: string;
  align: string;
  color: string;
  height: number;
}

function wrapLine(context: OffscreenCanvasRenderingContext2D, text: string, width: number): string[] {
  const rows: string[] = [];
  let current = '';
  for (const token of text.match(/[A-Za-z0-9_]+|\s+|./gu) ?? []) {
    if (current.length > 0 && context.measureText(current + token).width > width) {
      rows.push(current.trimEnd());
      current = token.trimStart();
    } else {
      current += token;
    }
  }
  rows.push(current);
  return rows;
}
