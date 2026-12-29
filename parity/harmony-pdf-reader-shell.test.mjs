import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { documentViewport } from '../harmony/controls/src/main/ets/MobileLayout.ts';
import { PdfReadingLayout } from '../harmony/entry/src/main/ets/pages/PdfReadingLayout.ts';

const index = readFileSync(new URL('../harmony/entry/src/main/ets/pages/Index.ets', import.meta.url), 'utf8');

test('Harmony clips single and continuous PDF layers to the measured content window independently of zoom', () => {
  const shellStart = index.indexOf('// Keep the share/export surface free');
  const shellEnd = index.indexOf(".id('visibleCanvas')", shellStart);
  const shell = index.slice(shellStart, shellEnd);
  assert.ok(shell.includes('Image(this.coursewarePage)'));
  assert.ok(shell.includes('ForEach(this.pdfReadingImages'));
  assert.ok(shell.includes('ForEach(this.pdfHighlights'));
  assert.ok(shell.includes('InkCanvasSurface('));
  const property = /\.height\('100%'\)\s+\.clip\(([^\n]+)\)\s*$/.exec(shell);
  assert.ok(property, 'all four surfaces share the outer content-window clip');
  const clips = new Function('return function () { return ' + property[1] + '; };')();
  const pages = new PdfReadingLayout([[1000, 1350], [1000, 1150]], 1, false, 20);
  for (const [width, height] of [[320, 660], [500, 320], [1024, 680], [680, 1024]]) {
    const viewport = documentViewport(width, height, false, false, false);
    for (const reading of [0, 1]) {
      const box = reading ? pages.pages[0] : { Left: 0, Top: 0, Right: 1000, Bottom: 1350 };
      const fit = Math.min(viewport.width / (box.Right - box.Left), viewport.height / (box.Bottom - box.Top));
      const at = zoom => viewport.centerY + (box.Top - box.Bottom) * zoom * fit / 2;
      assert.ok(at(.85) >= 0);
      assert.ok(at(3) < 0);
      for (const zoom of [.85, 3]) {
        assert.equal(clips.call({ mode: 'courseware', coursewareKind: 'pdf', pdfReadingMode: reading, pdfZoom: zoom }), true);
      }
    }
  }
  assert.equal(clips.call({ mode: 'board', coursewareKind: 'pdf' }), false);
  assert.equal(clips.call({ mode: 'courseware', coursewareKind: 'pptx' }), false);
});

test('Harmony annotated and organized PDF saves provide a default PDF name and use the confirmed URI', async () => {
  const begin = index.indexOf('      const base = this.coursewareName.replace(/\\.pdf$/i');
  const end = index.indexOf('      this.pdfOrganizerOpen = false;', begin);
  assert.ok(begin >= 0 && end > begin);
  const displayed = [];
  const destinations = [];
  const context = {};
  const options = { DocumentViewPicker: class {
    constructor(value) { assert.equal(value, context); }
    async save(value) { displayed.push(value); return displayed.length < 3 ? ['user-chosen.pdf'] : []; }
  } };
  const t = key => ({
    'modules.pdf.document.annotationSuffix': '-注释',
    'modules.other.visualizer.export.pdfType': 'PDF|文档'
  })[key];
  const copy = (...args) => destinations.push(args);
  const invoke = new Function('picker', 'context', 't', 'copyDocumentFile',
    'return async function (order, target) {\n' + index.slice(begin, end) + '\nreturn true; };')(options, context, t, copy);
  const shell = { coursewareName: '教材.PDF', originalDocument: 'original.pdf' };
  assert.equal(await invoke.call(shell, null, 'temporary.pdf'), true);
  assert.equal(await invoke.call(shell, [0], 'temporary.pdf'), true);
  assert.equal(await invoke.call(shell, null, 'temporary.pdf'), false);
  assert.deepEqual(displayed.slice(0, 2), [
    { newFileNames: ['教材-注释.pdf'], fileSuffixChoices: ['PDF 文档|.pdf'] },
    { newFileNames: ['教材-InkCanvas.pdf'], fileSuffixChoices: ['PDF 文档|.pdf'] }
  ]);
  assert.deepEqual(destinations, Array.from({ length: 2 }, () => ['temporary.pdf', 'user-chosen.pdf', 'original.pdf']));
});
