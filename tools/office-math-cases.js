// Synthetic OMML fixtures built entirely in the isolated browser. Only enabled by --office-math.
(async () => {
  'use strict';
  const report = { browser: navigator.userAgent, passed: [] };
  const api = window.courseware;
  const assert = (ok, message) => { if (!ok) throw new Error(message); };
  async function test(name, fn) {
    try {
      await fn();
      report.passed.push(name);
    } catch (error) { report.error = (report.error || '') + '\n' + name + '\n' + (error.stack ?? error); }
    finally { api.close(); }
  }
  async function receive(id) {
    for (let i = 0; i < 3000; i++) {
      const status = api.status(id);
      if (status === 'ok') {
        let output = '';
        for (;;) {
          const chunk = api.take(id, output.length, 131072);
          output += chunk;
          if (chunk.length < 131072) break;
        }
        api.clearResult();
        return JSON.parse(output);
      }
      if (status) throw new Error(status);
      await new Promise(resolve => setTimeout(resolve, 10));
    }
    throw new Error('Timed out');
  }
  async function load(name) {
    const response = await fetch('office/' + name);
    assert(response.ok, 'Generate the synthetic Office fixtures first');
    return new Uint8Array(await response.arrayBuffer());
  }
  async function open(data, type) {
    assert(api.begin(data.length), 'begin');
    for (let i = 0; i < data.length; i += 16384) {
      assert(api.append(btoa(String.fromCharCode(...data.subarray(i, i + 16384)))), 'append');
    }
    const result = await receive(api.open(type, 0));
    api.commit();
    return result;
  }

  const mathNS = 'http://schemas.openxmlformats.org/officeDocument/2006/math';
  const drawNS = 'http://schemas.openxmlformats.org/drawingml/2006/main';
  const run = text => '<m:r><m:rPr><m:sty m:val="p"/></m:rPr>' +
    '<w:rPr><w:sz w:val="48"/><w:color w:val="183767"/></w:rPr><m:t>' + text + '</m:t></m:r>';
  const fraction = (n, d) => '<m:f><m:num>' + n + '</m:num><m:den>' + d + '</m:den></m:f>';
  const radical = (x, degree = '') => '<m:rad><m:radPr><m:degHide m:val="' + (degree ? 0 : 1) +
    '"/></m:radPr><m:deg>' + degree + '</m:deg><m:e>' + x + '</m:e></m:rad>';
  const script = (x, sub, sup) => {
    const tag = sub && sup ? 'sSubSup' : sub ? 'sSub' : 'sSup';
    return '<m:' + tag + '><m:e>' + x + '</m:e>' + (sub ? '<m:sub>' + run(sub) + '</m:sub>' : '') +
      (sup ? '<m:sup>' + run(sup) + '</m:sup>' : '') + '</m:' + tag + '>';
  };
  const matrix = rows => '<m:d><m:dPr><m:begChr m:val="["/><m:endChr m:val="]"/></m:dPr><m:e><m:m>' +
    rows.map(row => '<m:mr>' + row.map(cell => '<m:e>' + run(cell) + '</m:e>').join('') + '</m:mr>').join('') +
    '</m:m></m:e></m:d>';
  const nary = (symbol, below, above, expression, limits) => '<m:nary><m:naryPr><m:chr m:val="' + symbol +
    '"/><m:limLoc m:val="' + limits + '"/></m:naryPr><m:sub>' + run(below) + '</m:sub><m:sup>' + run(above) +
    '</m:sup><m:e>' + expression + '</m:e></m:nary>';
  const forms = {
    fraction: fraction(run('123'), run('456')),
    root: radical(run('265')),
    index: script(run('X'), '3', '2'),
    matrix: matrix([['11', '22'], ['33', '44']]),
    sum: nary('∑', 'i=1', 'n', script(run('x'), 'i', ''), 'undOvr'),
    integral: nary('∫', 'a', 'b', run('f(x)dx'), 'subSup'),
    nested: radical(fraction(script(run('x'), '', '2') + run('+1'), run('y−2')), run('3'))
  };
  const omml = xml => '<m:oMath xmlns:m="' + mathNS + '">' + xml + '</m:oMath>';
  const display = xml => '<m:oMathPara xmlns:m="' + mathNS + '">' + omml(xml) + '</m:oMathPara>';
  const wordText = text => '<w:r><w:rPr><w:sz w:val="40"/></w:rPr><w:t>' + text + '</w:t></w:r>';
  const para = xml => '<w:p><w:pPr><w:jc w:val="center"/><w:rPr><w:sz w:val="48"/></w:rPr></w:pPr>' + xml + '</w:p>';
  async function word(body) {
    const zip = await JSZip.loadAsync(await load('word-math.docx'));
    const part = 'word/document.xml';
    const xml = await zip.file(part).async('string');
    const before = xml.slice(0, xml.indexOf('<w:body>') + 8);
    const after = xml.slice(xml.lastIndexOf('<w:sectPr '));
    zip.file(part, before + body + after);
    return await zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE' });
  }
  const pptMath = xml => '<a14:m xmlns:a14="http://schemas.microsoft.com/office/drawing/2010/main">' +
    display(xml).replaceAll(/<w:rPr>.*?<\/w:rPr>/g, '<a:rPr sz="2400"/>') + '</a14:m>';
  const pptText = text => '<a:r><a:rPr sz="2400"/><a:t>' + text + '</a:t></a:r>';
  function shape(xml) {
    return '<p:sp><p:nvSpPr><p:cNvPr id="2" name="Lesson"/><p:cNvSpPr txBox="1"/><p:nvPr/></p:nvSpPr>' +
      '<p:spPr><a:xfrm><a:off x="457200" y="2057400"/><a:ext cx="8229600" cy="2743200"/></a:xfrm>' +
      '<a:prstGeom prst="rect"><a:avLst/></a:prstGeom><a:noFill/></p:spPr><p:txBody>' +
      '<a:bodyPr wrap="square" anchor="ctr"/><a:lstStyle/><a:p><a:pPr algn="ctr"><a:defRPr sz="2400"/></a:pPr>' +
      xml + '<a:endParaRPr sz="2400"/></a:p></p:txBody></p:sp>';
  }
  async function powerPoint(shapes) {
    const zip = await JSZip.loadAsync(await load('slides-image.pptx'));
    const part = 'ppt/slides/slide1.xml';
    const xml = await zip.file(part).async('string');
    const before = xml.slice(0, xml.indexOf('<p:sp>'));
    const after = xml.slice(xml.indexOf('</p:spTree>'));
    zip.file(part, before + shapes + after);
    return await zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE' });
  }

  async function raster(frame, light = false) {
    const bytes = Uint8Array.from(atob(frame[0]), c => c.charCodeAt(0));
    const bitmap = await createImageBitmap(new Blob([bytes], { type: 'image/jpeg' }));
    const canvas = document.createElement('canvas');
    const width = canvas.width = bitmap.width, height = canvas.height = bitmap.height;
    const ctx = canvas.getContext('2d', { willReadFrequently: true });
    ctx.drawImage(bitmap, 0, 0);
    bitmap.close();
    const data = ctx.getImageData(0, 0, width, height).data;
    canvas.width = canvas.height = 0;
    const rows = [];
    let x1 = width, x2 = 0, y1 = height, y2 = 0, max = 0;
    for (let y = 0; y < height; y++) {
      const row = [];
      let streak = 0;
      for (let x = 0; x < width; x++) {
        const n = (y * width + x) * 4;
        const value = Math.min(data[n], data[n + 1], data[n + 2]);
        const blank = light ? value < 218 || x < width * 0.26 || x > width * 0.74 ||
          y < height * 0.36 || y > height * 0.64 : value >= 145;
        if (blank) { streak = 0; continue; }
        max = Math.max(max, ++streak);
        x1 = Math.min(x, x1); x2 = Math.max(x, x2);
        y1 = Math.min(y, y1); y2 = Math.max(y, y2);
        row.push(x);
      }
      rows.push(row);
    }
    const sample = (Math.floor(height / 2) * width + Math.floor(width / 4)) * 4;
    const background = data.slice(sample, sample + 3);
    return { rows, x1, x2, y1, y2, width, height, background, w: Math.max(0, x2 - x1 + 1), h: Math.max(0, y2 - y1 + 1), max };
  }


  // Check the final page JPEG returned to the native annotation surface. DOM-only
  // tests miss Word formula loss during capture and PPT's baseline-only fallback.
  function coverage(image, left, top, right, bottom) {
    const { rows, x1, y1, w, h } = image;
    let pixels = 0, longest = 0, height = 0;
    for (let y = y1 + Math.floor(top * h); y < y1 + bottom * h; y++) {
      let previous = -2, run = 0;
      for (const x of rows[y]) {
        if (x < x1 + left * w || x >= x1 + right * w) continue;
        if (previous === -2) height++;
        pixels++;
        run = previous + 1 === x ? run + 1 : 1;
        longest = Math.max(longest, run);
        previous = x;
      }
    }
    return { pixels, longest, height };
  }

  const expected = {
    fraction: '123/456', root: '√(265)', index: 'X_3^2', matrix: '[11,22;33,44]',
    sum: '∑_(i=1)^n x_i', integral: '∫_a^b f(x)dx', nested: '3√((x^2+1)/(y−2))'
  };
  function verify(name, image) {
    const { w, h } = image;
    const area = (...args) => coverage(image, ...args);
    const ink = (...args) => area(...args).pixels > 15;
    const line = (top, bottom, fraction) => area(0, top, 1, bottom).longest >= w * fraction;
    assert(w > 24 && h > 32 && w < image.width / 2, 'Missing or oversize equation');
    if (name === 'fraction') {
      assert(line(0.38, 0.66, 0.85) && ink(0.12, 0, 0.88, 0.31) && ink(0.12, 0.69, 0.88, 1),
        'Fraction must have ink on both sides of its horizontal rule');
    } else if (name === 'root') {
      assert(line(0, 0.12, 0.63) && ink(0, 0.4, 0.15, 0.86) && ink(0.1, 0.82, 0.25, 1) &&
        ink(0.31, 0.2, 1, 0.94), 'Radical hook, overbar or operand missing');
    } else if (name === 'index') {
      assert(ink(0, 0.3, 0.6, 0.7) && ink(0.65, 0, 1, 0.3) && ink(0.65, 0.7, 1, 1) &&
        !ink(0.7, 0.4, 1, 0.6) && !ink(0, 0, 0.57, 0.13) && !ink(0, 0.87, 0.57, 1),
        'Superscript and subscript must be on opposite sides of the base height');
    } else if (name === 'matrix') {
      assert(area(0, 0, 0.09, 1).height > 0.9 * h && area(0.91, 0, 1, 1).height > 0.9 * h,
        'Missing tall matrix delimiters');
      for (const x of [0.1, 0.57]) for (const y of [0.08, 0.57]) {
        assert(ink(x, y, x + 0.32, y + 0.35), 'Missing matrix cell');
      }
      assert(!ink(0.15, 0.46, 0.85, 0.54), 'Matrix rows collapsed');
    } else if (name === 'sum') {
      assert(ink(0.13, 0, 0.4, 0.15) && line(0.12, 0.3, 0.42) && line(0.68, 0.86, 0.42) &&
        ink(0.07, 0.86, 0.51, 1) && ink(0.63, 0.35, 1, 0.77), 'Sum limits or operator missing');
    } else if (name === 'integral') {
      assert(area(0, 0, 0.18, 1).height > h * 0.76 && ink(0.15, 0, 0.29, 0.2) &&
        ink(0.15, 0.8, 0.29, 1) && ink(0.33, 0.32, 1, 0.67), 'Integral, bounds or integrand missing');
    } else if (name === 'nested') {
      assert(line(0, 0.1, 0.6) && line(0.44, 0.72, 0.55) && ink(0, 0.08, 0.11, 0.31) &&
        ink(0.36, 0.13, 0.9, 0.46) && ink(0.32, 0.74, 0.9, 1), 'Nested fraction, root or degree missing');
    }
  }

  async function searchable(query) {
    const lines = await receive(api.textPage(0));
    assert(lines.some(line => line.includes(query)), 'Missing text ' + query + ' in ' + JSON.stringify(lines));
    const matches = await receive(api.findText(query, 0, 1));
    assert(matches.length === 1 && matches[0][0] === 0 && matches[0][1].includes(query), 'Missing search result');
    return lines;
  }

  for (const type of ['docx', 'pptx']) {
    for (const [name, xml] of Object.entries(forms)) {
      await test(type + ' ' + name + ' geometry and search', async () => {
        const input = type === 'docx' ? await word(para(display(xml))) : await powerPoint(shape(pptMath(xml)));
        const [count, , frame] = await open(input, type);
        assert(count === 1, 'One formula should fit in one page');
        verify(name, await raster(frame));
        assert((await searchable(expected[name])).join('') === expected[name], 'Duplicated or stray text');
      });
    }
    await test(type + ' inline Chinese and fraction share a baseline', async () => {
      const input = type === 'docx'
        ? await word(para(wordText('分式') + omml(forms.fraction) + wordText('完成')))
        : await powerPoint(shape(pptText('分式') + pptMath(forms.fraction) + pptText('完成')));
      const [, , frame] = await open(input, type);
      const image = await raster(frame);
      await searchable('分式123/456完成');
      assert(coverage(image, 0, 0.23, 0.27, 0.77).pixels > 100 && coverage(image, 0.73, 0.23, 1, 0.77).pixels > 100 &&
        coverage(image, 0.29, 0.36, 0.71, 0.63).longest > image.w * 0.25, 'Mixed runs lost or wrapped');
    });
  }

  for (const type of ['docx', 'doc']) {
    await test(type + ' Office-authored equation preserved in local preview', async () => {
      await open(await load('word-math.' + type), type);
      await searchable('x^2+y^2=25');
      const images = document.querySelectorAll('#word [role=math] img');
      assert(images.length === 1 && images[0].naturalHeight > 40, 'Missing or duplicated local formula');
      const xml = await receive(api.wordXml());
      assert(xml.includes('<m:oMath') && !xml.includes('data:image'), 'Source markup was replaced');
      const [, editable] = await receive(api.paragraphs(0));
      assert(editable.every(p => !p.includes('=25')), 'Equation must be protected during plain text edits');
    });
  }

  // Both producer conventions occur: a Word run with a local w:drawing fallback and
  // a14:m in an alternate PowerPoint shape with a local p:pic. Exercise the real
  // relationship IDs and PNGs from the generated packages.
  async function withAlternate(type, expression) {
    const isWord = type === 'docx';
    const zip = await JSZip.loadAsync(await load(isWord ? 'word-image.docx' : 'slides-image.pptx'));
    const path = isWord ? 'word/document.xml' : 'ppt/slides/slide1.xml';
    const source = await zip.file(path).async('string');
    const fallback = isWord ? '<w:r>' + source.match(/<w:drawing>.*?<\/w:drawing>/s)[0] + '</w:r>'
      : source.match(/<p:pic>.*?<\/p:pic>/s)[0];
    const alternate = '<mc:AlternateContent xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"' +
      ' xmlns:m="' + mathNS + '" xmlns:a14="http://schemas.microsoft.com/office/drawing/2010/main">' +
      '<mc:Choice Requires="' + (isWord ? 'm' : 'a14') + '">' +
      (isWord ? omml(expression) : shape(pptMath(expression))) +
      '</mc:Choice><mc:Fallback>' + fallback + '</mc:Fallback></mc:AlternateContent>';
    const xml = isWord
      ? source.slice(0, source.indexOf('<w:body>') + 8) + para(alternate) + source.slice(source.lastIndexOf('<w:sectPr '))
      : source.slice(0, source.indexOf('<p:sp>')) + alternate + source.slice(source.indexOf('</p:spTree>'));
    zip.file(path, xml);
    return await zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE' });
  }
  for (const type of ['docx', 'pptx']) {
    await test(type + ' selects one OMML variant when a legacy image also exists', async () => {
      const [, , frame] = await open(await withAlternate(type, forms.fraction), type);
      assert((await searchable(expected.fraction)).join('') === expected.fraction, 'Duplicated alternate');
      const pixels = await raster(frame);
      assert(pixels.w < 220, 'Legacy image rendered alongside formula');
      verify('fraction', pixels);
    });
    await test(type + ' retains local image fallback for an unsupported expression', async () => {
      const unknown = '<m:unknown><m:e>' + run('UNSUPPORTED') + '</m:e></m:unknown>';
      const [, , frame] = await open(await withAlternate(type, unknown), type);
      const image = await raster(frame);
      const lines = (await receive(api.textPage(0))).join('');
      assert(image.w > 290 && image.h > 130 && !lines.includes('UNSUPPORTED') &&
        !lines.includes('无法显示'), 'Package image fallback missing');
    });
    await test(type + ' depth and run limits isolate a malformed expression', async () => {
      const deep = '<m:box><m:e>'.repeat(32) + run('TOO_DEEP') + '</m:e></m:box>'.repeat(32);
      const huge = run('H'.repeat(5000));
      const bytes = type === 'docx' ? await word(para(display(deep)) + para(display(huge)) + para(display(forms.index)))
        : await powerPoint([deep, huge, forms.index].map((eq, i) => shape(pptMath(eq))
            .replace('id="2"', 'id="' + (i + 2) + '"').replace('y="2057400"', 'y="' + (i * 2100000) + '"')).join(''));
      await open(bytes, type);
      const lines = (await searchable(expected.index)).join(' ');
      assert(lines.includes('无法显示') && !lines.includes('TOO_DEEP') && !lines.includes('HHHHH'),
        'Expression limits must preserve neighbouring content');
    });
  }
  await test('docx plain paragraph edit preserves original OMML and excludes mixed runs', async () => {
    const body = para(wordText('可修改')) + para(wordText('作业') + omml(forms.fraction) + wordText('结束'));
    const input = await word(body);
    const original = await (await JSZip.loadAsync(input)).file('word/document.xml').async('string');
    await open(input, 'docx');
    const xml = await receive(api.wordXml());
    assert(xml === original, 'Opening altered source XML');
    assert(JSON.stringify(await receive(api.paragraphs(0))) === '[1,["可修改"]]', 'Mixed equation offered for editing');
    await receive(api.replaceParagraph(0, '已修改', 0));
    await searchable('作业123/456结束');
    const result = await JSZip.loadAsync(await receive(api.wordFile()), { base64: true });
    const saved = await result.file('word/document.xml').async('string');
    assert(saved.includes('已修改') && saved.includes('<m:f>') && saved.includes('<m:num>') &&
      saved.includes('>123<') && saved.includes('>456<') && !saved.includes('data:image/'), 'Equation lost during round trip');
  });

  await test('pptx retains coloured shapes behind formulas and preserves cached field text', async () => {
    const content = shape(pptMath(forms.fraction) + '<a:br/><a:fld id="{71097735-64B8-428E-91FA-C12C9FA0918A}"' +
      ' type="slidenum"><a:rPr sz="1800"/><a:t>第1页</a:t></a:fld>')
      .replace('<a:noFill/>', '<a:solidFill><a:srgbClr val="DEF4FB"/></a:solidFill>');
    const [, , frame] = await open(await powerPoint(content), 'pptx');
    const text = (await searchable(expected.fraction)).join('');
    const image = await raster(frame);
    assert(image.max > 65 && image.h > 105 && text === expected.fraction + '\n第1页', 'Styled text body lost its formula');
    assert(image.background?.[0] < 236 && image.background[2] > 235, 'Original background lost');
  });

  await test('pptx formulas in a bulleted text box retain its hanging indent and visible markers', async () => {
    const body = (marker) => shape(pptText('Example ') + pptMath(forms.index))
      .replace('<a:pPr algn="ctr">', '<a:pPr algn="l" marL="571500" indent="-381000">' + marker);
    const [, , plainFrame] = await open(await powerPoint(body('<a:buNone/>')
      .replace('indent="-381000"', 'indent="0"')), 'pptx');
    const [, , bulletFrame] = await open(await powerPoint(body('<a:buChar char="●"/>')), 'pptx');
    const [plain, bullet] = await Promise.all([raster(plainFrame), raster(bulletFrame)]);
    assert(bullet.x1 + 32 < plain.x1 && Math.abs(bullet.x2 - plain.x2) < 4,
      'Bullet marker must sit to the left of unchanged paragraph text');
    assert((await searchable(expected.index)).join('') === 'Example ' + expected.index,
      'List marker changed the searchable text');
  });

  await test('pptx many wide transparent placeholders use ink-sized images', async () => {
    const shapes = [];
    for (let i = 0; i < 24; i++) {
      const x = (i % 6 + 0.5) * 1524000 - 8229600 / 2;
      const y = (Math.floor(i / 6) + 0.5) * 1714500 - 2743200 / 2;
      shapes.push(shape(pptMath(fraction(run(String(101 + i)), run('456')))).replace('id="2"', 'id="' + (i + 2) + '"')
        .replace('x="457200" y="2057400"', 'x="' + x + '" y="' + y + '"'));
    }
    const [, , frame] = await open(await powerPoint(shapes.join('')), 'pptx');
    const lines = await searchable('124/456');
    assert(lines.length === 24 && lines.every(line => /^\d{3}\/456$/.test(line)), 'Placeholder budget lost a formula');
    const image = await raster(frame);
    const full = { ...image, x1: 0, y1: 0, w: image.width, h: image.height };
    for (let i = 0; i < 24; i++) {
      const x = i % 6 / 6, y = Math.floor(i / 6) / 4;
      assert(coverage(full, x + 0.02, y + 0.06, x + 0.145, y + 0.19).longest > 60, 'Displaced equation ' + i);
    }
  });

  for (const type of ['docx', 'pptx']) {
    await test(type + ' fields, hidden instructions and markup stay inert', async () => {
      const instruction = 'INCLUDEPICTURE https://example.invalid/disabled';
      const xml = '<w:r xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">' +
        '<w:instrText>' + instruction + '</w:instrText></w:r>' +
        run('x&lt;y') + '<m:r><m:t><m:instrText>SECRET</m:instrText></m:t></m:r>';
      const invalid = '<m:unknown><m:e>' + run('IGNORE_ME') + '</m:e></m:unknown>';
      const data = type === 'docx'
        ? await word(para(omml(invalid) + omml(xml) + omml(forms.index)))
        : await powerPoint(shape(pptMath(invalid) + pptMath(xml) + pptMath(forms.index)));
      const originalFetch = window.fetch;
      let requests = 0;
      window.fetch = async () => { requests++; throw new Error('No network access'); };
      try {
        await open(data, type);
        const text = (await searchable('x<yX_3^2')).join('');
        assert(text.includes('无法显示') && !/SECRET|INCLUDEPICTURE|IGNORE_ME|example\.invalid/.test(text),
          'Instruction or unsupported operand included in readable text');
        assert(!requests, 'Unexpected resource request');
      } finally {
        window.fetch = originalFetch;
      }
    });
  }

  await test('DrawingML table API measures, paints and returns the same linear text', async () => {
    const data = display(forms.fraction).replaceAll(/<w:rPr>.*?<\/w:rPr>/g, '');
    const doc = new DOMParser().parseFromString('<root>' + data + '</root>', 'application/xml');
    const formulas = officeMath.equations(doc);
    assert(formulas.length === 1 && formulas[0].localName === 'oMathPara', 'Duplicate paragraph and inline formula');
    const pool = officeMath.budget();
    const item = officeMath.measure(formulas[0], 32, '#0080FF', pool);
    const small = officeMath.measure(formulas[0], 16, '0080FF', pool);
    assert(item?.text === expected.fraction && item.width > 1.6 * small.width &&
      item.baseline > 0 && item.baseline < item.height, 'Invalid equation metrics or text');
    const canvas = document.createElement('canvas');
    canvas.width = Math.ceil(item.width) + 24;
    canvas.height = Math.ceil(item.height) + 24;
    const ctx = canvas.getContext('2d');
    ctx.fillStyle = '#ff0000';
    ctx.textBaseline = 'middle';
    ctx.textAlign = 'center';
    item.draw(ctx, 12, 12);
    assert(ctx.fillStyle === '#ff0000' && ctx.textBaseline === 'middle' && ctx.textAlign === 'center',
      'Table paint state leaked');
    let coloured = 0;
    const dataOut = ctx.getImageData(0, 0, canvas.width, canvas.height).data;
    for (let i = 0; i < dataOut.length; i += 4) {
      if (dataOut[i + 3] < 128) continue;
      const x = i / 4 % canvas.width, y = Math.floor(i / 4 / canvas.width);
      assert(x >= 12 && x < 12 + item.width && y >= 12 && y < 12 + item.height, 'Out-of-bounds glyph');
      if (dataOut[i + 2] > 220 && dataOut[i] < 20) coloured++;
    }
    assert(coloured > 100, 'Caller font colour was not used');
    pool.count = 0;
    assert(officeMath.measure(formulas[0], 32, '#111', pool) === null &&
      officeMath.measure(doc.documentElement, 32, '#111') === null, 'Unsupported or over-budget node accepted');
    const fallback = officeMath.cell(formulas[0], 32, '#111', pool);
    assert(fallback?.text === '⟦…⟧' && fallback.height > 0, 'Cell fallback should not concatenate operands');
    canvas.width = canvas.height = 0;
  });

  await test('docx narrow table cell contains a nested equation', async () => {
    const table = '<w:tbl><w:tblPr><w:tblW w:type="dxa" w:w="1600"/></w:tblPr>' +
      '<w:tblGrid><w:gridCol w:w="1600"/></w:tblGrid><w:tr><w:tc><w:tcPr><w:tcW w:w="1600" w:type="dxa"/>' +
      '</w:tcPr>' + para(display(forms.nested)) + '</w:tc></w:tr></w:tbl>';
    const [, , frame] = await open(await word(table + '<w:p/>'), 'docx');
    await searchable(expected.nested);
    const cell = document.querySelector('#word td');
    const image = cell?.querySelector('[role=math] img');
    assert(image && image.clientWidth <= cell.clientWidth && image.clientHeight <= cell.clientHeight,
      'Equation overflowed a narrow cell');
    verify('nested', await raster(frame));
  });

  await test('docx strict namespace, custom prefix and multiple equations per paragraph', async () => {
    const strict = 'http://purl.oclc.org/ooxml/officeDocument/math';
    const math = '<eq:oMathPara xmlns:eq="' + strict + '">' +
      (omml(forms.root) + omml(forms.index)).replaceAll('m:', 'eq:').replaceAll('xmlns:m=', 'xmlns:eq=')
        .replaceAll(mathNS, strict) + '</eq:oMathPara>';
    const [, , frame] = await open(await word(para(math)), 'docx');
    const lines = (await receive(api.textPage(0))).join(' ');
    assert(lines.includes(expected.root) && lines.includes(expected.index) &&
      (await raster(frame)).h > 100, 'Multi-line strict equation dropped');
  });

  await test('pptx light theme text, radical and fraction strokes remain visible on dark backgrounds', async () => {
    const formula = pptMath(forms.nested).replaceAll('<a:rPr sz="2400"/>',
      '<a:rPr sz="2400"><a:solidFill><a:schemeClr val="lt1"/></a:solidFill></a:rPr>');
    const content = shape(formula).replace('<a:noFill/>', '<a:solidFill><a:srgbClr val="142440"/></a:solidFill>');
    const [, , frame] = await open(await powerPoint(content), 'pptx');
    await searchable(expected.nested);
    verify('nested', await raster(frame, true));
  });

  await test('docx cancellation leaves both original package and active document unchanged', async () => {
    await open(await word(para(omml(forms.index))), 'docx');
    const input = await word(para(omml(forms.root)) + para(omml(forms.fraction)));
    const zip = await JSZip.loadAsync(input);
    const part = 'word/document.xml';
    const source = await zip.file(part).async('string');
    const doc = await officeContent.read(zip, part);
    let checks = 0, cancelled = false;
    try { await officeMath.prepareWord(zip, doc, () => ++checks < 2); }
    catch (error) { cancelled = /取消/.test(error.message); }
    assert(cancelled && source === await zip.file(part).async('string'), 'Cancelled preview changed its input');
    await searchable(expected.index);
  });

  await fetch('report', { method: 'POST', body: JSON.stringify(report) });
})();
