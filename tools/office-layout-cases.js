// Local synthetic Office fixtures generated with tools/office-corpus.py. Never loaded by ArkWeb or Android.
(async () => {
  const report = { browser: navigator.userAgent, passed: [] };
  const api = window.courseware;
  const assert = (ok, message) => { if (!ok) throw new Error(message); };
  async function load(name) {
    const response = await fetch('office/' + name);
    if (!response.ok) throw new Error(name + ' fixture is not installed');
    return new Uint8Array(await response.arrayBuffer());
  }
  function send(bytes) {
    assert(api.begin(bytes.length), 'begin');
    for (let index = 0; index < bytes.length; index += 16384) {
      assert(api.append(btoa(String.fromCharCode(...bytes.subarray(index, index + 16384)))), 'append');
    }
  }
  async function receive(id) {
    for (let i = 0; i < 4000; i++) {
      const status = api.status(id);
      if (status === 'ok') {
        let text = '';
        for (;;) {
          const chunk = api.take(id, text.length, 131072);
          text += chunk;
          if (chunk.length < 131072) break;
        }
        api.clearResult();
        return JSON.parse(text);
      }
      if (status) throw new Error(status);
      await new Promise(resolve => setTimeout(resolve, 10));
    }
    throw new Error('timeout');
  }
  async function check(name, test) {
    try {
      await test();
      report.passed.push(name);
    } catch (error) {
      report.error = (report.error ?? '') + '\n' + name + '\n' + (error.stack ?? error);
    } finally { api.close(); }
  }
  async function open(name) {
    send(await load(name));
    const info = await receive(api.open(name.split('.').at(-1), 0));
    api.commit();
    return info;
  }

  await check('Legacy loader retries after a missing asset and works without native gzip streams', async () => {
    const original = window.fetch;
    const stream = Object.getOwnPropertyDescriptor(window, 'DecompressionStream');
    let attempts = 0;
    window.fetch = async (input, init) => {
      if (String(input).endsWith('x2t.wasm.gz') && ++attempts === 1) return new Response(null, { status: 503 });
      return original(input, init);
    };
    try {
      Object.defineProperty(window, 'DecompressionStream', { value: undefined, configurable: true });
      const bytes = await load('word-basic.doc');
      send(bytes);
      await rejected(api.open('doc', 0));
      api.discard();
      const [count] = await openBytes(bytes, 'doc');
      assert(attempts === 2 && count === 1 && (await receive(api.textPage(0))).join(' ').includes('Local document'), 'Failed to recover converter');
    } finally {
      window.fetch = original;
      if (stream) Object.defineProperty(window, 'DecompressionStream', stream);
      else delete window.DecompressionStream;
    }
  });
  async function openBytes(bytes, kind, page = 0) {
    send(bytes);
    const result = await receive(api.open(kind, page));
    api.commit();
    return result;
  }
  async function modify(name, part, update) {
    const zip = await JSZip.loadAsync(await load(name));
    const xml = await zip.file(part).async('string');
    const changed = update(xml);
    assert(changed && changed !== xml, 'Test fixture did not change ' + part);
    zip.file(part, changed);
    return await zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE' });
  }
  async function wordDocument(body, name = 'word-basic.docx') {
    return modify(name, 'word/document.xml', source => {
      const prefix = source.slice(0, source.indexOf('<w:body>') + '<w:body>'.length);
      const suffix = source.slice(source.lastIndexOf('<w:sectPr '));
      return prefix + body + suffix;
    });
  }
  const text = async i => (await receive(api.textPage(i))).join('\n');
  async function rejected(id) {
    try { await receive(id); }
    catch (error) {
      if (error.message.startsWith('error')) return;
      throw error;
    }
    throw new Error('Expected the renderer to reject this input');
  }
  const simple = data => '<w:p><w:r><w:t>' + data + '</w:t></w:r></w:p>';
  async function readFrame(frame, inspect) {
    const bytes = Uint8Array.from(atob(frame[0]), c => c.charCodeAt(0));
    const bitmap = await createImageBitmap(new Blob([bytes], { type: 'image/jpeg' }));
    try {
      const canvas = document.createElement('canvas');
      canvas.width = bitmap.width;
      canvas.height = bitmap.height;
      const ctx = canvas.getContext('2d', { willReadFrequently: true });
      ctx.drawImage(bitmap, 0, 0);
      inspect(ctx, canvas);
    } finally { bitmap.close(); }
  }
  async function sample(frame, coords) {
    await readFrame(frame, (ctx, canvas) => {
      for (const [x, y, red, green, blue] of coords) {
        const rgba = ctx.getImageData(Math.round(x * canvas.width), Math.round(y * canvas.height), 1, 1).data;
        const difference = Math.max(Math.abs(rgba[0] - red), Math.abs(rgba[1] - green), Math.abs(rgba[2] - blue));
        assert(difference <= 15, 'Color mismatch at ' + [x, y] + ': ' + [...rgba]);
      }
    });
  }

  await check('Word groups use scaled child origins, nested transforms and visible text only', async () => {
    const shape = (x, y, label, fill) => '<wps:wsp><wps:spPr><a:xfrm><a:off x="' + x + '" y="' + y +
      '"/><a:ext cx="1250000" cy="500000"/></a:xfrm><a:prstGeom prst="rect"/><a:solidFill><a:srgbClr val="' +
      fill + '"/></a:solidFill></wps:spPr><wps:txbx><w:txbxContent><w:p><w:r><w:t>' + label + '</w:t></w:r>' +
      '<w:r><w:rPr><w:vanish/></w:rPr><w:t>private</w:t></w:r></w:p></w:txbxContent></wps:txbx><wps:bodyPr/></wps:wsp>';
    const group = '<wpg:wgp><wpg:grpSpPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="4000000" cy="1280000"/>' +
      '<a:chOff x="5000000" y="2000000"/><a:chExt cx="3000000" cy="1000000"/></a:xfrm></wpg:grpSpPr>' +
      shape(5000000, 2000000, 'Left group', '2368A2') +
      '<wpg:grpSp><wpg:grpSpPr><a:xfrm><a:off x="6500000" y="2500000"/><a:ext cx="1250000" cy="500000"/>' +
      '<a:chOff x="100000" y="100000"/><a:chExt cx="1250000" cy="500000"/></a:xfrm></wpg:grpSpPr>' +
      shape(100000, 100000, 'Right group', '209080') + '</wpg:grpSp></wpg:wgp>';
    const body = '<w:p><w:r><mc:AlternateContent><mc:Choice Requires="wpg"><w:drawing>' +
      '<wp:anchor><wp:positionH relativeFrom="column"><wp:posOffset>0</wp:posOffset></wp:positionH>' +
      '<wp:positionV relativeFrom="paragraph"><wp:posOffset>0</wp:posOffset></wp:positionV>' +
      '<wp:extent cx="4000000" cy="1280000"/><wp:wrapNone/>' +
      '<a:graphic xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">' +
      '<a:graphicData uri="http://schemas.microsoft.com/office/word/2010/wordprocessingGroup">' + group +
      '</a:graphicData></a:graphic></wp:anchor></w:drawing></mc:Choice>' +
      '<mc:Fallback><w:pict><v:group style="position:absolute;width:300pt;height:100pt">' +
      '<v:shape><v:textbox><w:txbxContent>' + simple('Fallback') +
      '</w:txbxContent></v:textbox></v:shape></v:group></w:pict></mc:Fallback></mc:AlternateContent></w:r></w:p>';
    const [, , frame] = await openBytes(await wordDocument(body), 'docx');
    const source = await text(0);
    assert(source.includes('Left group') && source.includes('Right group') &&
      !/private|Fallback/.test(source), 'Grouped text missing, hidden or duplicated');
    const page = document.querySelector('#word section.docx').getBoundingClientRect();
    const pics = [...document.querySelectorAll('#word article img[src^="data:image/svg+xml"]')];
    assert(pics.length === 2, 'Missing group geometry');
    const [a, b] = pics.map(p => p.getBoundingClientRect());
    assert(Math.abs(b.x - a.x - 2000000 / 9525) < 1 && Math.abs(b.y - a.y - 640000 / 9525) < 1, 'Incorrect child transforms');
    const probe = r => [(r.left - page.left + .85 * r.width) / page.width, (r.top - page.top + .84 * r.height) / page.height];
    await sample(frame, [[...probe(a), 35, 104, 162], [...probe(b), 32, 144, 128]]);
    const hits = await receive(api.findText('Right group', 0, 1));
    assert(hits.length === 1 && hits[0][0] === 0, 'Nested group missing from search');
  });

  const runXml = str => '<w:r><w:t>' + str + '</w:t></w:r>';
  const rubyXml = (str, guide) => '<w:ruby><w:rubyPr><w:hps w:val="12"/></w:rubyPr><w:rt>' +
    runXml(guide) + '</w:rt><w:rubyBase>' + runXml(str) + '</w:rubyBase></w:ruby>';
  const anchorXml = (inner, behind = false, rank = 1) => '<w:r><w:drawing><wp:anchor behindDoc="' +
    Number(behind) + '" relativeHeight="' + rank + '"><wp:positionH relativeFrom="column"><wp:posOffset>0</wp:posOffset>' +
    '</wp:positionH><wp:positionV relativeFrom="paragraph"><wp:posOffset>0</wp:posOffset></wp:positionV>' +
    '<wp:extent cx="3810000" cy="1143000"/><wp:wrapNone/><a:graphic xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">' +
    '<a:graphicData uri="http://schemas.microsoft.com/office/word/2010/wordprocessingShape">' +
    inner + '</a:graphicData></a:graphic></wp:anchor></w:drawing></w:r>';
  const boxXml = (content, color) => '<wps:wsp><wps:spPr><a:prstGeom prst="rect"/><a:solidFill>' +
    '<a:srgbClr val="' + color + '"/></a:solidFill></wps:spPr><wps:txbx><w:txbxContent>' +
    content + '</w:txbxContent></wps:txbx><wps:bodyPr/></wps:wsp>';
  const colorAt = (rect, page, rgb, x = .75, y = .75) =>
    [(rect.left - page.left + x * rect.width) / page.width, (rect.top - page.top + y * rect.height) / page.height, ...rgb];

  const fieldXml = (name, result, lock = false) => '<w:r><w:fldChar w:fldCharType="begin"' +
    (lock ? ' w:fldLock="1"' : '') + '/></w:r><w:r><w:instrText>' + name + '</w:instrText></w:r>' +
    '<w:r><w:fldChar w:fldCharType="separate"/></w:r>' + runXml(result) +
    '<w:r><w:fldChar w:fldCharType="end"/></w:r>';
  async function headerBody(zip, part, content) {
    const xml = await zip.file(part).async('string');
    zip.file(part, xml.slice(0, xml.indexOf('<w:p ')) + content + xml.slice(xml.lastIndexOf('</w:')));
  }
  const manualBreak = '<w:p><w:r><w:br w:type="page"/></w:r></w:p>';
  await check('Missing binary header distances use the half-inch default and preserve an explicit zero', async () => {
    for (const explicit of [false, true]) {
      const zip = await JSZip.loadAsync(await wordDocument(simple('Body'), 'word-header.docx'));
      const path = 'word/document.xml';
      const xml = await zip.file(path).async('string');
      zip.file(path, xml.replace(/ w:header="\d+"/g, explicit ? ' w:header="0"' : '')
        .replace(/ w:footer="\d+"/g, ''));
      const [count] = await openBytes(await zip.generateAsync({ type: 'uint8array' }), 'docx');
      const page = document.querySelector('#word section.docx');
      const header = page.querySelector('header'), footer = page.querySelector('footer');
      assert(header && footer && count === 1, 'Missing margin parts');
      const distance = header.getBoundingClientRect().top - page.getBoundingClientRect().top;
      assert(Math.abs(distance - (explicit ? 0 : 48)) < .75, 'Unexpected header position ' + distance);
      const bottom = page.getBoundingClientRect().bottom - footer.getBoundingClientRect().bottom;
      assert(Math.abs(bottom - 48) < 1, 'Unexpected footer position ' + bottom);
    }
  });

  await check('Automatically paginated Word sections select first, even and odd bands and recalculate page fields', async () => {
    const zip = await JSZip.loadAsync(await wordDocument(simple('Revision').repeat(137), 'word-header.docx'));
    for (const [index, primary] of [[1, 'Even'], [2, 'Odd'], [3, 'First']]) {
      await headerBody(zip, 'word/header' + index + '.xml', simple(primary));
      await headerBody(zip, 'word/footer' + index + '.xml', '<w:p>' + runXml(primary) + fieldXml(' PAGE ', '173') +
        runXml('/') + fieldXml(' NUMPAGES \\* MERGEFORMAT ', '194') + runXml('!') +
        fieldXml(' PAGE ', '22', true) + '</w:p>');
    }
    const source = await zip.file('word/document.xml').async('string');
    zip.file('word/document.xml', source.replace('</w:sectPr>', '<w:titlePg/></w:sectPr>'));
    const settings = await zip.file('word/settings.xml').async('string');
    zip.file('word/settings.xml', settings.replace('</w:settings>', '<w:evenAndOddHeaders/></w:settings>'));
    const [n] = await openBytes(await zip.generateAsync({ type: 'uint8array' }), 'docx');
    const pages = [...document.querySelectorAll('#word section.docx')];
    assert(n >= 4 && pages.length === n && !document.querySelector('#word [data-office-template]'), 'Unconsumed margin templates');
    for (const [i, page] of pages.entries()) {
      const expected = !i ? 'First' : i % 2 ? 'Even' : 'Odd';
      const foot = page.querySelector('footer')?.textContent;
      assert(page.querySelector('header')?.textContent === expected, 'Header ' + i + ' ' + page.querySelector('header')?.textContent);
      assert(foot === expected + (i + 1) + '/' + n + '!22', 'Page result ' + i + ' ' + foot);
    }
  });

  await check('Page fields inherit prior section footers, restart numbering and keep unrecognized instructions inert', async () => {
    const zip = await JSZip.loadAsync(await wordDocument(simple('Front matter') + manualBreak + simple('Contents'), 'word-header.docx'));
    const source = await zip.file('word/document.xml').async('string');
    const sect = source.slice(source.lastIndexOf('<w:sectPr '), source.indexOf('</w:body>'));
    const front = sect.replace('</w:sectPr>', '<w:pgNumType w:start="4" w:fmt="lowerRoman"/></w:sectPr>');
    const body = sect.replace(/<w:(?:header|footer)Reference[^>]*\/>/g, '')
      .replace('</w:sectPr>', '<w:pgNumType w:start="1" w:fmt="decimal"/></w:sectPr>');
    zip.file('word/document.xml', source.replace(sect,
      '<w:p><w:pPr>' + front + '</w:pPr></w:p>' + simple('Chapter one') + body));
    await headerBody(zip, 'word/footer2.xml', '<w:p>' + fieldXml('PAGE', '9') + runXml('/') +
      fieldXml(' SECTIONPAGES ', '9') + runXml(':') + fieldXml('PAGE \\* ROMAN', 'XX') +
      runXml('!') + fieldXml('DATE', 'fixed') + '</w:p>');
    const [n] = await openBytes(await zip.generateAsync({ type: 'uint8array' }), 'docx');
    const numbers = [...document.querySelectorAll('#word section.docx')].map(page => page.querySelector('footer')?.textContent);
    assert(n === 3 && numbers.join('|') === 'iv/2:IV!fixed|v/2:V!fixed|1/1:I!fixed', 'Section numbering ' + numbers);
  });

  await check('Disabled even bands stay hidden and page-relative backgrounds are behind the body on every page', async () => {
    const zip = await JSZip.loadAsync(await wordDocument(simple('Visible A') + manualBreak +
      simple('Visible B') + simple('Continuation').repeat(65), 'word-header.docx'));
    await headerBody(zip, 'word/header1.xml', simple('Unused'));
    const shape = anchorXml(boxXml('', '1A6D38'), true, 234)
      .replace('relativeFrom="column"', 'relativeFrom="page"')
      .replace('relativeFrom="paragraph"', 'relativeFrom="page"')
      .replace('<wp:posOffset>0</wp:posOffset>', '<wp:align>center</wp:align>');
    await headerBody(zip, 'word/header2.xml', '<w:p>' + shape + runXml('Active') + '</w:p>');
    const [n, , first] = await openBytes(await zip.generateAsync({ type: 'uint8array' }), 'docx');
    assert(n >= 3, 'Missing continuation');
    for (const [i, page] of [...document.querySelectorAll('#word section.docx')].entries()) {
      const box = page.querySelector('header [data-office-margin-anchor]');
      const band = page.querySelector('header')?.textContent;
      assert(band === 'Active' && box && +box.style.zIndex < 0, 'Wrong background on ' + i + ' ' + band);
      const pos = box.getBoundingClientRect(), bounds = page.getBoundingClientRect();
      assert(Math.abs(pos.top - bounds.top) < 2 &&
        Math.abs(pos.left + pos.width / 2 - bounds.left - bounds.width / 2) < 2, 'Incorrect band origin ' + i);
      if (i < 2) await sample(i ? await receive(api.page(i, 0)) : first,
        [colorAt(pos, bounds, [26, 109, 56], .7, .2)]);
    }
  });

  await check('Word incomplete last-rendered marks give way to reflow without removing explicit breaks', async () => {
    const zip = await JSZip.loadAsync(await wordDocument(simple('First') +
      '<w:p><w:r><w:lastRenderedPageBreak/><w:t>Second</w:t></w:r></w:p>' + manualBreak + simple('Third')));
    zip.file('docProps/app.xml', '<Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties">' +
      '<Pages>5</Pages></Properties>');
    const [count] = await openBytes(await zip.generateAsync({ type: 'uint8array' }), 'docx');
    assert(count === 2 && (await text(0)).includes('Second') && (await text(1)).includes('Third'), 'Stale pagination or lost explicit break');
  });

  await check('Complex script runs use their own font and size with logical right-to-left margins', async () => {
    const rtl = '<w:p><w:pPr><w:bidi/><w:jc w:val="left"/><w:ind w:left="360" w:right="120"/></w:pPr><w:r>' +
      '<w:rPr><w:rFonts w:ascii="Courier New" w:cs="Arial"/><w:sz w:val="20"/><w:szCs w:val="30"/><w:rtl/></w:rPr>' +
      '<w:t>التعليم</w:t></w:r></w:p>';
    const thai = '<w:p><w:r><w:rPr><w:rFonts w:asciiTheme="majorBidi" w:cstheme="majorBidi"/><w:lang w:bidi="th-TH"/>' +
      '<w:cs/><w:sz w:val="14"/><w:szCs w:val="20"/></w:rPr><w:t>การเรียนรู้</w:t></w:r></w:p>';
    await openBytes(await wordDocument(rtl + thai + simple('Latin prose')), 'docx');
    const [a, b, c] = [...document.querySelectorAll('#word article p')];
    const run = a.querySelector('span'), owner = getComputedStyle(a), body = getComputedStyle(run);
    assert(body.direction === 'rtl' && owner.direction === 'rtl' && owner.textAlign === 'start' &&
      body.fontFamily.includes('Arial') && Math.abs(parseFloat(body.fontSize) - 20) < .02 &&
      Math.abs(parseFloat(owner.marginRight) - 24) < .1 && Math.abs(parseFloat(owner.marginLeft) - 8) < .1,
      'RTL formatting ' + a.style.cssText + ' ' + run.style.cssText);
    const font = getComputedStyle(b.querySelector('span'));
    assert(font.fontFamily.includes('Angsana') && Math.abs(parseFloat(font.fontSize) - 40 / 3) < .02 &&
      getComputedStyle(c).direction === 'ltr', 'Missing Thai theme face or size ' + font.fontFamily);
  });

  await check('Legacy drawing fields project VML groups, text, nested origins and flipped lines only once', async () => {
    const vml = ' xmlns:v="urn:schemas-microsoft-com:vml"';
    const body = '<w:p><w:r><w:fldChar w:fldCharType="begin"/></w:r><w:r><w:instrText> SHAPE </w:instrText></w:r>' +
      '<w:r><w:fldChar w:fldCharType="separate"/></w:r><w:r><w:pict' + vml + '>' +
      '<v:group style="width:180pt;height:120pt" coordorigin="-100,50" coordsize="600,400">' +
      '<v:line from="-50,80" to="450,180" strokeweight="3pt" strokecolor="#145BCD" style="flip:y">' +
      '<v:stroke dashstyle="dash"/></v:line>' +
      '<v:group style="left:0;top:250;width:400;height:150" coordorigin="10,-10" coordsize="100,100">' +
      '<v:rect style="left:10;top:-10;width:100;height:100" fillcolor="#2AB659" stroked="f"/>' +
      '<v:shape style="left:10;top:-10;width:80;height:100" stroked="f"><v:textbox><w:txbxContent>' +
      simple('Axis') + '</w:txbxContent></v:textbox></v:shape></v:group>' +
      '<v:line from="1,2" to="9999999999,3" style="position:fixed" strokecolor="invalid"/>' +
      '</v:group></w:pict></w:r><w:r><w:pict' + vml + '><v:shape style="width:12pt;height:30pt">' +
      '<v:imagedata/></v:shape></w:pict><w:fldChar w:fldCharType="end"/></w:r></w:p>' + simple('Next');
    const [, , frame] = await openBytes(await wordDocument(body), 'docx');
    const group = document.querySelector('#word article [data-office-vml-group]');
    assert(group && (await text(0)).split('Axis').length === 2, 'Missing or repeated text');
    const lines = group.querySelectorAll('[data-office-line]');
    assert(lines.length === 1 && lines[0].dataset.officeLine === 'dashed' &&
      lines[0].style.transform.startsWith('rotate(-'), 'Stale or inverted line endpoints');
    const box = group.getBoundingClientRect();
    const page = group.closest('section').getBoundingClientRect();
    const next = group.closest('p').nextElementSibling.getBoundingClientRect();
    assert(Math.abs(box.width - 240) < .1 && Math.abs(box.height - 160) < .1 && next.top >= box.bottom - .5,
      'Inline group lost its vertical space');
    await sample(frame, [colorAt(box, page, [42, 182, 89], .75, .75)]);
  });

  await check('VML separators use their actual endpoints and stroke in exported page pixels', async () => {
    const segment = (from, to, dash, color) => '<w:r><w:pict><v:line xmlns:v="urn:schemas-microsoft-com:vml" ' +
      'from="' + from + '" to="' + to + '" style="position:absolute" strokeweight="4.5pt" strokecolor="' +
      color + '"><v:stroke dashstyle="' + dash + '"/></v:line></w:pict></w:r>';
    const body = '<w:p>' + segment('12pt,24pt', '120pt,24pt', 'dash', '#145BCD') +
      segment('1in,64px', '1in,144px', 'solid', '#D23425') + '</w:p>' + simple('Body');
    const [, , frame] = await openBytes(await wordDocument(body), 'docx');
    const nodes = document.querySelectorAll('#word article > p:first-child [data-office-line]');
    assert(nodes.length === 2 && nodes[0].dataset.officeLine === 'dashed', 'VML lines missing');
    const [h, v] = [...nodes].map(s => s.getBoundingClientRect());
    const p = nodes[0].closest('p').getBoundingClientRect();
    const page = nodes[0].closest('section').getBoundingClientRect();
    assert(Math.abs(h.width - 144) < 1 && Math.abs(h.height - 6) < .1 && Math.abs(h.top - p.top - 29) < 1 &&
      Math.abs(h.left - p.left - 16) < 1 && Math.abs(v.height - 80) < 1, 'Endpoint projection');
    // Count visible dash segments and gaps along the projected centerline.
    // Rasterizers can center the dash pattern with different end phases.
    await readFrame(frame, (ctx, canvas) => {
      const dx = canvas.width / page.width, dy = canvas.height / page.height;
      const data = ctx.getImageData(Math.round((h.left - page.left) * dx),
        Math.round((h.top + h.height / 2 - page.top) * dy), Math.round(h.width * dx), 1).data;
      let painted = 0, segments = 0, prev = false;
      for (let i = 0; i < data.length; i += 4) {
        const blue = data[i + 2] - data[i] > 100;
        if (blue) painted++;
        if (blue && !prev) segments++;
        prev = blue;
      }
      assert(segments >= 2 && painted > data.length / 12 && painted < data.length / 4.2,
        'Missing dashes ' + [segments, painted, data.length / 4]);
    });
    await sample(frame, [colorAt(v, page, [210, 52, 37], .5, .5)]);
  });

  await check('Floating text keeps its own line grid and a single anchor mark in body flow', async () => {
    const mark = '<w:pPr><w:rPr><w:sz w:val="16"/></w:rPr></w:pPr>';
    const contents = anchorXml(boxXml(simple('First') + simple('Second'), '00AA55'));
    const body = '<w:p>' + mark + contents + '</w:p>' + simple('Next');
    const zip = await JSZip.loadAsync(await wordDocument(body));
    const path = 'word/document.xml';
    zip.file(path, (await zip.file(path).async('string')).replace(/<w:docGrid[^>]*\/>/,
      '<w:docGrid w:type="lines" w:linePitch="450"/>'));
    await openBytes(await zip.generateAsync({ type: 'uint8array' }), 'docx');
    const anchor = document.querySelector('#word article > p');
    const h = anchor.getBoundingClientRect().height;
    assert(h > 10 && h < 12 && anchor.innerText.includes('Second'), 'Floating text occupied ' + h + ' px');
    const natural = await JSZip.loadAsync(await wordDocument(body));
    natural.file(path, (await natural.file(path).async('string')).replace(/<w:docGrid[^>]*\/>/, ''));
    await openBytes(await natural.generateAsync({ type: 'uint8array' }), 'docx');
    const line = document.querySelector('#word article > p');
    const leading = parseFloat(getComputedStyle(line).lineHeight);
    assert(leading > 0 && line.getBoundingClientRect().height >= leading - .1, 'Natural line leading lost: ' + [getComputedStyle(line).lineHeight, getComputedStyle(line).fontSize, line.getBoundingClientRect().height, line.style.cssText]);
  });

  const fieldEdge = type => '<w:fldChar w:fldCharType="' + type + '"/>';
  const codeXml = code => '<w:r><w:instrText xml:space="preserve">' + code + '</w:instrText></w:r>';
  const uncached = code => '<w:r>' + fieldEdge('begin') + '</w:r>' + codeXml(code) +
    '<w:r>' + fieldEdge('end') + '</w:r>';

  await check('Legacy Word EQ overstrikes recover split pronunciation guides and labels in form cells', async () => {
    const guide = (a, b) => codeXml('EQ \\* jc2 \\* "Font:Font One" \\* hps12 \\o\\ad(\\s\\up 9(') +
      codeXml(a) + codeXml('),' + b + ')');
    const fields = '<w:r>' + fieldEdge('begin') + '</w:r>' + guide('がく', '学') + '<w:r>' +
      fieldEdge('end') + fieldEdge('begin') + '</w:r>' + guide('せい', '生') + '<w:r>' + fieldEdge('end') + '</w:r>';
    const body = '<w:tbl><w:tblGrid><w:gridCol w:w="5600"/></w:tblGrid><w:tr><w:tc><w:p>' +
      fields + '</w:p><w:p>' + uncached('eq \\o\\ad(               ,連絡先)') + uncached(' eq \\o\\ac(○;印)') +
      '</w:p></w:tc></w:tr></w:tbl>' + simple('Editable');
    await openBytes(await wordDocument(body), 'docx');
    const page = document.querySelector('#word article');
    const labels = [...page.querySelectorAll('ruby')];
    assert(labels.map(r => r.textContent).join(' ') === '学がく 生せい', 'Incomplete ruby pair');
    assert(getComputedStyle(page.querySelector('rt')).fontSize === '8px', 'Guide size');
    assert(!page.innerText.includes('Font One') && page.innerText.includes('印'), 'Missing overstrike or code leak');
    for (const term of ['学生', 'せい', '連絡先']) {
      const matches = await receive(api.findText(term, 0, 1));
      assert(matches.length === 1 && matches[0][0] === 0, 'Search failed for ' + term);
    }
    const [n, list] = await receive(api.paragraphs(0));
    assert(n === 1 && list[0] === 'Editable', 'Instruction text must stay read-only');
  });

  await check('Legacy EQ leaves saved results, hidden and unsupported field codes untouched', async () => {
    const code = 'eq \\o\\ad(  ,PrivateLabel)';
    const start = '<w:r>' + fieldEdge('begin') + '</w:r>';
    const end = '<w:r>' + fieldEdge('end') + '</w:r>';
    const body = '<w:p>' + fieldXml(code, 'Saved') + uncached('eq \\o\\ad(x,\\f(PrivateLabel,7))') +
      uncached('eq \\o\\ad(x,PrivateLabel)\\* Other') + uncached('eq \\o\\ad(x,PrivateLabel' + 'x'.repeat(1010) + ')') +
      uncached(code).replace('<w:instrText', '<w:rPr><w:vanish/></w:rPr><w:instrText') +
      uncached(code).replace('w:fldCharType="begin"', 'w:fldCharType="begin" w:fldLock="true"') +
      start + uncached(code) + end + runXml('Public') + '</w:p>';
    await openBytes(await wordDocument(body), 'docx');
    const value = await text(0);
    assert(value.includes('Saved') && value.includes('Public') && !value.includes('PrivateLabel'), 'Unsafe field render');
  });

  await check('Word keeps adjacent ruby bases and their phonetic readings searchable and noneditable', async () => {
    const body = '<w:p><w:r><w:t>学ぶ</w:t>' + rubyXml('漢', 'かん') + rubyXml('字', 'じ') +
      '<w:t>練習</w:t></w:r></w:p>' + simple('Editable prose');
    await openBytes(await wordDocument(body), 'docx');
    const values = [...document.querySelectorAll('#word article ruby')];
    assert(values.length === 2 && values[0].textContent === '漢かん' && values[1].textContent === '字じ',
      'Ruby dropped or out of order: ' + await text(0));
    for (const term of ['漢字練習', 'かん']) {
      const hits = await receive(api.findText(term, 0, 1));
      assert(hits.length === 1 && hits[0][1].includes(term), 'Could not find ' + term);
    }
    assert(!document.querySelector('#word article rt[hidden]'), 'Search modified the visible reading');
    const [n, list] = await receive(api.paragraphs(0));
    assert(n === 1 && list[0] === 'Editable prose', 'Plain-text replacement could overwrite ruby');
  });

  await check('Word background artwork respects behindDoc and relativeHeight in exported pages', async () => {
    const front = anchorXml(boxXml(simple('Upper'), '18479A'), false, 44);
    const back = anchorXml(boxXml(simple('Under'), '239F83'), true, 1000);
    const middle = anchorXml(boxXml(simple('Middle'), 'B0B000'), false, 6);
    const [, , frame] = await openBytes(await wordDocument('<w:p>' + front + middle + back + '</w:p>'), 'docx');
    const nodes = [...document.querySelectorAll('#word article span[style*="z-index"]')];
    assert(nodes.length === 3 && +nodes[2].style.zIndex < 0 && +nodes[0].style.zIndex > +nodes[1].style.zIndex,
      'Anchor ordering lost');
    await sample(frame, [colorAt(nodes[0].getBoundingClientRect(), document.querySelector('#word section').getBoundingClientRect(),
      [24, 71, 154])]);
  });

  await check('Word text boxes keep merged table backgrounds, ruby, and visible runs without duplicate body cells', async () => {
    const cell = (props, p) => '<w:tc><w:tcPr>' + props + '</w:tcPr>' + p + '</w:tc>';
    const row = first => '<w:tr><w:trPr><w:trHeight w:val="480" w:hRule="exact"/></w:trPr>' +
      cell(first ? '<w:vMerge w:val="restart"/><w:shd w:fill="207865"/>' : '<w:vMerge/>',
        first ? '<w:p><w:r>' + rubyXml('水','みず') + '</w:r></w:p>' : '<w:p/>') +
      cell('', simple(first ? 'Note' : 'Second line')) + '</w:tr>';
    const data = '<w:tbl><w:tblGrid><w:gridCol w:w="1800"/><w:gridCol w:w="1800"/></w:tblGrid>' +
      row(true) + row(false) + '</w:tbl><w:p><w:del>' + runXml('Old') + '</w:del>' +
      '<w:r><w:rPr><w:vanish/></w:rPr><w:t>Secret</w:t></w:r></w:p>';
    const [, , frame] = await openBytes(await wordDocument('<w:p>' + anchorXml(boxXml(data,'FFFFFF')) + '</w:p>'), 'docx');
    const host = document.querySelector('#word article [data-office-text-table]');
    const source = await text(0);
    assert(host?.children.length === 3 && host.firstElementChild.style.gridRowEnd === '3' &&
      !document.querySelector('#word article table') && source.includes('水') && source.includes('みず') &&
      source.includes('Second line') && !/Secret|Old/.test(source), 'Grid flow failed ' + source);
    await sample(frame, [colorAt(host.firstElementChild.getBoundingClientRect(),
      document.querySelector('#word section').getBoundingClientRect(), [32,120,101])]);
    const glyphs = [0,1,20,21,35,36,50,51].map(x => officeContent.numeral(x,'decimalEnclosedCircle')).join('');
    assert(glyphs === '⓪①⑳㉑㉟㊱㊿51', 'Circled numbering ' + glyphs);
  });

  await check('Inline pictures use rotated bounds for rendering and pagination', async () => {
    const picture = '<pic:pic xmlns:pic="http://schemas.openxmlformats.org/drawingml/2006/picture">' +
      '<pic:blipFill><a:blip r:embed="Rotate"/></pic:blipFill><pic:spPr>' +
      '<a:xfrm rot="5400000"><a:off x="0" y="0"/><a:ext cx="1143000" cy="571500"/></a:xfrm>' +
      '</pic:spPr></pic:pic>';
    const drawing = '<w:p><w:r><w:drawing><wp:inline><wp:extent cx="1143000" cy="571500"/>' +
      '<a:graphic xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">' +
      '<a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/picture">' +
      picture + '</a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>';
    const zip = await JSZip.loadAsync(await wordDocument(drawing + simple('After')));
    const path = 'word/_rels/document.xml.rels';
    zip.file(path, (await zip.file(path).async('string')).replace('</Relationships>',
      '<Relationship Id="Rotate" Target="media/rotate.png" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"/></Relationships>'));
    const tile = document.createElement('canvas');
    tile.width = 120;
    tile.height = 60;
    const ctx = tile.getContext('2d');
    ctx.fillStyle = '#CC281E';
    ctx.fillRect(0,0,60,60);
    ctx.fillStyle = '#2674A0';
    ctx.fillRect(60,0,60,60);
    zip.file('word/media/rotate.png', tile.toDataURL().split(',')[1], { base64: true });
    const [, , frame] = await openBytes(await zip.generateAsync({ type: 'uint8array' }), 'docx');
    const image = document.querySelector('#word article img');
    const bounds = image.getBoundingClientRect();
    const page = image.closest('section').getBoundingClientRect();
    assert(Math.abs(bounds.width - 60) < 0.5 && Math.abs(bounds.height - 120) < 0.5, 'Rotated picture bounds');
    assert(image.closest('p').nextElementSibling.getBoundingClientRect().top >= bounds.bottom - 0.5, 'Text overlaps rotated image');
    await readFrame(frame, (ctx, canvas) => {
      const upper = colorAt(bounds, page, [0,0,0],.5,.25);
      const lower = colorAt(bounds, page, [0,0,0],.5,.75);
      const pixel = ([x, y]) => ctx.getImageData(Math.round(x * canvas.width), Math.round(y * canvas.height), 1, 1).data;
      const red = pixel(upper), blue = pixel(lower);
      assert(red[0] > red[2] + 30 && blue[2] > blue[0] + 30,
        'Rotation of the picture was missing in the JPEG ' + [...red] + ' / ' + [...blue]);
    });
  });

  await check('Word table controls show cached rows and cells and preserve the controls in saved files', async () => {
    const control = xml => '<w:sdt><w:sdtPr><w:alias w:val="Locked field"/></w:sdtPr><w:sdtContent>' +
      xml + '</w:sdtContent></w:sdt>';
    const cols = '<w:tblGrid><w:gridCol w:w="2000"/><w:gridCol w:w="2000"/></w:tblGrid>';
    const cell = value => '<w:tc>' + simple(value) + '</w:tc>';
    const row = '<w:tr>' + control(cell('First cell')) + cell('Second cell') + '</w:tr>';
    await openBytes(await wordDocument('<w:tbl>' + cols + control(row) + '</w:tbl>'), 'docx');
    const cells = [...document.querySelectorAll('#word article td')];
    assert(cells.map(c => c.textContent).join('|') === 'First cell|Second cell', 'Cached row or cell missing');
    assert((await text(0)).includes('First cell'), 'Cached value is absent from search');
    const saved = await receive(api.wordXml());
    assert(saved.includes('Locked field') && saved.includes('sdtContent'), 'Saved data lost the structured controls');
  });

  await check('Word groups use embedded picture bytes, crop each copy separately and skip external images', async () => {
    const pic = (id, x, side = 'l') => '<pic:pic xmlns:pic="http://schemas.openxmlformats.org/drawingml/2006/picture">' +
      '<pic:blipFill><a:blip r:embed="' + id + '"/><a:srcRect ' + side + '="50000"/></pic:blipFill>' +
      '<pic:spPr><a:xfrm><a:off x="' + x + '" y="0"/><a:ext cx="900000" cy="1000000"/></a:xfrm>' +
      '<a:prstGeom prst="rect"/></pic:spPr></pic:pic>';
    const group = '<wpg:wgp><wpg:grpSpPr><a:xfrm><a:ext cx="3810000" cy="1143000"/>' +
      '<a:chOff x="0" y="0"/><a:chExt cx="3810000" cy="1143000"/></a:xfrm></wpg:grpSpPr>' +
      pic('Local',0,'r') + pic('Same',950000) + pic('Web',1900000) + pic('Damaged',2850000) + '</wpg:wgp>';
    const zip = await JSZip.loadAsync(await wordDocument('<w:p>' + anchorXml(group) + '</w:p>'));
    const path = 'word/_rels/document.xml.rels';
    const rel = (id, target, mode = '') => '<Relationship Id="' + id + '" Target="' + target +
      '" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"' + mode + '/>';
    zip.file(path, (await zip.file(path).async('string')).replace('</Relationships>',
      rel('Local','media/ink.jpeg') + rel('Same','media/ink.jpeg') + rel('Web','https://example.invalid/s.png',' TargetMode="External"') +
      rel('Damaged', 'media/bad.png') + '</Relationships>'));
    const source = document.createElement('canvas');
    source.width = 64;
    source.height = 24;
    const ctx = source.getContext('2d');
    ctx.fillStyle = '#BD2520';
    ctx.fillRect(0,0,32,24);
    ctx.fillStyle = '#26748C';
    ctx.fillRect(32,0,32,24);
    zip.file('word/media/ink.jpeg', source.toDataURL('image/png').split(',')[1], { base64: true });
    zip.file('word/media/bad.png', '<svg xmlns="http://www.w3.org/2000/svg"><rect/></svg>');
    const [,,frame] = await openBytes(await zip.generateAsync({ type: 'uint8array' }), 'docx');
    const images = [...document.querySelectorAll('#word article img')];
    assert(images.length === 2 && images.every(img => img.src.startsWith('data:image/png;') && img.naturalWidth === 64),
      'MIME or relationship failure ' + images.length);
    const page = document.querySelector('#word section').getBoundingClientRect();
    await sample(frame, [colorAt(images[0].parentElement.getBoundingClientRect(), page, [189,37,32],.5,.4),
      colorAt(images[1].parentElement.getBoundingClientRect(), page, [38,116,140],.5,.4)]);
  });

  for (const extension of ['doc', 'docx']) {
    await check(extension + ' image relationships, MIME and rasterized colors', async () => {
      const [, , frame] = await open('word-image.' + extension);
      assert(typeof FileReader.prototype.readAsDataURL === 'function', 'The browser FileReader has been overwritten');
      const img = document.querySelector('#word article img');
      assert(img?.naturalWidth === 128 && img.src.startsWith('data:image/png;base64,'), 'Missing embedded image');
      await sample(frame, [[0.22, 0.27, 15, 118, 134], [0.39, 0.27, 234, 155, 64], [0.58, 0.27, 59, 89, 152]]);
    });

    await check(extension + ' visible drawings and anchored textbox', async () => {
      const [, , drawing] = await open('word-drawing.' + extension);
      await sample(drawing, [[76 / 595, 192 / 842, 38, 107, 153], [186 / 595, 192 / 842, 7, 126, 121],
        [296 / 595, 192 / 842, 216, 126, 0]]);
      const [, , box] = await open('word-textbox.' + extension);
      assert((await text(0)).includes('Check the units before submitting.'), 'Missing text inside drawing');
      await sample(box, [[140 / 595, 195 / 842, 230, 240, 253]]);
    });

    await check(extension + ' text flow preserves every numbered line and exact page ranges', async () => {
      const [count] = await open('word-flow.' + extension);
      assert(count === 3, 'Unexpected page count ' + count);
      let previous = 0;
      for (const end of [24, 51, 60]) {
        const index = [24, 51, 60].indexOf(end);
        const lines = Array.from((await text(index)).matchAll(/(\d\d)\. Explain/g), match => Number(match[1]));
        assert(lines.length === end - previous && lines.every((n, i) => n === previous + i + 1),
          'Wrong page break on page ' + index + ': ' + lines);
        previous = end;
      }
    });

    await check(extension + ' table preserves cell contents, order, horizontal direction and page boundary', async () => {
      const [count] = await open('word-table.' + extension);
      assert(count === 2, 'Unexpected table page count ' + count);
      const cells = [...document.querySelectorAll('#word td')];
      assert(cells.every(cell => getComputedStyle(cell).writingMode === 'horizontal-tb'), 'Unexpected vertical text');
      const a = await text(0), b = await text(1);
      const matches = [...(a + '\n' + b).matchAll(/R(\d+) \/ (\d)/g)];
      assert(matches.length === 123 && matches.every(([_, row, col], i) =>
        Number(row) === Math.floor(i / 3) + 2 && Number(col) === i % 3 + 1), 'Cells missing or reordered');
      assert(a.includes('R23 / 3') && !a.includes('R24 / 1') && b.includes('R24 / 1'), 'First row on page two missing');
    });
  }

  for (const extension of ['ppt', 'pptx']) {
    await check(extension + ' visible slide text includes all table cells and master labels, excluding prompts', async () => {
      await open('slides-table.' + extension);
      const table = await text(0);
      const rows = [...table.matchAll(/Round (\d) - (\d)/g)];
      assert(rows.length === 12 && rows.every(([_, row, col], i) => Number(row) === Math.floor(i / 3) + 1 &&
        Number(col) === i % 3 + 1), 'Lost table content');
      await open('slides-master.' + extension);
      const content = await text(1);
      assert(content.includes('Learning Lab') && !content.includes('单击此处') &&
        !content.includes('Click to edit'), 'Missing master text or visible template prompts');
    });
  }

  // Inspect shaped glyph positions, not a markup property. A tab remains a separator
  // in the extracted text and must move the printed content on both DOC and DOCX pages.
  function textRect(p, key) {
    const walker = document.createTreeWalker(p, NodeFilter.SHOW_TEXT);
    while (walker.nextNode()) {
      const node = walker.currentNode;
      const start = node.data.indexOf(key);
      if (start < 0) continue;
      const range = document.createRange();
      range.setStart(node, start);
      range.setEnd(node, start + key.length);
      return range.getBoundingClientRect();
    }
    throw new Error('Missing label ' + key);
  }
  function atTab(p, key, expected, fraction = 0) {
    const rect = textRect(p, key);
    const found = rect.left + fraction * rect.width - p.getBoundingClientRect().left;
    assert(Math.abs(found - expected) < 1.25, key + ' expected at ' + expected + 'px, got ' + found + 'px');
  }

  for (const ext of ['doc', 'docx']) {
    await check(ext + ' uses both explicit tab stops for all rows, including the exported JPEG', async () => {
      const [, , frame] = await open('word-tabstops.' + ext);
      const section = document.querySelector('#word section.docx');
      const rows = Array.from(section.querySelectorAll('article p')).filter(p => p.textContent.includes('Term '));
      assert(rows.length === 4, 'Rows missing');
      for (const [i, p] of rows.entries()) {
        atTab(p, 'Sample ' + (i + 1), 168);
        atTab(p, String((i + 1) * 12), 376);
      }
      assert(/Term 1\s+Sample 1\s+12/.test(await text(0)), 'Lost the tab text boundary');
      await withFrame(frame, bitmap => {
        const canvas = document.createElement('canvas');
        canvas.width = bitmap.width;
        canvas.height = bitmap.height;
        const ctx = canvas.getContext('2d');
        ctx.drawImage(bitmap, 0, 0);
        const bounds = section.getBoundingClientRect();
        const box = textRect(rows[0], '12');
        const sx = bitmap.width / bounds.width, sy = bitmap.height / bounds.height;
        const rgba = ctx.getImageData((box.left - bounds.left) * sx, (box.top - bounds.top) * sy,
          Math.ceil(box.width * sx), Math.ceil(box.height * sy)).data;
        let dark = 0;
        for (let i = 0; i < rgba.length; i += 4) if (rgba[i] < 150) dark++;
        assert(dark > 8, 'Rightmost column missing from page pixels');
      });
    });
  }

  await check('Word aligns centered, trailing and decimal fields across differently formatted runs', async () => {
    const tab = (pos, val, leader) => '<w:tab w:pos="' + pos + '" w:val="' + val +
      (leader ? '" w:leader="' + leader : '') + '"/>';
    const paragraph = (props, content) => '<w:p><w:pPr><w:tabs>' + props + '</w:tabs></w:pPr>' +
      '<w:r><w:t>Label</w:t><w:tab/>' + content + '</w:r></w:p>';
    const runs = (first, second) => '<w:t>' + first + '</w:t></w:r><w:r><w:rPr><w:b/></w:rPr><w:t>' +
      second + '</w:t>';
    const bytes = await wordDocument(
      paragraph(tab(3600, 'center'), '<w:t>Centered</w:t>') +
      paragraph(tab(5400, 'right', 'dot'), runs('Output', 'Tail')) +
      paragraph(tab(3960, 'decimal'), runs('2134', '.65')) +
      paragraph(tab(3960, 'decimal'), '<w:t>55.5</w:t>') +
      paragraph(tab(3960, 'decimal'), '<w:t>391</w:t>'));
    await openBytes(bytes, 'docx');
    const rows = document.querySelectorAll('#word article p');
    atTab(rows[0], 'Centered', 240, .5);
    atTab(rows[1], 'Tail', 360, 1);
    atTab(rows[2], '.65', 264);
    atTab(rows[3], '.5', 264);
    atTab(rows[4], '391', 264, 1);
    assert(/Label\s+OutputTail/.test(await text(0)), 'Leader leaked into searchable text');
  });

  await check('Inherited Word tab stops accumulate, clear by position, then resume on the document grid', async () => {
    const entries = '<w:tabs><w:tab w:val="clear" w:pos="900"/><w:tab w:val="left" w:pos="3000"/></w:tabs>';
    const body = '<w:p><w:pPr><w:pStyle w:val="row"/>' + entries + '</w:pPr>' +
      '<w:r><w:t>A</w:t><w:tab/><w:t>B</w:t><w:tab/><w:t>C</w:t><w:tab/><w:t>D</w:t>' +
      '<w:tab/><w:t>E</w:t></w:r></w:p>' +
      '<w:p><w:r><w:tab/><w:tab/><w:t>Auto</w:t><w:br/><w:tab/><w:t>New line</w:t></w:r></w:p>';
    const zip = await JSZip.loadAsync(await wordDocument(body));
    const styles = await zip.file('word/styles.xml').async('string');
    const style = (id, basedOn, coords) => '<w:style w:type="paragraph" w:styleId="' + id + '">' +
      (basedOn ? '<w:basedOn w:val="' + basedOn + '"/>' : '') + '<w:pPr><w:tabs>' +
      coords.map(pos => '<w:tab w:val="left" w:pos="' + pos + '"/>').join('') + '</w:tabs></w:pPr></w:style>';
    zip.file('word/styles.xml', styles.replace('</w:styles>', style('baseRow', '', [900, 1800]) +
      style('row', 'baseRow', [4200]) + '</w:styles>'));
    const settings = await zip.file('word/settings.xml').async('string');
    zip.file('word/settings.xml', settings.replace(/<w:defaultTabStop[^>]*\/>/, '<w:defaultTabStop w:val="720"/>'));
    await openBytes(await zip.generateAsync({ type: 'uint8array' }), 'docx');
    const [p, fallback] = document.querySelectorAll('#word article p');
    atTab(p, 'B', 120);
    atTab(p, 'C', 200);
    atTab(p, 'D', 280);
    atTab(p, 'E', 336);
    atTab(fallback, 'Auto', 96);
    atTab(fallback, 'New line', 48);
  });

  await check('Word uses East Asian line metrics only for automatic spacing outside a document grid', async () => {
    const paragraph = (sentence, rule, value) => '<w:p><w:pPr><w:spacing w:lineRule="' + rule +
      '" w:line="' + value + '" w:before="0" w:after="0"/></w:pPr>' +
      '<w:r><w:rPr><w:sz w:val="28"/></w:rPr><w:t>' + sentence + '</w:t></w:r></w:p>';
    const bytes = await wordDocument(paragraph('春日的山谷 15:30', 'auto', 276) +
      paragraph('観察のポイント', 'auto', 276) + paragraph('과학 수업 관찰 기록', 'auto', 276) +
      paragraph('固定行距', 'exact', 320) + paragraph('Latin text', 'auto', 276));
    const zip = await JSZip.loadAsync(bytes);
    const source = await zip.file('word/document.xml').async('string');
    zip.file('word/document.xml', source.replace(/<w:docGrid[^>]*\/>/, '<w:docGrid w:linePitch="360"/>'));
    await openBytes(await zip.generateAsync({ type: 'uint8array' }), 'docx');
    const heights = Array.from(document.querySelectorAll('#word article p'), p => p.getBoundingClientRect().height);
    assert(heights.length === 5 && heights.slice(0, 3).every(h => h > 28 && h < 40), 'Crowded East Asian lines ' + heights);
    assert(heights[3] < 26 && heights[4] < 26, 'Explicit or non-CJK spacing changed ' + heights);
  });

  await check('Word character pitch combines grid and run spacing with opt-outs, including explicit page breaks', async () => {
    const p = (props, content) => '<w:p><w:pPr><w:spacing w:lineRule="exact" w:line="240" w:after="0"/>' +
      props + '</w:pPr>' + content + '</w:p>';
    const run = (label, free = false) => '<w:r><w:rPr><w:sz w:val="20"/><w:spacing w:val="15"/>' +
      (free ? '<w:snapToGrid w:val="0"/>' : '') + '</w:rPr><w:t>' + label + '</w:t></w:r>';
    const content = p('', run('甲') + run('乙', true)) + p('<w:adjustRightInd w:val="0"/>', run('丙')) +
      p('<w:snapToGrid w:val="0"/>', run('丁') + '<w:r><w:br w:type="page"/></w:r>' + run('分頁')) +
      p('', run('復帰'));
    const zip = await JSZip.loadAsync(await wordDocument(content));
    const path = 'word/document.xml';
    zip.file(path, (await zip.file(path).async('string')).replace(/<w:docGrid[^>]*\/>/,
      '<w:docGrid w:type="linesAndChars" w:linePitch="280" w:charSpace="6144"/>'));
    const [count] = await openBytes(await zip.generateAsync({ type: 'uint8array' }), 'docx');
    const ps = [...document.querySelectorAll('#word article > p')].filter(node => node.textContent.trim());
    const gaps = ps.flatMap(node => [...node.querySelectorAll('span')].filter(n => n.textContent)
      .map(n => Math.round(parseFloat(getComputedStyle(n).letterSpacing) * 10) / 10));
    assert(count === 2 && gaps.join() === '3,1,3,1,1,3', 'Grid tracking leaked across a break ' + gaps);
    assert(parseFloat(getComputedStyle(ps[0]).marginRight) > 0 && parseFloat(getComputedStyle(ps[1]).marginRight) === 0,
      'Automatic indent must respect the document grid');
    assert(ps.every(p => Math.abs(p.getBoundingClientRect().height - 16) < .25), 'Line box drift in exact CJK text');
  });

  await check('Word retains table indentation, centering, fixed mixed-font lines and one-point empty rows', async () => {
    const cell = (rule, h, content) => '<w:tr><w:tc><w:p><w:pPr><w:spacing w:lineRule="' + rule +
      '" w:line="' + h + '" w:before="0" w:after="0"/><w:rPr><w:sz w:val="2"/></w:rPr></w:pPr>' +
      content + '</w:p></w:tc></w:tr>';
    const run = (font, content) => '<w:r><w:rPr><w:rFonts w:ascii="' + font + '"/><w:sz w:val="16"/></w:rPr>' +
      '<w:t>' + content + '</w:t></w:r>';
    const table = position => '<w:tbl><w:tblPr>' + position + '<w:tblW w:type="dxa" w:w="3300"/>' +
      '<w:tblLayout w:type="fixed"/></w:tblPr><w:tblGrid><w:gridCol w:w="3300"/></w:tblGrid>' +
      cell('exact', 200, run('Arial','A') + run('Times New Roman','B') + run('MS Mincho','日本語')) +
      cell('atLeast', 80, '') + cell('atLeast', 0, run('Arial', '横書き')) + '</w:tbl>';
    await openBytes(await wordDocument(table('<w:tblInd w:type="dxa" w:w="600"/>') + simple('Check') +
      table('<w:tblpPr w:tblpXSpec="center" w:leftFromText="142" w:rightFromText="142"/>')), 'docx');
    const body = document.querySelector('#word article').getBoundingClientRect();
    const [a, b] = [...document.querySelectorAll('#word article > table')].map(t => t.getBoundingClientRect());
    assert(Math.abs(a.left - body.left - 40) <= 1 && Math.abs(b.left + b.right - body.left - body.right) < 2,
      'Table indent or text-wrap side distances applied incorrectly');
    const hs = [...document.querySelectorAll('#word article > table:first-child p')].map(p => p.getBoundingClientRect().height);
    assert(hs.length === 3 && Math.abs(hs[0] - 200 / 15) < .15 && Math.abs(hs[1] - 80 / 15) < .15 &&
      hs[2] >= 13 && hs[2] < 19, 'Unexpected fixed / minimum row heights ' + hs);
  });

  await check('Word obeys confirmed row continuation marks near the page margin without repeating text', async () => {
    const fixed = (s, h) => '<w:p><w:pPr><w:spacing w:before="0" w:after="0" w:lineRule="exact" w:line="' +
      h + '"/></w:pPr>' + s + '</w:p>';
    const part = (before, after, cached) => '<w:tc>' + fixed((before ? runXml(before) : '') + '<w:r>' +
      (cached ? '<w:lastRenderedPageBreak/>' : '') + '<w:t>' + after + '</w:t></w:r>', 280) +
      fixed(runXml('End' + after), 280) + '</w:tc>';
    for (const marked of [true, false]) {
      const table = '<w:tbl><w:tblGrid><w:gridCol w:w="3000"/><w:gridCol w:w="3000"/></w:tblGrid>' +
        '<w:tr><w:tc>' + fixed(runXml('Heading A'), 260) + '</w:tc><w:tc>' + fixed(runXml('Heading B'), 260) +
        '</w:tc></w:tr><w:tr>' + part('Before', 'After', true) + part('', 'Companion', marked) + '</w:tr></w:tbl>';
      const body = fixed(runXml('Start'), 12930) + table + fixed(runXml('Following'), 600);
      const [count] = await openBytes(await wordDocument(body), 'docx');
      const a = await text(0), b = await text(1);
      assert(count === 2 && a.includes('Before') && b.includes('Following') &&
        b.includes('After') === marked && b.includes('Companion') === marked &&
        (a + b).split('After').length === 3 && (a + b).split('Companion').length === 3,
        'Incorrect use of saved row marks ' + [count,a,b]);
    }
  });

  await check('Word East Asian width balancing preserves passages and spaces while aligning repeated gaps', async () => {
    const bytes = await wordDocument('<w:p><w:r><w:rPr><w:rFonts w:ascii="Arial" w:eastAsia="SimSun"/>' +
      '<w:sz w:val="24"/></w:rPr><w:t>One    Two Three</w:t></w:r></w:p>');
    for (const flag of [0, 1]) {
      const zip = await JSZip.loadAsync(bytes);
      const source = await zip.file('word/settings.xml').async('string');
      const settings = source.replace(/<w:balanceSingleByteDoubleByteWidth[^>]*\/>/g, '')
        .replace('<w:compat>', '<w:compat><w:balanceSingleByteDoubleByteWidth w:val="' + flag + '"/>');
      zip.file('word/settings.xml', settings);
      await openBytes(await zip.generateAsync({ type: 'uint8array' }), 'docx');
      const p = document.querySelector('#word article p');
      const gap = textRect(p, 'Two').left - textRect(p, 'One').right;
      const single = textRect(p, 'Three').left - textRect(p, 'Two').right;
      assert(flag ? Math.abs(gap - 32) < 1 : Math.abs(gap - single * 4) < 1, 'Unexpected gap ' + gap + '/' + single);
      assert((await text(0)).includes('One    Two Three'), 'Spaces lost during extraction');
    }
  });

  await check('Word splits long paragraphs without losing runs, text, headers or footers', async () => {
    const labels = Array.from({ length: 980 }, (_, i) => 'token' + i);
    const data = await wordDocument(simple(labels.join(' ')), 'word-header.docx');
    const [count] = await openBytes(data, 'docx');
    assert(count >= 3 && count < 10, 'Expected multiple pages, received ' + count);
    const actual = [];
    for (let i = 0; i < count; i++) {
      const page = await text(i);
      assert(page.includes('Weekly practice') && page.includes('Worksheet 8'), 'Missing repeated header/footer');
      actual.push(...page.match(/token\d+/g));
    }
    assert(labels.join(' ') === actual.join(' '), 'Lost or duplicate words across page boundaries');
  });

  function borderedWord(body) {
    return modify('word-basic.docx', 'word/document.xml', xml =>
      xml.replace(/<w:body>[\s\S]*<\/w:body>/, '<w:body>' + body + '</w:body>'));
  }
  const borderSection = (border, top = 1440) => '<w:sectPr><w:pgSz w:w="12240" w:h="15840"/>' +
    '<w:pgMar w:left="1440" w:right="1440" w:top="' + top + '" w:bottom="1440"/>' + border + '</w:sectPr>';
  await check('Word prints the four strokes of a border-only page at their authored offsets', async () => {
    const sides = ['top', 'left', 'bottom', 'right'].map(name =>
      '<w:' + name + ' w:space="24" w:sz="48" w:color="auto" w:val="single"/>').join('');
    const [count, , frame] = await openBytes(await borderedWord(borderSection(
      '<w:pgBorders w:offsetFrom="page">' + sides + '</w:pgBorders>')), 'docx');
    assert(count === 1 && !await text(0), 'A page border created body text');
    const page = document.querySelector('#word section.docx');
    assert(page.scrollHeight === 1056 && page.scrollWidth === 816, 'Border changed the paper extent');
    await sample(frame, [[36 / 816, .5, 0, 0, 0], [780 / 816, .5, 0, 0, 0], [.5, 36 / 1056, 0, 0, 0],
      [.5, 1020 / 1056, 0, 0, 0], [.5, 27 / 1056, 255, 255, 255], [.5, 46 / 1056, 255, 255, 255]]);
  });
  await check('Word page borders follow sections across explicit breaks without shifting text', async () => {
    const br = '<w:p><w:r><w:br w:type="page"/></w:r></w:p>';
    const body = (first, later) => simple('Page one') + br + simple('Page two') + '<w:p><w:pPr>' +
      borderSection(first) + '</w:pPr></w:p>' + simple('Page three') + br + simple('Page four') + borderSection(later);
    const geometry = () => [...document.querySelectorAll('#word section.docx')].map(page => {
      const paragraph = page.querySelector('article p');
      const box = page.getBoundingClientRect(), p = paragraph.getBoundingClientRect();
      return [box.width, box.height, p.top - box.top, p.left - box.left, paragraph.innerText];
    });
    await openBytes(await borderedWord(body('', '')), 'docx');
    const before = JSON.stringify(geometry());
    const first = '<w:pgBorders w:offsetFrom="page" w:display="firstPage">' +
      '<w:top w:val="single" w:sz="48" w:space="24" w:color="E62020"/></w:pgBorders>';
    const later = '<w:pgBorders w:display="notFirstPage" w:zOrder="back">' +
      '<w:left w:val="single" w:sz="48" w:space="12" w:color="1030D0"/>' +
      '<w:right w:val="nil"/><w:top w:val="double" w:sz="48"/><w:bottom w:val="dashed" w:sz="24"/></w:pgBorders>';
    const [count,, frame] = await openBytes(await borderedWord(body(first, later)), 'docx');
    assert(count === 4 && before === JSON.stringify(geometry()), 'Changing borders changed text flow');
    const layers = [...document.querySelectorAll('#word section.docx')].map(p => p.querySelector('.office-page-border'));
    assert(layers[0] && !layers[1] && !layers[2] && layers[3], 'Wrong first page or section');
    const style = getComputedStyle(layers[3]);
    assert(style.borderTopStyle === 'double' && style.borderBottomStyle === 'dashed' && style.borderRightStyle === 'none',
      'Missing or spurious side');
    await sample(frame, [[.5, 36 / 1056, 230, 32, 32]]);
    await sample(await receive(api.page(3)), [[76 / 816, .5, 16, 48, 208], [94 / 816, .5, 255, 255, 255]]);
  });
  await check('Automatic Word continuations keep the non-first-page border and clamp oversized spacing', async () => {
    const body = Array.from({ length: 125 }, (_, i) => simple('Automatic row ' + i)).join('');
    const style = '<w:pgBorders w:offsetFrom="text" w:display="notFirstPage">' +
      '<w:left w:val="dotted" w:space="200" w:sz="24"/></w:pgBorders>';
    const [count] = await openBytes(await borderedWord(body + borderSection(style)), 'docx');
    assert(count > 1, 'No automatic continuation');
    for (const [i, page] of [...document.querySelectorAll('#word section.docx')].entries()) {
      const edge = page.querySelector('.office-page-border');
      assert(i ? edge && edge.style.left === '0px' && edge.style.borderLeftStyle === 'dotted' : !edge,
        'Wrong continuation border ' + i);
      assert(page.scrollWidth === 816, 'Border leaked outside page');
    }
  });
  await check('Word front and back page borders respect overlapping paragraph shading in exported pixels', async () => {
    const body = '<w:p><w:pPr><w:shd w:val="clear" w:fill="22AA44"/><w:spacing w:line="720" w:lineRule="exact"/>' +
      '</w:pPr><w:r><w:t>Shaded line</w:t></w:r></w:p>';
    for (const order of ['front', 'back']) {
      const border = '<w:pgBorders w:offsetFrom="page" w:zOrder="' + order + '">' +
        '<w:top w:val="single" w:sz="48" w:space="27" w:color="E62020"/></w:pgBorders>';
      const [,, frame] = await openBytes(await borderedWord(body + borderSection(border, 480)), 'docx');
      await sample(frame, [[.55, 40 / 1056, ...(order === 'front' ? [230, 32, 32] : [34, 170, 68])]]);
    }
  });

  await check('Word repeated explicit page breaks, continuous sections and authored page orientation', async () => {
    const repeated = '<w:p><w:r><w:t>One</w:t><w:br w:type="page"/><w:t>Two</w:t>' +
      '<w:br w:type="page"/><w:t>Three</w:t></w:r></w:p>';
    let [count] = await openBytes(await wordDocument(repeated), 'docx');
    assert(count === 3, 'Repeated break within a run was lost, got ' + count);
    for (let page = 0; page < count; page++) assert((await text(page)).trim() === ['One', 'Two', 'Three'][page], 'Wrong page text');
    const section = type => '<w:p><w:pPr><w:sectPr>' + (type ? '<w:type w:val="' + type + '"/>' : '') +
      '<w:pgSz w:w="11906" w:h="16838"/></w:sectPr></w:pPr></w:p>';
    const continuous = simple('Before') + section('nextPage') + simple('After') +
      section('continuous') + simple('New sheet');
    [count] = await openBytes(await wordDocument(continuous), 'docx');
    assert(count === 2 && (await text(0)).includes('After') && !(await text(0)).includes('New sheet') &&
      (await text(1)).includes('New sheet'), 'Section start type came from the preceding section');
    [count] = await openBytes(await wordDocument(simple('Alone') + section('continuous') + simple('Next')), 'docx');
    assert(count === 2 && (await text(1)).includes('Next'), 'Omitted section type must default to next page');
    [count] = await open('word-section.docx');
    assert(count === 2, 'Distinct page orientations should use distinct pages');
    const pages = [...document.querySelectorAll('#word section.docx')];
    assert(pages[0].offsetWidth < pages[0].offsetHeight && pages[1].offsetWidth > pages[1].offsetHeight, 'Orientation lost');
  });

  await check('Staged Word page cancellation restores the committed document and releases pending markup', async () => {
    await open('word-mixed.docx');
    const original = await text(0);
    send(await load('word-flow.docx'));
    await receive(api.open('docx', 1));
    api.discard();
    const after = await text(0);
    assert(original === after && document.querySelector('#word article')?.innerText.includes('W02TEST'), 'Committed Word DOM lost');
    await rejected(api.textPage(-1));
    api.close();
    assert(!document.querySelector('#word article'), 'Word DOM retained after closing');
  });

  await check('Input type and corrupt XML rejection leave active presentation unchanged', async () => {
    await open('slides-basic.pptx');
    const original = await text(0);
    send(await modify('word-basic.docx', 'word/document.xml', xml =>
      xml.replace('<w:document ', '<!DOCTYPE test><w:document ')));
    await rejected(api.open('docx', 0));
    api.discard();
    send(await load('slides-basic.pptx'));
    await rejected(api.open('unknown', 0));
    api.discard();
    assert(await text(0) === original, 'Committed slide text changed after invalid open');
  });

  async function withFrame(frame, callback) {
    const bytes = Uint8Array.from(atob(frame[0]), c => c.charCodeAt(0));
    const bitmap = await createImageBitmap(new Blob([bytes], { type: 'image/jpeg' }));
    try { return callback(bitmap); }
    finally { bitmap.close(); }
  }

  await check('Small thumbnails preserve the next full-size frame and animation metadata', async () => {
    for (const name of ['word-image.docx', 'slides-animation.pptx', 'slides-portrait.pptx']) {
      const [, , first] = await open(name);
      const thumb = await receive(api.page(0, 0, 240));
      const full = await receive(api.page(0, 0));
      const edge = frame => withFrame(frame, bitmap => Math.max(bitmap.width, bitmap.height));
      const size = await edge(thumb);
      assert(size > 230 && size <= 240, name + ' thumbnail size ' + size);
      assert((await edge(full)) === (await edge(first)) && (await edge(full)) > 1000, name + ' full size changed');
      assert(thumb[5] === first[5] && full[5] === first[5], name + ' animation changed');
    }
    api.close();
    await rejected(api.textPage(0));
    await rejected(api.page(0));
    assert(!document.querySelector('#word section.docx'), 'Word remained attached after close');
  });

  async function chartBytes(type) {
    const ppt = new PptxGenJS();
    const slide = ppt.addSlide();
    slide.addChart(ppt.ChartType[type], [{ name: 'Attendance', labels: ['March', 'April', 'May'], values: [42, 67, 86] }],
      { x: 0.5, y: 0.5, w: 8, h: 4.3, showLegend: true, showTitle: true, title: 'School terms',
        chartColors: ['3366BB', '33AA88', 'DD9922'], showValue: true });
    return new Uint8Array(await ppt.write({ outputType: 'arraybuffer' }));
  }
  for (const type of ['bar', 'pie']) {
    await check(type + ' chart paints colored areas, with selectable labels and cached values', async () => {
      const [, , frame] = await openBytes(await chartBytes(type), 'pptx');
      const content = await text(0);
      const pixels = await withFrame(frame, bitmap => {
        const canvas = document.createElement('canvas');
        canvas.width = 200;
        canvas.height = 120;
        const ctx = canvas.getContext('2d');
        ctx.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
        const rgba = ctx.getImageData(0, 0, canvas.width, canvas.height).data;
        let colored = 0;
        for (let i = 0; i < rgba.length; i += 4) {
          const r = rgba[i], g = rgba[i + 1], b = rgba[i + 2];
          if (Math.max(r, g, b) - Math.min(r, g, b) > 35) colored++;
        }
        return colored;
      });
      assert(pixels > 500, type + ' chart colors missing ' + pixels + ' text ' + content);
      for (const item of ['School terms', 'Attendance', 'April', 'May', '67', '86']) {
        assert(content.includes(item), 'Missing ' + item + ' in ' + content);
      }
    });
  }

  async function missingFonts(name) {
    const zip = await JSZip.loadAsync(await load(name));
    for (const [path, entry] of Object.entries(zip.files)) {
      if (!/\.xml$/i.test(path) || !/^(word|ppt)\//.test(path)) continue;
      const xml = await entry.async('string');
      const replaced = xml.replace(/(typeface|w:ascii|w:eastAsia|w:hAnsi|w:cs)="([^"]+)"/g,
        (_, attr, family) => attr + '="Uninstalled ' + family + ' UI Check"');
      if (replaced !== xml) zip.file(path, replaced);
    }
    return await zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE' });
  }
  await check('Word reflows unavailable Office fonts with Latin and CJK system fallbacks', async () => {
    const [count] = await openBytes(await missingFonts('word-flow.docx'), 'docx');
    const spans = [...document.querySelectorAll('#word article span')];
    const family = getComputedStyle(spans.find(s => s.innerText.includes('Explain'))).fontFamily;
    assert(family.includes('Uninstalled') && family.includes('HarmonyOS Sans') && family.includes('Noto Sans CJK SC') &&
      family.endsWith('sans-serif'), 'Missing mobile stack ' + family);
    assert(count >= 2 && count <= 5, 'Unexpected pagination ' + count);
    const rows = [];
    for (let index = 0; index < count; index++) {
      const body = await text(index);
      rows.push(...Array.from(body.matchAll(/(\d\d)\. Explain/g), match => Number(match[1])));
      const section = document.querySelectorAll('#word section.docx')[index];
      assert(section.scrollWidth <= section.clientWidth + 2, 'Horizontal overflow on page ' + index);
    }
    assert(rows.length === 60 && rows.every((n, i) => n === i + 1), 'Missing rows with unavailable fonts');
    await openBytes(await missingFonts('word-multilingual.docx'), 'docx');
    const block = await text(0);
    for (const term of ['三角形', '実験を記録', 'Energía', 'الكتابة', 'Проверка']) {
      assert(block.includes(term), 'Lost script ' + term);
    }
  });

  await check('Presentation with unavailable theme fonts paints its title without named desktop faces', async () => {
    const [, , frame] = await openBytes(await missingFonts('slides-titlelayout.pptx'), 'pptx');
    const content = await text(0);
    assert(content.includes('Lesson') && content.includes('standard layout'), 'Missing presentation title');
    await withFrame(frame, bitmap => {
      const canvas = document.createElement('canvas');
      const ctx = canvas.getContext('2d');
      ctx.drawImage(bitmap, 0, 0, 300, 150);
      const data = ctx.getImageData(0, 0, 300, 150).data;
      let dark = 0;
      for (let i = 0; i < data.length; i += 4) if (Math.min(data[i], data[i + 1], data[i + 2]) < 195) dark++;
      assert(dark > 100, 'Title bitmap missing');
    });
  });

  await check('Discarded Word edit leaves the previous export and page text unchanged', async () => {
    await open('word-basic.docx');
    const previous = await text(0);
    const before = await receive(api.wordXml());
    const pending = api.replaceParagraph(0, 'Do not commit this text', 0);
    await Promise.resolve();
    api.discard();
    await rejected(pending);
    await new Promise(resolve => setTimeout(resolve, 75));
    assert((await text(0)) === previous, 'Canceled edit changed displayed text');
    assert((await receive(api.wordXml())) === before, 'Canceled edit changed active package');
  });

  await check('Office archive checks reject malformed and oversized declarations before rendering', async () => {
    await open('word-basic.docx');
    const retained = await text(0);
    async function fail(bytes, expected) {
      send(bytes);
      const id = api.open('docx', 0);
      let reason = '';
      try { await receive(id); } catch (error) { reason = error.message; }
      assert(reason.includes(expected) && !reason.startsWith('error:viewer:'), 'Wrong rejection ' + reason);
      api.discard();
    }
    const mb = 1024 * 1024;
    assert(!api.begin(48 * mb + 1), 'Oversized file accepted');
    const zip = new JSZip();
    for (let i = 0; i < 4; i++) zip.file('small' + i + '.xml', '<one/>');
    // No large payload is allocated. Only the size metadata of these tiny records changes.
    const small = await zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE', streamFiles: true });
    function declared(sizes) {
      const bytes = small.slice();
      const data = new DataView(bytes.buffer);
      let pos = data.getUint32(bytes.length - 6, true);
      for (const size of sizes) {
        assert(data.getUint32(pos, true) === 0x02014b50, 'Directory marker');
        data.setUint32(pos + 24, size, true);
        pos += 46 + data.getUint16(pos + 28, true) + data.getUint16(pos + 30, true) + data.getUint16(pos + 32, true);
      }
      return bytes;
    }
    await fail(declared([64 * mb + 1]), 'ZIP size');
    await fail(declared([64 * mb, 64 * mb, 64 * mb, 1]), 'ZIP size');
    await fail(small.slice(0, -2), 'Invalid Office archive');
    const tooMany = small.slice();
    const end = new DataView(tooMany.buffer);
    end.setUint16(tooMany.length - 14, 15001, true);
    end.setUint16(tooMany.length - 12, 15001, true);
    await fail(tooMany, 'Invalid Office archive');
    assert((await text(0)) === retained, 'Rejected file replaced active document');
  });

  await check('Preview strips external media relationships while saved Word retains original links', async () => {
    const remote = 'https://offline-fixture.invalid/linked-image.png';
    const fetchOriginal = window.fetch;
    const attempts = [];
    const previews = [];
    const original = officeContent.localView;
    window.fetch = async (input, init) => {
      const url = new URL(input.url || input, document.baseURI);
      if (url.origin !== location.origin) {
        attempts.push(url.origin);
        throw new Error('No network');
      }
      return fetchOriginal(input, init);
    };
    officeContent.localView = async (...args) => {
      const sanitized = await original(...args);
      previews.push(sanitized);
      return sanitized;
    };
    try {
      for (const [name, part, kind] of [
        ['word-image.docx', 'word/_rels/document.xml.rels', 'docx'],
        ['slides-image.pptx', 'ppt/slides/_rels/slide1.xml.rels', 'pptx']
      ]) {
        const source = await modify(name, part, input => {
          const doc = new DOMParser().parseFromString(input, 'application/xml');
          const relation = [...doc.getElementsByTagNameNS('*', 'Relationship')]
            .find(node => node.getAttribute('Type').endsWith('/image'));
          relation.setAttribute('TargetMode', 'External');
          relation.setAttribute('Target', remote);
          return new XMLSerializer().serializeToString(doc);
        });
        const [count] = await openBytes(source, kind);
        assert(count > 0 && (await text(0)).length > 0, 'Document text was lost');
        assert(!(await previews.at(-1).file(part).async('string')).includes(remote), 'External target reached renderer');
        assert(!document.querySelector('#word img[src^="http"], #word a[href]'), 'Active network link in preview');
        if (kind === 'docx') {
          const exported = await JSZip.loadAsync(await receive(api.wordFile()), { base64: true });
          assert((await exported.file(part).async('string')).includes(remote), 'External link removed from saved file');
        }
      }
      assert(!attempts.length && previews.length === 2, 'Unexpected external access ' + attempts.length);
    } finally {
      window.fetch = fetchOriginal;
      officeContent.localView = original;
    }
  });

  await check('Old extensions with RTF and OOXML contents still open locally', async () => {
    const rtf = '{\\rtf1\\ansi\\deff0\\fs32 RTF \\b practice\\b0  text\\par Second paragraph.}';
    const [count] = await openBytes(new TextEncoder().encode(rtf), 'doc');
    const body = await text(0);
    assert(count === 1 && body.includes('practice') && body.includes('Second paragraph'), 'RTF text lost');
    const [wordCount] = await openBytes(await load('word-flow.docx'), 'doc');
    assert(wordCount === 3 && (await text(2)).includes('60. Explain'), 'OOXML under .doc extension');
    const [slideCount] = await openBytes(await load('slides-titlelayout.pptx'), 'ppt');
    assert(slideCount === 1 && (await text(0)).includes('Lesson'), 'OOXML under .ppt extension');
    send(new TextEncoder().encode('This is not an Office file'));
    await rejected(api.open('doc', 0));
    api.discard();
    assert((await text(0)).includes('Lesson'), 'Rejected legacy file replaced the active presentation');
  });

  for (const extension of ['doc', 'docx', 'ppt', 'pptx']) {
    await check(extension + ' list retains the displayed sequence in extracted text', async () => {
      const word = extension.startsWith('d');
      await open((word ? 'word' : 'slides') + '-list.' + extension);
      const lines = await text(0);
      for (const [index, label] of (word ? ['Measure', 'Record', 'Explain'] : ['Observe', 'Change', 'Compare']).entries()) {
        assert(lines.includes((index + 1) + '. ' + label), 'Missing list item ' + index + ' in ' + lines);
      }
    });
  }

  await check('Word nested counters restart at parent changes and survive pagination', async () => {
    const block = (level, label) => '<w:p><w:pPr><w:numPr><w:ilvl w:val="' + level +
      '"/><w:numId w:val="42"/></w:numPr></w:pPr><w:r><w:t>' + label + '</w:t></w:r></w:p>';
    const body = Array.from({ length: 36 }, (_, i) =>
      block(0, 'Question ' + i) + block(1, 'First part') + block(1, 'Second part')).join('');
    const zip = await JSZip.loadAsync(await wordDocument(body, 'word-list.docx'));
    const numbering = '<w:numbering xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">' +
      '<w:abstractNum w:abstractNumId="22">' +
      '<w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:lvlText w:val="%1."/></w:lvl>' +
      '<w:lvl w:ilvl="1"><w:start w:val="1"/><w:numFmt w:val="lowerLetter"/><w:lvlText w:val="%1.%2)"/></w:lvl>' +
      '</w:abstractNum><w:num w:numId="42"><w:abstractNumId w:val="22"/>' +
      '<w:lvlOverride w:ilvl="0"><w:startOverride w:val="3"/></w:lvlOverride></w:num></w:numbering>';
    zip.file('word/numbering.xml', numbering);
    const [count] = await openBytes(await zip.generateAsync({ type: 'uint8array' }), 'docx');
    assert(count > 1, 'Expected several pages');
    const paragraphs = [];
    for (let index = 0; index < count; index++) paragraphs.push(...await receive(api.textPage(index)));
    assert(paragraphs.length === 108, 'Unexpected number of list paragraphs');
    for (let i = 0; i < 36; i++) {
      const label = i + 3;
      assert(paragraphs[3 * i].startsWith(label + '. Question') &&
        paragraphs[3 * i + 1].startsWith(label + '.a) First') &&
        paragraphs[3 * i + 2].startsWith(label + '.b) Second'), 'Counter changed at ' + label);
    }
  });

  await check('Final Word columns flow to the bottom margin without off-page overflow', async () => {
    await open('word-columns.docx');
    const article = document.querySelector('#word article');
    const rows = [...article.querySelectorAll('p')];
    const first = rows[0].offsetLeft;
    const leftBottom = Math.max(...rows.filter(p => p.offsetLeft === first).map(p => p.offsetTop + p.offsetHeight));
    const rightBottom = Math.max(...rows.filter(p => p.offsetLeft > first).map(p => p.offsetTop + p.offsetHeight));
    assert(leftBottom > rightBottom && rightBottom > 0 && article.scrollWidth <= article.clientWidth + 2,
      'Unexpected column flow ' + [leftBottom, rightBottom, article.clientWidth, article.scrollWidth]);
  });

  await check('Word footnote separator follows its marker and appears in rendered page pixels', async () => {
    const [, , frame] = await open('word-footnote.docx');
    const section = document.querySelector('#word section.docx');
    const rule = section.querySelector('ol .office-note-rule');
    assert(rule, 'Missing footnote rule');
    const rect = rule.getBoundingClientRect(), bounds = section.getBoundingClientRect();
    assert(Math.abs(rect.width - 192) < 1 && rect.height > 0 && rect.height <= 1, 'Wrong footnote rule dimensions');
    assert(rect.top - bounds.top > bounds.height * .8 && rect.bottom < bounds.bottom, 'Rule outside footnote area');
    await withFrame(frame, bitmap => {
      const canvas = document.createElement('canvas');
      canvas.width = bitmap.width;
      canvas.height = bitmap.height;
      const ctx = canvas.getContext('2d');
      ctx.drawImage(bitmap, 0, 0);
      const sx = bitmap.width / bounds.width, sy = bitmap.height / bounds.height;
      const x = Math.ceil((rect.left - bounds.left) * sx), y = Math.floor((rect.top - bounds.top) * sy) - 1;
      const width = Math.floor(rect.width * sx) - 2;
      const image = ctx.getImageData(x, y, width, 4).data;
      let covered = 0;
      for (let col = 0; col < width; col++) {
        for (let row = 0; row < 4; row++) {
          if (image[(row * width + col) * 4] < 190) { covered++; break; }
        }
      }
      assert(covered > .9 * width, 'Footnote rule not rasterized');
    });
  });

  await check('Large Word runs reserve whole grid lines without multiplying the pitch a second time', async () => {
    for (const ext of ['doc', 'docx']) {
      await open('word-styles.' + ext);
      const rows = [...document.querySelectorAll('#word article p')].filter(p => p.textContent.trim());
      assert(rows.length === 6, 'Unexpected style test content');
      const first = textRect(rows[2], 'Emphasis'), last = textRect(rows[5], 'Highlighted');
      const y = first.top - rows[0].getBoundingClientRect().top;
      assert(Math.abs(y - 116) < 8 && Math.abs(last.top - first.top - 148) < 9,
        'Grid drift ' + ext + ': ' + y + ', ' + (last.top - first.top));
    }
  });

  await check('Numbered footnotes follow their references across automatic pages and endnotes stay last', async () => {
    const paragraph = (index, kind, id) => '<w:p><w:r><w:t>Observation ' + index + '</w:t>' +
      (kind ? '<w:' + kind + 'Reference w:id="' + id + '"/><w:t> confirmed</w:t>' : '') + '</w:r></w:p>';
    const body = paragraph(0, 'footnote', 7) + paragraph(1, 'endnote', 8) +
      Array.from({ length: 84 }, (_, i) => paragraph(i + 2)).join('') + paragraph(86, 'footnote', 11);
    const zip = await JSZip.loadAsync(await wordDocument(body, 'word-footnote.docx'));
    const definitions = (kind, entries) => '<w:' + kind + 's xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">' +
      entries.map(([id, text]) => '<w:' + kind + ' w:id="' + id + '"><w:p><w:r><w:' + kind + 'Ref/>' +
        '<w:t xml:space="preserve"> ' + text + '</w:t></w:r></w:p></w:' + kind + '>').join('') +
      '</w:' + kind + 's>';
    zip.file('word/footnotes.xml', definitions('footnote', [[7, 'First source'], [11, 'Final source']]));
    zip.file('word/endnotes.xml', definitions('endnote', [[8, 'Closing reference']]));
    const [count] = await openBytes(await zip.generateAsync({ type: 'uint8array' }), 'docx');
    assert(count >= 2, 'Long note fixture did not paginate');
    for (let index = 0; index < count; index++) {
      const content = (await text(index)).replace(/\s+/g, ' ');
      const page = document.querySelectorAll('#word section.docx')[index];
      assert(content.includes('1 First source') === (index === 0), 'First footnote was misplaced');
      assert(content.includes('2 Final source') === (index === count - 1), 'Last footnote was misplaced');
      assert(content.includes('i Closing reference') === (index === count - 1), 'Endnote was misplaced');
      for (const item of page.querySelectorAll(':scope > ol > li')) {
        assert(item.getBoundingClientRect().bottom <= page.getBoundingClientRect().bottom, 'Note was cropped');
      }
    }
  });

  await check('Paged text search maps normalized matches to the exact rendered DOC, DOCX, PPT and PPTX pages', async () => {
    for (const ext of ['doc', 'docx']) {
      await open('word-basic.' + ext);
      const hits = await receive(api.findText('ＬＯＣＡＬ    DOCUMENT', 0, 1));
      assert(hits.length === 1 && hits[0][0] === 0 && hits[0][1].includes('Local document'), ext + ' normalized search');
      await rejected(api.findText(' ', 0, 1));
      await rejected(api.findText('test', -1, 1));
      await rejected(api.findText('test', 0, 17));
    }
    for (const ext of ['ppt', 'pptx']) {
      await open('slides-multipage.' + ext);
      const first = await receive(api.findText('LESSON', 0, 2));
      const second = await receive(api.findText('LESSON', 2, 2));
      assert([...first, ...second].map(row => row[0]).join() === '0,1,2,3', 'Page index ' + ext);
      const found = await receive(api.findText('Lesson 3', 0, 4));
      assert(found.length === 1 && found[0][0] === 2 && found[0][1].includes('Lesson 3'), 'Search excerpt ' + ext);
      assert((await receive(api.findText('could not possibly match', 0, 4))).length === 0, 'False match');
      const frame = await receive(api.page(found[0][0], 2147483647, 180));
      const bmp = await createImageBitmap(new Blob([Uint8Array.from(atob(frame[0]), c => c.charCodeAt(0))]));
      try { assert(Math.max(bmp.width, bmp.height) <= 180, 'Thumbnail ignored size limit ' + ext); }
      finally { bmp.close(); }
    }
  });

  await check('Local attachment extraction keeps the active board document for DOC/DOCX/PPT/PPTX/PPS/PPSX', async () => {
    await open('word-basic.docx');
    const before = await text(0);
    for (const ext of ['doc', 'docx', 'ppt', 'pptx', 'pps', 'ppsx']) {
      const word = ext.startsWith('doc');
      send(await load((word ? 'word-basic.' : 'slides-basic.') + ext.replace('pps', 'ppt')));
      const body = await receive(api.attachmentText(ext));
      assert(body.includes(word ? 'Local document' : 'Lesson'), 'No attachment body for ' + ext);
      assert(await text(0) === before, 'Attachment displaced the source ' + ext);
    }
    assert((await receive(api.page(0)))[0].length > 100, 'Lost annotation background');
  });

  await check('Attachments retain slide text without presentation speaker notes', async () => {
    for (const ext of ['ppt', 'pptx']) {
      const name = 'slides-notes.' + ext;
      const [, , frame] = await open(name);
      assert(frame[1].includes('Presenter notes 1'), 'Speaker notes missing from source');
      send(await load(name));
      const body = await receive(api.attachmentText(ext));
      assert(body.includes('Lesson') && !body.includes('Presenter notes'), 'Speaker notes were mixed with visible text');
    }
  });

  await check('Word attachments discard deleted and hidden text and enforce a character limit', async () => {
    send(await wordDocument(simple('Public') + '<w:del>' + simple('Old') + '</w:del>' +
      '<w:p><w:r><w:rPr><w:vanish/></w:rPr><w:t>Hidden</w:t></w:r></w:p>'));
    assert(await receive(api.attachmentText('docx')) === 'Public', 'Hidden runs visible');
    send(await wordDocument(simple('x'.repeat(100001))));
    await rejected(api.attachmentText('docx'));
  });

  await check('XLSX attachments keep sparse columns, cached values and visible cells', async () => {
    const zip = new JSZip();
    zip.file('xl/workbook.xml', '<workbook xmlns:r="urn:local"><sheets><sheet name="Scores" r:id="a"/>' +
      '<sheet name="Other" state="veryHidden" r:id="b"/></sheets></workbook>');
    zip.file('xl/_rels/workbook.xml.rels', '<Relationships>' +
      '<Relationship Id="a" Target="worksheets/sheet1.xml" Type="urn:local/worksheet"/>' +
      '<Relationship Id="b" Target="worksheets/sheet2.xml" Type="urn:local/worksheet"/></Relationships>');
    zip.file('xl/sharedStrings.xml', '<sst><si><r><t>Group</t></r><rPh><t>reading</t></rPh></si></sst>');
    zip.file('xl/worksheets/sheet1.xml', '<worksheet><cols><col min="2" max="2" hidden="1"/></cols><sheetData>' +
      '<row><c r="A1" t="s"><v>0</v></c><c r="C1" t="inlineStr"><is><t>Test</t></is></c></row>' +
      '<row hidden="1"><c r="C2"><v>hidden row</v></c></row><row><c r="A3" t="b"><v>1</v></c>' +
      '<c r="B3"><v>hidden column</v></c><c r="C3"><f>1+1</f><v>2</v></c></row></sheetData></worksheet>');
    send(await zip.generateAsync({ type: 'uint8array' }));
    assert(await receive(api.attachmentText('xlsx')) === 'Scores\nGroup\t\tTest\nTRUE\t\t2', 'Wrong cell order or hidden data');
  });

  await fetch('report', { method: 'POST', body: JSON.stringify(report) });
})();
