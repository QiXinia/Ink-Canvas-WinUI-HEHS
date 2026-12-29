// @parity src/InkCanvas.Features/Board/BoardService.cs (BoardFile/BoardPageFile 格式)
// 画板包：Format/Version 严格校验；Background 大小写不敏感；GridSpacing 夹 12..160；
// 资源 Data 在画板模型中使用 base64，ZIP 容器会将其移入独立条目。
import type { ShapeSourceData } from '../ink/InkStroke';

export interface BoardStrokeSummary {
  Id?: string;
  InkLayerIndex?: number;
  InkWash?: Object;
  InkWashSeed?: number;
  Color: number;
  Width: number;
  Highlighter: boolean;
  HighlighterAlpha: number;
  Taper: number;
  Nib: number;
  NibRotation: number;
  LayerOrder: number | null;
  ShapeSource: ShapeSourceData | null;
  Shape: boolean;
  ObjectFrame: number[] | null;
  Points: number[][];
}

export interface BoardAssetSummary {
  Metadata?: string;
  IsPageBackground?: boolean;
  Id: string;
  Name: string;
  Data: string;
  ContentType: string;
  Left: number;
  Top: number;
  Width: number;
  Height: number;
  LayerOrder: number | null;
  Opacity?: number;
  PosterData?: string;
  NaturalWidth?: number;
  NaturalHeight?: number;
  Transform: number[] | null;
}

export interface BoardPageSummary {
  Id?: string;
  SlideId?: string;
  SlideSize?: number[];
  FitContentOnOpen?: boolean;
  InkLayerCount?: number;
  Background?: string;
  /** Android's dotted grid remains a standard Grid on readers without the extension. */
  AndroidDotted?: boolean;
  AndroidLayer?: number;
  GridSpacing?: number;
  Name?: string;
  ViewTransform?: number[];
  Viewport?: number[];
  TextObjects?: Object[];
  FormulaObjects?: Object[];
  Strokes: BoardStrokeSummary[];
  Images: BoardAssetSummary[];
  Media: BoardAssetSummary[];
}

export interface BoardPackSummary {
  Format: string;
  Version: number;
  Background: string;
  GridSpacing: number;
  AndroidPageIndex?: number;
  Pages: BoardPageSummary[];
}

function asDict(value: object): Record<string, Object> {
  return value as Record<string, Object>;
}

function num(value: Object | undefined, fallback: number): number {
  return typeof value === 'number' && isFinite(value as number) ? value as number : fallback;
}

function str(value: Object | undefined, fallback: string): string {
  return typeof value === 'string' ? value as string : fallback;
}

function bool(value: Object | undefined, fallback: boolean): boolean {
  return typeof value === 'boolean' ? value as boolean : fallback;
}

class RectShape {
  Left: number;
  Top: number;
  Right: number;
  Bottom: number;

  constructor(left: number, top: number, right: number, bottom: number) {
    this.Left = left;
    this.Top = top;
    this.Right = right;
    this.Bottom = bottom;
  }

  isEmpty(): boolean {
    return this.Right - this.Left <= 0 || this.Bottom - this.Top <= 0;
  }
}

export function normalizeBoardBackground(value: string, fallback: string = 'Black'): string {
  const lower = value.toLowerCase();
  if (lower === 'white') {
    return 'White';
  }
  if (lower === 'grid') {
    return 'Grid';
  }
  if (lower === 'lined') {
    return 'Lined';
  }
  if (lower === 'black') return 'Black';
  if (lower === 'green') return 'Green';
  if (lower === 'cream') return 'Cream';
  if (lower === 'coordinate') return 'Coordinate';
  return fallback;
}

export function readInkLayer(value: number): number {
  return Number.isInteger(value) ? Math.max(0, Math.min(63, value)) : 0;
}

export function validFileId(value: string): boolean {
  return /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value);
}

function readFiniteArray(value: Object | undefined, length: number): number[] | undefined {
  if (!Array.isArray(value) || value.length !== length) {
    return undefined;
  }
  const values = value as number[];
  return values.every((item: number) => Number.isFinite(item)) ? values : undefined;
}

function parseStroke(raw: object): BoardStrokeSummary | null {
  if (raw === null || typeof raw !== 'object' || Array.isArray(raw)) {
    return null;
  }
  const dict = asDict(raw);
  let taper = num(dict['Taper'], 0);
  if (taper < 0 || taper > 7 || !Number.isInteger(taper)) {
    taper = 0;
  }
  const points: number[][] = [];
  const rawPoints = dict['Points'];
  if (Array.isArray(rawPoints)) {
    const rows = rawPoints as Object[];
    for (let i = 0; i < rows.length; i++) {
      const row = rows[i];
      if (Array.isArray(row) && (row as Object[]).length >= 4) {
        const values = row as number[];
        const point = [
          num(values[0], 0), num(values[1], 0), num(values[2], 0.5),
          num(values[3], 0), values.length > 4 ? num(values[4], 0) : 0
        ];
        if (values.length > 5) {
          point.push(num(values[5], 0), num(values[6], 0), num(values[7], 0) > 0 ? 1 : 0);
        }
        points.push(point);
      }
    }
  }
  let objectFrame: number[] | null = null;
  const rawFrame = dict['ObjectFrame'];
  if (Array.isArray(rawFrame) && (rawFrame as Object[]).length === 10) {
    const values = rawFrame as number[];
    let finite = true;
    const copy: number[] = [];
    for (let k = 0; k < 10; k++) {
      const v = num(values[k], 0);
      if (!isFinite(v)) {
        finite = false;
      }
      copy.push(v);
    }
    if (finite) {
      const bounds = new RectShape(copy[0], copy[1], copy[2], copy[3]);
      const det = copy[4] * copy[7] - copy[5] * copy[6];
      if (!bounds.isEmpty() && Math.abs(det) > 1e-6) {
        objectFrame = copy;
      }
    }
  }
  const summary: BoardStrokeSummary = {
    Color: num(dict['Color'], 0),
    Width: num(dict['Width'], 0),
    Highlighter: bool(dict['Highlighter'], false),
    HighlighterAlpha: num(dict['HighlighterAlpha'], 96),
    Taper: taper,
    Nib: num(dict['Nib'], 0) === 1 ? 1 : 0,
    NibRotation: num(dict['NibRotation'], 0),
    LayerOrder: typeof dict['LayerOrder'] === 'number' && isFinite(dict['LayerOrder'] as number)
      ? (dict['LayerOrder'] as number)
      : null,
    ShapeSource: readShapeSource(dict['ShapeSource']),
    Shape: bool(dict['Shape'], false),
    ObjectFrame: objectFrame,
    Points: points
  };
  const layer = readInkLayer(num(dict['InkLayerIndex'], 0));
  if (layer > 0) summary.InkLayerIndex = layer;
  const id = str(dict['Id'], '');
  if (validFileId(id)) summary.Id = id;
  const wash = dict['InkWash'];
  if (wash !== undefined && wash !== null && typeof wash === 'object') summary.InkWash = wash;
  const seed = num(dict['InkWashSeed'], 0);
  if (seed !== 0) summary.InkWashSeed = seed;
  return summary;
}

function readShapeSource(value: Object | undefined): ShapeSourceData | null {
  if (value === null || value === undefined || typeof value !== 'object' || Array.isArray(value)) {
    return null;
  }
  const dict = asDict(value);
  const groupId = dict['GroupId'];
  const provider = dict['Provider'];
  const definition = dict['Definition'];
  if (typeof groupId === 'string' && typeof provider === 'string' && typeof definition === 'string') {
    const lengths = dict['FilledContourLengths'];
    const filledContourLengths = Array.isArray(lengths) ? lengths as number[] : undefined;
    return { GroupId: groupId, Provider: provider, Definition: definition, FilledContourLengths: filledContourLengths };
  }
  return null;
}

function parseAsset(raw: object, isVideo: boolean): BoardAssetSummary | null {
  if (raw === null || typeof raw !== 'object' || Array.isArray(raw)) {
    return null;
  }
  const dict = asDict(raw);
  const contentType = str(dict['ContentType'], isVideo ? 'video/mp4' : 'image/png');
  if (isVideo && !contentType.toLowerCase().startsWith('video/')) {
    return null;
  }
  const transformValue = dict['Transform'];
  let transform: number[] | null = null;
  if (Array.isArray(transformValue) && (transformValue as Object[]).length === 6) {
    const values = transformValue as number[];
    transform = [num(values[0], 1), num(values[1], 0), num(values[2], 0), num(values[3], 1), num(values[4], 0), num(values[5], 0)];
  }
  const summary: BoardAssetSummary = {
    Id: str(dict['Id'], ''),
    Name: str(dict['Name'], isVideo ? 'Video' : 'Image'),
    Data: str(dict['Data'], ''),
    ContentType: contentType,
    Left: num(dict['Left'], 0),
    Top: num(dict['Top'], 0),
    Width: num(dict['Width'], isVideo ? 360 : 0),
    Height: num(dict['Height'], isVideo ? 240 : 0),
    LayerOrder: typeof dict['LayerOrder'] === 'number' && isFinite(dict['LayerOrder'] as number)
      ? (dict['LayerOrder'] as number)
      : null,
    Transform: transform
  };
  // 类型专属字段：只在本类型的对象上创建键（undefined 值的键也会被 Object.keys 计入）。
  if (isVideo) {
    summary.PosterData = str(dict['PosterData'], '');
    summary.NaturalWidth = num(dict['NaturalWidth'], 0);
    summary.NaturalHeight = num(dict['NaturalHeight'], 0);
  } else {
    summary.Opacity = num(dict['Opacity'], 1);
    if (typeof dict['Metadata'] === 'string') summary.Metadata = dict['Metadata'] as string;
  }
  return summary;
}

export function boardSlideId(raw: Object | undefined): string | undefined {
  const id = str(raw, '').trim().toLowerCase();
  return /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/.test(id) && id !== '00000000-0000-0000-0000-000000000000'
    ? id : undefined;
}

export function boardSlideSize(raw: Object | undefined): number[] | undefined {
  const size = readFiniteArray(raw, 2);
  if (size === undefined) return undefined;
  return size[0] >= 1 && size[0] <= 100000 && size[1] >= 1 && size[1] <= 100000 ? size : undefined;
}

function identityTransform(raw: Object | null | undefined): boolean {
  if (raw === undefined || raw === null) return true;
  const transform = readFiniteArray(raw, 6);
  return transform !== undefined && transform[0] === 1 && transform[1] === 0 && transform[2] === 0 &&
    transform[3] === 1 && transform[4] === 0 && transform[5] === 0;
}

export function boardImageFitsSlide(image: BoardAssetSummary, size: number[] | undefined): boolean {
  return size !== undefined && /^(image\/(png|jpeg|bmp|gif|webp))$/i.test(image.ContentType) &&
    image.Left === 0 && image.Top === 0 && image.Width === size[0] && image.Height === size[1] &&
    image.LayerOrder === 0 && (image.Opacity ?? 1) === 1 && identityTransform(image.Transform);
}

function parsePage(raw: object): BoardPageSummary {
  const dict = asDict(raw);
  const viewport = readFiniteArray(dict['Viewport'], 2);
  const legacyId = boardSlideId(dict['AndroidEnbId']);
  const savedSize = dict['SlideSize'];
  const slideSize = savedSize !== undefined ? boardSlideSize(savedSize) :
    legacyId === undefined ? undefined : boardSlideSize(viewport);
  const invalidSize = (savedSize !== undefined || legacyId !== undefined) && slideSize === undefined;
  const slideId = invalidSize ? undefined : boardSlideId(dict['SlideId']) ?? legacyId;
  const strokes: BoardStrokeSummary[] = [];
  const rawStrokes = dict['Strokes'];
  if (Array.isArray(rawStrokes)) {
    const list = rawStrokes as Object[];
    for (let i = 0; i < list.length; i++) {
      const stroke = parseStroke(list[i]);
      if (stroke !== null) {
        strokes.push(stroke);
      }
    }
  }
  const images: BoardAssetSummary[] = [];
  const rawImages = dict['Images'];
  let hasBackground = false;
  if (Array.isArray(rawImages)) {
    const list = rawImages as Object[];
    for (let i = 0; i < list.length; i++) {
      const image = parseAsset(list[i], false);
      if (image !== null) {
        const fields = asDict(list[i]);
        const marked = fields['IsPageBackground'] === true || (fields['IsPageBackground'] === undefined &&
          legacyId !== undefined && fields['AndroidBackground'] === true);
        if (!hasBackground && marked && boardImageFitsSlide(image, slideSize) && identityTransform(fields['Transform']) &&
          fields['Left'] === 0 && fields['Top'] === 0 && (fields['Opacity'] === undefined || fields['Opacity'] === 1)) {
          image.IsPageBackground = true;
          hasBackground = true;
          images.unshift(image);
        } else images.push(image);
      }
    }
  }
  const media: BoardAssetSummary[] = [];
  const rawMedia = dict['Media'];
  if (Array.isArray(rawMedia)) {
    const list = rawMedia as Object[];
    for (let i = 0; i < list.length; i++) {
      const item = parseAsset(list[i], true);
      if (item !== null) {
        media.push(item);
      }
    }
  }
  const page: BoardPageSummary = { Strokes: strokes, Images: images, Media: media };
  if (slideId !== undefined) page.SlideId = slideId;
  if (slideSize !== undefined) page.SlideSize = slideSize;
  const pageId = str(dict['Id'], '');
  if (/^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(pageId)) page.Id = pageId.toLowerCase();
  const layers = Math.trunc(num(dict['InkLayerCount'], 1));
  if (layers > 1) page.InkLayerCount = Math.min(layers, 64);
  const active = Math.trunc(num(dict['AndroidLayer'], 0));
  if (active > 0) page.AndroidLayer = Math.min(active, 63);
  if (typeof dict['Name'] === 'string') page.Name = dict['Name'] as string;
  if (typeof dict['Background'] === 'string') page.Background = normalizeBoardBackground(dict['Background'] as string);
  if (page.Background === 'Grid' && dict['AndroidDotted'] === true) page.AndroidDotted = true;
  if (typeof dict['GridSpacing'] === 'number') page.GridSpacing = Math.max(12, Math.min(160, num(dict['GridSpacing'], 40)));
  const view = readFiniteArray(dict['ViewTransform'], 6);
  if (view !== undefined && Math.abs(view[0] * view[3] - view[1] * view[2]) > 1e-6) page.ViewTransform = view;
  if (dict['FitContentOnOpen'] === true && page.ViewTransform === undefined) page.FitContentOnOpen = true;
  if (viewport !== undefined) page.Viewport = viewport;
  if (Array.isArray(dict['TextObjects'])) page.TextObjects = dict['TextObjects'] as Object[];
  if (Array.isArray(dict['FormulaObjects'])) page.FormulaObjects = dict['FormulaObjects'] as Object[];
  return page;
}

export function parseBoardPack(text: string): BoardPackSummary {
  const root = JSON.parse(text) as object;
  if (root === null || typeof root !== 'object' || Array.isArray(root)) {
    throw new Error('The board file is empty or invalid.');
  }
  const dict = asDict(root);
  if (str(dict['Format'], '') !== 'inkcanvas-board') {
    throw new Error('Not a board file.');
  }
  const version = num(dict['Version'], 0);
  if (!Number.isInteger(version) || version < 1 || version > 4) {
    throw new Error('Unsupported board file version ' + version + '.');
  }
  const pages: BoardPageSummary[] = [];
  const rawPages = dict['Pages'];
  if (Array.isArray(rawPages)) {
    const list = rawPages as Object[];
    for (let i = 0; i < list.length; i++) {
      const page = list[i];
      if (page !== null && typeof page === 'object' && !Array.isArray(page)) {
        pages.push(parsePage(page));
      }
    }
  }
  if (pages.length > 99) {
    throw new Error('A board can contain at most 99 pages.');
  }
  if (pages.length === 0) {
    pages.push({ Strokes: [], Images: [], Media: [] });
  }
  let gridSpacing = num(dict['GridSpacing'], 40);
  if (!(gridSpacing > 0)) {
    gridSpacing = 40;
  }
  gridSpacing = Math.min(Math.max(gridSpacing, 12), 160);
  const current = Math.max(0, Math.min(pages.length - 1, Math.trunc(num(dict['AndroidPageIndex'], 0))));
  const pack: BoardPackSummary = {
    Format: 'inkcanvas-board',
    Version: version,
    Background: normalizeBoardBackground(str(dict['Background'], 'Black')),
    GridSpacing: gridSpacing,
    Pages: pages
  };
  if (current > 0) pack.AndroidPageIndex = current;
  return pack;
}

export function stringifyBoardPack(pack: BoardPackSummary): string {
  return JSON.stringify({
    Format: pack.Format,
    Version: pack.Version,
    Background: pack.Background,
    GridSpacing: pack.GridSpacing,
    AndroidPageIndex: pack.AndroidPageIndex,
    Pages: pack.Pages
  });
}

export function boardRoundtrip(text: string): BoardPackSummary {
  return parseBoardPack(stringifyBoardPack(parseBoardPack(text)));
}
