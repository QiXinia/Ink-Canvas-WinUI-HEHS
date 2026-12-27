import test from 'node:test';
import assert from 'node:assert/strict';
import { inflateRawSync } from 'node:zlib';
import { BoardArchive } from '../harmony/core/src/main/ets/persistence/BoardArchive.ts';
import { BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { appendTransform, hitBoardFrame, renderMatrix4Values } from '../harmony/features/src/main/ets/board/BoardElementMath.ts';
import {
  boardNativeText, insertBoardFormula, editBoardFormula, deleteBoardFormula, hitBoardFormula, moveBoardFormula
} from '../harmony/features/src/main/ets/board/BoardNativeText.ts';

function formula() {
  return { Id: '10203040-1122-3344-5566-8899aabbccdd', Latex: '\\frac{a}{b}', Left: 10, Top: 20,
    FontSize: 24, Width: 96, Height: 80, Color: '#FFB32154', LayerOrder: 7, Source: 'ai',
    CreatedAt: 12345, GroupId: 'group', Transform: [0, 1, -1, 0, 160, 20], Extra: { original: true } };
}

test('missing Windows formula frame fields use the cross-platform defaults without rewriting the DTO', () => {
  const dto = { Latex: 'x' };
  const object = boardNativeText([dto], true)[0];
  assert.deepEqual([object.FontSize, object.Width, object.Height], [30, 200, 80]);
  assert.deepEqual(dto, { Latex: 'x' });
  const bad = { Latex: 'x', FontSize: -3, Width: Number.NaN, Height: Infinity, Color: 'invalid' };
  const safe = boardNativeText([bad], true)[0];
  assert.deepEqual([safe.FontSize, safe.Width, safe.Height, safe.Color], [8, 200, 80, '']);
});

test('formula edits retain unknown fields across JSON, ICINK and side-board round trips', async () => {
  const main = new BoardDocument();
  const source = formula();
  assert.ok(insertBoardFormula(main.Current, source, 'insert'));
  assert.equal(main.Current.HasContent, true);
  assert.equal(main.Current.FormulaObjects.length, 1);
  const edit = '\\begin{pmatrix}1&2\\\\3&4\\end{pmatrix}';
  assert.ok(editBoardFormula(main.Current, 0, edit, 'edit'));
  assert.equal(source.Latex, '\\frac{a}{b}');
  const expected = { ...source, Latex: edit };
  const saved = main.savePageJson(0);
  assert.equal(JSON.parse(saved).Version, 4);
  const side = new BoardDocument();
  side.loadJson(saved);
  assert.deepEqual(side.Current.FormulaObjects, [expected]);
  const huge = 'x'.repeat(20000);
  assert.ok(editBoardFormula(side.Current, 0, huge, 'edit'));
  assert.ok(!editBoardFormula(side.Current, 0, huge + 'x', 'edit'));
  const bytes = BoardArchive.save(main.toPack([0]), null, side.toPack([0]), 0);
  const file = await BoardArchive.load(bytes, async bytes => inflateRawSync(bytes));
  const next = new BoardDocument();
  next.loadJson(file.Json);
  assert.deepEqual(next.Current.FormulaObjects, [expected]);
  next.loadJson(file.SideJson);
  assert.deepEqual(next.Current.FormulaObjects, [{ ...source, Latex: huge }]);
  assert.equal(boardNativeText(next.Current.FormulaObjects, true)[0].Latex, huge);
});

test('pre-existing oversized formulas round trip without silent truncation or split surrogate pairs', async () => {
  const board = new BoardDocument();
  const item = { ...formula(), Latex: 'x'.repeat(19999) + '🖊️ + 1' };
  board.Current.FormulaObjects = [item];
  const rendered = boardNativeText(board.Current.FormulaObjects, true)[0];
  assert.equal(rendered.Latex, item.Latex);
  assert.equal(rendered.Content, item.Latex);
  assert.ok(!editBoardFormula(board.Current, 0, item.Latex + 'x', 'edit'));
  assert.equal(board.Current.History.CanUndo, false);
  const bytes = BoardArchive.save(board.toPack([0]));
  const reloaded = await BoardArchive.load(bytes, async input => inflateRawSync(input));
  const saved = new BoardDocument();
  saved.loadJson(reloaded.Json);
  assert.deepEqual(saved.Current.FormulaObjects, [item]);
  assert.ok(editBoardFormula(saved.Current, 0, 'x^2', 'replace'));
  assert.ok(saved.Current.History.undo());
  assert.deepEqual(saved.Current.FormulaObjects, [item]);
});

test('selection uses the viewport and original DTO index, moving and deletion are single undo units', () => {
  const page = new BoardDocument().Current;
  const dto = formula();
  page.FormulaObjects = [null, { broken: true }];
  assert.ok(insertBoardFormula(page, dto, 'insert'));
  const objects = boardNativeText(page.FormulaObjects, true);
  assert.equal(objects[0].Index, 2);
  const view = [2, 0, 0, 2, 30, -10];
  const hit = hitBoardFormula(objects, view, 230, 130);
  assert.equal(hit?.Latex, dto.Latex);
  assert.equal(hitBoardFormula(objects, view, 0, 0), null);
  assert.ok(moveBoardFormula(page, hit, 10, -5, 'move'));
  const shifted = { ...dto, Transform: [0, 1, -1, 0, 170, 15] };
  assert.deepEqual(page.FormulaObjects[2], shifted);
  assert.ok(deleteBoardFormula(page, 2, 'delete'));
  assert.equal(page.FormulaObjects.length, 2);
  assert.ok(page.History.undo());
  assert.deepEqual(page.FormulaObjects[2], shifted);
  assert.ok(page.History.undo());
  assert.deepEqual(page.FormulaObjects[2], dto);
  assert.ok(page.History.undo());
  assert.equal(page.FormulaObjects.length, 2);
  assert.ok(page.History.redo());
  assert.deepEqual(page.FormulaObjects[2], dto);
  assert.ok(page.History.redo());
  assert.deepEqual(page.FormulaObjects[2], shifted);
  assert.ok(page.History.redo());
  assert.equal(page.FormulaObjects.length, 2);
});

test('ArkUI centre-origin drawing and formula hit testing agree on nonzero anchors after zoom and rotation', () => {
  for (const transform of [null, [0, 1, -1, 0, 160, 20], [1, 0.2, 0, 1, 5, -12]]) {
    const dto = { ...formula(), Left: 137, Top: -49, Transform: transform };
    const object = boardNativeText([dto], true)[0];
    for (const view of [[1, 0, 0, 1, 0, 0], [2, 0, 0, 2, 30, -10], [0.75, -0.1, 0.1, 0.75, 0, 0]]) {
      const affine = appendTransform(transform, view);
      const m = renderMatrix4Values(dto.Left, dto.Top, dto.Width, dto.Height, affine);
      const cx = dto.Left + dto.Width / 2;
      const cy = dto.Top + dto.Height / 2;
      for (const [dx, dy] of [[0, 0], [-42, 28], [40, -36], [50, 4], [0, -44]]) {
        const x = cx + m[0] * dx + m[4] * dy + m[12];
        const y = cy + m[1] * dx + m[5] * dy + m[13];
        assert.ok(Math.abs(x - (affine[0] * (cx + dx) + affine[2] * (cy + dy) + affine[4])) < 1e-8);
        assert.ok(Math.abs(y - (affine[1] * (cx + dx) + affine[3] * (cy + dy) + affine[5])) < 1e-8);
        const inside = Math.abs(dx) < dto.Width / 2 && Math.abs(dy) < dto.Height / 2;
        assert.equal(hitBoardFormula([object], view, x, y), inside ? object : null);
        assert.equal(hitBoardFrame(dto.Left, dto.Top, dto.Width, dto.Height, transform, view, x, y), inside);
      }
    }
  }
  assert.equal(hitBoardFrame(0, 0, 100, 100, [1, 0, 1, 0, 0, 0], [1, 0, 0, 1, 0, 0], 0, 0), false);
});

test('clearing a page restores all native objects and their exact LaTeX on undo', () => {
  const board = new BoardDocument();
  const page = board.Current;
  const initial = formula();
  assert.ok(insertBoardFormula(page, initial, 'insert'));
  assert.ok(editBoardFormula(page, 0, '\\input{missing}', 'edit'));
  const text = [{ Content: 'lesson' }];
  page.TextObjects = text;
  assert.ok(board.clearCurrentPage());
  assert.equal(page.HasContent, false);
  assert.equal(page.FormulaObjects, undefined);
  assert.equal(page.TextObjects, undefined);
  assert.ok(page.History.undo());
  assert.equal(page.FormulaObjects[0].Latex, '\\input{missing}');
  assert.equal(page.TextObjects, text);
  assert.ok(page.History.undo());
  assert.deepEqual(page.FormulaObjects[0], initial);
  assert.ok(page.History.redo());
  assert.ok(page.History.redo());
  assert.equal(page.FormulaObjects, undefined);
});
