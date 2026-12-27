// Isolated Edge only. Inspect decoded output pixels, not just XML or the viewer's shape model.
(async () => {
  'use strict';
  const { api, report, assert, check, receive, open, pixels, all, between } = window.drawingChecks;
  for (const ext of ['ppt', 'pptx']) {
    await check(ext + ' mixed CJK and Latin paragraphs have two distinct baselines', async () => {
      const { dark } = await open('mixed.' + ext);
      const bands = [];
      for (let y = 350; y < 620; y++) {
        if (between(70, 1000, x => dark(x, y)) < 6) continue;
        if (!bands.length || bands[bands.length - 1].to + 5 < y) bands.push({ from: y, to: y });
        else bands[bands.length - 1].to = y;
      }
      assert(bands.length === 2 && bands[1].from - bands[0].from >= 60 &&
        bands.every(band => band.to - band.from > 30), 'Overlapping or missing rows ' + JSON.stringify(bands));
    });
    await check(ext + ' centered subtitle does not inherit a body bullet', async () => {
      const { dark } = await open('titlelayout.' + ext);
      let left = Infinity, right = 0;
      for (let x = 100; x < 1700; x++) {
        if (between(710, 890, y => dark(x, y)) > 1) { left = Math.min(x, left); right = x; }
      }
      assert(right > left && Math.abs(left + right - 1800) < 70, 'Unexpected subtitle extent ' + [left, right]);
    });
    await check(ext + ' connector stroke width and open arrowhead survive conversion', async () => {
      const { blue } = await open('connectors.' + ext);
      const thickness = between(430, 510, y => blue(600, y));
      const arrow = between(620, 695, y => blue(1406, y));
      assert(thickness >= 8 && thickness <= 13 && arrow > thickness + 9, 'Shaft / arrow width ' + [thickness, arrow]);
      const thumb = await pixels(await receive(api.page(0, 0, 360)));
      assert(thumb.width === 360 && between(430, 510, y => thumb.blue(600, y)) >= 4, 'Missing connector in thumbnail');
    });
    await check(ext + ' table banding, white dividers and cell content survive reopening', async () => {
      const { rgb, dark, blue } = await open('table.' + ext);
      assert(blue(580, 425) && rgb(629, 425)[0] > 215, 'No header or column separator');
      const odd = rgb(580, 560), even = rgb(580, 737);
      assert(odd[2] > odd[0] + 15 && even[2] > even[0] + 7 && even[0] > odd[0] + 8,
        'Missing alternating theme fills ' + [odd, even]);
      assert(between(480, 558, y => between(127, 560, x => dark(x, y)) > 6) > 12, 'No text inside first body cell');
      const text = (await receive(api.textPage(0))).join('\n');
      assert(text.includes('Round 2 - 2') && text.includes('Round 4 - 3'), 'Missing searchable cell');
    });
  }
  await check('Bent connectors keep elbow geometry and reflect horizontal flips', async () => {
    const { blue } = await open('connectors.pptx', doc => {
      const [first] = all(doc, 'cxnSp');
      all(first, 'prstGeom')[0].setAttribute('prst', 'bentConnector3');
      all(first, 'xfrm')[0].setAttribute('flipH', '1');
    });
    assert(blue(1120, 375) && blue(781, 520) && blue(400, 663) && !blue(1120, 594), 'Unexpected elbow path');
  });
  await check('Merged header and vertically merged body keep the shared cells free of dividers', async () => {
    const { rgb, blue } = await open('table.pptx', doc => {
      const rows = all(doc, 'tr');
      all(rows[0], 'tc')[0].setAttribute('gridSpan', '2');
      all(rows[0], 'tc')[1].setAttribute('hMerge', '1');
      all(rows[1], 'tc')[0].setAttribute('rowSpan', '2');
      all(rows[2], 'tc')[0].setAttribute('vMerge', '1');
    });
    assert(blue(629, 425) && rgb(550, 632)[0] < 220 && rgb(950, 632)[0] > 234, 'Divider through merged cells');
  });
  await check('A native table fraction remains a fraction in the JPEG and text layer', async () => {
    const { dark } = await open('table.pptx', doc => {
      const body = all(all(doc, 'tc')[3], 'txBody')[0];
      const p = all(body, 'p')[0];
      const formula = new DOMParser().parseFromString(
        '<a14:m xmlns:a14="http://schemas.microsoft.com/office/drawing/2010/main" xmlns:m="http://schemas.openxmlformats.org/officeDocument/2006/math">' +
        '<m:oMath><m:f><m:num><m:r><m:t>1234</m:t></m:r></m:num>' +
        '<m:den><m:r><m:t>5678</m:t></m:r></m:den></m:f></m:oMath></a14:m>', 'application/xml');
      p.replaceChildren(doc.importNode(formula.documentElement, true));
    });
    let longest = 0;
    for (let y = 490; y < 615; y++) {
      let length = 0;
      for (let x = 132; x < 600; x++) {
        length = dark(x, y) ? length + 1 : 0;
        longest = Math.max(length, longest);
      }
    }
    const text = (await receive(api.textPage(0))).join(' ');
    assert(longest >= 35 && /1234\)?\/\(?5678/.test(text), 'Missing fraction rule or slash ' + longest);
  });
  await check('Two-colour tiled BMP keeps both inks, scale and foreground object in full view and thumbnails', async () => {
    const full = await open('basic.pptx', async (doc, zip) => {
      const types = await officeContent.read(zip, '[Content_Types].xml');
      const typeNode = types.createElementNS(types.documentElement.namespaceURI, 'Default');
      typeNode.setAttribute('Extension', 'bmp');
      typeNode.setAttribute('ContentType', 'image/bmp');
      types.documentElement.appendChild(typeNode);
      zip.file('[Content_Types].xml', officeContent.serialize(types));
      const picture = new Uint8Array(94);
      picture.set([66, 77, 94, 0, 0, 0, 0, 0, 0, 0, 62, 0, 0, 0, 40, 0, 0, 0, 8, 0, 0, 0, 8, 0, 0, 0, 1, 0, 1]);
      picture.set([255, 255, 255], 58);
      for (let row = 0; row < 8; ++row) picture[62 + row * 4] = 240;
      zip.file('ppt/media/pattern.bmp', picture);
      const type = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships';
      zip.file('ppt/slides/_rels/slide1.xml.rels', '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">' +
        '<Relationship Id="rId1" Type="' + type + '/slideLayout" Target="../slideLayouts/slideLayout7.xml"/>' +
        '<Relationship Id="rId2" Type="' + type + '/image" Target="../media/pattern.bmp"/></Relationships>');
      const tree = all(doc, 'spTree')[0];
      const shape = (id, x, y, w, h, fill) => {
        const text = '<p:sp xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" ' +
          'xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:r="' + type + '">' +
          '<p:nvSpPr><p:cNvPr id="' + id + '" name="Shape ' + id + '"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>' +
          '<p:spPr><a:xfrm><a:off x="' + (x * 5080) + '" y="' + (y * 5080) + '"/>' +
          '<a:ext cx="' + (w * 5080) + '" cy="' + (h * 5080) + '"/></a:xfrm>' +
          '<a:prstGeom prst="rect"><a:avLst/></a:prstGeom>' + fill + '</p:spPr></p:sp>';
        tree.appendChild(doc.importNode(new DOMParser().parseFromString(text, 'application/xml').documentElement, true));
      };
      shape(40, 400, 360, 800, 500, '<a:blipFill><a:blip r:embed="rId2"><a:duotone><a:srgbClr val="1020EE"/>' +
        '<a:srgbClr val="FFEE10"/></a:duotone></a:blip><a:tile sx="400000" sy="400000"/></a:blipFill>');
      shape(41, 730, 540, 140, 120, '<a:solidFill><a:srgbClr val="009933"/></a:solidFill>');
    });
    for (const { blue, rgb } of [full, await pixels(await receive(api.page(0, 0, 360)))]) {
      assert(blue(445, 450) && blue(505, 450), 'Lost repeating blue stripe');
      const [r, g, b] = rgb(415, 450);
      assert(r > 180 && g > 160 && b < 100, 'Lost yellow stripe');
      const [red, green, black] = rgb(800, 600);
      assert(green > 115 && red < 55 && black < 110, 'Texture covered a later shape');
      assert(rgb(370, 450).every(c => c > 210), 'Texture leaked outside the rectangle');
    }
  });

  await check('DrawingML custom paths resolve guides and keep arc fills separate from open strokes', async () => {
    const full = await open('basic.pptx', doc => {
      const xml = '<p:sp xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" ' +
        'xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">' +
        '<p:nvSpPr><p:cNvPr id="60" name="Arc guide"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>' +
        '<p:spPr><a:xfrm><a:off x="3048000" y="2540000"/><a:ext cx="3048000" cy="2032000"/></a:xfrm>' +
        '<a:custGeom><a:avLst/><a:gdLst><a:gd name="radiusX" fmla="val 300"/>' +
        '<a:gd name="radiusY" fmla="*/ 400 1 2"/><a:gd name="halfTurn" fmla="at2 -1 0"/></a:gdLst>' +
        '<a:pathLst><a:path w="600" h="400" stroke="0"><a:moveTo><a:pt x="600" y="radiusY"/></a:moveTo>' +
        '<a:arcTo wR="radiusX" hR="radiusY" stAng="0" swAng="halfTurn"/><a:close/></a:path>' +
        '<a:path w="600" h="400" fill="none"><a:moveTo><a:pt x="0" y="0"/></a:moveTo>' +
        '<a:lnTo><a:pt x="600" y="0"/></a:lnTo></a:path></a:pathLst></a:custGeom>' +
        '<a:solidFill><a:srgbClr val="2875C8"/></a:solidFill><a:ln w="63500"><a:solidFill>' +
        '<a:srgbClr val="DD261F"/></a:solidFill></a:ln></p:spPr></p:sp>';
      all(doc, 'spTree')[0].append(doc.importNode(new DOMParser().parseFromString(xml, 'application/xml').documentElement, true));
    });
    for (const { blue, rgb } of [full, await pixels(await receive(api.page(0, 0, 360)))]) {
      assert(blue(900, 785), 'Missing custom arc fill');
      assert(rgb(900, 590).every(c => c > 205), 'Custom fill leaked on the upper half');
      const [r, g, b] = rgb(900, 500);
      assert(r > g + 60 && r > b + 60, 'Missing open stroke');
    }
  });

  await check('Greek text from legacy Symbol runs is visible and searchable', async () => {
    const { dark } = await open('basic.pptx', doc => {
      const r = all(doc, 'r').find(run => all(run, 't').length);
      const text = all(r, 't')[0];
      text.textContent = '\uf061-\uf062';
      const props = all(r, 'rPr')[0] || doc.createElementNS(r.namespaceURI, 'a:rPr');
      if (!props.parentElement) r.prepend(props);
      const symbol = doc.createElementNS(r.namespaceURI, 'a:sym');
      symbol.setAttribute('typeface', 'Symbol');
      props.append(symbol);
    });
    const visible = between(0, 1200, y => between(0, 1799, x => dark(x, y)) >= 4);
    assert(visible > 15, 'Symbol run was blank');
    assert((await receive(api.textPage(0))).join(' ').includes('α-β'), 'Symbol encoding leaked into searchable text');
  });

  await check('Computer Modern math glyphs keep their meaning without changing ordinary Latin text', async () => {
    const { dark } = await open('basic.pptx', doc => {
      const run = all(doc, 'r').find(r => all(r, 't').length);
      const source = '§µ¸';
      all(run, 't')[0].textContent = source;
      const props = all(run, 'rPr')[0] || doc.createElementNS(run.namespaceURI, 'a:rPr');
      if (!props.parentElement) run.prepend(props);
      const face = all(props, 'latin')[0] || doc.createElementNS(run.namespaceURI, 'a:latin');
      face.setAttribute('typeface', 'cmsy10');
      if (!face.parentElement) props.append(face);
      const plain = run.cloneNode(true);
      all(plain, 't')[0].textContent = ' ' + source;
      all(plain, 'latin')[0].setAttribute('typeface', 'Arial');
      run.after(plain);
    });
    const text = (await receive(api.textPage(0))).join(' ');
    assert(text.includes('±⊆≥') && text.includes('§µ¸'), 'Incorrect decoding ' + text);
    assert(between(0, 1200, y => between(0, 1799, x => dark(x, y)) >= 5) > 15, 'Math glyphs were blank');
  });

  await check('DrawingML line breaks keep two centered title rows and searchable words', async () => {
    const { dark } = await open('titlelayout.pptx', doc => {
      const shape = all(doc, 'sp').find(s => all(s, 'ph')[0]?.getAttribute('type') === 'ctrTitle');
      const run = all(shape, 'r')[0];
      all(run, 't')[0].textContent = 'NORTH';
      const next = run.cloneNode(true);
      all(next, 't')[0].textContent = 'SOUTH';
      const br = doc.createElementNS(run.namespaceURI, 'a:br');
      br.append(doc.createElementNS(run.namespaceURI, 'a:rPr'));
      run.after(br, next);
      for (const subtitle of all(doc, 'sp').filter(s => s !== shape)) subtitle.remove();
    });
    const bands = [];
    for (let y = 32; y < 1000; y++) {
      if (between(200, 1600, x => dark(x, y)) < 12) continue;
      if (!bands.length || y - bands.at(-1).last > 6) bands.push({ first: y, last: y });
      else bands.at(-1).last = y;
    }
    assert(bands.length === 2 && bands.every(b => b.last - b.first > 30),
      'Unexpected title line geometry ' + JSON.stringify(bands));
    const text = (await receive(api.textPage(0))).join('\n');
    assert(/NORTH\s+SOUTH/.test(text), 'Line break joined the words');
  });

  await check('Standalone text shapes inherit list-level font size without changing explicit runs', async () => {
    const { dark } = await open('titlelayout.pptx', doc => {
      for (const shape of all(doc, 'sp')) shape.remove();
      const tree = all(doc, 'spTree')[0];
      for (const [id, x, explicit] of [[40, 80, ''], [41, 920, ' sz="1400"']]) {
        const shape = '<p:sp xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" ' +
          'xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">' +
          '<p:nvSpPr><p:cNvPr id="' + id + '" name="Example"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>' +
          '<p:spPr><a:xfrm><a:off x="' + x * 5080 + '" y="1524000"/>' +
          '<a:ext cx="3708400" cy="2400000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/>' +
          '</a:prstGeom><a:noFill/></p:spPr><p:txBody><a:bodyPr/><a:lstStyle>' +
          '<a:lvl1pPr><a:buNone/><a:defRPr sz="3600"/></a:lvl1pPr></a:lstStyle><a:p>' +
          '<a:r><a:rPr' + explicit + '/><a:t>TEXT</a:t></a:r></a:p></p:txBody></p:sp>';
        tree.append(doc.importNode(new DOMParser().parseFromString(shape, 'application/xml').documentElement, true));
      }
    });
    const rows = left => between(200, 750, y => between(left, left + 640, x => dark(x, y)) >= 3);
    const sizes = [rows(100), rows(940)];
    assert(sizes[1] > 10 && sizes[0] > 2 * sizes[1], 'Default and explicit font sizes ' + sizes);
  });
  await check('Explicit no-wrap text boxes extend past their width and keep authored breaks', async () => {
    const { dark } = await open('titlelayout.pptx', doc => {
      for (const item of all(doc, 'sp')) item.remove();
      const tree = all(doc, 'spTree')[0];
      const word = value => '<a:r><a:rPr sz="2600"/><a:t>' + value + '</a:t></a:r>';
      const shape = '<p:sp xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" ' +
        'xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">' +
        '<p:nvSpPr><p:cNvPr id="40" name="Label"/><p:cNvSpPr txBox="1"/><p:nvPr/></p:nvSpPr>' +
        '<p:spPr><a:xfrm><a:off x="508000" y="1524000"/><a:ext cx="1397000" cy="2540000"/></a:xfrm>' +
        '<a:prstGeom prst="rect"><a:avLst/></a:prstGeom><a:noFill/></p:spPr>' +
        '<p:txBody><a:bodyPr wrap="none"/><a:lstStyle/><a:p><a:pPr algn="l"><a:buNone/></a:pPr>' +
        word('KEEP THESE WORDS TOGETHER') + '<a:br/>' + word('NEXT') + '</a:p></p:txBody></p:sp>';
      tree.append(doc.importNode(new DOMParser().parseFromString(shape, 'application/xml').documentElement, true));
    });
    const bands = [];
    for (let y = 300; y < 950; y++) {
      if (between(100, 1500, x => dark(x, y)) < 5) continue;
      if (!bands.length || y - bands.at(-1) > 7) bands.push(y);
      else bands[bands.length - 1] = y;
    }
    const outsideWidth = between(460, 1200, x => between(300, 445, y => dark(x, y)) > 3);
    assert(bands.length === 2 && outsideWidth >= 60, 'Expected one overflow line and one authored break ' + bands);
    assert((await receive(api.textPage(0))).join(' ').includes('KEEP THESE WORDS TOGETHER'), 'Lost text search');
  });
  await fetch('report', { method: 'POST', body: JSON.stringify(report) });
})();
