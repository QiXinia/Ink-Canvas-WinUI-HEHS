import assert from 'node:assert/strict';
import test from 'node:test';
import { InkDocument } from '../harmony/core/src/main/ets/ink/InkDocument.ts';
import { InkPoint } from '../harmony/core/src/main/ets/ink/InkPoint.ts';
import { InkStroke } from '../harmony/core/src/main/ets/ink/InkStroke.ts';
import { StrokeAttributes } from '../harmony/core/src/main/ets/ink/StrokeAttributes.ts';
import { PressureCurve } from '../harmony/core/src/main/ets/ink/PressureCurve.ts';
import { SmartScriptMode, smartScriptOptions } from '../harmony/core/src/main/ets/ink/SmartScriptEngine.ts';
import { computeSmartScriptRequest, makeSmartScriptRequest, readSmartScriptResult } from
  '../harmony/core/src/main/ets/ink/SmartScriptBatchTransfer.ts';
import { refineStableSmartScriptBatch } from '../harmony/core/src/main/ets/ink/SmartScriptOnline.ts';
import { InkController, SmartScriptApplyResult } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';

function page(count, dense = false) {
  const controller = new InkController();
  controller.RecognizeShapes = false;
  const original = Array.from({ length: count }, (_, i) => {
    const rowX = dense ? 64 : 20 + Math.floor(i / 2) % 30 * 30;
    const rowY = dense ? 64 : 45 + Math.floor(i / 60) * 42;
    const attrs = new StrokeAttributes();
    if (i % 7 === 0) attrs.PressureCurve = PressureCurve.Const;
    const stroke = new InkStroke(attrs);
    stroke.LayerOrder = i + 10;
    stroke.restorePoints(Array.from({ length: 17 }, (_, index) => {
      const t = index / 16;
      const wobble = index % 2 ? 0.9 : -0.9;
      const x = i % 2 === 0 ? rowX + t * 16 : rowX + 8 + wobble;
      const y = i % 2 === 0 ? rowY + wobble : rowY - 10 + t * 20;
      return new InkPoint(x, y, t, 2 + wobble + t, index * 8, 11, -4, i % 3 !== 0);
    }));
    stroke.complete();
    return stroke;
  });
  controller.Document.addRange(original);
  return { controller, original };
}

function geometry(strokes) { return strokes.map(stroke => stroke.Points.map(point => point.toArray())); }

test('a 3000-stroke worker snapshot matches synchronous editing and applies as one undo item', () => {
  const { controller, original } = page(3000);
  const expected = refineStableSmartScriptBatch(original, smartScriptOptions(SmartScriptMode.Balanced));
  assert.ok(expected);
  const job = controller.PrepareSmartScriptJob(false);
  assert.ok(job);
  const request = structuredClone(job.request, { transfer: [job.request] });
  assert.equal(job.request.byteLength, 0);
  const computed = computeSmartScriptRequest(request);
  assert.ok(computed);
  assert.deepEqual(controller.Document.Strokes, original);
  assert.equal(controller.History.UndoCount, 0);
  assert.equal(controller.FinishSmartScriptJob(job, computed), SmartScriptApplyResult.Applied);
  assert.deepEqual(geometry(controller.Document.Strokes), geometry(expected));
  controller.Document.Strokes.forEach((stroke, i) => {
    assert.equal(stroke.Id, original[i].Id);
    assert.equal(stroke.LayerOrder, original[i].LayerOrder);
    assert.equal(stroke.Attributes.PressureCurve, original[i].Attributes.PressureCurve);
  });
  assert.equal(controller.History.UndoCount, 1);
  controller.Undo();
  assert.deepEqual(controller.Document.Strokes, original);
});

test('transferred selection spacing preserves an unselected contact and keeps the latest independent presets', () => {
  const { controller, original } = page(420);
  controller.Tool = InkTool.Select;
  controller.Selection = original.filter((_, i) => i !== 3);
  const expected = refineStableSmartScriptBatch(controller.Selection, smartScriptOptions(SmartScriptMode.Off), 1.2, 1.18,
    [original[3]]);
  assert.ok(expected);
  const first = controller.PrepareSmartScriptJob(true, 1.2);
  const newest = controller.PrepareSmartScriptJob(true, undefined, 1.18);
  assert.equal(newest.characters, 1.2);
  assert.equal(newest.lines, 1.18);
  const previous = computeSmartScriptRequest(first.request);
  assert.equal(controller.FinishSmartScriptJob(first, previous), SmartScriptApplyResult.Discarded);
  assert.equal(controller.FinishSmartScriptJob(newest, computeSmartScriptRequest(newest.request)), SmartScriptApplyResult.Applied);
  assert.deepEqual(geometry(controller.Selection), geometry(expected));
  assert.equal(controller.Document.Strokes[3], original[3]);
  assert.equal(controller.History.UndoCount, 1);
  assert.equal(controller.PrepareSmartScriptJob(true, 1, 1), undefined);
  assert.equal(controller.AdjustSelectionSpacing(1, 1), true);
  assert.deepEqual(controller.Document.Strokes, original);
  controller.Undo();
  assert.deepEqual(geometry(controller.Selection), geometry(expected));
});

test('late results cannot overwrite a hidden, replaced, modified, or actively drawn page', () => {
  for (const change of [
    controller => controller.CancelSmartScriptWork(),
    controller => controller.BindDocument(new InkDocument()),
    controller => controller.Document.touch(),
    controller => controller.Document.Strokes[0].setBaseWidth(6),
    controller => { controller.SmartScriptCharacterSpacing = 1.2; },
    controller => { controller.ActiveInkLayer = 1; },
    controller => { controller.Tool = InkTool.Eraser; controller.Tool = InkTool.Select; },
    controller => { controller.ClearSelection(); controller.SelectAll(); },
    controller => { controller.Undo(); controller.Redo(); },
    controller => {
      controller.Tool = InkTool.Pen;
      controller.onPointerDown(new PointerSample(1, 4, 10, 0.5, 0, 0, PointerKind.Pen));
      controller.onPointerMove(new PointerSample(1, 24, 10, 0.5, 0, 0, PointerKind.Pen, 20));
      controller.onPointerUp(new PointerSample(1, 36, 20, 0.5, 0, 0, PointerKind.Pen, 40));
    }
  ]) {
    const { controller } = page(260);
    controller.SelectAll();
    const job = controller.PrepareSmartScriptJob(true);
    const result = computeSmartScriptRequest(job.request);
    assert.ok(result);
    change(controller);
    const after = controller.Document.Strokes.slice();
    const undo = controller.History.UndoCount;
    assert.equal(controller.FinishSmartScriptJob(job, result), SmartScriptApplyResult.Discarded);
    assert.deepEqual(controller.Document.Strokes, after);
    assert.equal(controller.History.UndoCount, undo);
  }
});

test('invalid sizes, invalid point values and dense contact budgets produce no commit', () => {
  const { controller, original } = page(3000, true);
  const job = controller.PrepareSmartScriptJob(false);
  assert.ok(job);
  assert.equal(computeSmartScriptRequest(job.request), null);
  assert.equal(controller.FinishSmartScriptJob(job, null), SmartScriptApplyResult.Unchanged);
  assert.equal(controller.History.UndoCount, 0);
  assert.deepEqual(controller.Document.Strokes, original);

  const small = page(12);
  assert.equal(small.controller.PrepareSmartScriptJob(false), undefined);
  const options = smartScriptOptions(SmartScriptMode.Strong);
  const oversized = Array.from({ length: 4097 }, () => small.original[0]);
  assert.equal(makeSmartScriptRequest(oversized, [], options), null);
  const request = makeSmartScriptRequest(small.original, [], options);
  const unchanged = makeSmartScriptRequest(small.original, [], smartScriptOptions(SmartScriptMode.Off));
  assert.equal(computeSmartScriptRequest(unchanged).byteLength, 0);
  assert.equal(computeSmartScriptRequest(request, () => true), null);
  assert.equal(computeSmartScriptRequest(request.slice(0, -8)), null);
  new Float64Array(request)[15] = NaN;
  assert.equal(computeSmartScriptRequest(request), null);
  assert.equal(readSmartScriptResult(new Float64Array([1, 0, 17, NaN, 1, 3]).buffer, small.original), null);
});

test('a refused, cancelled, or unchanged spacing request preserves the last applied preset and its undo history', () => {
  for (const useWorker of [false, true]) {
    const { controller, original } = page(useWorker ? 420 : 12);
    controller.SelectAll();
    assert.equal(controller.AdjustSelectionSpacing(1.2), true);
    const priorSelection = controller.Selection.slice();
    const history = controller.History.UndoCount;
    if (useWorker) {
      const noChange = controller.PrepareSmartScriptJob(true, 0.85);
      assert.ok(noChange);
      assert.equal(controller.FinishSmartScriptJob(noChange, new ArrayBuffer(0)), SmartScriptApplyResult.Unchanged);
      const canceled = controller.PrepareSmartScriptJob(true, 0.85);
      controller.CancelSmartScriptWork();
      assert.equal(controller.FinishSmartScriptJob(canceled, null), SmartScriptApplyResult.Discarded);
      assert.deepEqual(controller.Selection, priorSelection);
      assert.equal(controller.History.UndoCount, history);
    }

    const fixed = new InkStroke(new StrokeAttributes());
    fixed.restorePoints([new InkPoint(-100, 45, 0.5, 3), new InkPoint(14000, 45, 0.5, 3)]);
    fixed.complete();
    controller.Document.add(fixed);
    const before = controller.Document.Strokes.slice();
    if (useWorker) {
      const refused = controller.PrepareSmartScriptJob(true, 0.85);
      assert.ok(refused);
      const result = computeSmartScriptRequest(refused.request);
      assert.equal(result, null);
      assert.equal(controller.FinishSmartScriptJob(refused, result), SmartScriptApplyResult.Unchanged);
    } else {
      assert.equal(controller.AdjustSelectionSpacing(0.85), false);
    }
    assert.deepEqual(controller.Document.Strokes, before);
    assert.deepEqual(controller.Selection, priorSelection);
    assert.equal(controller.SelectionCharacterSpacing, 1.2);
    assert.equal(controller.History.UndoCount, history);

    assert.equal(controller.AdjustSelectionSpacing(1, 1), true);
    assert.deepEqual(controller.Document.Strokes, [...original, fixed]);
    assert.equal(controller.History.UndoCount, history + 1);
    controller.Undo();
    assert.deepEqual(controller.Document.Strokes, before);
  }
});
