import assert from 'node:assert/strict';
import test from 'node:test';
import { InkPoint, InkStroke, StrokeAttributes, SmartScriptMode, smartScriptOptions } from '@inkcanvas/core';
import { InkController, SmartScriptApplyResult } from '../harmony/ink/src/main/ets/InkController.ts';
import { budgetScriptContacts, collectNearbyScriptStrokes } from '../harmony/core/src/main/ets/ink/SmartScriptBatchBudget.ts';
import { computeSmartScriptRequest, makeSmartScriptRequest } from '../harmony/core/src/main/ets/ink/SmartScriptBatchTransfer.ts';

function stroke(x, y, count = 20, layer = 0, width = 60) {
  const ink = new InkStroke(new StrokeAttributes());
  ink.InkLayerIndex = layer;
  ink.restorePoints(Array.from({ length: count }, (_, i) => {
    const t = i / (count - 1);
    return new InkPoint(x + t * width, y + t * 12 + Math.sin(t * Math.PI * 3), 0.5, 2, i * 8);
  }));
  ink.IsCompleted = true;
  return ink;
}

const options = smartScriptOptions(SmartScriptMode.Strong);

test('Harmony serializes only local context for a small selection spread across a large populated board', () => {
  const edited = [stroke(10, 10), stroke(15500, 10)];
  const distant = Array.from({ length: 4200 }, (_, i) => stroke(100 + i % 120 * 120, 12 + Math.floor(i / 120) % 2 * 12));
  const near = [stroke(-54, 0), stroke(15532, 30)];
  const anotherLayer = stroke(20, 10, 20, 1);
  assert.deepEqual(collectNearbyScriptStrokes(edited, [near[0], ...distant, anotherLayer, near[1]]), near);
  const request = makeSmartScriptRequest(edited, [near[0], ...distant, anotherLayer, near[1]], options);
  assert.ok(request instanceof ArrayBuffer);
  assert.equal(new Float64Array(request)[1], 4);
  assert.ok(computeSmartScriptRequest(request) instanceof ArrayBuffer);
});

test('Harmony context matches across tiles and also detects exceptionally long intersecting fixed ink', () => {
  const selected = [stroke(-138, 70), stroke(93, 69)];
  const wide = stroke(-5800, 82, 18, 0, 11500);
  const valid = stroke(172, 76);
  const wrongLayer = stroke(-50, 69, 20, 1);
  const tooFar = stroke(-4200, 520, 30);
  assert.deepEqual(collectNearbyScriptStrokes(selected, [tooFar, wide, wrongLayer, valid]), [wide, valid]);
});

test('Harmony queues a small selection with expensive local context, then reports its work limit without an undo entry', () => {
  const controller = new InkController();
  const selected = [stroke(10, 10, 40), stroke(10, 12, 40)];
  const dense = Array.from({ length: 3200 }, (_, i) => stroke(10 + i % 3, 10 + i % 9, 40));
  controller.Document.addRange(selected.concat(dense));
  controller.SelectAll();
  controller.Selection = selected.slice();
  const original = controller.Document.Strokes.slice();
  const job = controller.PrepareSmartScriptJob(true, 1.2);
  assert.ok(job?.request instanceof ArrayBuffer);
  const result = computeSmartScriptRequest(job.request);
  assert.equal(result, null);
  assert.equal(controller.FinishSmartScriptJob(job, result), SmartScriptApplyResult.Refused);
  assert.deepEqual(controller.Document.Strokes, original);
  assert.deepEqual(controller.Selection, selected);
  assert.equal(controller.History.UndoCount, 0);
});

test('Harmony exits local context and contact scans as soon as an in-flight task is canceled', () => {
  const normal = Array.from({ length: 160 }, (_, i) => stroke((i % 8) * 90, Math.floor(i / 8) * 100));
  let probes = 0;
  assert.equal(collectNearbyScriptStrokes([stroke(0, 0)], normal, () => ++probes === 2), null);
  assert.equal(probes, 2);
  probes = 0;
  assert.ok(budgetScriptContacts(normal));
  assert.equal(budgetScriptContacts(normal, normal.length, () => ++probes === 3), null);
  assert.equal(probes, 3);
});
