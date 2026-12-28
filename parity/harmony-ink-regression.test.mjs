import assert from 'node:assert/strict';
import test from 'node:test';
import { InkDocument, InkPoint, InkStroke, PenNib, StrokeAttributes, TaperKind, UndoStack, matrixFromArray } from '@inkcanvas/core';
import { normalizePenOffset } from '../harmony/core/src/main/ets/input/TouchCalibration.ts';
import { predictInkTail } from '../harmony/core/src/main/ets/ink/InkPrediction.ts';
import { parseIcink, stringifyIcink } from '../harmony/core/src/main/ets/persistence/IcinkCodec.ts';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PalmTouchMode, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';
import { penPressure } from '../harmony/platform/src/main/ets/input/InputAdapter.ts';
import { FOLLOW_WIDTH, FOLLOW_HEIGHT, matchWindowAnchor, matchWindowFrame } from '../harmony/entry/src/main/ets/entryability/WindowFrameMatch.ts';
import { matchPresentation } from '../harmony/entry/src/main/ets/entryability/PresentationFrameMatch.ts';
import { PdfReadingLayout } from '../harmony/entry/src/main/ets/pages/PdfReadingLayout.ts';
import { CommittedStrokeCommands, LiveStrokeCommands, sceneCommandForStroke } from '../harmony/ink/src/main/ets/SceneBuilder.ts';

test('explicit contact pressure zero stays hardware pressure while missing axes and lift defaults remain distinct', () => {
  assert.deepEqual(penPressure(true, true, 0, 0), { Pressure: 0, HasPressure: true });
  assert.deepEqual(penPressure(true, true, undefined, 0), { Pressure: 0.5, HasPressure: false });
  assert.deepEqual(penPressure(true, true, undefined, 0.5), { Pressure: 0.5, HasPressure: true });
  assert.deepEqual(penPressure(true, true, 65535, 0), { Pressure: 1, HasPressure: true });
  assert.deepEqual(penPressure(true, false, 0, 0), { Pressure: 0.5, HasPressure: false });
  assert.deepEqual(penPressure(false, true, 32768, 0.5), { Pressure: 0.5, HasPressure: false });
  const legacy = InkPoint.fromArray([10, 10, 0, 1.25, 0]);
  const hardware = InkPoint.fromArray([30, 25, 0, 0.31, 16, 0, 0, 1]);
  const stroke = new InkStroke(new StrokeAttributes());
  stroke.restorePoints([legacy, hardware]);
  stroke.complete();
  assert.deepEqual(parseIcink(stringifyIcink([stroke]))[0].Points.map(point => point.toArray()),
    [[10, 10, 0, 1.25, 0], [30, 25, 0, 0.31, 16, 0, 0, 1]]);
  const controller = new InkController();
  controller.RecognizeShapes = false;
  const sample = (x, time, pressure) => new PointerSample(1, x, 22, pressure.Pressure, 0, 0, PointerKind.Pen,
    time, false, false, 0, 0, pressure.HasPressure);
  controller.onPointerDown(sample(9, 0, penPressure(true, true, 0, 0)));
  controller.onPointerMove(sample(25, 22, penPressure(true, true, 32767.5, 0)));
  controller.onPointerMove(sample(45, 44, penPressure(true, true, 65535, 0)));
  controller.onPointerUp(sample(50, 50, penPressure(true, false, 0, 0)));
  const saved = controller.Document.Strokes[0].Points;
  assert.equal(saved[0].HasPressure, true);
  assert.equal(saved[0].Pressure, 0);
  assert.equal(saved.at(-1).HasPressure, true);
  assert.equal(saved.at(-1).Pressure, 1);
});

test('editing selection width preserves pressure, tilt and undo state and updates the rendered and saved line', () => {
  const controller = new InkController();
  const stroke = new InkStroke(new StrokeAttributes());
  stroke.Attributes.BaseWidth = 4;
  stroke.restorePoints([new InkPoint(12, 45, 0.16, 0.73, 0, 5, -7, true),
    new InkPoint(60, 45, 0.87, 6.2, 22, 12, -14, true)]);
  stroke.complete();
  const before = stroke.clone();
  const width = stroke.bounds().height();
  controller.Document.add(stroke);
  controller.Tool = InkTool.Select;
  controller.SelectAll();
  const oldScene = sceneCommandForStroke(stroke, false);
  controller.ScaleSelectionWidth(1.25);
  assert.deepEqual(stroke.Points.map(p => p.Width), [0.73 * 1.25, 6.2 * 1.25]);
  assert.ok(stroke.bounds().height() > width);
  assert.notDeepEqual(sceneCommandForStroke(stroke, false), oldScene);
  const adjusted = stroke.clone();
  assert.deepEqual(parseIcink(stringifyIcink([stroke]))[0].Points, stroke.Points);
  controller.CurrentAttributes.BaseWidth = 2;
  controller.RestoreSelectionWidth();
  assert.deepEqual(stroke.Points.map(p => p.Width), [0.365, 3.1]);
  controller.Undo();
  assert.deepEqual(stroke.Points, adjusted.Points);
  controller.Undo();
  assert.deepEqual(stroke.Points, before.Points);
  controller.Redo();
  assert.deepEqual(stroke.Points, adjusted.Points);
});

test('mixed ink wash and fill selection scales only the painted outline and restores brush width', () => {
  const controller = new InkController();
  controller.InkWashWidth = 32;
  const brush = new InkStroke(new StrokeAttributes());
  brush.Attributes.BaseWidth = 100;
  brush.Attributes.TaperKind = TaperKind.InkWash;
  brush.restorePoints([new InkPoint(5, 10, 0.5, 50), new InkPoint(30, 10, 0.5, 70)]);
  brush.complete();
  const fill = new InkStroke(new StrokeAttributes());
  fill.Attributes.BaseWidth = 4;
  fill.ShapeSource = { GroupId: 'fill', Provider: 'drawing', Definition: '', FilledContourLengths: [3] };
  fill.restorePoints([new InkPoint(2, 5, 0.5, 4), new InkPoint(6, 5, 0.5, 4), new InkPoint(5, 9, 0.5, 4)]);
  fill.complete();
  controller.Document.add(brush);
  controller.Document.add(fill);
  controller.Tool = InkTool.Select;
  controller.SelectAll();
  controller.ScaleSelectionWidth(2);
  assert.equal(brush.Attributes.BaseWidth, 120);
  assert.equal(brush.Points[0].Width, 60);
  assert.equal(fill.Attributes.BaseWidth, 4);
  controller.RestoreSelectionWidth();
  assert.equal(brush.Attributes.BaseWidth, 32);
  assert.equal(brush.Points[0].Width, 16);
  assert.equal(fill.Points[0].Width, 4);
});

test('display smoothing preserves pointer samples, undo and exported ink', () => {
  function write(smooth) {
    const controller = new InkController();
    const sample = (x, y, time) => new PointerSample(1, x, y, 0.5, 0, 0, PointerKind.Pen, time);
    controller.Invalidated = () => {
      const live = controller.ActiveStroke;
      if (live !== null) sceneCommandForStroke(live, smooth);
    };
    controller.onPointerDown(sample(10, 10, 0));
    controller.onPointerMove(sample(30, 10, 20));
    controller.onPointerMove(sample(34, 50, 40));
    controller.onPointerUp(sample(55, 60, 60));
    assert.equal(controller.Document.Count, 1);
    const stroke = controller.Document.Strokes[0];
    const command = sceneCommandForStroke(stroke, smooth);
    const saved = stringifyIcink(controller.Document.Strokes);
    controller.Undo();
    assert.equal(controller.Document.Count, 0);
    controller.Redo();
    assert.equal(stringifyIcink(controller.Document.Strokes), saved);
    return { command, saved };
  }
  const original = write(false);
  const smooth = write(true);
  assert.equal(smooth.saved, original.saved);
  assert.ok(smooth.command.Contours.length > original.command.Contours.length);
});

test('a long board keeps existing commands through unchanged frames and a new stroke', () => {
  const cache = new CommittedStrokeCommands();
  const document = new InkDocument();
  const makeStroke = (x) => {
    const stroke = new InkStroke(new StrokeAttributes());
    stroke.restorePoints([
      new InkPoint(x, 0, 0.5, 2), new InkPoint(x + 5, 0, 0.5, 2), new InkPoint(x + 10, 0, 0.5, 2)
    ]);
    return stroke;
  };
  document.addRange(Array.from({ length: 2050 }, (_, i) => makeStroke(i * 12)));
  cache.updateDocument(document);
  const first = document.Strokes.map(stroke => cache.get(stroke, false));
  document.add(makeStroke(30000));
  cache.updateDocument(document);
  first.forEach((command, i) => assert.strictEqual(cache.get(document.Strokes[i], false), command));

  const edited = document.Strokes[0];
  edited.restorePoints([new InkPoint(0, 0, 0.5, 2), new InkPoint(5, 4, 0.5, 2), new InkPoint(10, 0, 0.5, 2)]);
  const next = cache.get(edited, false);
  assert.notDeepEqual(next.Contours, first[0].Contours);
  assert.notStrictEqual(cache.get(edited, false, matrixFromArray([1, 0, 0, 1, 3, 4])), next);
  assert.strictEqual(cache.get(document.Strokes[1], false), first[1]);

  const nextDocument = new InkDocument();
  nextDocument.add(edited);
  cache.updateDocument(nextDocument);
  assert.notStrictEqual(cache.get(edited, false), next);
});

test('only a changed document or layer order rebuilds the committed command list', () => {
  const document = new InkDocument();
  const lower = new InkStroke(new StrokeAttributes());
  const upper = new InkStroke(new StrokeAttributes());
  lower.addPoint(20, 20);
  upper.addPoint(40, 40);
  upper.InkLayerIndex = 1;
  document.addRange([upper, lower]);
  const cache = new CommittedStrokeCommands();
  const first = cache.forDocument(document, false, 0);
  assert.strictEqual(cache.forDocument(document, false, 0), first);
  assert.strictEqual(first[0], cache.get(lower, false));
  lower.InkLayerIndex = 2;
  document.restoreInkLayers(3);
  const reordered = cache.forDocument(document, false, 1);
  assert.deepEqual(reordered, [first[1], first[0]]);
  document.remove(lower);
  assert.deepEqual(cache.forDocument(document, false, 1), [first[1]]);
});

test('live chunks preserve the full stroke geometry and reuse stable contours', () => {
  for (const kind of [TaperKind.Tail, TaperKind.Calligraphy]) {
    const attributes = new StrokeAttributes();
    attributes.TaperKind = kind;
    attributes.Nib = PenNib.Ellipse45;
    const stroke = new InkStroke(attributes);
    const cache = new LiveStrokeCommands();
    let stable;
    for (let index = 0; index < 180; index++) {
      stroke.addPoint(10 + index * 3, 100 + Math.sin(index / 5) * 8, 0.6, index * 8);
      const frame = cache.get(stroke, true);
      assert.strictEqual(cache.get(stroke, true), frame);
      if ([0, 1, 2, 41, 80, 100, 179].includes(index)) {
        assert.deepEqual(frame.Chunks.flatMap(chunk => chunk.Contours), sceneCommandForStroke(stroke, true).Contours);
      }
      if (index === 100) stable = frame.Chunks[0];
      if (index > 100) assert.strictEqual(frame.Chunks[0], stable);
    }
    stroke.restorePoints([...stroke.Points.map(p => new InkPoint(p.X + 10, p.Y, p.Pressure, p.Width)),
      new InkPoint(600, 100, 0.5, 2)]);
    const rebuilt = cache.get(stroke, true);
    assert.notStrictEqual(rebuilt.Chunks[0], stable);
    assert.deepEqual(rebuilt.Chunks.flatMap(chunk => chunk.Contours), sceneCommandForStroke(stroke, true).Contours);
    assert.equal(cache.get(null, true), null);
  }
});

test('prediction stays bounded and does not change saved ink', () => {
  const stroke = new InkStroke(new StrokeAttributes());
  for (let i = 0; i < 4; i++) stroke.addPoint(i * 10, 0, 0.5, i * 8);
  const before = stringifyIcink([stroke]);
  const predicted = predictInkTail(stroke, 2);
  assert.equal(predicted.X, 34);
  assert.equal(predicted.Y, 0);
  assert.equal(stringifyIcink([stroke]), before);
  stroke.addPoint(30, 10, 0.5, 32);
  assert.equal(predictInkTail(stroke, 2), null);
  stroke.complete();
  assert.equal(predictInkTail(stroke, 2), null);
});

test('stored pen offsets preserve half-unit calibration and handle old preferences', () => {
  assert.equal(normalizePenOffset(undefined), 0);
  assert.equal(normalizePenOffset('5'), 0);
  assert.equal(normalizePenOffset(Infinity), 0);
  assert.equal(normalizePenOffset(-1.5), -1.5);
  assert.equal(normalizePenOffset(60), 50);
  assert.equal(normalizePenOffset(-60), -50);
});

test('straight-line recognition respects the configured hold and angle tolerance', () => {
  function writeLine(hold, alignmentAngle) {
    const controller = new InkController();
    controller.RecognitionHoldMs = hold;
    controller.AlignRecognizedLines = true;
    controller.LineAlignmentAngle = alignmentAngle;
    const point = (x, y, time) => new PointerSample(1, x, y, 0.5, 0, 0, PointerKind.Pen, time);
    controller.onPointerDown(point(0, 0, 0));
    for (let index = 1; index <= 10; index++) {
      controller.onPointerMove(point(index * 10, index * 0.8, index * 12));
    }
    controller.onPointerUp(point(100, 8, 620));
    assert.equal(controller.Document.Count, 1);
    return controller.Document.Strokes[0].Points.at(-1).Y;
  }
  assert.equal(writeLine(600, 5), 8);
  assert.ok(Math.abs(writeLine(450, 5)) < 0.001);
  assert.ok(Math.abs(writeLine(450, 2) - 8) < 0.001);
});

test('pen priority prevents a palm from erasing while the pen is down', () => {
  function drawWithPalm(priority) {
    const controller = new InkController();
    controller.Palm.PenHasPriority = priority;
    controller.RecognizeShapes = false;
    controller.onPointerDown(new PointerSample(1, 20, 20, 0.5, 0, 0, PointerKind.Pen, 0));
    controller.onPointerMove(new PointerSample(1, 40, 20, 0.5, 0, 0, PointerKind.Pen, 30));
    controller.onPointerUp(new PointerSample(1, 60, 20, 0.5, 0, 0, PointerKind.Pen, 60));
    controller.onPointerDown(new PointerSample(2, 400, 400, 0.5, 0, 0, PointerKind.Pen, 90));
    const palm = new PointerSample(3, 40, 20, 0.5, 40, 40, PointerKind.Touch, 110);
    controller.onPointerDown(palm);
    controller.onPointerUp(palm);
    return controller.Document.Strokes.length === 1 && controller.Document.Strokes[0].bounds().contains(40, 20);
  }
  assert.equal(drawWithPalm(true), true);
  assert.equal(drawWithPalm(false), false);
});

test('parallel palm erasing keeps pen input and undo order', () => {
  const ink = new InkController();
  ink.RecognizeShapes = false;
  ink.PalmMode = PalmTouchMode.ParallelErase;
  const original = new InkStroke(new StrokeAttributes());
  [10, 20, 30].forEach(x => original.addPoint(x, 20));
  ink.Document.add(original);
  const pen = (x, time) => new PointerSample(1, x, 100, 0.5, 0, 0, PointerKind.Pen, time);
  const palm = (x, time) => new PointerSample(2, x, 20, 0.5, 60, 50, PointerKind.Touch, time);
  ink.onPointerDown(pen(20, 1));
  ink.onPointerDown(palm(20, 10));
  assert.equal(ink.Document.Count, 0);
  ink.onPointerMove(pen(40, 20));
  ink.onPointerUp(pen(40, 30));
  ink.onPointerUp(palm(25, 40));
  assert.equal(ink.Document.Count, 1);
  ink.Undo();
  assert.equal(ink.Document.Count, 0);
  ink.Undo();
  assert.strictEqual(ink.Document.Strokes[0], original);
  ink.Redo();
  ink.Redo();
  assert.equal(ink.Document.Count, 1);
  assert.notStrictEqual(ink.Document.Strokes[0], original);
});

test('finger reconnection joins a matching lift and leaves a separate stroke after a jump', () => {
  const ink = new InkController();
  ink.ReconnectTouchEnabled = true;
  ink.RecognizeShapes = false;
  const touch = (id, x, time) => new PointerSample(id, x, 10, 0.5, 3, 3, PointerKind.Touch, time);
  ink.onPointerDown(touch(1, 10, 10));
  ink.onPointerMove(touch(1, 20, 20));
  ink.onPointerMove(touch(1, 30, 30));
  ink.onPointerUp(touch(1, 30, 31));
  assert.equal(ink.Document.Count, 0);
  ink.onPointerDown(touch(2, 42, 44));
  ink.onPointerMove(touch(2, 52, 54));
  ink.onPointerUp(touch(2, 52, 55));
  ink.onPointerDown(touch(3, 200, 70));
  assert.equal(ink.Document.Count, 1);
  assert.equal(ink.Document.Strokes[0].Count, 5);
  ink.onPointerUp(touch(3, 200, 80));
  assert.equal(ink.Document.Count, 2);
  ink.Dispose();
});

test('pen lift correction discards only a short sideways hook', () => {
  const write = repair => {
    const ink = new InkController();
    ink.RecognizeShapes = false;
    ink.RepairLiftHook = repair;
    const pen = (x, y, t) => new PointerSample(1, x, y, 0.5, 0, 0, PointerKind.Pen, t, false, false, 0, 0, true);
    ink.onPointerDown(pen(10, 10, 10));
    for (let i = 1; i <= 3; i++) ink.onPointerMove(pen(10 + i * 8, 10, 10 + i * 8));
    ink.onPointerUp(pen(34, 16, 41));
    return ink.Document.Strokes[0].Count;
  };
  assert.equal(write(false), 5);
  assert.equal(write(true), 4);
});

test('laser is temporary and axis zoom preserves the cursor anchor', () => {
  const ink = new InkController();
  ink.Tool = InkTool.Laser;
  const pen = (x, t) => new PointerSample(1, x, 20, 0.5, 0, 0, PointerKind.Pen, t);
  ink.onPointerDown(pen(10, 10));
  ink.onPointerMove(pen(30, 20));
  ink.onPointerUp(pen(40, 25));
  assert.equal(ink.Document.Count, 0);
  assert.equal(ink.LaserTrail.length, 3);
  ink.Tool = InkTool.Pen;
  assert.equal(ink.LaserTrail.length, 0);
  ink.adjustViewport(80, 40, 0, 0, 2);
  assert.deepEqual([ink.toWorld(80, 40).X, ink.toWorld(80, 40).Y], [80, 40]);
});

test('window registration reports translation and rejects unrelated patterns', () => {
  let seed = 7;
  const noise = () => { seed = (1664525 * seed + 1013904223) >>> 0; return seed >>> 24; };
  const frame = Uint8Array.from({ length: FOLLOW_WIDTH * FOLLOW_HEIGHT }, noise);
  const shifted = Uint8Array.from({ length: frame.length }, (_, i) => {
    const x = i % FOLLOW_WIDTH - 5;
    const y = Math.floor(i / FOLLOW_WIDTH) + 8;
    return x < 0 || y >= FOLLOW_HEIGHT ? 0 : frame[y * FOLLOW_WIDTH + x];
  });
  assert.deepEqual(matchWindowFrame(frame, shifted), { scale: 1, x: 5, y: -8 });
  assert.equal(matchWindowFrame(frame, Uint8Array.from({ length: frame.length }, noise)), null);
});

test('window registration estimates combined scrolling and zoom', () => {
  const pattern = (x, y) => Math.max(0, Math.min(255,
    127 + 55 * Math.sin(x * 0.43 + y * 0.31) + 46 * Math.cos(x * 0.41 - y * 0.67) + 16 * Math.sin(y * 0.2)));
  const original = Uint8Array.from({ length: FOLLOW_WIDTH * FOLLOW_HEIGHT },
    (_, i) => pattern(i % FOLLOW_WIDTH, Math.floor(i / FOLLOW_WIDTH)));
  const scale = 1.22;
  const x = -6.56;
  const y = -12.04;
  const zoomed = Uint8Array.from(original,
    (_, i) => pattern((i % FOLLOW_WIDTH - x) / scale, (Math.floor(i / FOLLOW_WIDTH) - y) / scale));
  const match = matchWindowFrame(original, zoomed);
  assert.ok(match && Math.abs(match.scale - scale) < 0.02);
  assert.ok(Math.abs(match.x - x) < 1 && Math.abs(match.y - y) < 1);
});

test('external window scroll follows thin text below a fixed toolbar', () => {
  const textLines = [10, 13, 17, 24, 27, 33, 39, 41, 49, 54, 61, 67, 70];
  function page(offset) {
    return Uint8Array.from({ length: FOLLOW_WIDTH * FOLLOW_HEIGHT }, (_, index) => {
      const x = index % FOLLOW_WIDTH;
      const y = Math.floor(index / FOLLOW_WIDTH);
      if (y < 6) return y % 2 === 0 ? 230 : 247;
      if (x < 23) return 244;
      const darkness = textLines.reduce((value, line, lineIndex) => {
        const width = 24 + (lineIndex * 23) % 44;
        return x - 23 < width ? value + 28 * Math.exp(-Math.pow(y + offset - line, 2) / 0.7) : value;
      }, 0);
      return 255 - darkness;
    });
  }
  const before = page(0);
  const after = page(5.5);
  assert.deepEqual(matchWindowFrame(before, after), { scale: 1, x: 0, y: -5.5 });
  assert.deepEqual(matchWindowFrame(after, before), { scale: 1, x: 0, y: 5.5 });
});

test('zoom can follow the local annotation when fixed chrome has a different transform', () => {
  const spots = [[31, 12, 75], [34, 15, 120], [40, 16, 91], [44, 10, 130], [48, 14, 60]];
  const texture = (x, y) => 228 - spots.reduce((darkness, [cx, cy, amount]) =>
    darkness + amount * Math.exp(-((x - cx) ** 2 / 6 + (y - cy) ** 2 / 1.6)), 0);
  const render = (scale, dx, dy, variant) => Uint8Array.from({ length: FOLLOW_WIDTH * FOLLOW_HEIGHT }, (_, i) => {
    const x = i % FOLLOW_WIDTH;
    const y = Math.floor(i / FOLLOW_WIDTH);
    if (x < 12 || y < 5) return i % 5 === 1 ? 217 : 246;
    if (y >= 28 || x >= 69) return variant ? 218 - (i % 31) : 145 + (i % 49);
    return texture((x - dx) / scale, (y - dy) / scale);
  });
  const match = matchWindowAnchor(render(1, 0, 0, false), render(1.12, 1.6, -0.4, true),
    { x: 37, y: 15, width: 17 });
  assert.ok(match && Math.abs(match.scale - 1.12) < 0.06);
  assert.ok(Math.abs(37 * match.scale + match.x - (37 * 1.12 + 1.6)) < 1.2);
});

test('PDF gutter ink splits at a shared boundary and undo follows the edited page', () => {
  const layout = new PdfReadingLayout([[1000, 700], [1000, 750], [1000, 930]], 2, true, 150);
  assert.equal(layout.nearest(layout.pages[2].Left - 32, layout.pages[2].Top + 25), 2);
  const stroke = new InkStroke(new StrokeAttributes());
  stroke.restorePoints([new InkPoint(970, 42, 0.2, 3), new InkPoint(1300, 42, 0.8, 5, 100)]);
  const parts = layout.split(stroke, 1);
  assert.deepEqual(parts.map(part => part.index), [1, 2]);
  const end = parts[0].stroke.Points.at(-1);
  const start = parts[1].stroke.Points[0];
  assert.ok(Math.abs(end.X + layout.pages[1].Left - start.X - layout.pages[2].Left) < 0.001);
  assert.equal(end.Pressure, start.Pressure);
  assert.notEqual(parts[0].stroke.Id, parts[1].stroke.Id);
  const ink = new InkController();
  const history = new UndoStack();
  const other = new InkDocument();
  const edited = new InkDocument();
  ink.BindDocument(edited, history);
  ink.onPointerDown(new PointerSample(1, 5, 5, 0.5, 0, 0, PointerKind.Mouse, 10));
  ink.onPointerUp(new PointerSample(1, 45, 15, 0.5, 0, 0, PointerKind.Mouse, 25));
  assert.equal(edited.Count, 1);
  ink.BindDocument(other, history);
  ink.Undo();
  assert.equal(edited.Count, 0);
  ink.Redo();
  assert.equal(edited.Count, 1);
  assert.equal(other.Count, 0);
});

test('presentation synchronization refuses visually indistinguishable slides', () => {
  const signature = Uint8Array.from({ length: 32 * 24 }, (_, i) => 136 + 102 * Math.sin(i * 0.625));
  const different = Uint8Array.from(signature, (_, i) => 136 + 104 * Math.cos(i * 0.431));
  const frame = Uint8Array.from({ length: FOLLOW_WIDTH * FOLLOW_HEIGHT }, (_, i) => {
    const x = Math.floor((i % FOLLOW_WIDTH) / 3);
    const y = Math.min(23, Math.floor(Math.floor(i / FOLLOW_WIDTH) * 24 / FOLLOW_HEIGHT));
    return signature[y * 32 + x];
  });
  const match = matchPresentation(frame, [different, signature], FOLLOW_WIDTH / FOLLOW_HEIGHT);
  assert.equal(match?.index, 1);
  assert.equal(matchPresentation(frame, [signature, signature], FOLLOW_WIDTH / FOLLOW_HEIGHT), null);
});

test('speed eraser grows during rapid motion and resets on lift', () => {
  const ink = new InkController();
  ink.Tool = InkTool.Eraser;
  ink.SpeedEraserEnabled = true;
  const event = (x, time) => new PointerSample(1, x, 100, 0.5, 0, 0, PointerKind.Mouse, time);
  ink.onPointerDown(event(0, 10));
  for (let i = 1; i <= 6; i++) ink.onPointerMove(event(i * 42, 10 + i * 16));
  assert.ok(ink.effectiveEraserRadius > ink.EraserRadius);
  ink.onPointerUp(event(252, 120));
  assert.equal(ink.effectiveEraserRadius, ink.EraserRadius);
});
