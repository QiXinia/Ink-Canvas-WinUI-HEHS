// Exercise ArkTS loading and the negative paths without a browser or device.
import test from 'node:test';
import assert from 'node:assert/strict';
import { ResourceSet } from '../office-bridge/host.mjs';
import { parseCall } from '../office-bridge/protocol.mjs';
import { loadProduction, sourceDigest } from './load.mjs';
import { context, ensureClosed, fileIo, intercept, stageInput } from './kits.mjs';

const production = await loadProduction();

test('the production ArkWeb interceptor supplies the exact shared resources', () => {
  const resources = intercept(production.officeRendererResource, production.OFFICE_RENDERER_URL);
  const assets = ResourceSet.verified(resources);
  assert.ok(assets.has('renderer.html') && assets.has('x2t.wasm.gz'));
  assert.match(sourceDigest(), /^[0-9a-f]{64}$/);
});

test('short file reads abort the production transfer before open and release the handle', async () => {
  const methods = [];
  context({
    async invoke(source) {
      const { method, args } = parseCall(source);
      methods.push(method);
      if (method === 'begin') assert.deepEqual(args, [3]);
      if (method === 'append') assert.deepEqual(args, ['UEs=']);
      return true;
    }
  }, { rows: [], files: {} });
  const source = new production.OfficePageSource();
  const path = stageInput(0, [80, 75], true);
  await assert.rejects(source.open(path, 'docx', 0), /readIncomplete/);
  await assert.rejects(source.commit(), /requestNotSubmitted/);
  await source.discard();
  assert.deepEqual(methods, ['ready', 'begin', 'append', 'discard']);
  fileIo.unlinkSync(path);
  ensureClosed();
});

test('file handles never open a user path, unregistered name or URL', async () => {
  for (const name of ['/cache/probe-1-10.bin', '../x', '/cache/../x', 'file:///some.doc', 'https://other.invalid/'])
    await assert.rejects(fileIo.open(name, fileIo.OpenMode.READ_ONLY));
  ensureClosed();
});

test('closing a document cancels queued thumbnail requests before reaching the viewer', async () => {
  const methods = [];
  context({
    async invoke(source) {
      const { method } = parseCall(source);
      methods.push(method);
      if (method === 'page') return 1;
      if (method === 'status') return 'error:stale render reached the viewer';
      return true;
    }
  }, { rows: [], files: {} });
  const source = new production.OfficePageSource();
  const thumbnail = source.thumbnail(0);
  const rejected = assert.rejects(thumbnail, /requestNotSubmitted/);
  await source.close();
  await rejected;
  assert.deepEqual(methods, ['close']);
  ensureClosed();
});

test('an in-flight page bitmap is released if switching retires its document', async () => {
  context({ async invoke() { return true; } }, { rows: [], files: {} });
  const source = new production.OfficePageSource();
  const started = Promise.withResolvers();
  const complete = Promise.withResolvers();
  let released = 0;
  source.renderPage = async () => {
    started.resolve();
    await complete.promise;
    return { bitmap: { release() { released++; } } };
  };
  const page = source.render(0);
  const rejected = assert.rejects(page, /requestNotSubmitted/);
  await started.promise;
  const closing = source.close();
  complete.resolve();
  await Promise.all([closing, rejected]);
  assert.equal(released, 1);
  ensureClosed();
});
