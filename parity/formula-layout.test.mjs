import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { layoutFormula, formulaPreview, FormulaMarkKind } from '../harmony/core/src/main/ets/assistant/FormulaLayout.ts';
import {
  assistantFormulaCandidates, assistantFormulaSource, latexToPlain, formulaProbe, splitFormulas
} from '../harmony/core/src/main/ets/assistant/LatexLite.ts';
import { FORMULA_TEMPLATES, applyFormulaTemplate } from '../harmony/controls/src/main/ets/FormulaEdit.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';
import {
  FORMULA_SYMBOLS, FORMULA_MAX_LENGTH, FORMULA_MAX_DEPTH, FORMULA_MAX_NODES, FORMULA_MAX_EDITABLE
} from '../harmony/core/src/main/ets/assistant/FormulaSymbols.ts';

const shared = JSON.parse(readFileSync(new URL('../shared/formula/cases.json', import.meta.url)));
const layout = source => {
  const box = layoutFormula(source);
  assert.equal(box.Mode, 'layout', source.slice(0, 40));
  assert.ok(box.Width > 0 && box.Height > 0 && box.Baseline > 0);
  for (const mark of box.Marks) {
    assert.ok([mark.X, mark.Y, mark.Width, mark.Height, mark.Size].every(Number.isFinite));
    assert.ok(mark.X >= -1e-9 && mark.Y >= -1e-9 && mark.Width >= 0 && mark.Height > 0);
    assert.ok(mark.X + mark.Width <= box.Width + 1e-9 && mark.Y + mark.Height <= box.Height + 1e-9);
  }
  return box;
};

test('shared formula grammar, drawing features and complete symbol table', () => {
  assert.deepEqual(shared.limits, { length: FORMULA_MAX_LENGTH, depth: FORMULA_MAX_DEPTH, nodes: FORMULA_MAX_NODES,
    editable: FORMULA_MAX_EDITABLE });
  for (const row of shared.cases) {
    const box = row.mode === 'layout' ? layout(row.latex) : layoutFormula(row.latex);
    assert.equal(box.Mode, row.mode, row.id);
    const text = box.Marks.map(mark => mark.Text).join('');
    for (const glyph of row.glyphs) assert.ok(text.includes(glyph), row.id + ' ' + glyph);
    for (const feature of row.features) assert.ok(box.Features.includes(feature), row.id + ' ' + feature);
    if (row.mode !== 'layout') assert.equal(text, row.latex);
  }
  for (const [name, symbol] of FORMULA_SYMBOLS) assert.equal(layout('\\' + name).Plain, symbol, name);
  assert.equal(layout('\\leq\\geq\\rightarrow\\leftarrow').Plain, '≤≥→←');
});

test('Windows text, font, table and common operator forms retain their contents', () => {
  assert.equal(layout("\\boldsymbol{f}'(x)<=\\mathbb{R}>=\\mathcal{C}!=\\|x\\|").Plain, 'f′(x)≤R≥C≠‖x‖');
  assert.equal(layout('\\mbox{A\\&B}\\textrm{\\$5\\_\\{test\\}}').Plain, 'A&B$5_{test}');
  for (const env of ['array', 'align', 'aligned', 'gathered', 'smallmatrix']) {
    const spec = env === 'array' ? '{l|r}' : '';
    const box = layout('\\begin{' + env + '}' + spec + 'a&b\\\\xx&yy\\end{' + env + '}');
    assert.ok(box.Features.includes('matrix'));
    assert.equal(box.Plain, 'a b\nxx yy');
    const [a, b, x, , , y] = box.Marks;
    if (env === 'array') {
      assert.equal(a.X, x.X);
      assert.ok(Math.abs(b.X + b.Width - y.X - y.Width) < 1e-8);
    }
    if (env === 'align') assert.ok(a.X > x.X);
  }
  assert.equal(layout('\\begin{matrix}a&\\\\&b\\end{matrix}').Marks.length, 2);
  assert.equal(layoutFormula('\\begin{array}{\\input{x}}a\\end{array}').Mode, 'literal');
});

test('geometry separates fraction terms, both scripts, radicals and matrix cells', () => {
  const marks = layout('\\frac{x_i^2}{\\sqrt[3]{y}}').Marks;
  const glyph = text => marks.find(mark => mark.Text === text);
  const bar = marks.findLast(mark => mark.Kind === FormulaMarkKind.Rule);
  assert.ok(glyph('x').Y + glyph('x').Height < bar.Y);
  assert.ok(glyph('y').Y > bar.Y);
  assert.ok(glyph('3').Y < glyph('y').Y);
  assert.ok(glyph('2').X === glyph('i').X && glyph('2').Y + glyph('2').Height <= glyph('i').Y);
  assert.ok(marks.some(mark => mark.Kind === FormulaMarkKind.Root));
  const matrix = layout('\\begin{pmatrix}1&2\\\\3&4\\end{pmatrix}').Marks;
  const cell = text => matrix.find(mark => mark.Text === text);
  assert.equal(cell('1').X, cell('3').X);
  assert.equal(cell('2').Y, cell('1').Y);
  assert.ok(cell('1').Y + cell('1').Height < cell('3').Y);
  assert.equal(matrix.filter(mark => mark.Kind === FormulaMarkKind.Fence).length, 2);
});

test('parser limits bound nesting and work while preserving the exact original source', () => {
  const nested = n => '\\sqrt{'.repeat(n) + 'x' + '}'.repeat(n);
  layout(nested(FORMULA_MAX_DEPTH));
  layout('x'.repeat(FORMULA_MAX_NODES));
  layout(' '.repeat(FORMULA_MAX_LENGTH - 1) + 'x');
  for (const value of [
    nested(FORMULA_MAX_DEPTH + 1), '\\sqrt'.repeat(700) + 'x',
    'x'.repeat(FORMULA_MAX_NODES + 1), ' '.repeat(FORMULA_MAX_LENGTH) + 'x',
    '\\frac{'.repeat(30000), 'x^', 'x_1_2', '\\left(', '\\sqrt[]{x}',
    '\\begin{matrix}' + '&'.repeat(511) + '\\end{matrix}'
  ]) {
    const box = layoutFormula(value);
    assert.equal(box.Mode, 'fallback');
    assert.equal(box.Marks.length, 1);
    assert.equal(box.Plain, value);
    assert.equal(latexToPlain(value), value);
  }
  assert.equal(formulaProbe('$' + nested(300) + '$').Incomplete, 1);
  for (const limit of [512, 4096, 20000]) {
    const emoji = 'x'.repeat(limit - 2) + '𝕩+1';
    assert.equal(formulaPreview(emoji, limit), 'x'.repeat(limit - 2) + '…');
    assert.equal(formulaPreview(emoji.slice(0, limit), limit), emoji.slice(0, limit));
  }
});

test('assistant distinguishes explicit formula, standalone expression and a mixed text response', () => {
  assert.equal(assistantFormulaSource('x', 'ignored', false), 'x');
  assert.equal(assistantFormulaSource('', ' $$\\frac{a}{b}$$ ', false), '\\frac{a}{b}');
  assert.equal(assistantFormulaSource('', '\\[a^2\\]', false), 'a^2');
  assert.equal(assistantFormulaSource('', 'x^2', true), 'x^2');
  assert.equal(assistantFormulaSource('', '$x$ and $y$', false), '');
  assert.equal(assistantFormulaSource('', 'plain text', false), '');
  assert.equal(assistantFormulaSource('', '$\\text{\\$5}$', false), '\\text{\\$5}');
  const stream = splitFormulas('price \\$5, then \\(x^2\\) and \\[\\frac{a}{b}\\]');
  assert.deepEqual(stream.map(row => row.Kind), [0, 1, 0, 2]);
  assert.deepEqual(stream.filter(row => row.Kind).map(row => row.Raw), ['x^2', '\\frac{a}{b}']);
});

test('assistant extracts individual formulas without treating code, prices, questions or prose as formulas', () => {
  const text = '结果 \\(x^2\\) 和 \\[y_1\\]，$$z=1$$，$k$。```latex\r\n\\frac{1}{2}\r\n```';
  const candidates = assistantFormulaCandidates;
  assert.deepEqual(candidates(text), ['x^2', 'y_1', 'z=1', 'k', '\\frac{1}{2}']);
  assert.deepEqual(candidates('$x$ and $x$ and $y$'), ['x', 'y']);
  for (const item of ['x = 1', '\\frac{a}{b}', '  \\int_0^1 x \\, dx', 'x²', 'πr^2']) {
    assert.deepEqual(candidates(item), [item]);
  }
  for (const nonMath of ['`x_1`', '```kotlin\nval s = "\\(a\\)"\n```', '$10 and $20', '说明 x=1。',
    'The answer is a=1', 'https://example.net?p=1', '简短说明', '\\(unterminated', '$$',
    '\\[' + 't'.repeat(60000) + '\\]', '`'.repeat(60000)]) {
    assert.deepEqual(candidates(nonMath), []);
  }
  const many = Array.from({ length: 2000 }, (_, i) => '\\(x_' + i + '\\)').join(' ');
  assert.equal(candidates(many).length, 12);
});

test('the phone editor wraps the selection and each shortcut produces a complete initial expression', () => {
  for (const template of FORMULA_TEMPLATES) {
    const edit = applyFormulaTemplate('', 0, 0, template);
    layout(edit.text);
    assert.ok(edit.start <= edit.end && edit.end <= edit.text.length);
  }
  const selected = applyFormulaTemplate('y=a+b', 2, 5, FORMULA_TEMPLATES[1]);
  assert.equal(selected.text, 'y=\\sqrt{a+b}');
  assert.equal(applyFormulaTemplate('a+b', 0, 3, FORMULA_TEMPLATES[2]).text, '{a+b}^{2}');
  const script = applyFormulaTemplate('x', 1, 1, FORMULA_TEMPLATES[3]);
  assert.equal(script.text.slice(script.start, script.end), 'i');
  assert.equal(applyFormulaTemplate('𝕩', 1, 1, FORMULA_TEMPLATES[2]).text, '𝕩^{2}');
  assert.equal(applyFormulaTemplate('a𝕩b', 2, 3, FORMULA_TEMPLATES[1]).text, 'a\\sqrt{𝕩}b');
  assert.equal(applyFormulaTemplate('a𝕩b', 2, 1, FORMULA_TEMPLATES[1]).text, 'a\\sqrt{𝕩}b');
  const maximum = 'x'.repeat(20000);
  assert.equal(applyFormulaTemplate(maximum, 0, 0, FORMULA_TEMPLATES[0]).text, maximum);
});

test('production ArkTS painter emits in-bounds glyphs, radical paths and fraction rules on compact and wide frames', async () => {
  const core = new URL('../harmony/core/src/main/ets/assistant/FormulaLayout.ts', import.meta.url);
  const { paintFormula } = await loadAdapter(new URL('../harmony/controls/src/main/ets/FormulaPainter.ets', import.meta.url), {
    '@inkcanvas/core': 'export { FormulaMarkKind } from ' + JSON.stringify(core.href)
  });
  for (const [width, height] of [[104, 44], [260, 82], [540, 108]]) {
    for (const row of shared.cases) {
      const tokens = [], stack = [];
      let x = 0, y = 0, sy = 1, rules = 0, roots = 0;
      const point = (a, b) => assert.ok(x + a >= 0 && x + a <= width && y + b * sy >= 0 && y + b * sy <= height, row.id);
      const canvas = {
        width, height,
        clearRect() {}, beginPath() {}, moveTo: point, lineTo: point,
        stroke() { roots++; },
        save() { stack.push([x, y, sy]); },
        restore() { [x, y, sy] = stack.pop(); },
        translate(a, b) { x += a; y += b; },
        scale(a, b) { assert.equal(a, 1); sy *= b; },
        fillText(text, a, b, span) { point(a - span / 2, b); point(a + span / 2, b); tokens.push(text); },
        fillRect(a, b, w, h) { point(a, b); point(a + w, b + h); rules++; }
      };
      paintFormula(canvas, layoutFormula(row.latex), '#202020', 24);
      assert.equal(stack.length, 0);
      if (row.mode === 'layout') {
        for (const token of row.glyphs) assert.ok(tokens.join('').includes(token), row.id);
        if (row.features.includes('fraction')) assert.ok(rules > 0);
        if (row.features.includes('root')) assert.ok(roots > 0);
      } else assert.equal(tokens.length + rules + roots, 0);
    }
  }
});

test('dark-on-dark and light-on-light board formulas have an outline without mutating the requested ink', async () => {
  const core = new URL('../harmony/core/src/main/ets/assistant/FormulaLayout.ts', import.meta.url);
  const { formulaOutline, paintFormula } = await loadAdapter(
    new URL('../harmony/controls/src/main/ets/FormulaPainter.ets', import.meta.url),
    { '@inkcanvas/core': 'export { FormulaMarkKind } from ' + JSON.stringify(core.href) });
  const paper = '#FF1F3B2C';
  const ink = '#FF101828';
  const edge = formulaOutline(ink, paper);
  assert.equal(edge, '#FFFFFFFF');
  assert.equal(formulaOutline('#FFFFFF', '#FFFAFAFA'), '#FF101828');
  assert.equal(formulaOutline('#FFF8FAFF', paper), '');
  assert.equal(formulaOutline('#00101828', paper), '');
  assert.equal(formulaOutline('#FF101828', ''), '');
  const strokes = [], glyphs = [], rules = [], roots = [];
  const canvas = {
    width: 280, height: 118, clearRect() {}, save() {}, restore() {}, translate() {}, scale() {},
    beginPath() {}, moveTo() {}, lineTo() {}, stroke() { roots.push(this.strokeStyle); },
    strokeText(v) { strokes.push([this.strokeStyle, v]); }, fillText(v) { glyphs.push([this.fillStyle, v]); },
    fillRect() { rules.push(this.fillStyle); }
  };
  paintFormula(canvas, layout('\\left(\\frac{a}{\\sqrt{x}}\\right)'), ink, 24, edge);
  assert.deepEqual(strokes, ['(', 'a', 'x', ')'].map(x => [edge, x]));
  assert.deepEqual(glyphs, ['(', 'a', 'x', ')'].map(x => [ink, x]));
  assert.deepEqual(rules, [edge, edge, ink, ink]);
  assert.deepEqual(roots, [edge, ink]);
});

test('incomplete and malformed streamed input remains bounded and preserves unsupported source', () => {
  const pieces = ['{', '}', '\\frac', '\\text', '\\sqrt', '\\left(', '\\right)', '^', '_', 'x', '总',
    '\\alpha', '\\unknown', '[]', '\\\\', '&', '\\begin{array}', '\\end{array}', '\\$', '𝕩', ' '];
  let state = 271828;
  for (let i = 0; i < 600; i++) {
    let value = '';
    for (let j = 0; j < (i % 83) + 1; j++) {
      state = (1664525 * state + 1013904223) >>> 0;
      value += pieces[state % pieces.length];
    }
    const box = layoutFormula(value);
    assert.ok(Number.isFinite(box.Width) && Number.isFinite(box.Height));
    assert.ok(box.Width > 0 && box.Height > 0 && box.Marks.length <= FORMULA_MAX_NODES * 3);
    if (box.Mode !== 'layout') assert.equal(box.Plain, value);
  }
});
