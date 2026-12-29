import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import { deflateSync, inflateSync } from 'node:zlib';
import test from 'node:test';
import { InkPoint, InkStroke, PenNib, ShapeKind, StrokeAttributes } from '@inkcanvas/core';
import { BoardBackground, BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { boardDocumentBounds, boardPageDrawItems, boardPageRaster, editableBoardPdfLayers,
  planBoardSelectionPng } from '../harmony/features/src/main/ets/board/BoardCapture.ts';
import { boardViewport, fitBoardViewport } from '../harmony/controls/src/main/ets/MobileLayout.ts';
import { writingViewport } from '../harmony/controls/src/main/ets/TabletLayout.ts';
import { boardPreview } from '../harmony/controls/src/main/ets/BoardPreview.ts';
import { boardPdfInkTransform, boardPdfPageSize, buildPdfStamp } from '../harmony/entry/src/main/ets/pages/OfficePdf.ts';
import { restorePdfInk, transformPdfInk } from '../harmony/entry/src/main/ets/pages/PdfEditableInk.ts';
import { attachGeometry, Construction } from '../harmony/ink/src/main/ets/ShapeGroups.ts';
import { modelSlides, slidesFixture } from './node/enb-fixture.mjs';
import { loadAdapter } from './node/arkts-adapter.mjs';

function opened() {
  const board = new BoardDocument();
  board.loadPack(modelSlides());
  return board;
}

function stroke(width, x1, y1, x2, y2) {
  const attrs = new StrokeAttributes();
  attrs.BaseWidth = width;
  const line = new InkStroke(attrs);
  line.restorePoints([new InkPoint(x1, y1, .5, width, 0), new InkPoint(x2, y2, .5, width, 1)]);
  line.complete();
  return line;
}

function almost(value, expected) { assert.ok(Math.abs(value - expected) < 1e-6, `${value} ≠ ${expected}`); }

test('Harmony derives blank, portrait and landscape ENB exports, thumbnails and initial fit from fractional paper', () => {
  const board = opened();
  const layouts = [boardViewport(320, 660, false, 1), boardViewport(500, 320, false, 1),
    writingViewport(1110, 735, true, false, false, true)];
  for (const [index, page] of board.Pages.entries()) {
    const size = slidesFixture.slides[index].size;
    page.Viewport = [820, 1180];
    page.ViewTransform = [1.8, 0, 0, 1.8, -410, 830];
    const bounds = boardDocumentBounds(page);
    assert.deepEqual(bounds, [0, 0, ...size]);
    assert.deepEqual(boardPdfPageSize(bounds), { width: size[0] * .75, height: size[1] * .75 });
    const raster = boardPageRaster(page);
    assert.ok(raster.Width <= 2048 && raster.Height <= 2048);
    assert.equal(raster.Width > raster.Height, size[0] > size[1]);
    const thumbnail = boardPreview('', 'white', page.Document.Strokes, [], 128, 84, page.Viewport, '', bounds);
    const [left, top, right, bottom] = thumbnail.paperBox;
    almost((right - left) / (bottom - top), size[0] / size[1]);
    assert.equal(right - left > bottom - top, size[0] > size[1]);
    for (const layout of layouts) {
      const [scale, , , , x, y] = fitBoardViewport(bounds, layout);
      assert.ok(scale <= 1);
      assert.ok(x >= layout.centerX - layout.width / 2 && x + size[0] * scale <= layout.centerX + layout.width / 2);
      assert.ok(y >= layout.top && y + size[1] * scale <= layout.top + layout.height);
    }
  }
  assert.equal(board.Pages.at(-1).HasContent, false);
});

test('Harmony includes nib width and transformed paper-external content in the same 16-DIP expansion as Windows', () => {
  const board = opened();
  const page = board.Current;
  page.SlideSize = [100, 80];
  page.Images = [{ ...page.Images[0], IsPageBackground: undefined, Width: 10, Height: 20, Transform: [1, 0, 0, 1, 106, 72] }];
  page.Document.clear();
  page.Document.add(stroke(16, 2, 9, 8, 12));
  page.Document.add(stroke(2, 18, 12, 20, 14));
  const bounds = boardDocumentBounds(page);
  assert.deepEqual(bounds, [-22, -15, 132, 108]);
  const fit = fitBoardViewport(bounds, boardViewport(320, 660, false, 1));
  almost(fit[4] - 22 * fit[0], boardViewport(320, 660, false, 1).centerX - (132 + 22) * fit[0] / 2);
  assert.deepEqual(boardPdfPageSize(bounds), { width: 115.5, height: 92.25 });
});

test('Harmony bounds raster and PDF output for very large boards, with the existing viewport fallback for ordinary boards', () => {
  const regular = new BoardDocument().Current;
  assert.deepEqual(boardDocumentBounds(regular), [0, 0, 1920, 1080]);
  regular.Viewport = [430, 715];
  regular.ViewTransform = [4, 0, 0, 4, -100, -250];
  assert.deepEqual(boardDocumentBounds(regular), [0, 0, 430, 715]);
  regular.Document.add(stroke(2, -10, 100, 100, 200));
  assert.equal(boardDocumentBounds(regular)[2] - boardDocumentBounds(regular)[0], 430);
  regular.SlideSize = [100000, 100000];
  regular.Document.add(stroke(3, -100000000, -50000, 100000000, 50000));
  const raster = boardPageRaster(regular, 100_000);
  assert.equal(raster.Width, 2048);
  assert.ok(raster.Height >= 1 && raster.Height * raster.Width <= 2048 ** 2);
  assert.equal(boardPdfPageSize(raster.Bounds).width, 14400);
  assert.ok(raster.Bounds[0] < -100000000 && raster.Bounds[2] > 100000000);
});

test('Harmony whole-page visuals place the marked background below other assets and ordered foreground ink', () => {
  const page = opened().Current;
  const bottom = page.Images[0];
  page.Images = [{ ...bottom, Id: 'poster', IsPageBackground: undefined, LayerOrder: 3 }, bottom];
  page.Document.Strokes[0].LayerOrder = 2;
  const top = stroke(4, 10, 25, 145, 162);
  top.LayerOrder = 4;
  page.Document.add(top);
  const order = boardPageDrawItems(page);
  assert.equal(order[0].Asset, bottom);
  assert.equal(order[1].Stroke, page.Document.Strokes[0]);
  assert.equal(order[2].Asset.Id, 'poster');
  assert.equal(order[3].Stroke, top);
  assert.equal(order[2].Asset.IsPageBackground, undefined);
});

test('Harmony extracts only ink that can move above the raster without changing an overlap', () => {
  const page = opened().Current;
  page.Images = [{ ...page.Images[0], IsPageBackground: undefined, LayerOrder: 4, Left: 100, Top: 80, Width: 30, Height: 30 }];
  page.Document.clear();
  const safeBehind = stroke(3, 202, 103, 240, 103);
  const hiddenByStroke = stroke(5, 65, 95, 86, 95);
  const hiddenByImage = stroke(5, 81, 95, 117, 95);
  const safeAbove = stroke(4, 100, 93, 114, 93);
  const strokes = [safeBehind, hiddenByStroke, hiddenByImage, safeAbove];
  strokes.forEach((item, index) => { item.LayerOrder = index < 3 ? index + 1 : 5; page.Document.add(item); });
  const items = boardPageDrawItems(page);
  const plan = boardPageRaster(page);
  const selected = editableBoardPdfLayers(items, plan);
  assert.deepEqual(selected.Strokes, [safeBehind, safeAbove]);
  assert.deepEqual(selected.Raster.map(item => item.Stroke ?? item.Asset), [hiddenByStroke, hiddenByImage, page.Images[0]]);
  assert.equal(selected.Flattened, true);
  const noBudget = editableBoardPdfLayers(items, plan, 0);
  assert.deepEqual(noBudget.Strokes, []);
  assert.deepEqual(noBudget.Raster, items);
});

test('Harmony PDF layering matches the shared Windows occlusion, paper and edge-touch cases', () => {
  const shared = JSON.parse(readFileSync(new URL('../shared/mobile/board-pdf-layers.json', import.meta.url), 'utf8'));
  for (const row of shared.cases) {
    const items = row.paint.map(([kind, left, top, right, bottom, group]) => kind === 'ink' ? {
      Stroke: { Count: 2, InkLayerIndex: 0, ShapeSource: group ? { GroupId: group, Provider: 'fixture' } : undefined,
        bounds: () => ({ Left: left, Top: top, Right: right, Bottom: bottom, isEmpty: () => false }) }
    } : { Asset: { Left: left, Top: top, Width: right - left, Height: bottom - top, Transform: null,
      IsPageBackground: kind === 'background' } });
    const matches = editableBoardPdfLayers(items, { Bounds: [-170, -120, 380, 260], Scale: 1 });
    assert.deepEqual(matches.Raster.filter(item => item.Stroke).map(item => items.indexOf(item)), row.merged, row.case);
    assert.deepEqual(matches.Strokes, items.filter((item, i) => item.Stroke && !row.merged.includes(i)).map(item => item.Stroke), row.case);
  }
});

const pdfPlan = { Bounds: [0, 0, 2048, 2048], Width: 2048, Height: 2048, Scale: 1 };

function pdfInk(stroke) {
  return { Stroke: stroke, Order: 0, Layer: 0 };
}

function pdfCover(left, top, width, height, opacity = 1) {
  return { Asset: { Left: left, Top: top, Width: width, Height: height, Transform: null, Opacity: opacity }, Order: 0, Layer: 0 };
}

test('Harmony PDF ignores invisible images and retains the ink between disjoint covers in one cell', () => {
  const line = stroke(2, 108, 113, 116, 113);
  const invisible = pdfCover(96, 100, 30, 30, 0);
  const left = pdfCover(100, 108, 4, 12);
  const right = pdfCover(120, 108, 4, 12);
  const result = editableBoardPdfLayers([pdfInk(line), left, right, invisible], pdfPlan);
  assert.deepEqual(result.Strokes, [line]);
  assert.deepEqual(result.Raster, [left, right]);
  assert.equal(result.Flattened, false);
  const faint = pdfCover(96, 100, 30, 30, .05);
  assert.deepEqual(editableBoardPdfLayers([pdfInk(line), faint], pdfPlan).Raster, [pdfInk(line), faint]);
});

test('Harmony PDF keeps contiguous and interleaved shape members together through occlusion', () => {
  const shape = [stroke(4, 22, 36, 65, 36), stroke(4, 140, 40, 157, 49)];
  const unrelated = stroke(4, 300, 88, 340, 88);
  const source = { GroupId: '0b00e089-42fd-433d-93a8-171df25ff9c8', Provider: 'enb-shape', Definition: '' };
  shape.forEach(part => { part.ShapeSource = source; });
  const [back, front] = shape.map(pdfInk);
  const other = pdfInk(unrelated);
  const cover = pdfCover(55, 31, 20, 14);
  for (const items of [[back, front, cover, other], [back, other, cover, front]]) {
    const merged = editableBoardPdfLayers(items, pdfPlan);
    assert.deepEqual(merged.Strokes, [unrelated]);
    assert.deepEqual(merged.Raster, items.filter(item => item !== other));
  }
  const away = pdfCover(1000, 1000, 10, 10);
  const safe = editableBoardPdfLayers([back, other, away, front], pdfPlan);
  assert.deepEqual(safe.Strokes, [shape[0], unrelated, shape[1]]);
  assert.deepEqual(safe.Raster, [away]);
});

test('Harmony PDF keeps long sparse ink editable on a 3009-stroke board', () => {
  const strokes = Array.from({ length: 3009 }, (_, i) => stroke(2, 5, 100 + i, 9980, 8200 + i));
  const corner = pdfCover(10400, 11300, 80, 90);
  const model = { Bounds: [0, 0, 12000, 12000], Width: 2048, Height: 2048, Scale: 2048 / 12000 };
  const result = editableBoardPdfLayers([...strokes.map(pdfInk), corner], model);
  assert.deepEqual(result.Strokes, strokes);
  assert.deepEqual(result.Raster, [corner]);
  assert.equal(result.Flattened, false);
});

test('Harmony PDF preserves physical pen attributes and group identity on expanded negative coordinates', () => {
  const bounds = [-21000, -11000, 19000, 21000];
  const paper = boardPdfPageSize(bounds);
  const transform = boardPdfInkTransform(bounds, paper);
  const attributes = new StrokeAttributes();
  attributes.BaseWidth = 12;
  attributes.Nib = PenNib.Ellipse45;
  attributes.NibRotation = -.3;
  const input = new InkStroke(attributes);
  input.InkLayerIndex = 7;
  input.LayerOrder = 104;
  input.restorePoints([new InkPoint(-20940, -10020, 0, 6, 20, -14, 21, true),
    new InkPoint(-20800, -10056, .9, 14, 47, 38, -16, true)]);
  attachGeometry([input], 'da63d4eb-21ea-45ff-b829-3c653931ae9c', ShapeKind.Ellipse, Construction.Bounds,
    [-20940, -10056, -20800, -10020]);
  input.complete();
  const stamp = buildPdfStamp([transformPdfInk(input, transform)], paper, false);
  const [back] = restorePdfInk(stamp.data, stamp.layers, stamp.contours);
  assert.equal(back.ShapeSource.GroupId, 'gebd463daea21ff45b8293c653931ae9c');
  const geometry = JSON.parse(back.ShapeSource.Definition);
  assert.deepEqual(geometry.Parameters, [-20940, -10056, -20800, -10020]);
  assert.deepEqual(JSON.parse(input.ShapeSource.Definition).Transform, [1, 0, 0, 1, 0, 0]);
  assert.deepEqual(geometry.Transform, [transform.M11, 0, 0, transform.M22, transform.M31, transform.M32]);
  assert.equal(back.InkLayerIndex, 7);
  assert.equal(back.LayerOrder, 104);
  assert.equal(back.Attributes.Nib, PenNib.Ellipse45);
  almost(back.Attributes.NibRotation, attributes.NibRotation);
  almost(back.Attributes.BaseWidth, attributes.BaseWidth * transform.M11);
  back.Points.forEach((point, i) => {
    const original = input.Points[i];
    assert.equal(point.X, Math.fround((original.X - bounds[0]) * transform.M11));
    assert.equal(point.Y, Math.fround((original.Y - bounds[1]) * transform.M22));
    almost(point.Width, original.Width * transform.M11);
    almost(point.Pressure, original.Pressure);
    assert.deepEqual([point.TimeMs, point.TiltX, point.TiltY, point.HasPressure],
      [original.TimeMs, original.TiltX, original.TiltY, true]);
  });
});

const fixtureJpeg = '/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAgGBgcGBQgHBwcJCQgKDBQNDAsLDBkSEw8UHRofHh0aHBwgJC4nICIsIxwcKDcpLDAxNDQ0Hyc5PTgyPC4zNDL/2wBDAQkJCQwLDBgNDRgyIRwhMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjL/wAARCAACAAIDASIAAhEBAxEB/8QAFQABAQAAAAAAAAAAAAAAAAAAAAf/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/8QAFAEBAAAAAAAAAAAAAAAAAAAAAP/EABQRAQAAAAAAAAAAAAAAAAAAAAD/2gAMAwEAAhEDEQA/AL+AD//Z';
const featuresCapture = new URL('../harmony/features/src/main/ets/board/BoardCapture.ts', import.meta.url).href;
const featuresBoard = new URL('../harmony/features/src/main/ets/board/BoardDocument.ts', import.meta.url).href;
const formulaModule = new URL('../harmony/core/src/main/ets/assistant/FormulaLayout.ts', import.meta.url).href;
const coreShim = new URL('./node/core-shim.ts', import.meta.url).href;
const arktsShim = new URL('./node/arkts-shim.mjs', import.meta.url).href;

class TestCanvas {
  constructor(width, height, unit) {
    this.width = width;
    this.height = height;
    this.initialSize = [width, height, unit];
    this.calls = [];
    globalThis.HarmonyBoardRaster.canvases.push(this);
  }
  getContext() {
    const canvas = this;
    const ctx = { getPixelMap: (x, y, width, height) => ({ width, height, release: () => canvas.calls.push(['release-pixels']) }) };
    return new Proxy(ctx, {
      get: (target, key) => target[key] ?? ((...args) => canvas.calls.push([key, ...args])),
      set: (target, key, value) => { canvas.calls.push(['set', key, value]); target[key] = value; return true; }
    });
  }
}

test('Harmony native export entry points render distinct pages, preserve media boxes and release each raster', async () => {
  const previousCanvas = globalThis.OffscreenCanvas;
  const previousState = globalThis.HarmonyBoardRaster;
  const renderer = await loadAdapter(new URL('../harmony/platform/src/main/ets/rendering/CanvasInkRenderer.ets', import.meta.url), {});
  const formula = await loadAdapter(new URL('../harmony/controls/src/main/ets/FormulaPainter.ets', import.meta.url), {
    '@inkcanvas/core': `export { FormulaMarkKind } from '${formulaModule}';`
  });
  const state = { canvases: [], parts: [], packed: [], events: [], deflateSync, tasks: 0, cancelled: 0, ...renderer, ...formula };
  globalThis.OffscreenCanvas = TestCanvas;
  globalThis.HarmonyBoardRaster = state;
  try {
    const { renderBoardPagePng, renderBoardSelectionPng, writeBoardDocumentPdf } = await loadAdapter(
      new URL('../harmony/entry/src/main/ets/pages/BoardVisualExport.ets', import.meta.url), {
        '@kit.ArkUI': 'export const LengthMetricsUnit = { PX: "px" };',
        '@kit.ArkTS': `export { util } from '${arktsShim}';
          const s = globalThis.HarmonyBoardRaster;
          class Task { constructor(fn, ...args) { this.fn=fn; this.args=args; }
            static isCanceled() { return s.running?.cancelled === true; }
            setTransferList(buffers) { this.buffers=buffers; } }
          export const taskpool = { Task, Priority: { MEDIUM: 0 },
            cancel(task) { task.cancelled=true; s.cancelled++; }, async execute(task) {
              const args=structuredClone(task.args,{transfer:task.buffers});
              s.tasks++; s.running=task;
              try {
                if (s.delay) await new Promise(resolve=>setTimeout(resolve,65));
                return await task.fn(...args);
              } finally { s.running=null; }
            } };`,
        '@kit.ImageKit': `const s = globalThis.HarmonyBoardRaster;
          export const image = {
            createImageSource: bytes => ({ getImageInfo: async () => ({ size: { width: 2, height: 2 } }),
              createPixelMap: async () => ({ tag: 'bitmap', byteLength: bytes.byteLength, release: () => s.events.push('bitmap-release') }),
              release: () => s.events.push('source-release') }),
            createImagePacker: () => ({ packToData: async (pixels, options) => {
              s.packed.push([pixels.width, pixels.height, options.format]);
              return Uint8Array.from(Buffer.from('${fixtureJpeg}', 'base64')).buffer;
            }, release: () => s.events.push('packer-release') })
          };`,
        '@kit.CoreFileKit': `const s = globalThis.HarmonyBoardRaster;
          export const fileIo = { OpenMode: { CREATE: 1, WRITE_ONLY: 2, TRUNC: 4 },
            openSync: () => ({ fd: 4 }), closeSync: () => s.events.push('close'), fsyncSync: () => s.events.push('fsync'),
            writeSync: (_fd, bytes) => { s.parts.push(Buffer.from(bytes)); return bytes.byteLength; } };`,
        '@kit.BasicServicesKit': `const s = globalThis.HarmonyBoardRaster;
          export const zlib = { ReturnStatus: { OK: 0 }, createZip: async () => ({ compressBound: n => n * 2 + 64,
            compress: (out, input) => { const result = s.deflateSync(Buffer.from(input));
              new Uint8Array(out).set(result); return { status: 0, destLen: result.length }; } }) };`,
        '@inkcanvas/features': `export { boardPageDrawItems, boardPageRaster, editableBoardPdfLayers } from '${featuresCapture}';
          export { BoardBackground } from '${featuresBoard}';`,
        '@inkcanvas/core': `export * from '${coreShim}'; export { formulaPreview, layoutFormula } from '${formulaModule}';
          export const t = key => key;`,
        '@inkcanvas/platform': 'export const CanvasInkRenderer = globalThis.HarmonyBoardRaster.CanvasInkRenderer;',
        '@inkcanvas/controls': 'export const paintFormulaBox = globalThis.HarmonyBoardRaster.paintFormulaBox;'
      });
    const board = opened();
    const pressure = new InkStroke(new StrokeAttributes());
    pressure.InkLayerIndex = 2;
    pressure.LayerOrder = 12;
    pressure.Attributes.IsHighlighter = true;
    pressure.Attributes.HighlighterAlpha = 118;
    pressure.restorePoints([new InkPoint(-24, 90, .22, 3, 40, 5, 9, true), new InkPoint(40, 96, .81, 7, 52, 0, 0, true)]);
    pressure.complete();
    board.Pages[0].Document.add(pressure);
    const invisible = { ...board.Current.Images[0], Id: 'invisible', IsPageBackground: undefined, Opacity: 0, Data: '' };
    board.Current.Images.push(invisible);
    const pages = board.Pages.map(page => ({ page, paper: '#FFF2F2F2', pattern: BoardBackground.White, spacing: 40 }));
    assert.ok(await writeBoardDocumentPdf('sandbox.pdf', pages, false, () => true));
    const bytes = Buffer.concat(state.parts);
    const pdf = bytes.toString('latin1');
    assert.deepEqual([...pdf.matchAll(/\/MediaBox \[0 0 (\S+) (\S+)\]/g)].map(match => match.slice(1).map(Number)),
      board.Pages.map(page => { const size = boardPdfPageSize(boardDocumentBounds(page)); return [size.width, size.height]; }));
    assert.match(pdf, /\/Count 3/);
    assert.ok(pdf.endsWith('%%EOF\n'));
    assert.deepEqual(state.packed, board.Pages.map(page => {
      const raster = boardPageRaster(page);
      return [raster.Width, raster.Height, 'image/jpeg'];
    }));
    const portrait = state.canvases[1];
    const first = state.canvases[0];
    assert.deepEqual(first.calls[0], ['set', 'fillStyle', '#FFFFFFFF']);
    assert.equal(first.calls.filter(([op]) => op === 'drawImage').length, 1);
    assert.equal(first.calls.some(([op]) => op === 'fill'), false);
    const field = name => {
      const ref = new RegExp(`/${name} (\\d+) 0 R`).exec(pdf)[1];
      const object = new RegExp(`(?:^|\\n)${ref} 0 obj\\n<<[^>]* /Length (\\d+) >>\\nstream\\n`).exec(pdf);
      const start = object.index + object[0].length;
      return bytes.subarray(start, start + Number(object[1]));
    };
    const editable = restorePdfInk(inflateSync(field('InkCanvasData')), field('InkCanvasLayers'), new Uint8Array());
    const highlighter = editable.find(item => item.Attributes.IsHighlighter);
    assert.equal(highlighter.InkLayerIndex, 2);
    assert.equal(highlighter.LayerOrder, 12);
    assert.equal(highlighter.Attributes.HighlighterAlpha, 118);
    const origin = boardDocumentBounds(board.Current);
    for (let i = 0; i < pressure.Count; i++) {
      const original = pressure.Points[i];
      const restored = highlighter.Points[i];
      almost(restored.X, original.X - origin[0]);
      almost(restored.Y, original.Y - origin[1]);
      almost(restored.Pressure, original.Pressure);
      assert.equal(restored.Width, original.Width);
      assert.equal(restored.TimeMs, original.TimeMs);
      assert.equal(restored.TiltX, original.TiltX);
      assert.equal(restored.TiltY, original.TiltY);
      assert.equal(restored.HasPressure, true);
    }
    assert.deepEqual(state.canvases[2].calls.filter(([op]) => op === 'drawImage' || op === 'fill'), []);
    assert.ok(state.canvases.every(canvas => canvas.width === 1 && canvas.height === 1));
    assert.equal(portrait.initialSize[2], 'px');
    assert.deepEqual(state.events.slice(-2), ['fsync', 'close']);
    await renderBoardPagePng(pages[1], false, () => true);
    assert.equal(state.packed.at(-1)[2], 'image/png');
    assert.deepEqual(state.canvases.at(-1).calls[0], ['set', 'fillStyle', '#FFFFFFFF']);
    const selectedStroke = stroke(2, -18, -12, 50, 60);
    selectedStroke.LayerOrder = 10;
    const under = { ...board.Current.Images[0], Id: 'selected-under', IsPageBackground: false, LayerOrder: 6,
      Data: fixtureJpeg, Left: -12, Top: -5, Width: 25, Height: 35, Transform: null };
    const over = { ...under, Id: 'selected-over', LayerOrder: 15, Left: 2, Top: 6, Opacity: .5 };
    const sameId = { ...over, Data: 'unselected-secret-do-not-decode', Opacity: 1 };
    const allAssets = [board.Current.Images[0], sameId, under, over];
    const allInk = [selectedStroke, pressure];
    assert.equal(planBoardSelectionPng(allInk, [selectedStroke], allAssets, [], [over], 800, false), null);
    assert.equal(planBoardSelectionPng(allInk, [selectedStroke], allAssets, [], [board.Current.Images[0]], 800, true), null);
    assert.equal(planBoardSelectionPng(allInk, [selectedStroke], allAssets, [], [{ ...over }], 800, true), null);
    const selected = planBoardSelectionPng(allInk, [selectedStroke], allAssets, [], [under, over], 800, true);
    assert.deepEqual(selected.items.map(item => item.Asset ?? item.Stroke), [under, selectedStroke, over]);
    assert.ok(selected.raster.Bounds[0] < -18);
    assert.ok(selected.raster.Bounds[1] < -12);
    assert.ok(await renderBoardSelectionPng(selected, false, () => true));
    const isolated = state.canvases.at(-1).calls;
    assert.equal(isolated[0][0], 'scale');
    assert.equal(isolated.some(([op]) => op === 'fillRect'), false);
    assert.deepEqual(isolated.filter(([op]) => op === 'drawImage' || op === 'fill').map(([op]) => op), ['drawImage', 'fill', 'drawImage']);
    assert.ok(isolated.some(([op, key, value]) => op === 'set' && key === 'globalAlpha' && value === .5));
    assert.deepEqual(state.packed.at(-1), [selected.raster.Width, selected.raster.Height, 'image/png']);
    const beforeCancelledSelection = state.packed.length;
    assert.equal(await renderBoardSelectionPng(selected, false, () => false), null);
    assert.equal(state.packed.length, beforeCancelledSelection);
    const before = state.packed.length;
    assert.equal(await writeBoardDocumentPdf('abandoned.pdf', pages, false, () => false), false);
    assert.equal(state.packed.length, before);
    assert.equal(state.events.at(-1), 'close');

    const large = pages[2];
    for (let i = 0; i < 130; i++) {
      large.page.Document.add(stroke(3, 20 + i, 20, 24 + i, 25));
    }
    state.parts.length = 0;
    assert.ok(await writeBoardDocumentPdf('large.pdf', [large], false, () => true));
    assert.equal(state.tasks, 1);
    assert.match(Buffer.concat(state.parts).toString('latin1'), /\/InkCanvasData \d+ 0 R/);
    assert.equal(state.canvases.at(-1).calls.some(([op]) => op === 'fill'), false);
    state.parts.length = 0;
    state.delay = true;
    let allowed = true;
    const packing = writeBoardDocumentPdf('cancel-large.pdf', [large], false, () => allowed);
    await new Promise(resolve => setImmediate(resolve));
    allowed = false;
    assert.equal(await packing, false);
    assert.equal(state.tasks, 2);
    assert.equal(state.cancelled, 1);
    assert.doesNotMatch(Buffer.concat(state.parts).toString('latin1'), /\/Type \/Page \/Parent/);
    assert.equal(state.events.at(-1), 'close');
  } finally {
    globalThis.OffscreenCanvas = previousCanvas;
    globalThis.HarmonyBoardRaster = previousState;
  }
});

test('Harmony export commands stage and clean PDFs and never publish a cancelled or failed file', async () => {
  const index = readFileSync(new URL('../harmony/entry/src/main/ets/pages/Index.ets', import.meta.url), 'utf8');
  const code = ['boardVisualPage', 'boardVisualPages', 'exportBoardVisual'].map(name => {
    const from = index.search(new RegExp(`^  private (async )?${name}\\(`, 'm'));
    return index.slice(from, index.indexOf('\n  }', from) + 4);
  }).join('\n');
  const cls = stripTypeScriptTypes(`class Tool {\n${code}\n}`);
  const calls = [];
  const board = opened();
  let outcome = 'write';
  const args = { util: { generateRandomUUID: () => 'temporary' }, boardPaper: () => BoardBackground.White,
    picker: { DocumentViewPicker: class { async save(opts) { calls.push(opts.newFileNames[0]); return outcome === 'cancel-picker' ? [] : ['picked']; } } },
    writeBoardDocumentPdf: async (_path, pages, _smooth, active) => {
      assert.ok(active());
      calls.push(['PDF', ...pages.map(page => page.page.SlideId)]);
      if (outcome === 'fail') throw new Error('raster failed');
      return outcome !== 'cancel-render';
    }, renderBoardPagePng: async page => { calls.push(['PNG', page.page.SlideId]); return new Uint8Array([1]); },
    copyDocumentFile: async (_path, target) => { calls.push(['copy', target]); },
    writeDocumentBytes: async (target, bytes) => { calls.push(['write', target, bytes.length]); },
    promptAction: { showToast: toast => calls.push(toast.message) }, t: key => key };
  const Tool = new Function(...Object.keys(args), cls + '\nreturn Tool;')(...Object.values(args));
  const host = Object.assign(new Tool(), { boardOpen: true, board, mainBoard: board, sideBoard: null,
    storage: { fullPathPublic: name => '/temp/' + name, delete: name => calls.push(['delete', name]) },
    writingInProgress: () => false, controller: { FlushTouchLift() {} }, boardBackgroundColor: () => '#FFFFFFFF', incomingChanged() {} });
  await host.exportBoardVisual(true);
  assert.deepEqual(calls.splice(0), [['PDF', ...slidesFixture.slides.map(page => page.id)], 'board.pdf', ['copy', 'picked'],
    'app.board.saved', ['delete', 'board-export-temporary.tmp']]);
  for (outcome of ['cancel-picker', 'cancel-render', 'fail']) {
    await host.exportBoardVisual(true);
    assert.equal(calls.some(entry => Array.isArray(entry) && entry[0] === 'copy'), false);
    assert.deepEqual(calls.pop(), ['delete', 'board-export-temporary.tmp']);
    assert.equal(host.boardFileBusy, false);
    calls.length = 0;
  }
  outcome = 'write';
  board.navigate(1);
  await host.exportBoardVisual(false);
  assert.deepEqual(calls, [['PNG', slidesFixture.slides[1].id], 'board-page-2.png', ['write', 'picked', 1], 'app.board.saved']);
});
