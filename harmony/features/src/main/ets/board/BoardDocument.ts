// @parity src/InkCanvas.Features/Board/BoardService.cs（分页/元素/保存语义）
import { fallbackGroupId, rekeyClones } from '@inkcanvas/ink';
import {
  InkDocument,
  InkStroke,
  InkPoint,
  InkColor,
  StrokeAttributes,
  PenNib,
  boardSlideId,
  parseBoardPack,
  stringifyBoardPack,
  parseIcink,
  stringifyIcink
} from '@inkcanvas/core';
import type {
  BoardPackSummary,
  BoardPageSummary,
  BoardAssetSummary,
  BoardStrokeSummary,
  BoardArchive,
  VerifiedBoardPdf
} from '@inkcanvas/core';
import { BoardElementHistory } from './BoardElementHistory';

export enum BoardBackground {
  Black = 0,
  White = 1,
  Grid = 2,
  Lined = 3,
  Green = 4,
  Cream = 5,
  Coordinate = 6,
  Dotted = 7
}

export interface BoardAsset {
  Metadata?: string;
  PdfSource?: VerifiedBoardPdf;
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

export interface BoardPageInput {
  Strokes: InkStroke[];
  Images: BoardAsset[];
  Name?: string;
  InkLayers?: number;
}

export class BoardPage {
  Id: string | undefined = undefined;
  SlideId: string | undefined = undefined;
  SlideSize: number[] | undefined = undefined;
  FitContentOnOpen: boolean = false;
  Paper: string | undefined = undefined;
  GridSpacing: number | undefined = undefined;
  Name: string | undefined = undefined;
  ViewTransform: number[] | undefined = undefined;
  Viewport: number[] | undefined = undefined;
  TextObjects: Object[] | undefined = undefined;
  FormulaObjects: Object[] | undefined = undefined;
  ActiveInkLayer: number = 0;
  Document: InkDocument = new InkDocument();
  Images: BoardAsset[] = [];
  Media: BoardAsset[] = [];
  // 当前页的墨迹和对象共用按操作时间排列的历史。
  History: BoardElementHistory = new BoardElementHistory();

  get HasContent(): boolean {
    return this.Images.length > 0 || this.HasClearableContent;
  }

  get HasClearableContent(): boolean {
    return this.Document.Count > 0 || this.Images.some((image: BoardAsset): boolean => !image.IsPageBackground) || this.Media.length > 0 ||
      (this.TextObjects?.length ?? 0) > 0 || (this.FormulaObjects?.length ?? 0) > 0;
  }

  get HasActiveInk(): boolean {
    return this.Document.Strokes.some((stroke: InkStroke) => stroke.InkLayerIndex === this.ActiveInkLayer);
  }

  private restoreLayers(count: number, selected: number): void {
    this.Document.restoreInkLayers(count);
    this.ActiveInkLayer = selected;
    this.Document.touch();
  }

  addInkLayer(): boolean {
    const count = this.Document.InkLayerCount;
    const active = this.ActiveInkLayer;
    if (count >= 64) return false;
    const add = (): void => this.restoreLayers(count + 1, count);
    add();
    this.History.push({ name: 'add ink layer', redo: add, undo: () => this.restoreLayers(count, active) });
    return true;
  }

  removeActiveInk(removeLayer: boolean): boolean {
    const count = this.Document.InkLayerCount;
    const active = this.ActiveInkLayer;
    if (removeLayer ? count <= 1 : !this.HasActiveInk) return false;
    // Preserve stroke identity and order: previous ink actions refer to these exact objects.
    // Photos, media, text and formulas belong to the page and never move with an ink layer.
    const original = this.Document.Strokes.slice();
    const levels = original.map((stroke: InkStroke) => stroke.InkLayerIndex);
    const restore = (removed: boolean): void => {
      const nextCount = removed && removeLayer ? count - 1 : count;
      this.Document.clear();
      for (let i = 0; i < original.length; i++) {
        const level = levels[i];
        if (removed && level === active) continue;
        original[i].InkLayerIndex = removed && removeLayer && level > active ? level - 1 : level;
        this.Document.add(original[i]);
      }
      this.restoreLayers(nextCount, Math.min(active, nextCount - 1));
    };
    restore(true);
    this.History.push({ name: removeLayer ? 'delete ink layer' : 'clear ink layer',
      redo: () => restore(true), undo: () => restore(false) });
    return true;
  }
}

function assetSummary(asset: BoardAsset): BoardAssetSummary {
  return {
    Id: asset.Id,
    Metadata: asset.Metadata,
    IsPageBackground: asset.IsPageBackground,
    Name: asset.Name,
    Data: asset.Data,
    ContentType: asset.ContentType,
    Left: asset.Left,
    Top: asset.Top,
    Width: asset.Width,
    Height: asset.Height,
    LayerOrder: asset.LayerOrder,
    Opacity: asset.Opacity,
    PosterData: asset.PosterData,
    NaturalWidth: asset.NaturalWidth,
    NaturalHeight: asset.NaturalHeight,
    Transform: asset.Transform
  };
}

function assetFromSummary(summary: BoardAssetSummary): BoardAsset {
  return {
    Id: summary.Id,
    Metadata: summary.Metadata,
    IsPageBackground: summary.IsPageBackground,
    Name: summary.Name,
    Data: summary.Data,
    ContentType: summary.ContentType,
    Left: summary.Left,
    Top: summary.Top,
    Width: summary.Width,
    Height: summary.Height,
    LayerOrder: summary.LayerOrder,
    Opacity: summary.Opacity,
    PosterData: summary.PosterData,
    NaturalWidth: summary.NaturalWidth,
    NaturalHeight: summary.NaturalHeight,
    Transform: summary.Transform
  };
}

function strokeSummary(stroke: InkStroke): BoardStrokeSummary {
  const points: number[][] = [];
  for (let i = 0; i < stroke.Count; i++) {
    const p = stroke.Points[i];
    points.push(p.toArray());
  }
  return {
    Id: stroke.FileId ?? undefined,
    InkLayerIndex: stroke.InkLayerIndex || undefined,
    InkWash: stroke.InkWash ?? undefined,
    InkWashSeed: stroke.InkWashSeed || undefined,
    Color: stroke.Attributes.Color.packedArgb(),
    Width: stroke.Attributes.BaseWidth,
    Highlighter: stroke.Attributes.IsHighlighter,
    HighlighterAlpha: stroke.Attributes.HighlighterAlpha,
    Taper: stroke.Attributes.TaperKind,
    Nib: stroke.Attributes.Nib,
    NibRotation: stroke.Attributes.NibRotation,
    LayerOrder: stroke.LayerOrder,
    ShapeSource: stroke.ShapeSource === null ? null : {
      GroupId: stroke.ShapeSource.GroupId,
      Provider: stroke.ShapeSource.Provider,
      Definition: stroke.ShapeSource.Definition,
      FilledContourLengths: stroke.ShapeSource.FilledContourLengths?.slice()
    },
    Shape: stroke.IsRecognizedShape,
    ObjectFrame: stroke.exportObjectFrame(),
    Points: points
  };
}

function strokeFromSummary(summary: BoardStrokeSummary): InkStroke {
  const attributes = new StrokeAttributes();
  attributes.Color = InkColor.fromPackedArgb(summary.Color);
  attributes.BaseWidth = summary.Width;
  attributes.IsHighlighter = summary.Highlighter;
  attributes.HighlighterAlpha = summary.HighlighterAlpha;
  attributes.TaperKind = summary.Taper;
  attributes.Nib = summary.Nib === 1 ? PenNib.Ellipse45 : PenNib.Round;
  attributes.NibRotation = summary.NibRotation;
  const stroke = new InkStroke(attributes);
  stroke.FileId = summary.Id ?? null;
  stroke.InkLayerIndex = summary.InkLayerIndex ?? 0;
  stroke.InkWash = summary.InkWash ?? null;
  stroke.InkWashSeed = summary.InkWashSeed ?? 0;
  stroke.IsRecognizedShape = summary.Shape;
  stroke.LayerOrder = summary.LayerOrder;
  stroke.ShapeSource = summary.ShapeSource === null ? null : {
    GroupId: summary.ShapeSource.GroupId,
    Provider: summary.ShapeSource.Provider,
    Definition: summary.ShapeSource.Definition,
    FilledContourLengths: summary.ShapeSource.FilledContourLengths?.slice()
  };
  const points: InkPoint[] = [];
  for (let i = 0; i < summary.Points.length; i++) {
    const row = summary.Points[i];
    if (row.length >= 4) {
      points.push(InkPoint.fromArray(row));
    }
  }
  stroke.restorePoints(points);
  stroke.complete();
  stroke.importObjectFrame(summary.ObjectFrame);
  return stroke;
}

export class BoardDocument {
  static readonly MAX_PAGES: number = 99;
  Pages: BoardPage[] = [new BoardPage()];
  CurrentIndex: number = 0;
  Background: BoardBackground = BoardBackground.Black;
  GridSpacing: number = 40;

  get Current(): BoardPage {
    return this.Pages[this.CurrentIndex];
  }

  get PageCount(): number {
    return this.Pages.length;
  }

  addPage(): boolean {
    if (this.Pages.length >= BoardDocument.MAX_PAGES) {
      return false;
    }
    this.Pages.splice(this.CurrentIndex + 1, 0, new BoardPage());
    this.CurrentIndex += 1;
    return true;
  }

  removePage(index: number): boolean {
    if (this.Pages.length <= 1 || index < 0 || index >= this.Pages.length) {
      return false;
    }
    this.Pages.splice(index, 1);
    if (this.CurrentIndex >= this.Pages.length) {
      this.CurrentIndex = this.Pages.length - 1;
    }
    return true;
  }

  moveCurrentPage(index: number): boolean {
    if (!Number.isInteger(index) || index < 0 || index >= this.PageCount || index === this.CurrentIndex) return false;
    const page = this.Pages.splice(this.CurrentIndex, 1)[0];
    this.Pages.splice(index, 0, page);
    this.CurrentIndex = index;
    return true;
  }

  duplicateCurrentPage(idPrefix: string): boolean {
    if (!idPrefix || this.PageCount >= BoardDocument.MAX_PAGES) return false;
    const source = this.Current;
    const page = new BoardPage();
    const copyId = boardSlideId(idPrefix);
    if ((source.SlideId !== undefined || source.SlideSize !== undefined) && copyId !== undefined &&
      !this.Pages.some((item: BoardPage): boolean => item.SlideId === copyId)) page.SlideId = copyId;
    page.SlideSize = source.SlideSize?.slice();
    page.FitContentOnOpen = source.FitContentOnOpen;
    page.Paper = source.Paper;
    page.Name = source.Name;
    page.GridSpacing = source.GridSpacing;
    page.Viewport = source.Viewport?.slice();
    page.ViewTransform = source.ViewTransform?.slice();
    page.ActiveInkLayer = source.ActiveInkLayer;
    // Native objects are JSON storage records. A copied transform or formula must not alias the source.
    if (source.TextObjects) page.TextObjects = JSON.parse(JSON.stringify(source.TextObjects)) as Object[];
    if (source.FormulaObjects) page.FormulaObjects = JSON.parse(JSON.stringify(source.FormulaObjects)) as Object[];
    const strokes = source.Document.Strokes.map((stroke: InkStroke): InkStroke => stroke.cloneAsNew());
    rekeyClones(strokes, fallbackGroupId);
    page.Document.addRange(strokes);
    page.Document.restoreInkLayers(source.Document.InkLayerCount);
    page.Images = source.Images.map((asset: BoardAsset, index: number) => cloneBoardAsset(asset, idPrefix + '-img-' + index));
    page.Media = source.Media.map((asset: BoardAsset, index: number) => cloneBoardAsset(asset, idPrefix + '-media-' + index));
    this.Pages.splice(this.CurrentIndex + 1, 0, page);
    this.CurrentIndex++;
    return true;
  }

  navigate(delta: number): void {
    this.CurrentIndex = Math.min(Math.max(this.CurrentIndex + delta, 0), this.Pages.length - 1);
  }

  // D6（C# InsertPagesAfterCurrent）：当前页后批量插入独立页（各自墨迹+图片，无媒体），
  // 导航到第一插入页；不记撤销（导入语义）。页数超上限/重复引用拒绝。
  insertPagesAfterCurrent(pages: BoardPageInput[]): boolean {
    if (pages.length === 0 || this.Pages.length + pages.length > BoardDocument.MAX_PAGES) {
      return false;
    }
    const insertion = this.CurrentIndex + 1;
    const prepared: BoardPage[] = [];
    const seen = new Set<Object>();
    for (const input of pages) {
      const page = new BoardPage();
      for (const stroke of input.Strokes) {
        if (seen.has(stroke)) return false;
        seen.add(stroke);
      }
      for (const asset of input.Images) {
        if (seen.has(asset)) return false;
        seen.add(asset);
        page.Images.push(asset);
      }
      page.Name = input.Name;
      page.Document.addRange(input.Strokes);
      page.Document.restoreInkLayers(input.InkLayers ?? 1);
      prepared.push(page);
    }
    this.Pages.splice(insertion, 0, ...prepared);
    this.CurrentIndex = insertion;
    return true;
  }

  // 原子清空当前页（C# ClearCurrentPage），单次撤销恢复墨迹、媒体、文本和公式。
  clearCurrentPage(): boolean {
    const page = this.Current;
    if (!page.HasClearableContent) return false;
    const strokes = page.Document.Strokes.slice();
    const images = page.Images.slice();
    const background = images.find((asset: BoardAsset): boolean => asset.IsPageBackground === true);
    const media = page.Media.slice();
    const text = page.TextObjects;
    const formulas = page.FormulaObjects;
    const apply = (): void => {
      page.Document.clear();
      page.TextObjects = undefined;
      page.FormulaObjects = undefined;
      page.Images.length = 0;
      if (background !== undefined) page.Images.push(background);
      page.Media.length = 0;
    };
    const revert = (): void => {
      page.TextObjects = text;
      page.FormulaObjects = formulas;
      page.Document.addRange(strokes);
      page.Images.length = 0;
      for (let i = 0; i < images.length; i++) {
        page.Images.push(images[i]);
      }
      page.Media.length = 0;
      for (let i = 0; i < media.length; i++) {
        page.Media.push(media[i]);
      }
    };
    apply();
    page.History.push({ name: 'clear board page', redo: apply, undo: revert });
    return true;
  }

  // 衍至新页（C# CloneSelectionToNewPage）：选中墨迹/图片/视频克隆到新页（共享字节、新 Id），
  // 单撤销单元记在新页 History；翻页携带绘制状态由单控制器天然成立（属性跨页保持）。
  cloneSelectionToNewPage(strokes: InkStroke[], imageIds: string[], mediaIds: string[], idPrefix: string): boolean {
    if (this.Pages.length >= BoardDocument.MAX_PAGES) {
      return false;
    }
    if (strokes.length + imageIds.length + mediaIds.length === 0) {
      return false;
    }
    const clones = strokes.map((stroke: InkStroke): InkStroke => stroke.cloneAsNew());
    rekeyClones(clones, fallbackGroupId);
    const source = this.Current;
    const images: BoardAsset[] = [];
    for (let i = 0; i < imageIds.length; i++) {
      for (let j = 0; j < source.Images.length; j++) {
        if (source.Images[j].Id === imageIds[i] && !source.Images[j].IsPageBackground) {
          images.push(this.cloneAsset(source.Images[j], idPrefix + '-img-' + i));
          break;
        }
      }
    }
    const media: BoardAsset[] = [];
    for (let i = 0; i < mediaIds.length; i++) {
      for (let j = 0; j < source.Media.length; j++) {
        if (source.Media[j].Id === mediaIds[i]) {
          media.push(this.cloneAsset(source.Media[j], idPrefix + '-media-' + i));
          break;
        }
      }
    }
    if (clones.length + images.length + media.length === 0) {
      return false;
    }
    if (!this.addPage()) {
      return false;
    }
    const page = this.Current;
    const apply = (): void => {
      page.Document.addRange(clones);
      for (let i = 0; i < images.length; i++) {
        page.Images.push(images[i]);
      }
      for (let i = 0; i < media.length; i++) {
        page.Media.push(media[i]);
      }
    };
    const revert = (): void => {
      page.Document.removeAll(clones);
      page.Images = page.Images.filter((asset: BoardAsset): boolean => images.indexOf(asset) < 0);
      page.Media = page.Media.filter((asset: BoardAsset): boolean => media.indexOf(asset) < 0);
    };
    apply();
    page.History.push({ name: 'clone selection to page', redo: apply, undo: revert });
    return true;
  }

  private cloneAsset(asset: BoardAsset, newId: string): BoardAsset {
    return cloneBoardAsset(asset, newId);
  }

  toPack(indices: number[]): BoardPackSummary {
    const pages: BoardPageSummary[] = [];
    for (let i = 0; i < indices.length; i++) {
      const page = this.Pages[indices[i]];
      const strokes: BoardStrokeSummary[] = [];
      for (let s = 0; s < page.Document.Strokes.length; s++) {
        strokes.push(strokeSummary(page.Document.Strokes[s]));
      }
      const images: BoardAssetSummary[] = [];
      for (let a = 0; a < page.Images.length; a++) {
        images.push(assetSummary(page.Images[a]));
      }
      const media: BoardAssetSummary[] = [];
      for (let a = 0; a < page.Media.length; a++) {
        media.push(assetSummary(page.Media[a]));
      }
      const dotted = page.Paper === 'Dotted' || (!page.Paper && this.Background === BoardBackground.Dotted);
      pages.push({
        Id: page.Id, Strokes: strokes, Images: images, Media: media,
        SlideId: page.SlideId, SlideSize: page.SlideSize,
        FitContentOnOpen: page.FitContentOnOpen && page.ViewTransform === undefined ? true : undefined,
        InkLayerCount: page.Document.InkLayerCount > 1 ? page.Document.InkLayerCount : undefined,
        Background: dotted ? 'Grid' : page.Paper, AndroidDotted: dotted ? true : undefined,
        AndroidLayer: page.ActiveInkLayer > 0 ? page.ActiveInkLayer : undefined,
        GridSpacing: page.GridSpacing, Name: page.Name,
        Viewport: page.Viewport, ViewTransform: page.ViewTransform,
        TextObjects: page.TextObjects, FormulaObjects: page.FormulaObjects
      });
    }
    return {
      Format: 'inkcanvas-board',
      Version: pages.some((page: BoardPageSummary): boolean => page.SlideId !== undefined || page.SlideSize !== undefined ||
        (page.FormulaObjects?.length ?? 0) + (page.TextObjects?.length ?? 0) > 0) ? 4 : 1,
      Background: this.Background === BoardBackground.Dotted ? 'Grid' : backgroundName(this.Background),
      GridSpacing: this.GridSpacing,
      AndroidPageIndex: indices.indexOf(this.CurrentIndex) > 0 ? indices.indexOf(this.CurrentIndex) : undefined,
      Pages: pages
    };
  }

  attachPdfSources(archive: BoardArchive): void {
    for (const page of this.Pages) {
      for (const image of page.Images) {
        const source = archive.getPdfSource(image.Metadata);
        if (source === undefined) continue;
        image.PdfSource = source;
        image.Metadata = source.Metadata;
      }
    }
  }

  collectPdfSources(indices: number[], sources: Map<string, VerifiedBoardPdf>): void {
    for (const index of indices) {
      for (const image of this.Pages[index].Images) {
        const source = image.PdfSource;
        if (source !== undefined && source.Metadata === image.Metadata) sources.set(source.Sha256, source);
      }
    }
  }

  saveBoardJson(): string {
    const indices: number[] = [];
    for (let i = 0; i < this.Pages.length; i++) {
      indices.push(i);
    }
    return stringifyBoardPack(this.toPack(indices));
  }

  // A raw stroke list cannot preserve an explicitly selected paper or grid spacing.
  savePageJson(index: number): string {
    const page = this.Pages[index];
    if (!page.Id && page.SlideId === undefined && page.SlideSize === undefined && !page.Paper &&
      page.GridSpacing === undefined && this.Background !== BoardBackground.Dotted &&
      page.Images.length === 0 && page.Media.length === 0 && page.Document.InkLayerCount === 1 &&
      page.TextObjects === undefined && page.FormulaObjects === undefined) {
      return stringifyIcink(page.Document.Strokes);
    }
    return stringifyBoardPack(this.toPack([index]));
  }

  loadJson(text: string): void {
    let pack: BoardPackSummary;
    try {
      pack = parseBoardPack(text);
    } catch (e) {
      // 仅当确实不是画板包（缺少 Format 字段）时才回退到单表面 .icink；
      // 画板包版本/页数/损坏错误向上抛出，避免静默清空当前画板。
      let hasFormat = false;
      try {
        const probe = JSON.parse(text) as Record<string, Object>;
        hasFormat = probe !== null && typeof probe === 'object' && probe['Format'] !== undefined;
      } catch (probeError) {
        hasFormat = false;
      }
      if (hasFormat) {
        throw e;
      }
      const strokes = parseIcink(text);
      const page = new BoardPage();
      page.Document.addRange(strokes);
      this.Pages = [page];
      this.CurrentIndex = 0;
      this.Background = BoardBackground.Black;
      this.GridSpacing = 40;
      return;
    }
    this.loadPack(pack);
  }

  loadPack(pack: BoardPackSummary): void {
    const pages: BoardPage[] = [];
    for (let i = 0; i < pack.Pages.length; i++) {
      const source = pack.Pages[i];
      const page = new BoardPage();
      page.Id = source.Id;
      page.SlideId = source.SlideId;
      page.SlideSize = source.SlideSize?.slice();
      page.FitContentOnOpen = source.FitContentOnOpen === true && source.ViewTransform === undefined;
      const strokes: InkStroke[] = [];
      for (let s = 0; s < source.Strokes.length; s++) {
        strokes.push(strokeFromSummary(source.Strokes[s]));
      }
      page.Document.addRange(strokes);
      page.Document.restoreInkLayers(source.InkLayerCount ?? 1);
      page.ActiveInkLayer = Math.min(page.Document.InkLayerCount - 1, source.AndroidLayer ?? 0);
      page.Paper = source.Background === 'Grid' && source.AndroidDotted ? 'Dotted' : source.Background;
      page.GridSpacing = source.GridSpacing;
      page.Name = source.Name;
      page.ViewTransform = source.ViewTransform;
      page.Viewport = source.Viewport;
      page.TextObjects = source.TextObjects;
      page.FormulaObjects = source.FormulaObjects;
      for (let a = 0; a < source.Images.length; a++) {
        page.Images.push(assetFromSummary(source.Images[a]));
      }
      for (let a = 0; a < source.Media.length; a++) {
        page.Media.push(assetFromSummary(source.Media[a]));
      }
      pages.push(page);
    }
    if (pages.length === 0) {
      pages.push(new BoardPage());
    }
    this.Pages = pages;
    this.CurrentIndex = pack.AndroidPageIndex ?? 0;
    this.Background = BoardBackground.Black;
    if (pack.Background === 'White') {
      this.Background = BoardBackground.White;
    } else if (pack.Background === 'Grid') {
      this.Background = BoardBackground.Grid;
    } else if (pack.Background === 'Lined') {
      this.Background = BoardBackground.Lined;
    } else if (pack.Background === 'Green') {
      this.Background = BoardBackground.Green;
    } else if (pack.Background === 'Cream') {
      this.Background = BoardBackground.Cream;
    } else if (pack.Background === 'Coordinate') {
      this.Background = BoardBackground.Coordinate;
    }
    if (pack.GridSpacing > 0) {
      this.GridSpacing = Math.min(Math.max(pack.GridSpacing, 12), 160);
    }
  }
}

export function cloneBoardAsset(asset: BoardAsset, newId: string): BoardAsset {
  return {
    Id: newId,
    Metadata: asset.Metadata,
    PdfSource: asset.PdfSource,
    IsPageBackground: asset.IsPageBackground,
    Name: asset.Name,
    Data: asset.Data,
    ContentType: asset.ContentType,
    Left: asset.Left,
    Top: asset.Top,
    Width: asset.Width,
    Height: asset.Height,
    LayerOrder: asset.LayerOrder,
    Opacity: asset.Opacity,
    PosterData: asset.PosterData,
    NaturalWidth: asset.NaturalWidth,
    NaturalHeight: asset.NaturalHeight,
    Transform: asset.Transform === null ? null : asset.Transform.slice()
  };
}

export interface BoardDocumentSummary {
  Pages: number;
  Current: number;
  Background: string;
  GridSpacing: number;
  CurrentStrokes: number;
  CurrentImages: number;
  CurrentMedia: number;
}

export function backgroundName(value: BoardBackground): string {
  if (value === BoardBackground.Dotted) return 'Dotted';
  if (value === BoardBackground.Green) return 'Green';
  if (value === BoardBackground.Cream) return 'Cream';
  if (value === BoardBackground.Coordinate) return 'Coordinate';
  if (value === BoardBackground.White) {
    return 'White';
  }
  if (value === BoardBackground.Grid) {
    return 'Grid';
  }
  if (value === BoardBackground.Lined) {
    return 'Lined';
  }
  return 'Black';
}

export function boardPaper(value: string | undefined, fallback: BoardBackground): BoardBackground {
  switch (value) {
    case 'Dotted': return BoardBackground.Dotted;
    case 'Black': return BoardBackground.Black;
    case 'White': return BoardBackground.White;
    case 'Grid': return BoardBackground.Grid;
    case 'Lined': return BoardBackground.Lined;
    case 'Green': return BoardBackground.Green;
    case 'Cream': return BoardBackground.Cream;
    case 'Coordinate': return BoardBackground.Coordinate;
    default: return fallback;
  }
}

export function boardRoundtrip(text: string): BoardDocumentSummary {
  const board = new BoardDocument();
  board.loadJson(text);
  const saved = board.saveBoardJson();
  const reloaded = new BoardDocument();
  reloaded.loadJson(saved);
  return boardDocumentSummary(reloaded);
}

export interface BoardSavePageProbe {
  IsBoardPack: boolean;
  MediaCount: number;
}

export function boardSavePageProbe(text: string, index: number): BoardSavePageProbe {
  const board = new BoardDocument();
  board.loadJson(text);
  const saved = board.savePageJson(index);
  try {
    const pack = parseBoardPack(saved);
    return { IsBoardPack: true, MediaCount: pack.Pages[0].Media.length };
  } catch (e) {
    return { IsBoardPack: false, MediaCount: 0 };
  }
}

export function boardDocumentSummary(board: BoardDocument): BoardDocumentSummary {
  return {
    Pages: board.Pages.length,
    Current: board.CurrentIndex,
    Background: BoardBackground[board.Background],
    GridSpacing: board.GridSpacing,
    CurrentStrokes: board.Current.Document.Count,
    CurrentImages: board.Current.Images.length,
    CurrentMedia: board.Current.Media.length
  };
}

export interface BoardPageCounts {
  pages: number;
  current: number;
  strokes: number;
  images: number;
  media: number;
}

// 确定性向量入口：loadJson 后按序执行 ops，返回每步结果。
// op：'counts' 当前页计数；'clear' 原子清空；'undo'/'redo' 当前页 History；
// 'clone:<笔画索引表>|<图片Id表>|<视频Id表>' 衍至新页（Id 前缀 'v'）。
export function boardPageOpsProbe(text: string, ops: string[]): Object[] {
  const board = new BoardDocument();
  board.loadJson(text);
  const results: Object[] = [];
  for (let i = 0; i < ops.length; i++) {
    const op = ops[i];
    if (op === 'counts') {
      results.push({
        pages: board.Pages.length,
        current: board.CurrentIndex,
        strokes: board.Current.Document.Count,
        images: board.Current.Images.length,
        media: board.Current.Media.length
      } as BoardPageCounts);
    } else if (op === 'clear') {
      results.push(board.clearCurrentPage());
    } else if (op === 'undo') {
      results.push(board.Current.History.undo());
    } else if (op === 'redo') {
      results.push(board.Current.History.redo());
    } else if (op.startsWith('insertpages:')) {
      const count = Number(op.substring('insertpages:'.length));
      const pages: { Strokes: InkStroke[]; Images: BoardAsset[] }[] = [];
      for (let j = 0; j < count; j++) {
        const stroke = new InkStroke(new StrokeAttributes());
        stroke.restorePoints([new InkPoint(50 + j, 60, 0.5, 2.5, 0)]);
        stroke.complete();
        pages.push({ Strokes: [stroke], Images: [] });
      }
      results.push(board.insertPagesAfterCurrent(pages));
    } else if (op.startsWith('clone:')) {
      const parts = op.substring(6).split('|');
      const indexText = parts.length > 0 ? parts[0] : '';
      const imageText = parts.length > 1 ? parts[1] : '';
      const mediaText = parts.length > 2 ? parts[2] : '';
      const indexes: number[] = [];
      const indexParts = indexText.length > 0 ? indexText.split(',') : [];
      for (let j = 0; j < indexParts.length; j++) {
        indexes.push(Number(indexParts[j]));
      }
      const strokes: InkStroke[] = [];
      for (let j = 0; j < indexes.length; j++) {
        const stroke = board.Current.Document.Strokes[indexes[j]];
        if (stroke !== undefined) {
          strokes.push(stroke);
        }
      }
      const imageIds = imageText.length > 0 ? imageText.split(',') : [];
      const mediaIds = mediaText.length > 0 ? mediaText.split(',') : [];
      results.push(board.cloneSelectionToNewPage(strokes, imageIds, mediaIds, 'v'));
    }
  }
  return results;
}
