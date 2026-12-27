import { readFileSync } from 'node:fs';
import test from 'node:test';
import assert from 'node:assert/strict';
import { parseIncomingFile, incomingFileLabel } from '../harmony/entry/src/main/ets/pages/IncomingCourseware.ts';

const contract = JSON.parse(readFileSync(new URL('../shared/courseware/contract.json', import.meta.url)));
const action = 'ohos.want.action.viewData';
const own = 'hehs.inkcanvas.qiqi';
const grant = (uri, type = '', flags = 1, name = action) => parseIncomingFile(name, uri, type, flags, own);
const base = 'file://docs/storage/Users/currentUser/Download/';

test('HarmonyOS FileOpen accepts the seven shared types and retains the original read grant', () => {
  for (const [format, utd] of Object.entries(contract.fileOpenTypes)) {
    const uri = base + encodeURIComponent('课堂 #42 + 1.' + format.toUpperCase());
    assert.deepEqual(grant(uri, utd, 3), { uri, format });
    assert.deepEqual(grant(uri), { uri, format });
    const opaque = 'file://com.example.app/storage/42';
    assert.deepEqual(grant(opaque, utd), { uri: opaque, format });
    assert.equal(grant(opaque, (contract.types[format] ?? 'application/pdf') + '; charset=utf-8').format,
      format === 'pps' ? 'ppt' : format);
  }
  assert.equal(grant(base + 'P%2EPpS', contract.types.ppt).format, 'pps');
});

test('the pending-open banner shows just the decoded filename, with no path or direction overrides', () => {
  const label = file => incomingFileLabel(JSON.stringify(grant(base + encodeURIComponent(file))));
  assert.equal(label('课堂 #42 + 1.PPTX'), '课堂 #42 + 1.PPTX');
  assert.equal(label('a\u202e\u000b.doc'), '');
  assert.equal(label('a\u202e\u2028.pdf'), 'a.pdf');
  assert.ok(label('中'.repeat(300) + '.ppt').endsWith('.ppt'));
  assert.equal(incomingFileLabel(JSON.stringify(grant(base + '42', 'application/pdf'))), '42.pdf');
  for (const payload of ['null', '', '{', '{}']) assert.equal(incomingFileLabel(payload), '');
});

test('FileOpen rejects unsupported, in-app and malformed locations and requires a read grant', () => {
  for (const flags of [0, 2, 4, 0x100]) assert.equal(grant(base + '1.doc', '', flags), null);
  assert.equal(grant(base + '1.ppt', '', 1, 'ohos.want.action.home'), null);
  for (const uri of [
    'https://example.org/1.pptx', 'file:///data/1.pptx', 'data:text/plain,doc', 'file://a@b/1.ppt',
    'file://' + own.toUpperCase() + '/data/1.docx', 'file://docs/', base + 'a.docx.exe',
    base + 'x%2Fy.doc', base + 'x%5cy.docx', base + 'bad%1.doc', base + 'a%00.doc',
    base + 'a.doc?target=1.doc', base + 'a.doc#1.doc', base + 'a//b.ppt',
    base + '%2e%2E/1.pps', base + '../1.pps', base + './1.docx', base + '.pdf', base + 'a'.repeat(8192)
  ]) assert.equal(grant(uri, 'application/pdf'), null);
  assert.equal(grant(base + '42', 'text/plain'), null);
});
