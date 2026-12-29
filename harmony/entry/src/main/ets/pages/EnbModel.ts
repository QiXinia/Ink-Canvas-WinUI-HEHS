import type { BoardAssetSummary, BoardPackSummary, BoardPageSummary, BoardStrokeSummary } from '@inkcanvas/core';
import { boardImageFitsSlide, boardSlideSize } from '@inkcanvas/core';
import { enbShapePaths } from './EnbShapes';

export const ENB_ARCHIVE_BYTES: number = 128 * 1024 * 1024;
export const ENB_EXPANDED_BYTES: number = 128 * 1024 * 1024;
export const ENB_MAX_ENTRIES: number = 4096;
export const ENB_XML_BYTES: number = 32 * 1024 * 1024;
const IMAGE_BYTES = 24 * 1024 * 1024;
const REFERENCED_IMAGE_BYTES = 64 * 1024 * 1024;
const MAX_PAGES = 99;
const MAX_ELEMENTS = 100_000;
const MAX_POINTS_PER_STROKE = 250_000;
const MAX_POINTS = 1_000_000;
const DEFAULT_SLIDE_WIDTH = 1920;
const DEFAULT_SLIDE_HEIGHT = 1080;
const IDENTITY: number[] = [1, 0, 0, 1, 0, 0];
const XML_HEADER = '<?xml version="1.0" encoding="utf-8" standalone="no"?>';

export interface EnbElement {
  readonly name: string;
  readonly children: EnbElement[];
  readonly text: string;
  child(name: string): EnbElement | undefined;
  attribute(name: string): string;
}

export interface EnbIo {
  parse(bytes: Uint8Array): EnbElement;
  utf8(text: string): Uint8Array;
  encode(bytes: Uint8Array): string;
  decode(base64: string): Uint8Array;
  uuid(): string;
}

class EnbBudget {
  points: number = MAX_POINTS;
  images: number = REFERENCED_IMAGE_BYTES;

  requirePoints(count: number): void {
    if (count > MAX_POINTS_PER_STROKE || count > this.points) throw new Error('ENB stroke point limit exceeded');
    this.points -= count;
  }

  requireImage(bytes: number): void {
    this.images -= bytes;
    if (this.images < 0) throw new Error('ENB image limit exceeded');
  }
}

function numeric(text: string): number {
  const value = text.trim();
  return /^[+-]?(?:[0-9]+\.?[0-9]*|\.[0-9]+)(?:e[+-]?[0-9]+)?$/i.test(value) ? Number(value) : NaN;
}

function positive(data: Map<string, string>, name: string, fallback: number): number {
  const value = numeric(data.get(name) ?? '');
  return value > 0 && value <= 1e8 ? value : fallback;
}

function slideDimension(data: Map<string, string>, name: string, fallback: number): number {
  const value = numeric(data.get(name) ?? '');
  return value >= 1 && value <= 100000 ? value : fallback;
}

function guid(raw: string): string {
  const value = raw.trim().replace(/^\{(.*)\}$/, '$1').toLowerCase();
  if (!/^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/.test(value) || /^0{8}(?:-0{4}){3}-0{12}$/.test(value)) {
    return '';
  }
  return value;
}

function pathName(raw: string): string {
  const value = raw.trim().replace(/\\/g, '/');
  if (value.length === 0 || value.length > 512 || /[:\x00-\x1f\x7f]/.test(value)) return '';
  for (const segment of value.split('/')) {
    if (segment.length === 0 || segment === '.' || segment === '..') return '';
  }
  return value;
}

function dataMap(root: EnbElement): Map<string, string> {
  const result = new Map<string, string>();
  for (const element of root.child('Data')?.children ?? []) result.set(element.name, element.text);
  return result;
}

function parsePackage(bytes: Uint8Array, type: string, io: EnbIo): EnbElement {
  if (bytes.length > ENB_XML_BYTES) throw new Error('ENB XML limit exceeded');
  const root = io.parse(bytes);
  const declared = root.attribute('Type');
  if (root.name !== 'Package' || (declared && declared !== type) ||
    root.children.filter((child: EnbElement): boolean => child.name === 'Data').length !== 1) {
    throw new Error('Invalid ENB package');
  }
  return root;
}

function color(value: string): number {
  if (/^#[0-9a-f]{6}$/i.test(value)) return (0xff000000 | Number.parseInt(value.substring(1), 16)) >>> 0;
  if (/^#[0-9a-f]{8}$/i.test(value)) return Number.parseInt(value.substring(1), 16);
  return 0xff000000;
}

function background(value: number): string {
  const r = (value >>> 16) & 255;
  const g = (value >>> 8) & 255;
  const b = value & 255;
  if (g > r * 1.15 && g > b * 1.15) return 'Green';
  if (r > 220 && g > 210 && b >= 170 && b <= 235 && r - b >= 15) return 'Cream';
  return r + g + b < 384 ? 'Black' : 'White';
}

export function enbMatrix(raw: string): number[] {
  const values = raw.split(',').slice(0, 6).map(numeric);
  return values.length === 6 && values.every((value: number): boolean => Math.abs(value) <= 1e8) ? values : IDENTITY;
}

export function enbPoint(token: string, readPressure: boolean): number[] | undefined {
  const fields = token.split(',');
  if (fields.length < 2 || fields.length > 3) return undefined;
  const x = numeric(fields[0]);
  const y = numeric(fields[1]);
  if (!(Math.abs(x) <= 1e8 && Math.abs(y) <= 1e8)) return undefined;
  const pressure = readPressure && fields.length === 3 ? numeric(fields[2]) : NaN;
  return [x, y, Number.isFinite(pressure) ? Math.max(0, Math.min(1, pressure)) : 0.5];
}

function parsePoints(raw: string, readPressure: boolean, budget: EnbBudget, charge: boolean = true): number[][] {
  if (raw.length === 0) return [];
  const points: number[][] = [];
  let start = 0;
  let seen = 0;
  while (start < raw.length) {
    const separator = raw.indexOf(';', start);
    const end = separator < 0 ? raw.length : separator;
    if (++seen > MAX_POINTS_PER_STROKE || seen > budget.points) throw new Error('ENB stroke point limit exceeded');
    const point = enbPoint(raw.substring(start, end), readPressure);
    if (point !== undefined) points.push(point);
    else if (points.length > 0) points.push(points[points.length - 1]);
    start = end + 1;
  }
  if (charge) budget.requirePoints(points.length);
  return points;
}

function ink(positions: number[][], width: number, argb: number, marker: boolean, order: number,
  group: string = ''): BoardStrokeSummary {
  const shape = group.length > 0;
  let alpha = argb >>> 24;
  if (marker && alpha === 255) alpha = 128;
  return {
    Color: argb, Width: width, Highlighter: marker, HighlighterAlpha: alpha, Taper: 0, Nib: 0, NibRotation: 0,
    LayerOrder: order, ShapeSource: shape ? { GroupId: group, Provider: 'enb-shape', Definition: '' } : null,
    Shape: false, ObjectFrame: null,
    Points: positions.map((point: number[], index: number): number[] =>
      [point[0], point[1], point[2] ?? 0.5, width, index, 0, 0, shape ? 0 : 1])
  };
}

function imageType(path: string): string {
  switch (path.slice(path.lastIndexOf('.')).toLowerCase()) {
    case '.png': return 'image/png';
    case '.jpg':
    case '.jpeg': return 'image/jpeg';
    case '.bmp': return 'image/bmp';
    case '.gif': return 'image/gif';
    case '.webp': return 'image/webp';
    default: return '';
  }
}

function imageExtension(mime: string): string {
  switch (mime.toLowerCase()) {
    case 'image/png': return 'png';
    case 'image/jpeg': return 'jpg';
    case 'image/bmp': return 'bmp';
    case 'image/gif': return 'gif';
    case 'image/webp': return 'webp';
    default: return '';
  }
}

function matches(bytes: Uint8Array, signature: number[], offset: number = 0): boolean {
  return bytes.length >= offset + signature.length &&
    signature.every((byte: number, index: number): boolean => bytes[offset + index] === byte);
}

function validImage(bytes: Uint8Array, mime: string): boolean {
  if (bytes.length > IMAGE_BYTES) return false;
  switch (mime) {
    case 'image/png': return matches(bytes, [137, 80, 78, 71, 13, 10, 26, 10]);
    case 'image/jpeg': return matches(bytes, [255, 216, 255]);
    case 'image/bmp': return matches(bytes, [66, 77]);
    case 'image/gif': return matches(bytes, [71, 73, 70, 56, 55, 97]) || matches(bytes, [71, 73, 70, 56, 57, 97]);
    case 'image/webp': return matches(bytes, [82, 73, 70, 70]) && matches(bytes, [87, 69, 66, 80], 8);
    default: return false;
  }
}

class EnbPictures {
  private readonly entries: Map<string, Uint8Array>;
  private readonly cache: Map<string, string> = new Map();
  private readonly io: EnbIo;
  private readonly budget: EnbBudget;

  constructor(entries: Map<string, Uint8Array>, io: EnbIo, budget: EnbBudget) {
    this.entries = entries;
    this.io = io;
    this.budget = budget;
  }

  read(source: string, width: number, height: number, transform: number[] | null,
    order: number): BoardAssetSummary | undefined {
    const path = pathName(source);
    if (!path || width <= 0 || height <= 0) return undefined;
    const lower = path.toLowerCase();
    const resource = lower.startsWith('resources/') ? lower : 'resources/' + lower;
    const key = this.entries.has(resource) ? resource : lower;
    const bytes = this.entries.get(key);
    const mime = imageType(key);
    if (bytes === undefined || !validImage(bytes, mime)) return undefined;
    this.budget.requireImage(bytes.length);
    let encoded = this.cache.get(key);
    if (encoded === undefined) {
      encoded = this.io.encode(bytes);
      this.cache.set(key, encoded);
    }
    return { Id: this.io.uuid(), Name: path.substring(path.lastIndexOf('/') + 1), Data: encoded,
      ContentType: mime, Left: 0, Top: 0, Width: width, Height: height, LayerOrder: order, Opacity: 1,
      Transform: transform !== null && transform.some((value: number, i: number): boolean =>
        Math.abs(value - IDENTITY[i]) >= 1e-6) ? transform : null };
  }
}

export function readEnb(entries: Map<string, Uint8Array>, io: EnbIo): BoardPackSummary {
  if (entries.size > ENB_MAX_ENTRIES) throw new Error('ENB entry limit exceeded');
  const normalized = new Map<string, Uint8Array>();
  const slides = new Map<number, Uint8Array>();
  entries.forEach((bytes: Uint8Array, original: string): void => {
    const path = pathName(original.replace(/[\\/]$/, '')).toLowerCase();
    if (!path || normalized.has(path)) throw new Error('Invalid ENB path');
    normalized.set(path, bytes);
    if (/[\\/]$/.test(original)) return;
    const match = /^slides\/slide_([0-9]+)\.xml$/.exec(path);
    if (match === null) return;
    const index = Number(match[1]);
    if (!Number.isSafeInteger(index) || slides.has(index)) throw new Error('Duplicate ENB slide');
    slides.set(index, bytes);
  });
  if (slides.size === 0 || slides.size > MAX_PAGES) throw new Error('Invalid ENB slide count');
  const board = normalized.get('board.xml');
  const fallback = board === undefined ? [] : (dataMap(parsePackage(board, 'Board', io)).get('Slides') ?? '').split(';');
  const pages: BoardPageSummary[] = [];
  const budget = new EnbBudget();
  const pictures = new EnbPictures(normalized, io, budget);
  const usedIds = new Set<string>();
  const indices = Array.from(slides.keys()).sort((a: number, b: number): number => a - b);
  for (const index of indices) {
    const root = parsePackage(slides.get(index) as Uint8Array, 'Slide', io);
    const data = dataMap(root);
    const id = guid(data.get('Id') ?? '') || guid(fallback[pages.length] ?? '');
    const slideId = id && !usedIds.has(id) ? id : io.uuid();
    const slideSize = [slideDimension(data, 'Width', DEFAULT_SLIDE_WIDTH), slideDimension(data, 'Height', DEFAULT_SLIDE_HEIGHT)];
    const page: BoardPageSummary = { Id: slideId, SlideId: slideId, SlideSize: slideSize, FitContentOnOpen: true, Background: 'White',
      Strokes: [], Images: [], Media: [] };
    usedIds.add(slideId);
    const backgroundPath = data.get('Res_BackgroundImage') ?? '';
    if (data.get('BackgroundType')?.toLowerCase() === 'imagebrush' && backgroundPath.trim().length > 0) {
      const image = pictures.read(backgroundPath, slideSize[0], slideSize[1], null, 0);
      if (image !== undefined) {
        image.IsPageBackground = true;
        page.Images.push(image);
      }
    } else {
      page.Background = background(color(data.get('BackgroundValue') ?? ''));
    }
    let order = 0;
    for (const child of root.child('Packages')?.children ?? []) {
      if (child.name !== 'Package') continue;
      if (++order > MAX_ELEMENTS) throw new Error('ENB slide element limit exceeded');
      const element = dataMap(child);
      const type = child.attribute('Type');
      if (type === 'Picture') {
        const image = pictures.read(element.get('Res_SourcePath') ?? '', positive(element, 'BitmapWidth', 0),
          positive(element, 'BitmapHeight', 0), enbMatrix(element.get('Transform') ?? ''), order);
        if (image !== undefined) page.Images.push(image);
        continue;
      }
      const width = Math.min(100000, positive(element, 'Thickness', 3));
      const argb = color(element.get('ForegroundColor') ?? '');
      if (type === 'Ink') {
        const pts = parsePoints(element.get('Points') ?? '', true, budget);
        if (pts.length > 0) page.Strokes.push(ink(pts, width, argb,
          element.get('InkType')?.toLowerCase() === 'markpenstroke', order));
        continue;
      }
      const paths = enbShapePaths(type, element, width, budget.points,
        (raw: string): number[][] => parsePoints(raw, false, budget, false), enbPoint, enbMatrix);
      if (paths.length === 0) continue;
      const group = io.uuid();
      for (const path of paths) {
        budget.requirePoints(path.length);
        if (page.Strokes.length >= MAX_ELEMENTS) throw new Error('ENB slide element limit exceeded');
        page.Strokes.push(ink(path, width, argb, false, order, group));
      }
    }
    pages.push(page);
  }
  return { Format: 'inkcanvas-board', Version: 1, Background: pages[0].Background ?? 'White', GridSpacing: 40, Pages: pages };
}

function field(name: string, value: string): string {
  return '<' + name + '>' + value.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;') + '</' + name + '>';
}

function xmlPackage(type: string, data: string, children: string = ''): string {
  return '<Package' + (type ? ' Type="' + type + '"' : '') + '><Data>' + data + '</Data>' +
    (children ? '<Packages>' + children + '</Packages>' : '') + '</Package>';
}

function exportStroke(stroke: BoardStrokeSummary, budget: EnbBudget): string {
  budget.requirePoints(stroke.Points.length);
  const parts: string[] = [];
  for (const point of stroke.Points) {
    if (!Number.isFinite(point[0]) || !Number.isFinite(point[1])) continue;
    const pressure = Number.isFinite(point[2]) ? Math.max(0, Math.min(1, point[2])) : 0.5;
    parts.push(point[0] + ',' + point[1] + ',' + pressure + ';');
  }
  const argb = stroke.Highlighter ? ((stroke.HighlighterAlpha & 255) << 24) | (stroke.Color & 0xffffff) : stroke.Color;
  return xmlPackage('Ink', field('Thickness', String(Math.min(100000, Math.max(0.001, stroke.Width)))) +
    field('ForegroundColor', '#' + (argb >>> 0).toString(16).padStart(8, '0').toUpperCase()) +
    field('Points', parts.join('')) + field('InkType', stroke.Highlighter ? 'MarkPenStroke' : 'HardPenStroke') +
    field('StylusTipTransform', '1.0,0.0,0.0,1.0,0.0,0.0'));
}

function exportPicture(asset: BoardAssetSummary, name: string): string {
  const matrix = asset.Transform ?? IDENTITY;
  const tx = asset.Left * matrix[0] + asset.Top * matrix[2] + matrix[4];
  const ty = asset.Left * matrix[1] + asset.Top * matrix[3] + matrix[5];
  return xmlPackage('Picture', field('Res_SourcePath', name) +
    field('Transform', [matrix[0], matrix[1], matrix[2], matrix[3], tx, ty].join(',')) +
    field('BitmapWidth', String(Math.max(1, asset.Width))) +
    field('BitmapHeight', String(Math.max(1, asset.Height))) +
    field('BitmapBright', '0') + field('BitmapContrast', '0'));
}

function backgroundArgb(value: string): string {
  switch (value) {
    case 'Black': return '#FF000000';
    case 'Green': return '#FF173F31';
    case 'Cream': return '#FFFAF5E0';
    default: return '#FFFFFFFF';
  }
}

interface EnbItem {
  order: number;
  stroke?: BoardStrokeSummary;
  image?: BoardAssetSummary;
}

function enbBackground(page: BoardPageSummary, size: number[] | undefined): BoardAssetSummary | undefined {
  return page.Images.find((image: BoardAssetSummary): boolean =>
    image.IsPageBackground === true && boardImageFitsSlide(image, size));
}

export function enbHasUnsupportedContent(pack: BoardPackSummary): boolean {
  return pack.Pages.some((page: BoardPageSummary): boolean => {
    const paper = page.Background ?? pack.Background;
    const background = enbBackground(page, boardSlideSize(page.SlideSize));
    return (paper !== 'Black' && paper !== 'White' && paper !== 'Green' && paper !== 'Cream') ||
      page.Media.length > 0 || (page.TextObjects?.length ?? 0) > 0 || (page.FormulaObjects?.length ?? 0) > 0 ||
      (page.InkLayerCount ?? 1) > 1 || page.Strokes.some((stroke: BoardStrokeSummary): boolean =>
        stroke.Nib !== 0 || stroke.Taper !== 0 || stroke.ShapeSource !== null || stroke.InkWash !== undefined ||
        stroke.Points.some((point: number[]): boolean => Math.abs(point[3] - stroke.Width) > 0.01)) ||
      page.Images.some((image: BoardAssetSummary): boolean => !imageExtension(image.ContentType) ||
        (image.Opacity ?? 1) !== 1 || !!image.Metadata || (image.IsPageBackground === true && image !== background));
  });
}

export function writeEnb(pack: BoardPackSummary, io: EnbIo): Map<string, Uint8Array> {
  if (pack.Pages.length === 0 || pack.Pages.length > MAX_PAGES) throw new Error('Invalid ENB slide count');
  const entries = new Map<string, Uint8Array>();
  const images = new Map<string, string>();
  const types = new Set<string>();
  types.add('xml');
  const ids: string[] = [];
  const usedIds = new Set<string>();
  const budget = new EnbBudget();
  let expanded = 0;
  const put = (path: string, bytes: Uint8Array): void => {
    expanded += bytes.length;
    if (expanded > ENB_EXPANDED_BYTES || entries.size >= ENB_MAX_ENTRIES) throw new Error('ENB archive limit exceeded');
    entries.set(path, bytes);
  };
  const putXml = (path: string, xml: string): void => {
    const content = io.utf8(XML_HEADER + xml);
    if (content.length > ENB_XML_BYTES) throw new Error('ENB XML limit exceeded');
    put(path, content);
  };
  const resource = (asset: BoardAssetSummary): string => {
    const ext = imageExtension(asset.ContentType);
    if (!ext || asset.Data.length === 0 || !(asset.Width > 0 && asset.Height > 0)) return '';
    if (asset.Data.length > Math.ceil(IMAGE_BYTES / 3) * 4) throw new Error('ENB image size limit exceeded');
    const key = ext + ':' + asset.Data;
    let name = images.get(key);
    if (name === undefined) {
      const bytes = io.decode(asset.Data);
      if (!validImage(bytes, asset.ContentType.toLowerCase())) return '';
      name = 'Image_' + images.size + '.' + ext;
      images.set(key, name);
      types.add(ext);
      put('Resources/' + name, bytes);
    }
    budget.requireImage(Math.floor(asset.Data.length * 3 / 4));
    return name;
  };
  for (const page of pack.Pages) {
    const savedSize = boardSlideSize(page.SlideSize);
    const slideSize = savedSize ?? [DEFAULT_SLIDE_WIDTH, DEFAULT_SLIDE_HEIGHT];
    const background = enbBackground(page, savedSize);
    const backgroundName = background === undefined ? '' : resource(background);
    const items: EnbItem[] = [];
    if (page.Strokes.length + page.Images.length > MAX_ELEMENTS) throw new Error('ENB slide element limit exceeded');
    for (const stroke of page.Strokes) items.push({ order: stroke.LayerOrder ?? 0, stroke: stroke });
    for (const image of page.Images) {
      if (image !== background || !backgroundName) items.push({ order: image.LayerOrder ?? 0, image: image });
    }
    items.sort((a: EnbItem, b: EnbItem): number => a.order - b.order);
    const children: string[] = [];
    let childrenBytes = 0;
    for (const item of items) {
      let xml = '';
      if (item.stroke !== undefined && item.stroke.Points.length > 0) xml = exportStroke(item.stroke, budget);
      const asset = item.image;
      if (asset !== undefined) {
        const name = resource(asset);
        if (name) xml = exportPicture(asset, name);
      }
      if (xml.length === 0) continue;
      childrenBytes += xml.length; // Generated element markup and values are ASCII.
      if (childrenBytes > ENB_XML_BYTES) throw new Error('ENB XML limit exceeded');
      children.push(xml);
    }
    const desired = guid(page.SlideId ?? '') || guid(page.Id ?? '');
    const id = desired && !usedIds.has(desired) ? desired : io.uuid();
    usedIds.add(id);
    const paper = backgroundName ? field('BackgroundType', 'ImageBrush') + field('Res_BackgroundImage', backgroundName) :
      field('BackgroundType', 'SolidColorBrush') + field('BackgroundValue', backgroundArgb(page.Background ?? pack.Background));
    const info = field('Id', id) + field('ElementCount', String(children.length)) + field('Width', String(slideSize[0])) +
      field('Height', String(slideSize[1])) + paper;
    putXml('Slides/Slide_' + ids.length + '.xml', xmlPackage('Slide', info, children.join('')));
    ids.push(id);
  }
  putXml('Board.xml', xmlPackage('Board', field('SlideCount', String(ids.length)) + field('Slides', ids.join(';') + ';')));
  putXml('Config.xml', xmlPackage('', ''));
  const timestamp = new Date().toISOString().slice(0, 19);
  putXml('Document.xml', xmlPackage('DocumentInfo', field('Creator', 'InkCanvas') + field('LastModifiedBy', 'InkCanvas') +
    field('CreatedDateTime', timestamp) + field('ModifiedDateTime', timestamp) + field('CreatedDocumentVersion', '1.0.0.00') +
    field('DocumentVersion', '1.0.0.00') + field('CreatedAppVersion', '3.0.4.00')));
  const typeXml = Array.from(types).map((ext: string): string => '<Default Extension="' + ext + '" ContentType=""/>').join('');
  putXml('[Content_Types].xml', '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">' + typeXml + '</Types>');
  return entries;
}
