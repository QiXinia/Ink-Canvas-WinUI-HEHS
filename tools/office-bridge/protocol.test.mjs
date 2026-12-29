// No browser, network, phone, emulator or SDK required.
import test from 'node:test';
import assert from 'node:assert/strict';
import contract from '../../shared/courseware/contract.json' with { type: 'json' };
import { parseCall } from './protocol.mjs';
import { ResourceSet, readResource } from './host.mjs';

test('accept the fixed ArkWeb and WebView probes and platform argument encodings', () => {
  for (const probe of ['!!window.courseware', "!!window.courseware && typeof window.courseware.open === 'function'"])
    assert.deepEqual(parseCall(probe), { method: 'ready', args: [] });
  for (const kind of Object.keys(contract.types))
    assert.deepEqual(parseCall('courseware.open("' + kind + '",0)'), { method: 'open', args: [kind, 0] });
  for (const probe of ["courseware.pdfInk('readPages')", 'window.courseware.pdfInk("readPages")'])
    assert.deepEqual(parseCall(probe), { method: 'pdfInk', args: ['readPages'] });
  assert.deepEqual(parseCall('window.courseware.page(999,2147483647,256)').args, [999, 2147483647, 256]);
  assert.deepEqual(parseCall('courseware.page(0,2147483647,1800)').args, [0, 2147483647, 1800]);
  assert.deepEqual(parseCall('courseware.stripPdfInk([1,0])').args, [[1, 0]]);
  const literal = '中文 🌱"\\"); courseware.close(); // 🔍 \n';
  assert.deepEqual(parseCall('courseware.findText(' + JSON.stringify(literal) + ',0,1)').args, [literal, 0, 1]);
});

test('board PDF operations accept only bounded page lists, budgets and clockwise quarter turns', () => {
  for (const valid of [
    "courseware.pdfInk('prepareBoardPages',[0,1999])", 'courseware.pdfInk("validateBoardPage",[])',
    'courseware.takeBoardPdfPage(0,25165824)', 'courseware.takeBoardPdfPage(1999,12640,3)'
  ]) assert.ok(parseCall(valid).method);
  for (const invalid of [
    "courseware.pdfInk('prepareBoardPages',[])", "courseware.pdfInk('prepareBoardPages',[2000])",
    'courseware.pdfInk("validateBoardPage",[1])', 'courseware.takeBoardPdfPage(-1,10)',
    'courseware.takeBoardPdfPage(2000,20)', 'courseware.takeBoardPdfPage(0,25165825)',
    'courseware.takeBoardPdfPage(1,0)', 'courseware.takeBoardPdfPage(1,1000,4)',
    'courseware.takeBoardPdfPage(0,512,"1")'
  ]) assert.throws(() => parseCall(invalid));
});

test('reject other expressions, chained calls, unknown methods and out-of-contract payloads', () => {
  for (const invalid of [
    null, {}, [], '', 'window.location', '!!window.courseware || true', 'courseware.__proto__()',
    'window.courseware.constructor("test")', 'courseware["close"]()', 'courseware.close.call(null)',
    'courseware.close();courseware.open("doc",0)', 'courseware.close()//', 'courseware.close(1)',
    'courseware.readUink(true)', 'courseware.scanImage(false)', 'courseware.findText(alert(1),0,1)',
    'courseware.findText({},0,1)', 'courseware.findText("x",0,17)', 'courseware.findText("x",-1,1)',
    'courseware.open("../test.doc",0)', 'courseware.open("pdf",0)', 'courseware.open("doc",1e999)',
    'courseware.page(0,0,99999)', 'courseware.page(0,0,-1)', 'courseware.page(0,0,0)',
    'courseware.page(0.5,0)', 'courseware.page(1000,0)', 'courseware.append("../../")',
    'courseware.append("AAAA===")', 'courseware.begin(0)', 'courseware.begin(50331649)',
    'courseware.take(1,0,196609)', 'courseware.pdfInk("stage")', "courseware.pdfInk('readPages',0)",
    'courseware.stripPdfInk([1,-1])', 'courseware.stripPdfInk({"__proto__":[]})', 'x'.repeat(380001)
  ]) assert.throws(() => parseCall(invalid));
});

test('require every allowlisted resource exactly once with matching MIME and bytes', () => {
  for (const path of ['../renderer.js', '../x.html', 'renderer.html?x=1', 'relay.js', 'file:///renderer.js'])
    assert.throws(() => readResource(path));
  const files = new ResourceSet();
  assert.throws(() => ResourceSet.verified({}));
  assert.throws(() => ResourceSet.verified(files), /Incomplete/);
  const html = readResource('renderer.html');
  assert.throws(() => files.add('renderer.html', 'text/javascript', html));
  assert.throws(() => files.add('renderer.html', 'text/html', html.subarray(1)));
  for (const [mime, names] of Object.entries(contract.resources))
    for (const name of names) files.add(name, mime, readResource(name));
  assert.throws(() => files.add('renderer.html', 'text/html', html));
  const served = ResourceSet.verified(files);
  assert.ok(served.get('renderer.html').bytes.toString().includes('<script src="relay.js"></script>'));
  served.get('renderer.js').bytes.fill(0);
  assert.ok(ResourceSet.verified(files).get('renderer.js').bytes.equals(readResource('renderer.js')));
});
