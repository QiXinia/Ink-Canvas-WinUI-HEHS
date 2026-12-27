// Exercise both formats with self-contained Office XML and the normal renderer bridge.
(async () => {
  'use strict';
  const { api, assert, report, check, receive, pixels, all, between } = drawingChecks;
  const o = 'http://schemas.openxmlformats.org/';
  const a = o + 'drawingml/2006/main', r = o + 'officeDocument/2006/relationships';
  const dgm = o + 'drawingml/2006/diagram', dsp = 'http://schemas.microsoft.com/office/drawing/2008/diagram';
  const dc = 'http://schemas.microsoft.com/office/2007/relationships/diagramDrawing';
  const ns = `xmlns:a="${a}" xmlns:r="${r}" xmlns:dgm="${dgm}" xmlns:dsp="${dsp}"`;
  const bounds = (x, y, w, h) => `<a:off x="${5080 * x}" y="${5080 * y}"/>` +
    `<a:ext cx="${5080 * w}" cy="${5080 * h}"/>`;
  const shape = (id, text, preset, fill, pos, turn = false) =>
    `<dsp:sp modelId="${id}"><dsp:nvSpPr><dsp:cNvPr id="0" name=""/><dsp:cNvSpPr/></dsp:nvSpPr>` +
    `<dsp:spPr><a:xfrm>${pos}</a:xfrm><a:prstGeom prst="${preset}"/><a:solidFill>${fill}</a:solidFill>` +
    '<a:ln><a:noFill/></a:ln></dsp:spPr><dsp:txBody><a:bodyPr anchor="ctr"/><a:lstStyle/>' +
    '<a:p><a:pPr algn="ctr"/><a:r><a:rPr sz="1450"><a:solidFill><a:srgbClr val="121212"/></a:solidFill>' +
    `</a:rPr><a:t>${text}</a:t></a:r></a:p></dsp:txBody>` +
    (turn ? `<dsp:txXfrm rot="-5400000">${bounds(435, 195, 280, 50)}</dsp:txXfrm>` : '') + '</dsp:sp>';
  const baseShapes = shape(1, 'Overview', 'rect', '<a:srgbClr val="2881EE"/>', bounds(40, 80, 300, 280)) +
    shape(2, 'Turned', 'ellipse', '<a:srgbClr val="FD9122"/>', bounds(500, 70, 150, 300), true);
  const rel = (id, type, target, external) =>
    `<Relationship Id="${id}" Type="${type}" Target="${target}" ${external ? 'TargetMode="External"' : ''}/>`;

  async function fixture(kind, opts) {
    const slide = kind === 'pptx';
    const zip = await JSZip.loadAsync(await (await fetch('office/' + (slide ? 'slides-basic.pptx' : 'word-basic.docx'))).arrayBuffer());
    const root = slide ? 'ppt/' : 'word/';
    const path = slide ? 'ppt/slides/slide1.xml' : 'word/document.xml';
    const relPath = slide ? 'ppt/slides/_rels/slide1.xml.rels' : 'word/_rels/document.xml.rels';
    const folder = (slide ? '../' : '') + 'diagrams/';
    const graphic = `<a:graphic ${ns}><a:graphicData uri="${dgm}"><dgm:relIds r:dm="model" r:lo="lo" r:qs="qs" r:cs="cs"/>` +
      '</a:graphicData></a:graphic>';
    let main = await zip.file(path).async('string');
    if (slide) {
      const frame = '<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id="432" name="Local diagram"/>' +
        '<p:cNvGraphicFramePr/><p:nvPr/></p:nvGraphicFramePr>' +
        `<p:xfrm>${bounds(390, 350, 860, 440)}</p:xfrm>${graphic}</p:graphicFrame>`;
      main = main.replace(/<\/p:grpSpPr>[\s\S]*?<\/p:spTree>/, '</p:grpSpPr>' + frame + '</p:spTree>');
      if (opts.animation) main = main.replace('</p:sld>', '<p:timing><p:tnLst><p:par><p:cTn nodeType="clickEffect" ' +
        'presetClass="entr"><p:childTnLst><p:anim><p:cBhvr><p:tgtEl><p:spTgt spid="432"/></p:tgtEl>' +
        '</p:cBhvr></p:anim></p:childTnLst></p:cTn></p:par></p:tnLst></p:timing></p:sld>');
    } else {
      const drawing = `<w:drawing><wp:inline><wp:extent cx="${860 * 5080}" cy="${440 * 5080}"/>` +
        '<wp:docPr id="432" name="Local diagram"/>' + graphic + '</wp:inline></w:drawing>';
      main = main.replace(/<w:body>[\s\S]*?<w:sectPr\b/, '<w:body><w:p><w:r><w:t>Before</w:t></w:r></w:p>' +
        '<w:p><w:r>' + drawing + '</w:r></w:p><w:p><w:r><w:t>After</w:t></w:r></w:p><w:sectPr');
    }
    assert(main.includes('dgm:relIds'), 'Synthetic diagram was not inserted');
    if (opts.fallback) {
      const cached = document.createElement('canvas');
      cached.width = 32;
      cached.height = 16;
      const pen = cached.getContext('2d');
      pen.fillStyle = '#18ce67';
      pen.fillRect(0, 0, 32, 16);
      zip.file(root + 'media/preview.png', cached.toDataURL().split(',')[1], { base64: true });
      const wrapper = '<mc:AlternateContent xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" ' +
        'xmlns:dgm="' + dgm + '"><mc:Choice Requires="dgm">';
      const image = '<pic:pic xmlns:pic="' + o + 'drawingml/2006/picture" xmlns:a="' + a + '"><pic:blipFill>' +
        '<a:blip r:embed="preview"/></pic:blipFill><pic:spPr><a:xfrm>' + bounds(0, 0, 860, 440) + '</a:xfrm></pic:spPr></pic:pic>';
      const fallback = slide ? image.replaceAll('pic:', 'p:') :
        '<w:drawing><wp:inline><wp:extent cx="4368800" cy="2235200"/><a:graphic xmlns:a="' + a + '">' +
        '<a:graphicData uri="' + o + 'drawingml/2006/picture">' + image + '</a:graphicData></a:graphic></wp:inline></w:drawing>';
      main = main.replace(slide ? /<p:graphicFrame>[\s\S]*?<\/p:graphicFrame>/ : /<w:drawing>[\s\S]*?<\/w:drawing>/,
        node => wrapper + node + '</mc:Choice><mc:Fallback>' + fallback + '</mc:Fallback></mc:AlternateContent>');
    }
    zip.file(path, main);
    const rels = await zip.file(relPath).async('string');
    const cache = rel('cache9', opts.wrongType ? r + '/image' : dc, folder + 'cached7.xml', opts.external);
    zip.file(relPath, rels.replace('</Relationships>', rel('model', r + '/diagramData', folder + 'source3.xml') +
      (opts.fallback ? rel('preview', r + '/image', (slide ? '../' : '') + 'media/preview.png') : '') +
      (opts.missing ? '' : cache) + '</Relationships>'));
    const data = `<dgm:dataModel ${ns}><dgm:ptLst><dgm:pt modelId="1"><dgm:t><a:p><a:r><a:t>Overview</a:t>` +
      '</a:r></a:p></dgm:t></dgm:pt></dgm:ptLst><dgm:extLst><a:ext uri="' + dsp + '">' +
      '<dsp:dataModelExt relId="cache9"/></a:ext></dgm:extLst></dgm:dataModel>';
    zip.file(root + 'diagrams/source3.xml', data);
    zip.file(root + 'diagrams/cached7.xml', (opts.prefix || '') +
      `<dsp:drawing ${ns}><dsp:spTree><dsp:nvGrpSpPr/><dsp:grpSpPr/>${opts.shapes ?? baseShapes}</dsp:spTree></dsp:drawing>`);
    return zip;
  }

  async function open(kind, options = {}) {
    const zip = await fixture(kind, options);
    return render(kind, await zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE' }));
  }
  async function render(kind, bytes) {
    assert(api.begin(bytes.length), 'Begin');
    for (let i = 0; i < bytes.length; i += 32768) {
      assert(api.append(btoa(String.fromCharCode(...bytes.subarray(i, i + 32768)))), 'Transfer');
    }
    const [count, , frame] = await receive(api.open(kind, 0));
    assert(count === 1, 'Unexpected pagination: ' + count);
    api.commit();
    return pixels(frame);
  }
  const text = async () => (await receive(api.textPage(0))).join(' ');
  const dark = rgb => Math.max(...rgb) < 80;
  const blue = rgb => rgb[2] - rgb[0] > 130 && rgb[1] > 90;
  const orange = rgb => rgb[0] > 205 && rgb[1] > 100 && rgb[2] < 85;
  const white = rgb => Math.min(...rgb) > 232;
  const off = async key => !((await text()).includes(key));

  await check('PPTX cached shapes are painted in frame coordinates at both export sizes', async () => {
    const full = await open('pptx');
    for (const { rgb, width } of [full, await pixels(await receive(api.page(0, 0, 720)))]) {
      assert(blue(rgb(480, 475)), 'Blue node missing at ' + rgb(480, 475));
      assert(orange(rgb(962, 469)), 'Orange node missing');
      assert(white(rgb(893, 424)), 'Ellipse changed into a rectangle');
      assert(white(rgb(750, 547)), 'Backdrop is not transparent');
      const ink = test => between(465, 688, x => between(540, 598, y => test(rgb(x, y))) > 0);
      // JPEG subsampling blends the blue background into small glyphs. Use luminance for contrast.
      const contrast = ink(([r, g, b]) => r * .299 + g * .587 + b * .114 < 75);
      assert(contrast > 90, 'Too few dark glyph columns ' + [width, contrast]);
    }
  });
  await check('PPTX text transform rotates independently of the enclosing shape', async () => {
    const { rgb } = await open('pptx');
    const horizontal = between(913, 1015, x => between(452, 684, y => dark(rgb(x, y))) > 0);
    const vertical = between(452, 684, y => between(913, 1015, x => dark(rgb(x, y))) > 0);
    assert(vertical > 72 && horizontal < 42, 'Expected rotated text, got ' + horizontal + 'x' + vertical);
  });
  await check('PPTX cached group keeps the original entrance timing', async () => {
    const { rgb } = await open('pptx', { animation: true });
    assert(white(rgb(480, 475)), 'Entrance group visible too early');
    const revealed = await pixels(await receive(api.page(0, 1)));
    assert(blue(revealed.rgb(480, 475)), 'Entrance never revealed the cached group');
  });
  for (const kind of ['pptx', 'docx']) {
    await check(kind + ' alternate picture is used when the cache is absent', async () => {
      const { rgb } = await open(kind, { missing: true, fallback: true });
      const painted = between(200, 1470, x => between(65, 670, y => {
        const [r, g, b] = rgb(x, y);
        return g > 167 && r < 62 && b < 130;
      }) > 110);
      assert(painted > 420, 'Fallback picture missing ' + painted);
      assert((await text()).includes('Overview'), 'Missing fallback label');
    });
    await check(kind + ' linear text remains searchable in source order exactly once', async () => {
      await open(kind);
      const output = await text();
      assert(output.indexOf('Overview') >= 0 && output.indexOf('Turned') > output.indexOf('Overview') &&
        output.split('Overview').length === 2, 'Unexpected diagram text: ' + output);
      const result = await receive(api.findText('turned', 0, 1));
      assert(result.length === 1 && result[0][0] === 0, 'Search did not find diagram');
      if (kind === 'docx') assert(/^Before\b.*\bAfter$/.test(output), 'Adjacent Word text missing');
    });
  }
  await check('DOCX shape positions survive layout and an ordinary paragraph edit', async () => {
    const { rgb } = await open('docx');
    const painted = checkColor => between(200, 1500, x => between(70, 520, y => checkColor(rgb(x, y))) >= 50);
    assert(painted(blue) > 160 && painted(orange) > 78, 'Word diagram missing from exported image');
    await receive(api.replaceParagraph(0, 'New title', 0));
    const rows = await text();
    assert(rows.includes('New title') && rows.includes('Turned'), 'Edit discarded the diagram');
    const encoded = await receive(api.wordFile());
    const zip = await JSZip.loadAsync(encoded, { base64: true });
    const main = await zip.file('word/document.xml').async('string');
    assert(main.includes('dgm:relIds') && !main.includes('data:image/png') &&
      (await zip.file('word/diagrams/cached7.xml').async('string')).includes('Turned'), 'Original layout rewritten');
  });
  await check('A missing diagram cache shows semantic text without fabricated nodes', async () => {
    const { rgb } = await open('pptx', { missing: true });
    const columns = between(600, 1030, x => between(539, 601, y => dark(rgb(x, y))) > 1);
    assert(columns > 75 && white(rgb(480, 475)), 'Semantic labels did not render');
  });
  await check('An entirely hidden cache cannot reappear through model text extraction', async () => {
    const { rgb } = await open('pptx', { fallback: true, shapes: baseShapes.replaceAll('name=""', 'name="" hidden="true"') });
    assert(await off('Overview') && await off('Turned'), 'Hidden labels became searchable');
    assert(white(rgb(480, 475)) && white(rgb(825, 570)), 'Hidden group or alternate image still visible');
  });
  for (const kind of ['pptx', 'docx']) {
    await check(kind + ' diagram labels retain bidirectional and CJK text while omitting hidden nodes', async () => {
      const labels = shape(1, 'مقدمة 章节', 'hexagon', '<a:schemeClr val="accent1"/>', bounds(40, 80, 410, 280))
        .replace('algn="ctr"', 'algn="r" rtl="1"') +
        shape(2, 'SkipThis', 'ellipse', '<a:srgbClr val="FD9122"/>', bounds(500, 70, 150, 300))
          .replace('name=""', 'name="" hidden="1"');
      const { rgb } = await open(kind, { shapes: labels });
      const rows = await text();
      assert(rows.includes('مقدمة 章节') && !rows.includes('SkipThis'), 'Hidden text or wrong label order');
      assert((await receive(api.findText('章节', 0, 1))).length === 1, 'Missing CJK search hit');
      const painted = between(180, 1320, x => between(68, 800, y => {
        const pixel = rgb(x, y);
        return Math.max(...pixel) - Math.min(...pixel) > 40;
      }) > 40);
      assert(painted > 130, 'No theme color or preset shape');
    });
  }
  for (const [name, opts] of [
    ['missing', { missing: true }], ['external', { external: true }], ['wrong relationship', { wrongType: true }],
    ['document type declaration', { prefix: '<!DOCTYPE drawing>' }],
    ['excessive shape count', { shapes: baseShapes.repeat(330) }],
    ['overlapping shape budget', { shapes: shape(9, 'Turned', 'rect', '<a:srgbClr val="DD8033"/>',
      bounds(0, 0, 860, 440)).repeat(240) }]
  ]) {
    await check(name + ' layout is ignored, source data labels still available', async () => {
      await open('pptx', opts);
      assert(await off('Turned'), 'Invalid cached shape reached the reader');
      assert((await text()).includes('Overview'), 'Missing diagram data fallback');
    });
  }
  await check('cancelled diagram reads do not modify a Word source package', async () => {
    const zip = await fixture('docx', {});
    const xml = await officeContent.read(zip, 'word/document.xml');
    const before = officeContent.serialize(xml);
    let cancelled = false;
    try { await officeDiagrams.word(zip, xml, null, () => false); } catch (error) { cancelled = error.message === '请求已取消'; }
    assert(cancelled && officeContent.serialize(xml) === before, 'Expected cancellation');
  });
  if (document.querySelector('meta[name="check-public-diagrams"]')) {
    for (const [file, runs] of [['smartart-simple.pptx', 3],
      ['lo-Bar_List-ca6ca.pptx', 11], ['lo-Bullet_Timeline_one_Event-6861d.pptx', 2]]) {
      await check(file + ' recovers all ' + runs + ' cached runs and colored artwork', async () => {
        const response = await fetch(file);
        assert(response.ok, 'No pinned fixture for ' + file);
        const bytes = new Uint8Array(await response.arrayBuffer());
        const source = await JSZip.loadAsync(bytes);
        const labels = all(await officeContent.read(source, 'ppt/diagrams/drawing1.xml'), 't')
          .map(node => node.textContent).filter(Boolean);
        assert(labels.length === runs, 'Mismatched reference counts');
        const { rgb } = await render('pptx', bytes);
        const clean = value => value.normalize('NFKC').replace(/\s/g, '');
        const output = clean(await text());
        assert(output.includes(clean(labels.join(''))), 'Missing, reordered or duplicated diagram runs');
        const colors = between(0, 599, x => between(0, 449, y => {
          const c = rgb(x * 3, y * 3);
          return Math.max(...c) - Math.min(...c) > 30;
        }) > 2);
        assert(colors > 20, 'No colored diagram in the returned JPEG');
      });
    }
  }
  await fetch('report', { method: 'POST', body: JSON.stringify(report) });
})();
