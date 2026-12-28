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
import { CommittedStrokeCommands, sceneCommandForStroke } from '../harmony/ink/src/main/ets/SceneBuilder.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';
import { PdfReadingLayout } from '../harmony/entry/src/main/ets/pages/PdfReadingLayout.ts';
import { CoursewareSession } from '../harmony/features/src/main/ets/courseware/CoursewareSession.ts';
import { Matrix3x2 } from '../harmony/core/src/main/ets/math/Matrix3x2.ts';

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

function shift(stroke, dx, dy) {
  const copy = stroke.clone();
  const points = stroke.Points.map(point => {
    const next = point.clone();
    next.X += dx;
    next.Y += dy;
    return next;
  });
  copy.restorePoints(points);
  return copy;
}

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

test('all four paper edges allow the complete stroke footprint plus the maximum refinement displacement', () => {
  const stroke = interior();
  const bounds = stroke.bounds();
  for (const [dx, dy] of [[4.5 - bounds.Left, 0], [reader.width - 4.5 - bounds.Right, 0],
    [0, 4.5 - bounds.Top], [0, reader.height - 4.5 - bounds.Bottom]]) {
    const edge = shift(stroke, dx, dy);
    assert.equal(refineReaderPen(edge, [], reader), edge);
  }
  const closeButSafe = shift(stroke, 5.1 - bounds.Left, 0);
  assert.notEqual(refineReaderPen(closeButSafe, [], reader), closeButSafe);
});

test('collision protection includes a wide pressure dot and the width of a nearly touching stroke', () => {
  const stroke = interior();
  const dot = ink([340, 623]);
  dot.setBaseWidth(70);
  assert.equal(dot.Count, 1);
  assert.ok(dot.bounds().Top < 606);
  assert.equal(refineReaderPen(stroke, [dot], reader), stroke);
  const thinDot = ink([340, 623]);
  assert.notEqual(refineReaderPen(stroke, [thinDot], reader), stroke);
  const old = ink([310, 608, 368, 608]);
  old.Attributes.BaseWidth = 10;
  old.restorePoints(old.Points.map(point => new InkPoint(point.X, point.Y, 0.01, 0.5)));
  assert.equal(refineReaderPen(stroke, [old], reader), stroke);
});

test('the reader stops before scanning oversized old geometry and leaves valid smaller pages editable', () => {
  const stroke = interior();
  const far = ink([1, 1]);
  const oversized = ink([900, 1300]);
  Object.defineProperty(oversized, 'Count', { value: 250001 });
  oversized.bounds = () => assert.fail('scanned an oversized old stroke');
  assert.equal(refineReaderPen(stroke, [oversized], reader), stroke);
  assert.equal(refineReaderPen(stroke, Array(4097).fill(oversized), reader), stroke);
  assert.notEqual(refineReaderPen(stroke, Array(3000).fill(far), reader), stroke);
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

test('a stroke that crosses the gutter in an active gesture commits unchanged fragments that survive reflow and reopening', () => {
  const source = readFileSync(new URL('../harmony/entry/src/main/ets/pages/Index.ets', import.meta.url), 'utf8');
  const body = source.match(/^  private commitPdfStroke\([^]*?^  }/m)?.[0];
  const Panel = new Function('refineReaderPen', 't', `return ${stripTypeScriptTypes(`class Pdf { ${body} }`)}`)(refineReaderPen, key => key);
  const session = new CoursewareSession();
  session.open(2);
  const layout = new PdfReadingLayout(fixture.pages, 1, false, fixture.gap);
  const original = ink(fixture.cases.find(candidate => candidate.id === 'cross-page').xy);
  const expected = layout.split(original, 0);
  assert.deepEqual(expected.map(part => part.index), [0, 1]);
  const panel = Object.assign(new Panel(), { pdfReading: layout, coursewareIndex: 0,
    pdfHistory: new UndoStack(), readerInkContext: () => assert.fail('ran Smart Script on a cross-page stroke'), courseware: session });
  assert.equal(panel.commitPdfStroke([original], true), true);
  const saved = session.saveBundle();
  const restored = new CoursewareSession();
  restored.loadBundle(saved, 2);
  panel.pdfReading = new PdfReadingLayout(fixture.pages, 2, false, 160);
  assert.equal(panel.pdfHistory.undo(), true);
  assert.deepEqual([session.pageDocument(0).Count, session.pageDocument(1).Count], [0, 0]);
  assert.equal(panel.pdfHistory.redo(), true);
  for (const part of expected) {
    const current = session.pageDocument(part.index).Strokes[0];
    const reopened = restored.pageDocument(part.index).Strokes[0];
    assert.deepEqual(current.Points.map(point => point.toArray()), part.stroke.Points.map(point => point.toArray()));
    assert.ok(movement(current, reopened) < 1e-5);
    assert.deepEqual(metadata(reopened), metadata(current));
  }
});

test('a display resize settles an ongoing document stroke before applying the new view transform', () => {
  const ctrl = new InkController();
  ctrl.Tool = InkTool.Pen;
  ctrl.RecognizeShapes = false;
  ctrl.ReaderInkContext = () => reader;
  const path = interior().Points;
  const at = (x, y, t) => new PointerSample(1, x, y, 0.5, 0, 0, PointerKind.Pen, t, false, false, 0, 0, true);
  ctrl.onPointerDown(at(path[0].X, path[0].Y, 0));
  for (let i = 1; i < 8; i++) ctrl.onPointerMove(at(path[i].X, path[i].Y, i * 12));
  const before = geometry(ctrl.ActiveStroke);
  ctrl.FinishStrokesBeforeViewportChange();
  ctrl.ViewTransform = new Matrix3x2(0.3, 0, 0, 0.3, 400, 320);
  ctrl.onPointerMove(at(300, 200, 108));
  ctrl.onPointerUp(at(302, 202, 120));
  assert.deepEqual(geometry(ctrl.Document.Strokes[0]), before);
  assert.equal(ctrl.Document.Count, 1);
  assert.equal(ctrl.History.UndoCount, 1);
});

test('a visible adjacent PDF page reuses translated contours and invalidates them on edits or layout changes', () => {
  const doc = new InkDocument();
  const original = interior();
  doc.add(original);
  const nearby = new CommittedStrokeCommands();
  const continuous = new Matrix3x2(1, 0, 0, 1, 0, 1428);
  const facing = new Matrix3x2(1, 0, 0, 1, 1160, 0);
  const first = nearby.forDocument(doc, false, 0, continuous);
  assert.deepEqual(first[0], sceneCommandForStroke(original, false, continuous));
  assert.equal(nearby.forDocument(doc, false, 0, new Matrix3x2(1, 0, 0, 1, 0, 1428)), first);
  const secondStroke = shift(original, 100, 0);
  doc.add(secondStroke);
  const second = nearby.forDocument(doc, false, 0, continuous);
  assert.equal(second[0], first[0]);
  assert.equal(second.length, 2);
  doc.remove(secondStroke);
  assert.equal(nearby.forDocument(doc, false, 0, continuous)[0], first[0]);
  const moved = nearby.forDocument(doc, false, 0, facing);
  assert.deepEqual(moved[0], sceneCommandForStroke(original, false, facing));
  assert.notDeepEqual(moved[0].Contours, first[0].Contours);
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
