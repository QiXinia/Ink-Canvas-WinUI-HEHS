// Only injected by Office browser checks. No external origins or user data are involved.
window.officeComparison = (() => {
  // Recall on a multiset of normalized adjacent characters. Repeated missing cells are counted independently.
  function textScore(reference, actual) {
    const clean = value => value.normalize('NFKC').toLowerCase().replace(/[^\p{L}\p{N}]/gu, '');
    const a = clean(reference), b = clean(actual);
    if (a.length < 2) return b.includes(a) ? 1 : 0;
    const pairs = new Map();
    for (let i = 1; i < b.length; i++) {
      const key = b.slice(i - 1, i + 1);
      pairs.set(key, 1 + (pairs.get(key) ?? 0));
    }
    let found = 0;
    for (let i = 1; i < a.length; i++) {
      const key = a.slice(i - 1, i + 1);
      if (pairs.get(key)) { pairs.set(key, pairs.get(key) - 1); found++; }
    }
    return found / (a.length - 1);
  }

  // Benchmark spatial ink coverage, not a pixel-perfect fidelity claim. White margins do not earn points.
  const w = 36, h = 36;
  const thumb = document.createElement('canvas');
  thumb.width = w * 8;
  thumb.height = h * 8;
  const g = thumb.getContext('2d', { willReadFrequently: true });
  function density(image) {
    g.fillStyle = 'white';
    g.fillRect(0, 0, thumb.width, thumb.height);
    g.drawImage(image, 0, 0, thumb.width, thumb.height);
    const rgba = g.getImageData(0, 0, thumb.width, thumb.height).data;
    const cells = new Float64Array(w * h);
    for (let y = 0, p = 0; y < thumb.height; y++) {
      for (let x = 0; x < thumb.width; x++, p += 4) {
        const darkness = 255 - Math.min(rgba[p], rgba[p + 1], rgba[p + 2]);
        if (darkness > 18) cells[(y >> 3) * w + (x >> 3)] += darkness / (255 * 64);
      }
    }
    return cells;
  }
  function covered(a, b) {
    let total = 0, match = 0;
    for (let i = 0; i < a.length; i++) {
      total += a[i];
      if (!a[i]) continue;
      let best = 0;
      const x = i % w, y = Math.floor(i / w);
      for (let yy = Math.max(0, y - 1); yy <= Math.min(h - 1, y + 1); yy++) {
        for (let xx = Math.max(0, x - 1); xx <= Math.min(w - 1, x + 1); xx++) best = Math.max(best, b[yy * w + xx]);
      }
      match += Math.min(a[i], best);
    }
    return total > 0 ? match / total : 0;
  }

  return { textScore, density, covered };
})();

window.checkOfficeCorpus = async ({ api, assert, send, run, decode, utf8, getBitmap }) => {
  const cases = await (await fetch('office/manifest.json')).json();
  const rows = [];
  const publicSet = cases.every(item => item.public === true);
  const upload = async (name, bytes) => {
    const response = await fetch('office/' + name, { method: 'POST', body: bytes });
    assert(response.ok, 'Cannot store ' + name);
  };

  const { textScore, density, covered } = officeComparison;

  // One real editable stroke from the Windows interop fixture. This exercises the shared PDF bridge,
  // not the OS-specific drawing UI or an Office application's native annotation support.
  // Use the inflated bytes of windows-ink.bin. The PDF writer adds its own FlateDecode stream.
  const stroke = 'SUNLNAEAAACS5dN/L+jzQ5Q3TZgcyElfARAAAAAAAAAAAAAAAP8AAEBAAGABAAAAAQAAAAAAMEE9Ctc+AAAwQq5H4T4AAAAAAAACAAAAAACgQQAA8EEAAAA/AABAQAAAAAAAAAAAAAAAAAAAACBCAABIQgAAQD8AAEBAAADwQQEAAGBBAADgwA==';
  const windowsInk = !!document.querySelector('meta[name="check-windows-ink"]');
  async function annotatedCopy(frames, row) {
    const pdf = await PDFLib.PDFDocument.create();
    const records = [];
    for (let index = 0; index < frames.length; index++) {
      const picture = await pdf.embedJpg(frames[index]);
      const page = pdf.addPage([picture.width, picture.height]);
      page.drawImage(picture, { x: 0, y: 0, width: picture.width, height: picture.height });
      const key = 'ink-' + index;
      page.node.addAnnot(pdf.context.register(pdf.context.obj({ Type: 'Annot', Subtype: 'Ink',
        Rect: [13, picture.height - 40, 32, picture.height - 20],
        InkList: [[15, picture.height - 22.5, 30, picture.height - 37.5]],
        Contents: PDFLib.PDFHexString.fromText('Ink Canvas ink ' + key) })));
      records.push({ key, data: stroke, layer: index + 1 });
    }
    send(utf8(JSON.stringify(records)));
    await run(api.pdfInk('stage'));
    send(await pdf.save());
    const bytes = decode(await run(api.pdfInk('write')));
    if (windowsInk) {
      row.windowsInk = (await fetch('office-ink/' + frames.length, { method: 'POST', body: bytes })).ok;
      if (!row.windowsInk) return false;
    }
    send(bytes);
    const ink = await run(api.pdfInk('read'));
    const reopened = await PDFLib.PDFDocument.load(bytes);
    return ink.length === frames.length && reopened.getPageCount() === frames.length &&
      ink.every((entry, index) => entry.page === index && entry.data === stroke && decode(entry.layers)[0] === index + 1 &&
        reopened.getPage(index).node.Resources().lookup(PDFLib.PDFName.of('XObject')).keys().length === 1);
  }

  for (const item of cases) {
    const row = { name: item.name, expected: item.pages.length, opened: false, pages: [] };
    rows.push(row);
    try {
      const format = item.name.split('.').at(-1);
      const word = format.startsWith('doc');
      const bytes = new Uint8Array(await (await fetch('office/' + item.name)).arrayBuffer());
      send(bytes);
      const [count, index, first] = await run(api.open(format, 0));
      assert(count >= 1 && count <= 40 && index === 0, 'Invalid page range');
      api.commit();
      row.opened = true;
      row.received = count;
      if (publicSet && word) row.expected = null; // POI supplies logical Word text, not a print layout.
      row.pageCount = row.expected === null || count === row.expected;
      const frames = [];
      const allText = [];
      for (let page = 0; page < count; page++) {
        const frame = page > 0 ? await run(api.page(page, 0)) : first;
        // Compare the fully revealed slide, including click-triggered content, with Office's PDF export.
        const raster = frame[5] > 0 ? (await run(api.page(page, frame[5])))[0] : frame[0];
        const bitmap = await getBitmap(raster);
        frames.push(decode(raster));
        const text = (await run(api.textPage(page))).join(' ');
        allText.push(text);
        try {
          const expected = item.pages[page];
          if (publicSet) {
            const printed = density(bitmap).filter(value => value > 0.005).length;
            const nonEmpty = /[\p{L}\p{N}]/u.test(expected?.text ?? '');
            row.pages.push({ width: bitmap.width, height: bitmap.height, printed, nonEmpty,
              textRecall: word ? null : textScore(expected?.text ?? '', text) });
            if (item.field) row.pages.at(-1).textChars = text.normalize('NFKC').replace(/[^\p{L}\p{N}]/gu, '').length;
            continue;
          }
          if (!expected) continue;
          await upload(item.name + '-' + page + '.jpg', frames.at(-1));
          const reference = await createImageBitmap(await (await fetch('office/' + expected.image)).blob());
          const ref = density(reference), actual = density(bitmap);
          reference.close();
          const aspectError = Math.abs(1 - (bitmap.width / bitmap.height) / expected.aspect);
          const recall = covered(ref, actual), precision = covered(actual, ref);
          const layout = 2 * precision * recall / Math.max(0.00001, precision + recall);
          const metrics = {};
          if (word) {
            const section = document.querySelectorAll('#word section.docx')[page];
            for (const [key, selector] of [['first', 'article > p'], ['body', 'article > p:nth-child(2)'], ['table', 'td p']]) {
              const block = section?.querySelector(selector);
              if (!block) continue;
              const style = getComputedStyle(block);
              const run = getComputedStyle(block.querySelector('span') ?? block);
              const rect = block.getBoundingClientRect();
              metrics[key] = [rect.top - section.getBoundingClientRect().top, rect.height, style.lineHeight,
                style.marginTop, style.marginBottom, run.fontSize, run.fontFamily];
            }
            metrics.rowCount = section?.querySelectorAll('tr').length;
          }
          row.pages.push({ width: bitmap.width, height: bitmap.height, aspectError, layout, ...metrics,
            recall, precision, textRecall: textScore(expected.text, text), notes: frame[1].length });
        } finally { bitmap.close(); }
      }
      // Keep text-free documents out of text statistics. Whole-document precision exposes
      // duplicated text or non-reference labels without changing the original acceptance rules.
      const reference = item.pages.map(page => page.text).join(' ');
      const actual = allText.join(' ');
      row.hasText = /[\p{L}\p{N}]/u.test(reference);
      if (row.hasText) {
        row.documentRecall = textScore(reference, actual);
        row.documentPrecision = /[\p{L}\p{N}]/u.test(actual) ? textScore(actual, reference) : 0;
      }
      if (publicSet) {
        row.textRecall = word ? textScore(item.pages[0].text, allText.join(' ')) :
          Math.min(...row.pages.map(page => page.textRecall));
        row.contents = row.textRecall >= 0.90;
        row.visible = row.pages.some(page => page.printed > 0) &&
          row.pages.every(page => !page.nonEmpty || page.printed > 0);
        row.annotations = await annotatedCopy(frames, row);
        row.passed = row.pageCount && row.contents && row.visible && row.annotations;
        continue;
      }
      row.contents = allText.join('').includes(item.token) &&
        row.pages.length === item.pages.length && row.pages.every(p => p.textRecall >= 0.90);
      row.layout = row.pages.length === item.pages.length && row.pages.every(p => p.aspectError <= 0.05 && p.layout >= 0.65);
      row.annotations = await annotatedCopy(frames, row);
      if (item.name === 'word-basic.docx') {
        await run(api.replaceParagraph(0, 'Ink Canvas revised', 0));
        await upload('rewritten.docx', decode(await run(api.wordFile())));
      }
      row.passed = row.pageCount && row.contents && row.layout && row.annotations;
    } catch (error) {
      row.error = String(error.message ?? error).slice(0, 300);
      row.passed = false;
    } finally { api.close(); }
  }
  if (!publicSet) await upload('assistant.pptx', decode(await run(api.createSlides('# Unit 1\n- Start\n# Unit 2\n- End'))));
  return rows;
};
