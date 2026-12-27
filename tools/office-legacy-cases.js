// Isolated Chromium only. The worker uses the normal resource URLs and renderer CSP.
// Inject failures at message boundaries, without modifying the packaged converter.
(async () => {
  'use strict';
  const report = { browser: navigator.userAgent, passed: [] };
  const api = window.courseware;
  const assert = (value, why) => { if (!value) throw new Error(why); };
  const original = { Worker, setTimeout: setTimeout.bind(window), fetch: fetch.bind(window) };
  const pause = ms => new Promise(resolve => original.setTimeout(resolve, ms));
  const faults = [];
  addEventListener('error', event => faults.push(event.message));
  addEventListener('unhandledrejection', event => faults.push(String(event.reason)));
  addEventListener('securitypolicyviolation', event => faults.push('CSP ' + event.violatedDirective));
  let mode, starts = 0, stopped = 0, submitted = 0;
  class ObservedWorker extends original.Worker {
    constructor(url) {
      assert(url === new URL('legacy-office.js', document.baseURI).href, 'Unexpected worker resource');
      super(url);
      starts++;
    }
    postMessage(payload, transfer) {
      if (payload.kind) {
        submitted++;
        if (mode === 'hang') return;
        if (mode === 'abort') {
          this.dispatchEvent(new ErrorEvent('error', { cancelable: true, message: 'Simulated runtime trap' }));
          return;
        }
      }
      return super.postMessage(payload, transfer);
    }
    terminate() { ++stopped; return super.terminate(); }
  }
  window.Worker = ObservedWorker;
  async function check(name, run) {
    try { await run(); report.passed.push(name); }
    catch (error) { report.error = (report.error || '') + '\n' + name + '\n' + (error.stack ?? error); }
    finally {
      mode = null;
      window.fetch = original.fetch;
      window.setTimeout = original.setTimeout;
      api.close();
    }
  }
  async function load(name) {
    const response = await fetch('office/' + name);
    assert(response.ok, 'Missing synthetic fixture ' + name);
    return new Uint8Array(await response.arrayBuffer());
  }
  function send(bytes) {
    assert(api.begin(bytes.length), 'File length');
    for (let at = 0; at < bytes.length; at += 16384) {
      assert(api.append(btoa(String.fromCharCode(...bytes.subarray(at, at + 16384)))), 'File transfer');
    }
  }
  async function until(condition) {
    for (let i = 0; i < 1000; ++i) {
      if (condition()) return;
      await pause(10);
    }
    throw new Error('No response from renderer');
  }
  async function receive(id) {
    await until(() => api.status(id));
    if (api.status(id) !== 'ok') throw new Error(api.status(id));
    let data = '';
    for (;;) {
      const chunk = api.take(id, data.length, 131072);
      data += chunk;
      if (chunk.length < 131072) break;
    }
    api.clearResult();
    return JSON.parse(data);
  }
  async function open(kind, bytes) {
    send(bytes || await load((kind === 'doc' ? 'word-basic.doc' : 'slides-basic.ppt')));
    const [count, index, frame] = await receive(api.open(kind, 0));
    assert(count === 1 && index === 0 && frame[0].length > 2000, 'No first page');
    api.commit();
  }
  async function reject(kind, bytes, expected) {
    send(bytes);
    const id = api.open(kind, 0);
    await until(() => api.status(id));
    const status = api.status(id);
    api.discard();
    assert(status.startsWith('error:') && (!expected || status.includes(expected)), 'Unexpected status ' + status);
  }
  function damaged() {
    const bytes = new Uint8Array(512);
    bytes.set([208, 207, 17, 224, 161, 177, 26, 225]);
    return bytes;
  }
  await check('DOC, PPT, PPS and an attachment use one converter on the allowlisted worker URL', async () => {
    await open('doc');
    await open('ppt');
    await open('pps');
    send(await load('word-basic.doc'));
    const text = await receive(api.attachmentText('doc'));
    assert(text.includes('Local document'), 'Missing attachment text');
    assert(starts === 1 && stopped === 0 && submitted === 4, 'Runtime not reused');
  });
  await check('A rejected OLE file preserves the edited Word document and its current page', async () => {
    await open('doc');
    const marker = 'Keep this paragraph after a failed conversion';
    await receive(api.replaceParagraph(0, marker, 0));
    api.commit();
    const xml = await receive(api.wordXml());
    const frame = await receive(api.page(0, 0, 420));
    await reject('ppt', damaged());
    assert(await receive(api.wordXml()) === xml && xml.includes(marker), 'Lost committed edits');
    assert((await receive(api.page(0, 0, 420)))[0] === frame[0], 'Lost committed image');
    await open('doc');
    await open('ppt');
  });
  await check('An aborted runtime is released and subsequent DOC and PPT still render', async () => {
    const before = stopped;
    mode = 'abort';
    await reject('ppt', await load('slides-basic.ppt'));
    mode = null;
    assert(stopped === before + 1, 'Runtime not terminated');
    await open('doc');
    await open('ppt');
  });
  await check('Cancelling a busy worker cannot replace the active page', async () => {
    await open('doc');
    const before = stopped;
    const sent = submitted;
    mode = 'hang';
    send(await load('slides-basic.ppt'));
    api.open('ppt', 0);
    await until(() => submitted > sent);
    api.discard();
    await until(() => stopped > before);
    mode = null;
    assert((await receive(api.textPage(0))).join(' ').includes('Local document'), 'Active page lost');
    await open('ppt');
  });
  await check('An unresponsive conversion times out without resubmission on the UI thread', async () => {
    const before = stopped;
    const data = await load('word-basic.doc');
    mode = 'hang';
    // Exercise the production timeout handler using a shorter test clock on an already warm worker.
    window.setTimeout = (fn, ms, ...args) => original.setTimeout(fn, ms === 18000 ? 180 : ms, ...args);
    await reject('doc', data, '超时');
    mode = null;
    window.setTimeout = original.setTimeout;
    assert(stopped === before + 1, 'Timed-out runtime retained');
    await open('doc');
    await open('ppt');
  });
  await check('Invalid data and disguised OOXML bypass the worker while RTF converts locally', async () => {
    const sent = submitted;
    await reject('doc', new Uint8Array([1, 2, 3, 4]));
    await open('doc', await load('word-basic.docx'));
    await open('ppt', await load('slides-basic.pptx'));
    assert(submitted === sent, 'Unnecessary converter invocation');
    await open('doc', new TextEncoder().encode('{\\rtf1\\ansi A local RTF file\\par}'));
    assert((await receive(api.textPage(0))).join(' ').includes('local RTF file'), 'RTF content');
  });
  await check('Idle release frees the WebAssembly runtime', async () => {
    const before = stopped;
    window.setTimeout = (fn, ms, ...args) => original.setTimeout(fn, ms === 45000 ? 90 : ms, ...args);
    await open('ppt');
    await until(() => stopped > before);
    assert(stopped === starts, 'Leaked worker');
  });
  await check('A WebView without workers can retry a missing asset and open valid files after a bad file', async () => {
    window.Worker = undefined;
    const before = starts;
    let attempts = 0;
    window.fetch = (url, init) => {
      if (url === 'x2t.wasm.gz' && ++attempts === 1) return Promise.resolve(new Response(null, { status: 503 }));
      return original.fetch(url, init);
    };
    await reject('doc', await load('word-basic.doc'));
    await open('doc');
    await reject('ppt', damaged());
    await open('ppt');
    await open('doc');
    assert(starts === before && attempts === 2, 'Fallback did not reuse the local runtime');
  });
  window.Worker = original.Worker;
  await check('No CSP violation, unhandled rejection or global redeclaration', () => {
    assert(!faults.length, faults.join(', '));
  });
  await fetch('report', { method: 'POST', body: JSON.stringify(report) });
})();
