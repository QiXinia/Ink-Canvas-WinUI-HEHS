import test from 'node:test';
import assert from 'node:assert/strict';
import { PdfPagePlan, InkDocument, InkPoint, InkStroke, StrokeAttributes, transformPointByMatrix } from '@inkcanvas/core';
import { loadAdapter } from './node/arkts-adapter.mjs';
import { BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { transformedBounds } from '../harmony/features/src/main/ets/board/BoardElementMath.ts';

const { pdfBoardPage, pdfBoardTransform } = await loadAdapter(
  new URL('../harmony/entry/src/main/ets/pages/PdfBoardImport.ets', import.meta.url), {});

test('PDF board import keeps all rotations, pressure, empty layers and grouped shapes aligned', () => {
  const original = new InkDocument();
  const stroke = new InkStroke(new StrokeAttributes());
  stroke.Attributes.BaseWidth = 5;
  stroke.restorePoints([new InkPoint(0, 0, .75, 5, 17), new InkPoint(500, 750, .6, 3, 52)]);
  stroke.complete();
  stroke.FileId = 'original';
  stroke.InkLayerIndex = 2;
  stroke.ShapeSource = { GroupId: 'group', Definition: 'shape', Provider: 'service' };
  original.addRange([stroke, stroke.clone()]);
  original.restoreInkLayers(5);
  const board = new BoardDocument();
  const initial = board.Current;
  board.addPage();
  const last = board.Current;
  board.navigate(-1);
  const pages = [];
  let nextId = 0;
  for (const angle of [0, 90, 180, 270]) {
    const view = pdfBoardTransform(1000, 1500, angle, 1200, 800);
    const prepared = pdfBoardPage(original, [1000, 1500], view, 'AA==', 'p' + angle, () => String(++nextId));
    const [asset] = prepared.Images;
    const [copy, other] = prepared.Strokes;
    const [left, top, right, bottom] = transformedBounds(asset.Left, asset.Top, asset.Width, asset.Height, asset.Transform);
    const cornerX = angle === 0 || angle === 270 ? left : right;
    const cornerY = angle === 0 || angle === 90 ? top : bottom;
    assert.ok(Math.abs(copy.Points[0].X - cornerX) < 1e-5 && Math.abs(copy.Points[0].Y - cornerY) < 1e-5);
    assert.ok(Math.abs(copy.Points[1].X - 600) < 1e-5 && Math.abs(copy.Points[1].Y - 400) < 1e-5);
    const center = transformPointByMatrix(view, 500, 750);
    assert.ok(Math.abs(center.X - 600) < 1e-5 && Math.abs(center.Y - 400) < 1e-5);
    assert.equal(copy.Points[0].Pressure, .75);
    assert.equal(copy.InkLayerIndex, 2);
    assert.notEqual(copy.Id, stroke.Id);
    assert.notEqual(copy.FileId, stroke.FileId);
    assert.notEqual(copy.ShapeSource.GroupId, 'group');
    assert.equal(copy.ShapeSource.GroupId, other.ShapeSource.GroupId);
    assert.ok(copy.LayerOrder > asset.LayerOrder && other.LayerOrder > copy.LayerOrder);
    pages.push(prepared);
  }
  assert.ok(board.insertPagesAfterCurrent(pages));
  assert.equal(board.Pages[0], initial);
  assert.equal(board.Pages[5], last);
  assert.equal(board.Current.Name, 'p0');
  assert.equal(board.Current.Document.InkLayerCount, 5);
  assert.equal(stroke.Points[1].X, 500);
  assert.equal(stroke.Attributes.BaseWidth, 5);
  assert.equal(stroke.ShapeSource.GroupId, 'group');
  assert.throws(() => pdfBoardTransform(0, 1400, 0, 1200, 800));
  assert.throws(() => pdfBoardTransform(1000, 1400, 46, 1200, 800));
});

test('PDF import rolls back the batch on duplicate object references or capacity failure', () => {
  const board = new BoardDocument();
  const initial = board.Current;
  const source = pdfBoardPage(new InkDocument(), [1000, 1500],
    pdfBoardTransform(1000, 1500, 0, 1200, 800), 'AA==', 'page', () => 'copy');
  assert.equal(board.insertPagesAfterCurrent([source, source]), false);
  assert.equal(board.insertPagesAfterCurrent(Array(99).fill(source)), false);
  assert.equal(board.Current, initial);
  assert.equal(board.PageCount, 1);
  assert.equal(board.Current.Images.length, 0);
});

test('PDF page selection uses displayed positions and moves discontinuous selections in order', () => {
  const pages = new PdfPagePlan(6, 1);
  pages.toggle(3);
  pages.move(-1);
  assert.deepEqual(pages.order, [1, 0, 3, 2, 4, 5]);
  assert.deepEqual(pages.selected, [1, 3]);
  assert.equal(pages.canMove(-1), false);
  pages.move(-1);
  assert.equal(pages.selectRange('1，2-3，6'), true);
  assert.deepEqual(pages.selected, [1, 0, 3, 5]);
  assert.equal(pages.selectRange('1,9'), false);
  assert.deepEqual(pages.selected, [1, 0, 3, 5]);
  pages.rotate(-90);
  assert.deepEqual(pages.rotations, [270, 270, 0, 270, 0, 270]);
  pages.remove();
  assert.deepEqual(pages.order, [2, 4]);
  assert.deepEqual(pages.selected, [2]);
  pages.undo();
  assert.deepEqual(pages.selected, [1, 0, 3, 5]);
  pages.redo();
  assert.deepEqual(pages.order, [2, 4]);
  pages.reset();
  assert.deepEqual(pages.order, [0, 1, 2, 3, 4, 5]);
  assert.deepEqual(pages.rotations, [0, 0, 0, 0, 0, 0]);
  pages.undo();
  assert.deepEqual(pages.order, [2, 4]);
  pages.rotate(90);
  assert.equal(pages.canRedo, false);
});

test('PDF organizer refuses empty output, keeps rotation with its source and caps history', () => {
  const pages = new PdfPagePlan(4, 3);
  pages.move(1);
  assert.equal(pages.canUndo, false);
  pages.selectAllOrNone();
  pages.remove();
  assert.equal(pages.order.length, 4);
  pages.selectAllOrNone();
  pages.toggle(50);
  assert.deepEqual(pages.selected, []);
  pages.selectRange('2-3');
  pages.move(1);
  assert.deepEqual(pages.order, [0, 3, 1, 2]);
  pages.rotate(90);
  assert.deepEqual(pages.rotations, [0, 90, 90, 0]);
  for (let i = 0; i < 50; i++) pages.rotate(90);
  let count = 0;
  while (pages.canUndo && count < 60) { pages.undo(); count++; }
  assert.equal(count, 32);
});
