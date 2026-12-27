// The test drivers call the shipped HarmonyOS editor and ICINK archive code.
import assert from 'node:assert/strict';
import { readFile, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { BoardArchive } from '../harmony/core/src/main/ets/persistence/BoardArchive.ts';
import { BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { boardNativeText, editBoardFormula, insertBoardFormula } from '../harmony/features/src/main/ets/board/BoardNativeText.ts';

const contract = JSON.parse(await readFile(new URL('../shared/formula/cases.json', import.meta.url), 'utf8'));
const source = id => contract.cases.find(entry => entry.id === id).latex;
const id = n => '10000000-0000-4000-8000-00000000000' + n;
const boundary = 'x'.repeat(4095) + '😀';
const editable = boundary + 'z'.repeat(15903);
const oversized = boundary + 'y'.repeat(15902) + '😀';
assert.equal(editable.length, contract.limits.editable);
assert.equal(oversized.length, contract.limits.editable + 1);

function formula(n, latex) {
  return {
    Id: id(n), Latex: latex, FontSize: 32, Color: '#FF173A58', Left: n === 1 ? 12 : 420,
    Top: n === 1 ? 20 : 140 * (n - 1), Width: 310, Height: 100, LayerOrder: n,
    Source: n === 1 ? 'ai' : 'manual', CreatedAt: 1700000000000 + n,
    Transform: n === 1 ? [0, 1, -1, 0, 288, 24] : [1, 0, 0, 1, 0, 0]
  };
}

export async function writeFormulaBoard(directory) {
  const main = new BoardDocument();
  const side = new BoardDocument();
  for (const page of [main.Current, side.Current]) {
    page.Paper = 'White';
    page.Viewport = [1024, 768];
  }
  const first = { ...formula(1, source('quadratic')), GroupId: 'lesson-a', Instruction: '求根',
    Extension: { material: '数学', revision: 3 } };
  for (const item of [first, formula(2, editable), formula(3, source('unknown'))]) {
    assert.ok(insertBoardFormula(main.Current, item, 'insert'));
  }
  assert.ok(insertBoardFormula(side.Current, formula(4, source('cube-root')), 'insert'));
  // A malformed legacy file may already contain a longer entry. New insertions must reject it.
  assert.equal(insertBoardFormula(side.Current, formula(5, oversized), 'insert'), false);
  side.Current.FormulaObjects.push(formula(5, oversized));
  const archive = BoardArchive.save(main.toPack([0]), null, side.toPack([0]), 0);
  await writeFile(join(directory, 'harmony-formulas.icink'), archive);
}

export async function verifyEditedFormulas(directory, inflate, windows = false) {
  const name = windows ? 'windows-from-harmony-android-formulas.icink' : 'android-from-harmony-formulas.icink';
  const file = await readFile(join(directory, name));
  const archive = await BoardArchive.load(file, inflate);
  const main = new BoardDocument();
  const side = new BoardDocument();
  main.loadJson(archive.Json);
  side.loadJson(archive.SideJson);
  const top = main.Current.FormulaObjects;
  const bottom = side.Current.FormulaObjects;
  assert.equal(top.length, 3);
  assert.equal(bottom.length, 3);
  assert.deepEqual([...top, ...bottom].map(item => item.Id), [1, 2, 3, 4, 5, 6].map(id));
  const mainLatex = source(windows ? 'trig' : 'matrix');
  for (const [key, value] of Object.entries({ ...formula(1, mainLatex), FontSize: 42,
    GroupId: 'lesson-a', Instruction: '求根', Extension: { material: '数学', revision: 3 } })) {
    assert.deepEqual(top[0][key], value, key);
  }
  const read = values => boardNativeText(values, true).map(value => value.Latex);
  assert.deepEqual(read(top), [mainLatex, editable, source('unknown')]);
  assert.deepEqual(read(bottom), [source('cube-root'), oversized, source(windows ? 'root' : 'ratio')]);
  if (windows) {
    console.log('PASS HarmonyOS reopened the Windows formula edit with all six sources and extension data');
    return;
  }
  assert.ok(editBoardFormula(side.Current, 2, source('root'), 'edit'));
  assert.ok(side.Current.History.undo());
  assert.equal(side.Current.FormulaObjects[2].Latex, source('ratio'));
  assert.ok(side.Current.History.redo());
  assert.equal(side.Current.FormulaObjects[2].Latex, source('root'));
  await writeFile(join(directory, 'harmony-from-android-formulas.icink'),
    BoardArchive.save(main.toPack([0]), archive, side.toPack([0]), 0));
  console.log('PASS HarmonyOS verified Android formula geometry, edits, metadata, source limits and undo');
}
