// Browser-only probes on the shared renderer. Text, pictures and font data never enter the report.
(async () => {
  'use strict';
  const { api, receive, assert } = drawingChecks;
  const { density, covered, textScore } = officeComparison;
  const now = () => performance.now();
  const ms = start => Math.round((now() - start) * 10) / 10;
  const clean = text => text.normalize('NFKC').toLowerCase().replace(/[^\p{L}\p{N}]/gu, '');
  const json = async path => (await fetch(path)).json();
  const report = { browser: navigator.userAgent, rows: [] };
  const style = () => document.head.appendChild(document.createElement('style'));
  const bindings = style(), policy = style();
  // Wait for applyFontStacks() to resolve inline styles and inherited theme
  // faces. The measure tree is attached and its font stacks are written in
  // the same JS task, before the renderer yields to image/font loading.
  const selector = 'section.docx[data-font-audit]';
  const mounted = new MutationObserver(records => {
    if (!policy.textContent) return;
    for (const record of records) for (const root of record.addedNodes) {
      if (root.nodeType !== Node.ELEMENT_NODE) continue;
      for (const sheet of root.querySelectorAll('section.docx')) sheet.dataset.fontAudit = '1';
    }
  });
  mounted.observe(document.body, { childList: true });
  const urls = [];
  const references = new Map(), baseline = new Map();
  let measuring;
  for (const [host, key, output] of [[window, 'convertLegacyOffice', 'conversionMs'], [officeWord, 'load', 'wordLoadMs']]) {
    const original = host[key];
    host[key] = async (...args) => {
      const start = now();
      try { return await original(...args); }
      finally { measuring[output] = ms(start); }
    };
  }

  async function install(fonts) {
    const rules = await Promise.all(fonts.map(async f => {
      const response = await fetch('fonts/' + f.name);
      assert(response.ok, 'Missing font ' + f.name);
      const url = URL.createObjectURL(await response.blob());
      urls.push(url);
      return '@font-face{font-family:Test' + f.family + ';font-weight:' + f.weight + ';src:url("' + url + '")}';
    }));
    bindings.textContent = rules.join('\n');
    for (const f of fonts) {
      const loaded = await document.fonts.load(f.weight + ' 16px Test' + f.family);
      assert(loaded.length > 0 && loaded.every(face => face.status === 'loaded'), 'Font did not load ' + f.name);
    }
    await document.fonts.ready;
  }

  function select(scenario) {
    const sans = scenario === 'fira-han' ? 'TestOpenLatin, TestThai, TestOpenCjk, TestCjkSans' :
      'TestAndroidSans, TestThai, TestCjkSans';
    policy.textContent = scenario === 'native' ? '' :
      selector + ',' + selector + ' *{font-family:' + sans + ', sans-serif!important}';
    if (scenario === 'android-roles') {
      // Preserve common inline serif declarations. This is a stress profile, not an OEM font resolver.
      const tokens = ['Times', 'Garamond', 'Cambria', 'Georgia', 'Mincho', '明朝', 'SimSun', '宋体', 'TestAndroidSerif'];
      const selectors = tokens.map(t => selector + ' [style*="' + t + '" i]').join(',');
      policy.textContent += selectors + '{font-family: TestAndroidSerif, TestThai, TestCjkSerif, serif!important}';
    }
  }

  async function probeGlyphs() {
    // Probe distinct letters and digits under the measured font families, not raw sentences.
    const group = new Map();
    for (const node of document.querySelectorAll('#word section.docx span')) {
      if (!node.getClientRects().length) continue;
      const chars = [...node.childNodes].filter(n => n.nodeType === 3).flatMap(n => n.data.match(/[\p{L}\p{N}]/gu) ?? []);
      if (!chars.length) continue;
      const css = getComputedStyle(node);
      const key = css.fontWeight + ' 16px ' + css.fontFamily;
      if (!group.has(key)) group.set(key, new Set());
      for (const c of chars) group.get(key).add(c);
    }
    const holder = document.createElement('div');
    holder.id = 'font-audit';
    holder.style.cssText = 'position:fixed;left:0;top:0;opacity:0;pointer-events:none';
    for (const [key, chars] of group) {
      const slot = holder.appendChild(document.createElement('span'));
      slot.style.font = key;
      slot.textContent = [...chars].join('');
    }
    document.body.append(holder);
    try { await document.fonts.ready; return await json('probe'); }
    finally { holder.remove(); }
  }

  async function start(doc) {
    const response = await fetch('office/' + doc.name);
    assert(response.ok, 'Missing ' + doc.name);
    const bytes = new Uint8Array(await response.arrayBuffer());
    const first = now();
    assert(api.begin(bytes.length), 'Staging failed');
    for (let i = 0; i < bytes.length; i += 16384)
      assert(api.append(btoa(String.fromCharCode(...bytes.subarray(i, i + 16384)))), 'Transfer failed');
    const [count, , frame] = await receive(api.open(doc.name.split('.').at(-1), 0));
    api.commit();
    measuring.firstMs = ms(first);
    return { count, frame };
  }

  async function compare(page, frame) {
    if (!references.has(page.image)) {
      const source = await createImageBitmap(await (await fetch('office/' + page.image)).blob());
      try { references.set(page.image, density(source)); }
      finally { source.close(); }
    }
    const bytes = Uint8Array.from(atob(frame[0]), c => c.charCodeAt(0));
    const image = await createImageBitmap(new Blob([bytes], { type: 'image/jpeg' }));
    try {
      const a = references.get(page.image), b = density(image);
      const recall = covered(a, b), precision = covered(b, a);
      return { layout: 2 * recall * precision / Math.max(.00001, recall + precision),
        aspectError: Math.abs(1 - image.width / image.height / page.aspect) };
    } finally { image.close(); }
  }

  // Compare the same unsplit paragraph in the same document. Skip duplicate
  // source IDs (repeated table heads and split fragments) and changed text.
  const nativeAnchors = new Map();
  function compareAnchors(name, profile) {
    const current = new Map();
    for (const [page, sheet] of [...document.querySelectorAll('#word section.docx')].entries()) {
      const box = sheet.getBoundingClientRect();
      for (const p of sheet.querySelectorAll('article p[data-office-source]')) {
        const key = p.dataset.officeSource;
        if (current.has(key)) { current.set(key, null); continue; }
        current.set(key, null);
        if (!p.getClientRects().length) continue;
        const walk = document.createTreeWalker(p, NodeFilter.SHOW_TEXT);
        const range = document.createRange();
        while (walk.nextNode()) {
          const n = walk.currentNode;
          const glyph = /[\p{L}\p{N}]/u.exec(n.data);
          if (!glyph || n.parentElement.closest('p') !== p) continue;
          range.setStart(n, glyph.index);
          range.setEnd(n, glyph.index + glyph[0].length);
          const b = range.getBoundingClientRect();
          if (!b.width || !b.height) continue;
          current.set(key, { page, text: clean(p.textContent), aspect: box.width / box.height,
            x: (b.left - box.left) / box.width, y: (b.top - box.top) / box.height });
          break;
        }
      }
    }
    if (profile === 'native') nativeAnchors.set(name, current);
    const original = nativeAnchors.get(name);
    const distances = [];
    let moved = 0;
    for (const [id, anchor] of current) {
      const ref = original.get(id);
      if (!anchor || !ref || ref.text !== anchor.text) continue;
      if (ref.page !== anchor.page) moved++;
      else distances.push(Math.hypot((ref.x - anchor.x) * ref.aspect, ref.y - anchor.y));
    }
    distances.sort((a, b) => a - b);
    const percentile = q => distances.length ? distances[Math.ceil(q * distances.length) - 1] : null;
    return { matched: distances.length + moved, moved, median: percentile(.5), p90: percentile(.9), max: percentile(1) };
  }

  async function inspect(doc, scenario, pass) {
    const row = measuring = { name: doc.name, scenario, pass, expected: doc.pages.length, pages: [] };
    const { count, frame } = await start(doc);
    if (scenario !== 'native') assert(document.querySelectorAll('#word ' + selector).length === count,
      'Font override missing from one or more measured pages');
    row.count = count;
    const actual = [];
    if (scenario === 'native') baseline.set(doc.name, actual);
    const original = baseline.get(doc.name);
    let boundary = 0;
    for (let p = 0; p < Math.max(count, doc.pages.length, original.length); p++) {
      const ref = doc.pages[p];
      const page = { index: p + 1, expected: ref ? clean(ref.text).length : null };
      if (p < count) {
        const start = now();
        const picture = p ? await receive(api.page(p, 0)) : frame;
        if (p) page.turnMs = ms(start);
        const value = clean((await receive(api.textPage(p))).join(' '));
        actual.push(value);
        page.length = value.length;
        if (ref) {
          page.recall = textScore(ref.text, value);
          Object.assign(page, await compare(ref, picture));
        }
      }
      page.changed = original[p] !== actual[p];
      boundary += (actual[p]?.length ?? 0) - (original[p]?.length ?? 0);
      page.boundaryDelta = boundary;
      row.pages.push(page);
    }
    const all = actual.join('');
    row.length = all.length;
    row.recall = textScore(doc.pages.map(p => p.text).join(''), all);
    row.sameTextAsNative = all === original.join('');
    row.anchors = compareAnchors(doc.name, scenario);
    row.glyphs = await probeGlyphs();
    if (scenario !== 'native') assert(Object.keys(row.glyphs).some(k => k.startsWith('audit/')), 'No custom glyphs ' + doc.name);
    return row;
  }

  try {
    const { docs, runs, scenarios, info, synthetic } = await json('setup');
    const before = now();
    await install(info);
    report.preloadMs = ms(before);
    if (synthetic) {
      measuring = {};
      report.cases = await window.runFontCases(select);
    }
    report.startup = [];
    for (const ext of ['.doc', '.docx']) {
      const sample = docs.find(doc => doc.name.endsWith(ext));
      if (!sample) continue;
      measuring = { name: sample.name };
      try { await start(sample); report.startup.push(measuring); }
      finally { api.close(); }
    }
    for (let pass = 1; pass <= runs; pass++) {
      const order = pass % 2 ? scenarios : ['native', ...scenarios.slice(1).reverse()];
      for (const scenario of order) {
        select(scenario);
        for (const doc of docs) {
          try { report.rows.push(await inspect(doc, scenario, pass)); }
          finally { api.close(); }
        }
      }
    }
  } catch (error) { report.error = String(error.stack ?? error); }
  finally { mounted.disconnect(); urls.forEach(url => URL.revokeObjectURL(url)); }
  await fetch('report', { method: 'POST', body: JSON.stringify(report) });
})();
