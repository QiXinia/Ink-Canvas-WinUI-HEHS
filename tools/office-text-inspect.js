// Loaded only by the isolated test harness. Diagnostic counts do not participate in scoring.
// Reports contain counts without the document text. The opt-in paired image check stores
// local renderings in an ignored subdirectory, separately from the official check.
(async () => {
  'use strict';
  const { api, assert, receive, report, all } = drawingChecks;
  const prefix = document.currentScript.dataset.prefix;
  const images = document.currentScript.dataset.images === '1';
  const { density, covered, textScore } = officeComparison;
  const normalize = value => value.normalize('NFKC').toLowerCase().replace(/[^\p{L}\p{N}]/gu, '');
  const charCount = value => normalize(value).length;
  const text = node => all(node, 't').map(run => run.textContent).join('');
  const round = n => Math.round(n * 10) / 10;
  const attributes = node => node ? Object.fromEntries([...node.attributes].filter(a =>
    a.value.length < 18 && /^[-+]?[0-9.]+$/.test(a.value)).map(a => [a.localName, +a.value])) : {};
  function pairs(value) {
    const result = new Map();
    for (let i = 1; i < value.length; i++) {
      const key = value.slice(i - 1, i + 1);
      result.set(key, 1 + (result.get(key) ?? 0));
    }
    return result;
  }
  function consume(bag, value) {
    let counted = 0;
    for (let i = 1; i < value.length; i++) {
      const key = value.slice(i - 1, i + 1);
      if (!bag.get(key)) continue;
      bag.set(key, bag.get(key) - 1);
      counted++;
    }
    return counted;
  }
  function ratio(original, actual) {
    if (original.length < 2) return Number(actual.includes(original));
    return consume(pairs(actual), original) / (original.length - 1);
  }
  // Compare the source XML, logical browser text and PDF text independently.
  // Exclude headers (e.g. dynamic page fields) from the first comparison.
  // Counts are evidence only, never a replacement for the frozen PDF score.
  function logicalText(xml, pages, reference) {
    const body = all(xml, 'body')[0];
    const source = normalize(all(body, 't').map(node => node.textContent).join(''));
    if (!/[\p{Script=Arabic}\p{Script=Hebrew}]/u.test(source)) return;
    const rendered = normalize(pages.flatMap(p =>
      [...p.querySelectorAll(':scope > article')].map(a => a.innerText)).join(''));
    const difference = new Map();
    for (const c of source) difference.set(c, (difference.get(c) || 0) + 1);
    for (const c of reference) difference.set(c, (difference.get(c) || 0) - 1);
    const loss = sign => [...difference.values()].reduce((n, v) => n + Math.max(0, v * sign), 0);
    return {
      source: source.length, rendered: rendered.length, exact: source === rendered,
      sourceRecall: ratio(source, rendered), referenceRecall: ratio(reference, source),
      onlySource: loss(1), onlyReference: loss(-1),
      arabicYeh: difference.get('\u064a') || 0, farsiYeh: difference.get('\u06cc') || 0,
      heh: difference.get('\u0647') || 0, hehDoachashmee: difference.get('\u06be') || 0
    };
  }
  function wordPage(element, groups) {
    const bounds = element.getBoundingClientRect();
    const css = getComputedStyle(element);
    const metrics = { height: round(bounds.height), padding: css.padding, blocks: [], tables: [], bodyLines: [] };
    const paragraphMetric = p => {
      const style = getComputedStyle(p);
      const run = getComputedStyle(p.querySelector('span') ?? p);
      const range = document.createRange();
      range.selectNodeContents(p);
      const lines = new Set([...range.getClientRects()].filter(r => r.width > 0)
        .map(rect => Math.round(rect.bottom / 4)));
      return [charCount(p.innerText ?? ''), round(p.getBoundingClientRect().height),
        round(parseFloat(style.lineHeight)), round(parseFloat(style.fontSize)), round(parseFloat(run.fontSize)),
        round(parseFloat(style.marginTop)), round(parseFloat(style.marginBottom)), lines.size,
        round(parseFloat(style.marginLeft)), round(parseFloat(style.marginRight)), round(parseFloat(style.textIndent)),
        round(parseFloat(run.letterSpacing)), round(p.getBoundingClientRect().width)];
    };
    for (const item of [...element.querySelectorAll(':scope > article > table')].slice(0, 8)) {
      const rect = item.getBoundingClientRect();
      const sizes = [...item.querySelectorAll('td p')].filter(p => p.innerText).slice(0, 12).map(paragraphMetric);
      const rows = [];
      if (prefix && item.rows.length < 150) for (const row of item.rows) {
        rows.push([...row.cells].slice(0, 24).map(cell => [
          round(cell.getBoundingClientRect().height), cell.rowSpan, [...cell.querySelectorAll(':scope > p')].slice(0,20).map(p => [
            +p.dataset.officeSource, ...paragraphMetric(p).slice(0, 5), [...p.querySelectorAll('span')].slice(0,8).map(span => {
              const cs = getComputedStyle(span);
              return [span.innerText.length, round(parseFloat(cs.fontSize)), round(parseFloat(cs.lineHeight)),
                round(span.getBoundingClientRect().height), cs.fontFamily.split(',')[0].slice(0,30)];
            })
          ])
        ]));
      }
      metrics.tables.push([round(rect.left - bounds.left), round(rect.width), sizes, rows]);
    }
    if (prefix) {
      metrics.tabLines = [...element.querySelectorAll(':scope > article > p')].slice(0, 80).flatMap((p, i) => {
        const tabs = p.querySelectorAll('[data-office-tab]');
        if (!tabs.length) return [];
        const line = p.getBoundingClientRect();
        const info = node => {
          const s = getComputedStyle(node), b = node.getBoundingClientRect();
          return [s.display, s.verticalAlign, parseFloat(s.fontSize), parseFloat(s.lineHeight),
            round(b.x - line.x), round(b.y - line.y), round(b.width), round(b.height)];
        };
        return [[i, +p.dataset.officeSource, info(p), ...[...tabs].slice(0, 10).map(tab => [info(tab.parentElement), info(tab)])]];
      });
      // Bound the diagnostics to geometry and styles. Do not copy object
      // payloads or original text into the inspection report.
      metrics.inlineBoxes = [...element.querySelectorAll(':scope > article > p')].slice(0, 80).flatMap((p, i) => {
        const top = p.getBoundingClientRect().top;
        const boxes = [...p.querySelectorAll('img,svg,[role=math],br')].slice(0, 12).map(o => {
          const chain = [];
          for (let item = o; item && item !== p && chain.length < 6; item = item.parentElement) {
            const style = getComputedStyle(item), box = item.getBoundingClientRect();
            chain.push([item.localName, style.display, style.verticalAlign, round(box.top - top), round(box.height),
              round(parseFloat(style.fontSize)), round(parseFloat(style.lineHeight))]);
          }
          return chain;
        });
        return boxes.length ? [[i, +p.dataset.officeSource, boxes]] : [];
      });
      metrics.bodyStyles = [...element.querySelectorAll(':scope > article > p')].slice(0, 64).map(p => {
        const s = getComputedStyle(p);
        const seen = new Set(), runs = [];
        for (const span of p.querySelectorAll('span')) {
          const rs = getComputedStyle(span);
          const info = [rs.fontFamily.split(',')[0].replaceAll('"','').slice(0,28), round(parseFloat(rs.fontSize)),
            span.style.fontSize, span.className.slice(0,28), span.style.letterSpacing];
          const key = info.join();
          if (!seen.has(key) && seen.size < 8) { runs.push(info); seen.add(key); }
        }
        return [p.className?.slice(0,28), p.style.fontSize, s.fontFamily.split(',')[0].replaceAll('"',''),
          s.textAlign, s.direction, runs];
      });
      metrics.flow = [...element.children].map(b => [b.tagName, round(b.getBoundingClientRect().top - bounds.top),
        round(b.getBoundingClientRect().height), getComputedStyle(b).margin]);
    }
    metrics.lineWidths = [...element.querySelectorAll(':scope > article > p')].slice(0,32).map(p => {
      const range = document.createRange();
      const scan = document.createTreeWalker(p, NodeFilter.SHOW_TEXT);
      const lines = new Map();
      while (scan.nextNode() && lines.size < 24) {
        range.selectNodeContents(scan.currentNode);
        for (const r of range.getClientRects()) {
          if (r.width < 1) continue;
          const y = Math.round(r.top + r.height / 2);
          const row = lines.get(y) ?? [Infinity, 0];
          lines.set(y, [Math.min(row[0], r.left), Math.max(row[1], r.right)]);
        }
      }
      return [...lines.values()].map(([l, r]) => [round(l - bounds.left), round(r - bounds.left)]);
    });
    metrics.bodyLines = [...element.querySelectorAll(':scope > article > p')].slice(0, 32).map(paragraphMetric);
    for (const [key, selector] of Object.entries({
      headers: ':scope > header, :scope > footer', notes: ':scope > ol', numbers: 'p[data-office-label] > span:first-child',
      repeatedRows: 'tr[data-repeat-header]', floating: 'article [style*="position: absolute"]'
    })) groups[key].push(...[...element.querySelectorAll(selector)].map(node => node.innerText ?? ''));
    for (const block of element.querySelectorAll(':scope > article > *')) {
      const rect = block.getBoundingClientRect();
      const missing = !!block.querySelector('svg, img');
      const row = [block.localName, round(rect.top - bounds.top), round(rect.height), charCount(block.innerText || '')];
      if (block.rows) {
        row.push([...block.rows].slice(0, 96).map(tr => [round(tr.getBoundingClientRect().height),
          charCount(tr.innerText), Math.max(0, ...[...tr.cells].map(c => c.rowSpan))]));
      } else if (missing) row.push('drawing');
      metrics.blocks.push(row);
      if (metrics.blocks.length === 160) break;
    }
    return metrics;
  }
  async function slideSources(zip, part, groups) {
    for (const [, rows] of officeCharts.rows(zip, part) ?? []) groups.charts.push(...rows);
    for (const [, rows] of officeMath.rows(zip, part) ?? []) groups.equations.push(...rows);
    for (const kind of ['slideLayout', 'slideMaster']) {
      const link = [...(await officeContent.relations(zip, part)).values()].find(item => item.type?.endsWith('/' + kind));
      if (!link || !zip.file(link.target)) break;
      part = link.target;
      const root = await officeContent.read(zip, part);
      if (root) groups.templates.push(...all(root, 'sp').filter(shape => !all(shape, 'ph').length).map(text));
    }
  }
  let word, slide, modelMetrics;
  const parse = window.docx.parseAsync;
  window.docx.parseAsync = async (...args) => {
    const doc = await parse(...args);
    const rows = [];
    const collect = node => {
      if (node.type === 'paragraph') rows.push(node);
      if (node.children) for (const c of node.children) collect(c);
    };
    collect(doc.documentPart.body);
    modelMetrics = { paragraphs: rows.length, tables: doc.documentPart.body.children.filter(b => b.type === 'table').length };
    return doc;
  };
  const wordLoader = officeWord.load;
  officeWord.load = async (...args) => {
    word = { xml: await officeContent.read(args[1], 'word/document.xml'), styles: await officeContent.read(args[1], 'word/styles.xml'),
      settings: await officeContent.read(args[1], 'word/settings.xml'), ...await wordLoader(...args) };
    return word;
  };
  const readSlide = officeContent.slideText;
  officeContent.slideText = (zip, part) => { slide = { zip, part }; return readSlide(zip, part); };
  async function inspect(item) {
    const response = await fetch('office/' + item.name);
    assert(response.ok, 'Missing fixture');
    const data = new Uint8Array(await response.arrayBuffer());
    assert(api.begin(data.length), 'Staging');
    for (let i = 0; i < data.length; i += 16384)
      assert(api.append(btoa(String.fromCharCode(...data.subarray(i, i + 16384)))), 'Transfer');
    const [count, , first] = await receive(api.open(item.name.split('.').at(-1), 0));
    api.commit();
    const reference = item.pages.map(page => normalize(page.text));
    const groups = word ? { headers: [], notes: [], numbers: [], repeatedRows: [], floating: [] } :
      { templates: [], charts: [], equations: [] };
    const row = { name: item.name, count, expected: reference.length, pages: [] };
    if (word) {
      const xml = word.xml;
      row.structure = {
        sections: all(xml, 'sectPr').slice(0, 48).map(section => ({
          margins: attributes(all(section, 'pgMar')[0]), grid: attributes(all(section, 'docGrid')[0]),
          size: attributes(all(section, 'pgSz')[0]), kind: all(section, 'type')[0]?.getAttribute('w:val')
        })),
        textBoxes: all(xml, 'txbxContent').map(box => charCount(text(box))).slice(0, 64),
        breaks: all(xml, 'br').filter(br => br.getAttribute('w:type') === 'page').length,
        cached: all(xml, 'lastRenderedPageBreak').length,
        model: modelMetrics,
        domPara: word.pages.reduce((n, p) => n + p.querySelectorAll('article p').length, 0),
        defaultSize: word.styles && all(word.styles, 'sz').slice(0, 12).map(s => s.getAttribute('w:val')),
        styleSizes: word.styles && all(word.styles, 'style').filter((s, i) => i < 6 || s.hasAttribute('w:default'))
          .map(s=>[s.getAttribute('w:type'),all(s,'sz')[0]?.getAttribute('w:val'),all(s,'spacing').slice(0,3).map(attributes)]),
        compatibility: word.settings && all(word.settings,'compat')[0] ? [...all(word.settings,'compat')[0].children]
          .filter(s=>s.getAttribute('w:val')!=='0').map(s=>s.localName).slice(0,64) : [],
        adjustment: all(xml,'adjustRightInd').slice(0,4).map(x=>x.getAttribute('w:val')),
        sourceBody: [...all(xml, 'body')[0].children].filter(node => node.localName === 'p').slice(-80).map(node => [
          charCount(text(node)), attributes(all(node, 'ind')[0]), attributes(all(node, 'spacing')[0]),
          [...new Set(all(node, 'snapToGrid').map(v => v.getAttribute('w:val')))],
          [...new Set(all(node, 'spacing').map(v => v.getAttribute('w:val')).filter(Boolean))].slice(0, 6),
          [...node.children].filter(c=>c.localName==='r').slice(0,6).map(run=>[text(run).length,all(run,'sz')[0]?.getAttribute('w:val'),all(run,'spacing')[0]?.getAttribute('w:val')])
        ]),
        gridTypes: all(xml, 'docGrid').slice(0, 12).map(grid => grid.getAttribute('w:type')),
        pCount: all(xml, 'p').filter(p => !p.closest('txbxContent,del')).length,
        spacings: [...new Set(all(xml, 'spacing').filter(s => s.hasAttribute('w:line')).map(s =>
          [s.getAttribute('w:line'), s.getAttribute('w:lineRule')].join(' ')))].slice(0, 36),
        rowBreaks: all(xml, 'tr').flatMap((tr, i) => all(tr, 'lastRenderedPageBreak').length ? [i] : []),
        tables: all(xml, 'tbl').map(t => all(t, 'tr').length).slice(0, 64)
      };
    }
    const actual = [];
    for (let p = 0; p < count; p++) {
      const value = normalize((await receive(api.textPage(p))).join(' '));
      const page = { length: value.length, expected: reference[p]?.length ?? null };
      if (reference[p] !== undefined) page.recall = textScore(reference[p], value);
      if (images) {
        const frame = p === 0 ? first : await receive(api.page(p, 0));
        // Publication PDFs contain the last build of each slide, including all reveals.
        const raster = frame[5] > 0 ? (await receive(api.page(p, frame[5])))[0] : frame[0];
        const bytes = Uint8Array.from(atob(raster), c => c.charCodeAt(0));
        assert((await fetch('inspect/' + item.name + '-' + p + '.jpg', { method: 'POST', body: bytes })).ok, 'Upload');
        if (item.pages[p]) {
          const expected = await createImageBitmap(await (await fetch('office/' + item.pages[p].image)).blob());
          const bitmap = await createImageBitmap(new Blob([bytes], { type: 'image/jpeg' }));
          try {
            const a = density(expected), b = density(bitmap);
            const recall = covered(a, b), precision = covered(b, a);
            page.layout = 2 * precision * recall / Math.max(.00001, precision + recall);
            page.aspectError = Math.abs(1 - (bitmap.width / bitmap.height) / item.pages[p].aspect);
          } finally { expected.close(); bitmap.close(); }
        }
      }
      if (reference.length > 1 && reference.length <= 16) page.overlaps = reference.map(r => round(ratio(r, value) * 100));
      if (word && p < 24) Object.assign(page, wordPage(word.pages[p], groups));
      if (!word && slide) await slideSources(slide.zip, slide.part, groups);
      actual.push(value);
      row.pages.push(page);
    }
    const ref = reference.join(''), live = actual.join('');
    const extra = pairs(live);
    const matched = consume(extra, ref);
    if (word) row.logical = logicalText(word.xml, word.pages, ref);
    row.length = live.length;
    row.reference = ref.length;
    row.recall = ratio(ref, live);
    row.overlap = matched;
    row.extra = Math.max(0, live.length - 1 - matched);
    row.sources = {};
    for (const [name, items] of Object.entries(groups)) {
      // Sources are a diagnostic upper bound. A common bigram can occur in several parts.
      row.sources[name] = items.reduce((total, item) => total + consume(extra, normalize(item)), 0);
    }
    return row;
  }
  report.inspect = [];
  try {
    const manifest = await (await fetch('office/manifest.json')).json();
    for (const item of manifest.filter(value => value.name.startsWith(prefix))) {
      try { report.inspect.push(await inspect(item)); }
      finally { api.close(); word = slide = null; }
    }
    report.passed.push('Inspected ' + report.inspect.length + ' documents');
  } catch (error) { report.error = String(error.stack ?? error); }
  await fetch('report', { method: 'POST', body: JSON.stringify(report) });
})();
