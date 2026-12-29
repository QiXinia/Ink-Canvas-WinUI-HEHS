// @parity src/InkCanvas.Features/Persistence/Stores.cs (InkFileStore)
// .icink 单表面墨迹存档：PascalCase 字段、点行 float[5]、读取不校验 Version、损坏 JSON 抛错。
import { InkColor } from '../ink/InkColor';
import { InkPoint } from '../ink/InkPoint';
import { InkStroke } from '../ink/InkStroke';
import { StrokeAttributes, TaperKind, PenNib } from '../ink/StrokeAttributes';
import type { ShapeSourceData } from '../ink/InkStroke';
import { readInkLayer, validFileId } from './BoardPackCodec';

export interface IcinkPointRow {
  X: number;
  Y: number;
  Pressure: number;
  Width: number;
  TimeMs: number;
}

export interface IcinkStrokeSummary {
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
  // 基线演进：图层序（null 也写出）与形状来源公式（对象或 null）。
  LayerOrder: number | null;
  ShapeSource: ShapeSourceData | null;
  Shape: boolean;
  ObjectFrame: number[] | null;
  Points: number[][];
}

function asDict(value: object): Record<string, Object> {
  return value as Record<string, Object>;
}

function num(value: Object | undefined, fallback: number): number {
  return typeof value === 'number' && isFinite(value as number) ? value as number : fallback;
}

function bool(value: Object | undefined, fallback: boolean): boolean {
  return typeof value === 'boolean' ? value as boolean : fallback;
}

export function parseIcink(text: string): InkStroke[] {
  const root = JSON.parse(text) as object;
  if (root === null || typeof root !== 'object' || Array.isArray(root)) {
    throw new Error('Invalid .icink document');
  }
  const rawStrokes = asDict(root)['Strokes'];
  if (!Array.isArray(rawStrokes)) {
    throw new Error('Invalid .icink stroke list');
  }
  const strokes: InkStroke[] = [];
  const list = rawStrokes as Object[];
  for (let i = 0; i < list.length; i++) {
    const raw = list[i];
    if (raw === null || typeof raw !== 'object' || Array.isArray(raw)) {
      continue;
    }
    const dict = asDict(raw);
    const attributes = new StrokeAttributes();
    attributes.Color = InkColor.fromPackedArgb(num(dict['Color'], 0));
    attributes.BaseWidth = num(dict['Width'], 0);
    attributes.IsHighlighter = bool(dict['Highlighter'], false);
    attributes.HighlighterAlpha = num(dict['HighlighterAlpha'], 96);
    attributes.TaperKind = num(dict['Taper'], 0) as TaperKind;
    // Nib 缺省 Round(0)、NibRotation 缺省 0（与 C# StrokeFile 默认一致；越界回落）。
    const nibValue = num(dict['Nib'], 0);
    attributes.Nib = (nibValue === 1 ? 1 : 0) as PenNib;
    const nibRotationValue = num(dict['NibRotation'], 0);
    attributes.NibRotation = isFinite(nibRotationValue) ? nibRotationValue : 0;
    const stroke = new InkStroke(attributes);
    stroke.InkLayerIndex = readInkLayer(num(dict['InkLayerIndex'], 0));
    const id = dict['Id'];
    if (typeof id === 'string' && validFileId(id)) stroke.FileId = id;
    const wash = dict['InkWash'];
    if (wash !== undefined && wash !== null && typeof wash === 'object') stroke.InkWash = wash;
    stroke.InkWashSeed = num(dict['InkWashSeed'], 0);
    stroke.IsRecognizedShape = bool(dict['Shape'], false);
    // LayerOrder：number 或 null（缺失/null 均为 null——未分层）。
    const layerValue = dict['LayerOrder'];
    stroke.LayerOrder = typeof layerValue === 'number' && isFinite(layerValue) ? layerValue : null;
    // ShapeSource：{GroupId, Provider, Definition} 对象或 null。
    const sourceValue = dict['ShapeSource'];
    if (sourceValue !== null && typeof sourceValue === 'object' && !Array.isArray(sourceValue)) {
      const sourceDict = asDict(sourceValue);
      const groupId = sourceDict['GroupId'];
      const provider = sourceDict['Provider'];
      const definition = sourceDict['Definition'];
      if (typeof groupId === 'string' && typeof provider === 'string' && typeof definition === 'string') {
        const lengths = sourceDict['FilledContourLengths'];
        stroke.ShapeSource = {
          GroupId: groupId, Provider: provider, Definition: definition,
          FilledContourLengths: Array.isArray(lengths) ? lengths as number[] : undefined
        };
      }
    }
    const points: InkPoint[] = [];
    const rawPoints = dict['Points'];
    if (Array.isArray(rawPoints)) {
      const rows = rawPoints as Object[];
      for (let j = 0; j < rows.length; j++) {
        const row = rows[j];
        if (Array.isArray(row) && (row as Object[]).length >= 4) {
          const values = row as number[];
          points.push(new InkPoint(
            num(values[0], 0), num(values[1], 0), num(values[2], 0.5),
            num(values[3], 0), num(values[4], 0), num(values[5], 0), num(values[6], 0), num(values[7], 0) > 0));
        }
      }
    }
    stroke.restorePoints(points);
    stroke.complete();
    const frameValue = dict['ObjectFrame'];
    let frame: number[] | null = null;
    if (Array.isArray(frameValue) && (frameValue as Object[]).length === 10) {
      const values = frameValue as number[];
      const copy: number[] = [];
      for (let k = 0; k < 10; k++) {
        copy.push(num(values[k], 0));
      }
      frame = copy;
    }
    stroke.importObjectFrame(frame);
    strokes.push(stroke);
  }
  return strokes;
}

function storedInkId(id: string): string | undefined {
  if (validFileId(id)) return id;
  if (!/^g[0-9a-f]{32}$/i.test(id)) return undefined;
  // The PDF codec exposes the original .NET GUID bytes. ICINK stores the canonical GUID text.
  const hex = id.slice(1);
  return hex.slice(6, 8) + hex.slice(4, 6) + hex.slice(2, 4) + hex.slice(0, 2) + '-' +
    hex.slice(10, 12) + hex.slice(8, 10) + '-' + hex.slice(14, 16) + hex.slice(12, 14) + '-' +
    hex.slice(16, 20) + '-' + hex.slice(20);
}

function summaryOf(stroke: InkStroke, includeFileMetadata: boolean, retainNewIdentity: boolean = false): IcinkStrokeSummary {
  const points: number[][] = [];
  for (let i = 0; i < stroke.Count; i++) {
    const p = stroke.Points[i];
    points.push(p.toArray());
  }
  const summary: IcinkStrokeSummary = {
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
  if (includeFileMetadata) {
    const id = stroke.FileId ?? (retainNewIdentity ? stroke.Id : '');
    if (id) summary.Id = storedInkId(id) ?? stroke.FileId ?? undefined;
    if (stroke.InkLayerIndex > 0) summary.InkLayerIndex = stroke.InkLayerIndex;
    if (stroke.InkWash !== null) summary.InkWash = stroke.InkWash;
    if (stroke.InkWashSeed !== 0) summary.InkWashSeed = stroke.InkWashSeed;
  }
  return summary;
}

export function stringifyIcink(strokes: InkStroke[], retainNewIdentity: boolean = false): string {
  const list = strokes.map((stroke: InkStroke): IcinkStrokeSummary => summaryOf(stroke, true, retainNewIdentity));
  return JSON.stringify({ Version: 1, Strokes: list });
}

export function icinkRoundtrip(text: string): IcinkStrokeSummary[] {
  const strokes = parseIcink(stringifyIcink(parseIcink(text)));
  const result: IcinkStrokeSummary[] = [];
  for (let i = 0; i < strokes.length; i++) {
    result.push(summaryOf(strokes[i], false));
  }
  return result;
}
