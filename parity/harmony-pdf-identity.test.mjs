import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import test from 'node:test';
import { decodePdfInkSummary, encodePdfInk, InkPoint, InkStroke, StrokeAttributes } from '@inkcanvas/core';
import { InkController, InkTool, PointerKind, PointerSample } from '@inkcanvas/ink';
import { BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { CoursewareSession } from '../harmony/features/src/main/ets/courseware/CoursewareSession.ts';
import { restorePdfPages } from '../harmony/entry/src/main/ets/pages/PdfEditableInk.ts';

const base = new URL('../', import.meta.url);
const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
const legacy = /^g([0-9a-f]{8})\1{3}$/;
const b64 = bytes => Buffer.from(bytes).toString('base64');
const decode = base64 => Buffer.from(base64, 'base64');
const record = (strokes, page = 0) => ({ page, width: 750, data: b64(encodePdfInk(strokes)),
  layers: b64(strokes.map(stroke => stroke.InkLayerIndex)), contours: '' });

function line(y) {
  const stroke = new InkStroke(new StrokeAttributes());
  stroke.restorePoints([new InkPoint(30, y, .2, 2, 1), new InkPoint(250, y, .8, 4, 10)]);
  stroke.complete();
  return stroke;
}

test('Harmony independently minted fragments survive a merged PDF page and later saves', () => {
  const child = `
    import { encodePdfInk, eraseDisc, InkPoint, InkStroke, StrokeAttributes } from '@inkcanvas/core';
    import { fallbackGroupId } from '@inkcanvas/ink';
    const y = Number(process.argv[1]);
    const stroke = new InkStroke(new StrokeAttributes());
    stroke.restorePoints([new InkPoint(30, y, .2, 2, 1), new InkPoint(250, y, .8, 4, 10)]);
    stroke.complete();
    const { Fragments } = eraseDisc(stroke, 110, y, 12);
    console.log(JSON.stringify({ source: stroke.Id, group: fallbackGroupId(), ids: Fragments.map(s => s.Id),
      data: Buffer.from(encodePdfInk(Fragments)).toString('base64') }));
  `;
  const fresh = y => JSON.parse(execFileSync(process.execPath,
    ['--disable-warning=ExperimentalWarning', '--experimental-transform-types', '--experimental-loader',
      './parity/ts-resolve-loader.mjs', '--input-type=module', '-e', child, String(y)], { cwd: base, encoding: 'utf8' }));
  const a = fresh(70);
  const b = fresh(180);
  const ids = [a.source, a.group, ...a.ids, b.source, b.group, ...b.ids];
  assert.equal(ids.length, 8);
  assert.equal(new Set(ids).size, 8);
  assert.ok(ids.every(id => uuid.test(id)));
  const rows = [a, b].map(({ data }) => ({ page: 0, width: 750, data, layers: '', contours: '' }));
  const restored = restorePdfPages(rows, 1, decode).pages.get(0);
  assert.deepEqual(restored.map(stroke => stroke.Points[0].Y), [180, 180, 70, 70]);
  const saved = record(restored);
  assert.deepEqual(record(restorePdfPages([saved], 1, decode).pages.get(0)), saved);
});

test('Harmony preserves distinct legacy short-ID collisions while deduplicating equivalent appearances', () => {
  const first = line(70);
  const second = line(180);
  first.FileId = 'stroke-2';
  second.FileId = 'stroke-2';
  const current = line(200);
  current.FileId = 'da63d4eb-21ea-45ff-b829-3c653931ae9c';
  const rows = [record([second, current]), record([first, current]), record([second])];
  const restored = restorePdfPages(rows, 1, decode);
  const strokes = restored.pages.get(0);
  assert.deepEqual(restored.indices, [0, 1, 2]);
  assert.deepEqual(strokes.map(stroke => stroke.Points[0].Y), [180, 70, 200]);
  assert.ok(legacy.test(strokes[0].FileId));
  assert.ok(uuid.test(strokes[1].FileId));
  assert.equal(strokes[2].FileId, 'gebd463daea21ff45b8293c653931ae9c');
  assert.deepEqual(restored.sourceIdentities, restorePdfPages(rows, 1, decode).sourceIdentities);
  assert.equal(restored.sourceIdentities[0], restored.sourceIdentities[1]);
  const oneStamp = restorePdfPages([record([first, second, second, current])], 1, decode);
  assert.equal(oneStamp.pages.get(0).length, 3);
  const separate = restorePdfPages([record([first]), record([second], 1)], 2, decode);
  assert.deepEqual([...separate.pages.values()].map(strokes => strokes.length), [1, 1]);
  assert.equal(separate.pages.get(0)[0].FileId, separate.pages.get(1)[0].FileId);
});

test('Harmony area erase undo, redo and PDF recovery preserve the same new fragment identities', () => {
  const controller = new InkController();
  controller.Document.add(line(70));
  const original = controller.Document.Strokes[0];
  controller.Tool = InkTool.Eraser;
  controller.onPointerDown(new PointerSample(1, 110, 70, .5, 0, 0, PointerKind.Mouse, 10));
  controller.onPointerUp(new PointerSample(1, 110, 70, .5, 0, 0, PointerKind.Mouse, 25));
  assert.equal(controller.Document.Count, 2);
  const encoded = encodePdfInk(controller.Document.Strokes);
  controller.Undo();
  assert.equal(controller.Document.Count, 1);
  assert.equal(controller.Document.Strokes[0].Id, original.Id);
  controller.Redo();
  assert.deepEqual(encodePdfInk(controller.Document.Strokes), encoded);

  const session = new CoursewareSession();
  session.open(1);
  session.Current.addRange(controller.Document.Strokes);
  const keepIds = session.saveBundle(true, true);
  const recovered = new CoursewareSession();
  recovered.loadBundle(keepIds, 1);
  assert.deepEqual(encodePdfInk(recovered.Current.Strokes), encoded);
  assert.ok(session.saveBundle(true).Pages.every(page => !page.Content.includes('"Id"')));
  const imported = restorePdfPages([record(controller.Document.Strokes)], 1, decode);
  const reopened = new CoursewareSession();
  reopened.open(1);
  reopened.Current.addRange(imported.pages.get(0));
  const roundtrip = new CoursewareSession();
  roundtrip.loadBundle(reopened.saveBundle(true, true), 1);
  assert.deepEqual(decodePdfInkSummary(encodePdfInk(roundtrip.Current.Strokes)).map(s => s.Id),
    imported.pages.get(0).map(stroke => stroke.FileId));
});

test('Harmony copied board shapes mint new identities for both strokes and groups', () => {
  const board = new BoardDocument();
  const a = line(70);
  const b = line(80);
  const source = { GroupId: '17d2313f-9379-47fb-985d-b504f766c05a', Provider: 'inkcanvas.shape', Definition: '' };
  a.ShapeSource = source;
  b.ShapeSource = source;
  board.Current.Document.addRange([a, b]);
  assert.equal(a.clone().Id, a.Id);
  assert.notEqual(a.cloneAsNew().Id, a.Id);
  assert.ok(board.duplicateCurrentPage('e73fb96a-2a90-48e1-b99e-ffbf837bb2ab'));
  const cloned = board.Current.Document.Strokes;
  assert.equal(cloned[0].ShapeSource.GroupId, cloned[1].ShapeSource.GroupId);
  assert.ok(uuid.test(cloned[0].ShapeSource.GroupId));
  assert.notEqual(cloned[0].ShapeSource.GroupId, source.GroupId);
  assert.equal(new Set([a.Id, b.Id, ...cloned.map(stroke => stroke.Id)]).size, 4);
});
