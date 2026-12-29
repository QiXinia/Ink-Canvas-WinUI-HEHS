// Word and slide exports use the same page dimensions and editable Stamp as Android's
// RasterPdfWriter. The platform supplies zlib and a file sink. No PDF Kit is needed to export.
import { InkStroke, Matrix3x2, WASH_OPACITY, encodePdfInk, encodePdfInkCooperatively } from '@inkcanvas/core';
import { sceneCommandForStroke } from '@inkcanvas/ink';
import { transformPdfInk } from './PdfEditableInk';

export const MAX_BOARD_PDF_TRANSFER: number = 24 * 1024 * 1024;

export interface CoursewareJpeg {
  data: Uint8Array;
  width: number;
  height: number;
}

export interface PdfPageSize {
  width: number;
  height: number;
}

export function boardPdfPageSize(bounds: number[]): PdfPageSize {
  const width = bounds[2] - bounds[0];
  const height = bounds[3] - bounds[1];
  const points = Math.min(0.75, 14400 / Math.max(width, height));
  return { width: Math.max(1, Math.min(14400, width * points)), height: Math.max(1, Math.min(14400, height * points)) };
}

export function boardPdfInkTransform(bounds: number[], paper: PdfPageSize): Matrix3x2 {
  const x = paper.width * 4 / 3 / (bounds[2] - bounds[0]);
  const y = paper.height * 4 / 3 / (bounds[3] - bounds[1]);
  return new Matrix3x2(x, 0, 0, y, -bounds[0] * x, -bounds[1] * y);
}

export function exportPageSize(width: number, height: number): PdfPageSize {
  if (!Number.isInteger(width) || !Number.isInteger(height) || width < 1 || height < 1 ||
    width > 8192 || height > 8192 || width * height > 16000000) throw new Error('Invalid page dimensions');
  const factor = 792 / Math.max(width, height);
  return { width: Math.max(1, Math.round(width * factor)), height: Math.max(1, Math.round(height * factor)) };
}

// The WebView always returns an 8-bit, three-channel JPEG. Read its dimensions without
// decompressing and recompressing it on the way to the board or the PDF.
export function readCoursewareJpeg(data: Uint8Array): CoursewareJpeg {
  const length = data.length;
  if (data[0] !== 255 || data[1] !== 216 || data[length - 2] !== 255 || data[length - 1] !== 217) {
    throw new Error('Invalid page image');
  }
  let offset = 2;
  while (offset + 4 < length && data[offset] === 255) {
    while (offset < length && data[offset] === 255) offset++;
    const tag = data[offset++];
    if (tag === 218 || tag === 217) break;
    const size = data[offset] * 256 + data[offset + 1];
    if (size < 2 || offset + size > length) break;
    if (tag === 192 || tag === 193 || tag === 194) {
      if (size < 17 || data[offset + 2] !== 8 || data[offset + 7] !== 3) break;
      const height = data[offset + 3] * 256 + data[offset + 4];
      const width = data[offset + 5] * 256 + data[offset + 6];
      exportPageSize(width, height);
      return { data: data, width: width, height: height };
    }
    offset += size;
  }
  throw new Error('Invalid JPEG dimensions');
}

function imageTransform(paper: PdfPageSize, rotation: number): string {
  const w = paper.width;
  const h = paper.height;
  if (rotation === 90) return '0 ' + (-h) + ' ' + w + ' 0 0 ' + h;
  if (rotation === 180) return (-w) + ' 0 0 ' + (-h) + ' ' + w + ' ' + h;
  if (rotation === 270) return '0 ' + h + ' ' + (-w) + ' 0 ' + w + ' 0';
  return w + ' 0 0 ' + h + ' 0 0';
}

export function exportInkTransform(paper: PdfPageSize, rotation: number): Matrix3x2 {
  const w = paper.width * 4 / 3;
  const h = paper.height * 4 / 3;
  const k = (rotation === 90 || rotation === 270 ? h : w) / 1000;
  if (rotation === 90) return new Matrix3x2(0, k, -k, 0, w, 0);
  if (rotation === 180) return new Matrix3x2(-k, 0, 0, -k, w, h);
  if (rotation === 270) return new Matrix3x2(0, -k, k, 0, 0, h);
  if (rotation !== 0) throw new Error('Invalid rotation');
  return new Matrix3x2(k, 0, 0, k, 0, 0);
}

function ascii(source: string): Uint8Array {
  const bytes = new Uint8Array(source.length);
  for (let i = 0; i < bytes.length; i++) bytes[i] = source.charCodeAt(i);
  return bytes;
}

function numberText(value: number): string {
  if (!Number.isFinite(value) || Math.abs(value) >= 100000000) throw new Error('Invalid PDF coordinate');
  return (Math.round(value * 1000) / 1000).toString();
}

function contourState(strokes: InkStroke[]): Uint8Array {
  const lengths: number[] = [];
  for (let index = 0; index < strokes.length; index++) {
    const rings = strokes[index].ShapeSource?.FilledContourLengths;
    if (!rings || rings.length === 0) continue;
    if (rings.length > 10000) throw new Error('Too many contours');
    lengths.push(index, rings.length);
    let total = 0;
    for (const count of rings) {
      if (!Number.isInteger(count) || count < 3) throw new Error('Invalid contour');
      total += count;
      lengths.push(count);
    }
    if (total !== strokes[index].Count) throw new Error('Incomplete contour');
  }
  if (!lengths.length) return new Uint8Array(0);
  lengths.push(-1);
  const result = new Uint8Array(lengths.length * 4);
  const view = new DataView(result.buffer);
  for (let i = 0; i < lengths.length; i++) view.setInt32(i * 4, lengths[i], true);
  return result;
}

class StampAppearance {
  private parts: Uint8Array[] = [];
  private buffer: string = '';
  private length: number = 0;
  private cancelled: () => boolean;
  alphas: Set<number> = new Set<number>();

  constructor(cancelled: () => boolean) { this.cancelled = cancelled; }

  private emit(s: string): void {
    this.length += s.length;
    if (this.length > 32 * 1024 * 1024) throw new Error('PDF appearance too large');
    this.buffer += s;
    if (this.buffer.length >= 16384) {
      if (this.cancelled()) throw new Error('PDF appearance cancelled');
      this.parts.push(ascii(this.buffer));
      this.buffer = '';
    }
  }

  private paths(contours: number[][]): void {
    for (const path of contours) {
      if (path.length < 6) continue;
      for (let i = 0; i + 1 < path.length; i += 2) {
        this.emit(numberText(path[i]) + ' ' + numberText(path[i + 1]) + (i === 0 ? ' m\n' : ' l\n'));
      }
      this.emit('h\n');
    }
  }

  private begin(alpha: number): void {
    this.alphas.add(alpha);
    this.emit('q /GS' + alpha + ' gs\n');
  }

  // Render each highlighter pass only once. The dry streaks clip just the current wash.
  render(strokes: InkStroke[], paper: PdfPageSize, smooth: boolean): Uint8Array {
    this.emit('q 0.75 0 0 -0.75 0 ' + paper.height + ' cm\n');
    for (const stroke of strokes) {
      if (this.cancelled()) throw new Error('PDF appearance cancelled');
      const command = sceneCommandForStroke(stroke, smooth);
      const color = command.Color;
      const alpha = color >>> 24;
      if (alpha === 0) continue;
      this.emit(numberText(((color >>> 16) & 255) / 255) + ' ' + numberText(((color >>> 8) & 255) / 255) +
        ' ' + numberText((color & 255) / 255) + ' rg\n');
      const wash = command.Wash;
      if (!wash) {
        this.begin(alpha);
        this.paths(command.Contours);
        this.emit('f Q\n');
        continue;
      }
      const holes = wash.some(chunk => chunk.cutouts.length > 0);
      for (let i = 0; i < WASH_OPACITY.length; i++) {
        this.begin(Math.round(alpha * WASH_OPACITY[i] / 255));
        if (holes && i !== 1) {
          this.emit('0 0 ' + numberText(paper.width * 4 / 3) + ' ' + numberText(paper.height * 4 / 3) + ' re\n');
          for (const chunk of wash) this.paths(chunk.cutouts);
          this.emit('W* n\n');
        }
        for (const chunk of wash) this.paths(chunk.layers[i]);
        this.emit('f Q\n');
      }
    }
    this.emit('Q\n');
    const result = new Uint8Array(this.length);
    let at = 0;
    for (const chunk of this.parts) {
      result.set(chunk, at);
      at += chunk.length;
    }
    result.set(ascii(this.buffer), at);
    this.parts = [];
    this.buffer = '';
    return result;
  }
}

// A single drawing implementation for raster Office exports and organized native PDF pages.
export interface PdfStamp {
  data: Uint8Array;
  layers: Uint8Array;
  contours: Uint8Array;
  appearance: Uint8Array;
  alphas: number[];
}

export interface PdfInkSnapshot {
  data: Uint8Array;
  layers: Uint8Array;
  contours: Uint8Array;
}

function pdfInkLayers(strokes: InkStroke[]): Uint8Array {
  const layers = new Uint8Array(strokes.length);
  for (let i = 0; i < strokes.length; i++) {
    const layer = strokes[i].InkLayerIndex;
    if (!Number.isInteger(layer) || layer < 0 || layer >= 64) throw new Error('Invalid ink layer');
    layers[i] = layer;
  }
  return layers;
}

export function buildPdfInkSnapshot(strokes: InkStroke[]): PdfInkSnapshot {
  return { data: encodePdfInk(strokes), layers: pdfInkLayers(strokes), contours: contourState(strokes) };
}

export async function buildPdfInkSnapshotCooperatively(strokes: InkStroke[], active: () => boolean): Promise<PdfInkSnapshot | null> {
  const data = await encodePdfInkCooperatively(strokes, active);
  if (data === null || !active()) return null;
  return { data: data, layers: pdfInkLayers(strokes), contours: contourState(strokes) };
}

export function buildPdfStamp(strokes: InkStroke[], paper: PdfPageSize, smooth: boolean,
  cancelled: () => boolean = () => false): PdfStamp {
  if (cancelled()) throw new Error('PDF appearance cancelled');
  const snapshot = buildPdfInkSnapshot(strokes);
  const drawing = new StampAppearance(cancelled);
  const appearance = drawing.render(strokes, paper, smooth);
  return { data: snapshot.data, layers: snapshot.layers, contours: snapshot.contours, appearance, alphas: Array.from(drawing.alphas) };
}

export class OfficePdfWriter {
  private sink: (data: Uint8Array) => void;
  private compress: (data: Uint8Array) => Promise<Uint8Array>;
  private count: number;
  private offsets: number[];
  private position: number = 0;
  private index: number = 0;
  private finished: boolean = false;

  constructor(count: number, sink: (data: Uint8Array) => void,
    compress: (data: Uint8Array) => Promise<Uint8Array>) {
    if (!Number.isInteger(count) || count <= 0 || count > 1000) throw new Error('Invalid page count');
    this.count = count;
    this.sink = sink;
    this.compress = compress;
    this.offsets = new Array<number>(3 + 3 * count).fill(0);
    this.raw('%PDF-1.4\n%\xe2\xe3\xcf\xd3\n');
    this.object(1, '<< /Type /Catalog /Pages 2 0 R >>');
    const kids: string[] = [];
    for (let i = 0; i < count; i++) kids.push((3 + i * 3) + ' 0 R');
    this.object(2, '<< /Type /Pages /Kids [' + kids.join(' ') + '] /Count ' + count + ' >>');
  }

  async add(image: CoursewareJpeg, original: InkStroke[], smooth: boolean = false, rotation: number = 0): Promise<void> {
    this.checkImage(image);
    const paper = rotation === 90 || rotation === 270 ? exportPageSize(image.height, image.width) :
      exportPageSize(image.width, image.height);
    const size = paper.width + ' ' + paper.height;
    const transform = exportInkTransform(paper, rotation);
    const strokes = original.filter((item: InkStroke): boolean => item.Count > 0)
      .map((item: InkStroke): InkStroke => transformPdfInk(item, transform));
    const annotation = strokes.length ? '/Annots [' + await this.writeStamp(buildPdfStamp(strokes, paper, smooth), size) + ' 0 R] ' : '';
    this.imagePage(image, paper, rotation, annotation);
  }

  async addBoardPage(image: CoursewareJpeg, paper: PdfPageSize, ink?: PdfStamp, compressed: boolean = false): Promise<void> {
    this.checkImage(image);
    if (!(paper.width >= 1 && paper.width <= 14400 && paper.height >= 1 && paper.height <= 14400)) {
      throw new Error('Invalid PDF page dimensions');
    }
    const size = paper.width + ' ' + paper.height;
    const annotation = ink === undefined ? '' : '/Annots [' + await this.writeStamp(ink, size, compressed) + ' 0 R] ';
    this.imagePage(image, paper, 0, annotation);
  }

  private checkImage(image: CoursewareJpeg): void {
    if (this.finished || this.index >= this.count || image.data.length < 4 ||
      image.data[0] !== 255 || image.data[1] !== 216 || image.data[2] !== 255) throw new Error('Invalid JPEG page');
  }

  private imagePage(image: CoursewareJpeg, paper: PdfPageSize, rotation: number, annotation: string): void {
    const id = 3 + this.index * 3;
    const size = paper.width + ' ' + paper.height;
    this.object(id, '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ' + size + '] ' + annotation +
      '/Resources << /XObject << /Img ' + (id + 2) + ' 0 R >> >> /Contents ' + (id + 1) + ' 0 R >>');
    this.stream(id + 1, ascii('q ' + imageTransform(paper, rotation) + ' cm /Img Do Q\n'), '');
    this.stream(id + 2, image.data, '/Type /XObject /Subtype /Image /Width ' + image.width +
      ' /Height ' + image.height + ' /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode');
    this.index++;
  }

  private async writeStamp(stamp: PdfStamp, size: string, compressed: boolean = false): Promise<number> {
    const data = await this.stampStream(stamp.data, '', compressed);
    const layers = stamp.layers;
    let metadata = '/InkCanvasVersion 1 /InkCanvasData ' + data + ' 0 R ';
    if (layers.some((n: number): boolean => n !== 0)) {
      metadata += '/InkCanvasLayers ' + this.stream(this.reserve(), layers, '') + ' 0 R ';
    }
    const rings = stamp.contours;
    if (rings.length) metadata += '/InkCanvasContours ' + await this.stampStream(rings, '', compressed) + ' 0 R ';
    const states: string[] = [];
    stamp.alphas.forEach((alpha: number): void => {
      const opacity = numberText(alpha / 255);
      states.push('/GS' + alpha + ' << /Type /ExtGState /ca ' + opacity + ' /CA ' + opacity + ' >>');
    });
    const form = await this.stampStream(stamp.appearance, '/Type /XObject /Subtype /Form /FormType 1 /BBox [0 0 ' + size +
      '] /Resources << /ExtGState << ' + states.join(' ') + ' >> >>', compressed);
    const id = this.reserve();
    this.object(id, '<< /Type /Annot /Subtype /Stamp /F 4 /Rect [0 0 ' + size + '] ' +
      '/Contents (Ink Canvas editable ink) /NM (InkCanvas-' + this.index + ') ' + metadata +
      '/AP << /N ' + form + ' 0 R >> >>');
    return id;
  }

  private reserve(): number {
    this.offsets.push(0);
    return this.offsets.length - 1;
  }

  private async stampStream(data: Uint8Array, attributes: string, compressed: boolean): Promise<number> {
    return compressed ? this.stream(this.reserve(), data, attributes + ' /Filter /FlateDecode') : this.flate(data, attributes);
  }

  private async flate(data: Uint8Array, attributes: string = ''): Promise<number> {
    const compressed = await this.compress(data);
    if (!compressed.length) throw new Error('Compression failed');
    return this.stream(this.reserve(), compressed, attributes + ' /Filter /FlateDecode');
  }

  private stream(id: number, data: Uint8Array, attributes: string): number {
    this.offsets[id] = this.position;
    this.raw(id + ' 0 obj\n<< ' + attributes + ' /Length ' + data.length + ' >>\nstream\n');
    this.append(data);
    this.raw('\nendstream\nendobj\n');
    return id;
  }

  private object(id: number, value: string): void {
    this.offsets[id] = this.position;
    this.raw(id + ' 0 obj\n' + value + '\nendobj\n');
  }

  private raw(value: string): void {
    this.append(ascii(value));
  }

  private append(bytes: Uint8Array): void {
    if (this.position + bytes.length > 2147483647) throw new Error('PDF too large');
    this.sink(bytes);
    this.position += bytes.length;
  }

  finish(): void {
    if (this.finished || this.index !== this.count) throw new Error('Incomplete PDF');
    const xref = this.position;
    this.raw('xref\n0 ' + this.offsets.length + '\n0000000000 65535 f \n');
    const lines: string[] = [];
    for (let i = 1; i < this.offsets.length; i++) {
      if (!this.offsets[i]) throw new Error('Incomplete object table');
      lines.push(this.offsets[i].toString().padStart(10, '0') + ' 00000 n \n');
    }
    this.raw(lines.join('') + 'trailer\n<< /Size ' + this.offsets.length +
      ' /Root 1 0 R >>\nstartxref\n' + xref + '\n%%EOF\n');
    this.finished = true;
  }
}
