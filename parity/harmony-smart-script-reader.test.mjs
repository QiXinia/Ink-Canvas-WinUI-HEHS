import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { InkDocument } from '../harmony/core/src/main/ets/ink/InkDocument.ts';
import { InkPoint } from '../harmony/core/src/main/ets/ink/InkPoint.ts';
import { InkStroke } from '../harmony/core/src/main/ets/ink/InkStroke.ts';
import { StrokeAttributes } from '../harmony/core/src/main/ets/ink/StrokeAttributes.ts';
import { refineReaderPen } from '../harmony/core/src/main/ets/ink/SmartScriptReader.ts';
import { SmartScriptMode } from '../harmony/core/src/main/ets/ink/SmartScriptEngine.ts';
import { UndoStack } from '../harmony/core/src/main/ets/history/UndoStack.ts';
import { parseSettings, stringifySettings } from '../harmony/core/src/main/ets/persistence/SettingsCodec.ts';
import { createDefaultSettings } from '../harmony/core/src/main/ets/settings/AppSettings.ts';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';
import { PdfReadingLayout } from '../harmony/entry/src/main/ets/pages/PdfReadingLayout.ts';

const fixture = JSON.parse(readFileSync(new URL('../shared/mobile/ink-document.json', import.meta.url), 'utf8'));
const reader = { enabled: true, width: fixture.pages[0][0], height: fixture.pages[0][1],
  strength: 0.65, straightenStrokes: true, optimizeCjk: true };

function ink(xy, highlighter = false) {
  const attributes = new StrokeAttributes();
  attributes.BaseWidth = fixture.baseWidth;
  attributes.IsHighlighter = highlighter;
  const stroke = new InkStroke(attributes);
  stroke.InkLayerIndex = 1;
  stroke.LayerOrder = 14;
  stroke.restorePoints(Array.from({ length: xy.length / 2 }, (_, index) => new InkPoint(xy[index * 2], xy[index * 2 + 1],
    fixture.pressure[index % fixture.pressure.length], fixture.width[index % fixture.width.length], index * fixture.intervalMs,
    14, -5, true)));
  stroke.complete();
  return stroke;
}

const interior = () => ink(fixture.cases.find(testCase => testCase.id === 'interior').xy);
const metadata = stroke => stroke.Points.map(point => point.toArray().slice(2));
const movement = (a, b) => Math.max(...a.Points.map((point, index) =>
  Math.hypot(b.Points[index].X - point.X, b.Points[index].Y - point.Y)));

test('reader pen refines an interior stroke in place and protects page boundaries and existing marks', () => {
  const layout = new PdfReadingLayout(fixture.pages, 1, false, fixture.gap);
  const existing = ink(fixture.existing);
  const untouched = existing.Points.map(point => point.toArray());
  for (const candidate of fixture.cases) {
    const stroke = ink(candidate.xy);
    const parts = layout.split(stroke, fixture.activePage);
    assert.deepEqual(parts.length === 0 ? [fixture.activePage] : parts.map(part => part.index), candidate.pages);
    const adjusted = parts.length > 1 ? stroke : refineReaderPen(stroke, [existing], reader);
    if (!candidate.refine) {
      assert.equal(adjusted, stroke, candidate.id);
      continue;
    }
    assert.ok(movement(stroke, adjusted) > 0);
    assert.ok(movement(stroke, adjusted) <= 0.800001);
    assert.deepEqual(adjusted.Points[0], stroke.Points[0]);
    assert.deepEqual(adjusted.Points.at(-1), stroke.Points.at(-1));
    assert.equal(adjusted.Id, stroke.Id);
    assert.equal(adjusted.LayerOrder, stroke.LayerOrder);
    assert.equal(adjusted.InkLayerIndex, stroke.InkLayerIndex);
    assert.deepEqual(metadata(adjusted), metadata(stroke));
  }
  const off = interior();
  assert.equal(refineReaderPen(off, [], { ...reader, enabled: false }), off);
  assert.equal(refineReaderPen(off, [off.clone()], reader), off);
  const long = ink(Array.from({ length: 24 }, (_, index) => [200 + index * 12, 240 + index % 2]).flat());
  assert.equal(refineReaderPen(long, [], reader), long);
  const marker = ink(fixture.cases[0].xy, true);
  assert.equal(refineReaderPen(marker, [], reader), marker);
  assert.deepEqual(existing.Points.map(point => point.toArray()), untouched);
});

test('single-page PDF and Office use only the chosen reader policy and keep one undoable stroke', () => {
  function draw(enabled, boardMode = false) {
    const controller = new InkController();
    controller.RecognizeShapes = false;
    controller.Tool = InkTool.Pen;
    controller.SmartScriptMode = SmartScriptMode.Strong;
    controller.SmartScriptCharacterSpacing = 1.8;
    controller.SmartScriptLineSpacing = 2;
    controller.ReaderInkContext = () => boardMode ? null : { ...reader, enabled };
    const previous = ink(fixture.existing);
    controller.Document.add(previous);
    const points = interior().Points;
    const sample = (point, index) =>
      new PointerSample(1, point.X, point.Y, point.Pressure, 0, 0, PointerKind.Pen, index * 12, false, false, 14, -5, true);
    controller.onPointerDown(sample(points[0], 0));
    for (let i = 1; i < points.length - 1; i++) controller.onPointerMove(sample(points[i], i));
    controller.onPointerUp(sample(points.at(-1), points.length - 1));
    const created = controller.Document.Strokes[1];
    assert.equal(controller.Document.Strokes[0], previous);
    assert.equal(controller.History.UndoCount, 1);
    controller.Undo();
    assert.deepEqual(controller.Document.Strokes, [previous]);
    controller.Redo();
    assert.deepEqual(controller.Document.Strokes, [previous, created]);
    return created;
  }
  const raw = draw(false);
  const adjusted = draw(true);
  assert.ok(movement(raw, adjusted) > 0 && movement(raw, adjusted) <= 0.800001);
  assert.deepEqual(raw.Points[0], adjusted.Points[0]);
  assert.deepEqual(raw.Points.at(-1), adjusted.Points.at(-1));
  assert.deepEqual(metadata(raw), metadata(adjusted));
  assert.notDeepEqual(geometry(draw(true, true)), geometry(adjusted));
});

function geometry(stroke) { return stroke.Points.map(point => [point.X, point.Y]); }

test('continuously read and facing PDF pages put adjacent-page strokes and dots in the actual page and share one undo entry', () => {
  const source = readFileSync(new URL('../harmony/entry/src/main/ets/pages/Index.ets', import.meta.url), 'utf8');
  const body = source.match(/^  private commitPdfStroke\([^]*?^  }/m)?.[0];
  assert.ok(body);
  const Panel = new Function('refineReaderPen', 't', `return ${stripTypeScriptTypes(`class Pdf { ${body} }`)}`)(refineReaderPen, key => key);
  for (const mode of [1, 2]) {
    const layout = new PdfReadingLayout(fixture.pages, mode, false, fixture.gap);
    const pages = [new InkDocument(), new InkDocument()];
    const panel = Object.assign(new Panel(), { pdfReading: layout, coursewareIndex: 0,
      pdfHistory: new UndoStack(), readerInkContext: () => reader, courseware: { pageDocument: index => pages[index] } });
    const across = interior().Points.flatMap(point => [
      point.X + layout.pages[1].Left - layout.pages[0].Left, point.Y + layout.pages[1].Top - layout.pages[0].Top
    ]);
    const stroke = ink(across);
    assert.equal(panel.commitPdfStroke([stroke], true), true);
    assert.equal(pages[0].Count, 0);
    const onPage = pages[1].Strokes[0];
    assert.equal(onPage.Id, stroke.Id);
    assert.ok(movement(interior(), onPage) <= 0.800001);
    assert.deepEqual(onPage.Points[0], interior().Points[0]);
    assert.deepEqual(metadata(onPage), metadata(stroke));
    assert.equal(panel.pdfHistory.UndoCount, 1);
    assert.equal(panel.pdfHistory.undo(), true);
    assert.equal(pages[1].Count, 0);
    assert.equal(panel.pdfHistory.redo(), true);
    assert.equal(pages[1].Strokes[0], onPage);

    const dot = ink(across.slice(0, 2));
    assert.equal(panel.commitPdfStroke([dot], true), true);
    assert.equal(pages[0].Count, 0);
    assert.equal(pages[1].Count, 2);
    assert.equal(pages[1].Strokes[1].Count, 1);
    assert.deepEqual(pages[1].Strokes[1].Points[0], interior().Points[0]);
  }
});

test('the reader defaults off and migrates the previous global choice once without linking subsequent settings', () => {
  assert.equal(createDefaultSettings().canvas.readerSmartScript, false);
  assert.equal(parseSettings('{"canvas":{"smartScript":0}}').canvas.readerSmartScript, false);
  assert.equal(parseSettings('{"canvas":{"smartScript":9}}').canvas.readerSmartScript, false);
  const migrated = parseSettings('{"Canvas":{"smartScript":2}}');
  assert.equal(migrated.canvas.readerSmartScript, true);
  migrated.canvas.smartScript = 0;
  assert.equal(parseSettings(stringifySettings(migrated)).canvas.readerSmartScript, true);
  const explicit = parseSettings('{"canvas":{"smartScript":3,"readerSmartScript":false}}');
  assert.equal(explicit.canvas.readerSmartScript, false);
  explicit.canvas.smartScript = 1;
  assert.equal(parseSettings(stringifySettings(explicit)).canvas.readerSmartScript, false);
});
