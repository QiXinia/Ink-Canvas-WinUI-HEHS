// Loaded only by check-courseware-browser.mjs, never by the packaged ArkWeb page.
(async () => {
  const api = window.courseware;
  const report = { browser: navigator.userAgent, passed: [] };
  const assert = (ok, message) => { if (!ok) throw new Error(message); };
  const decode = data => Uint8Array.from(atob(data), c => c.charCodeAt(0));
  const utf8 = text => new TextEncoder().encode(text);
  function send(bytes) {
    assert(api.begin(bytes.length), 'begin');
    for (let i = 0; i < bytes.length; i += 16384) {
      assert(api.append(btoa(String.fromCharCode(...bytes.subarray(i, i + 16384)))), 'append');
    }
  }
  async function run(id) {
    for (let poll = 0; poll < 2500; poll++) {
      const status = api.status(id);
      if (status === 'ok') {
        let json = '';
        for (;;) {
          const chunk = api.take(id, json.length, 32768);
          json += chunk;
          if (chunk.length < 32768) break;
        }
        api.clearResult();
        return JSON.parse(json);
      }
      if (status) throw new Error(status);
      await new Promise(resolve => setTimeout(resolve, 10));
    }
    throw new Error('Bridge did not respond');
  }
  async function rejects(id, message) {
    try { await run(id); } catch (error) {
      assert(error.message.startsWith('error:'), error.message);
      return;
    }
    throw new Error(message);
  }
  async function check(name, work) {
    try { await work(); report.passed.push(name); } catch (error) {
      report.error = (report.error ?? '') + '\n' + name + '\n' + (error.stack ?? error);
    } finally {
      api?.close();
      api?.closeScan();
    }
  }
  async function getBitmap(base64) {
    const blob = new Blob([decode(base64)], { type: 'image/jpeg' });
    const bitmap = await createImageBitmap(blob);
    assert(bitmap.width > 10 && bitmap.height > 10, 'Expected nonempty bitmap');
    return bitmap;
  }
  async function wordBytes() {
    const zip = new JSZip();
    const ns = 'http://schemas.openxmlformats.org';
    zip.file('[Content_Types].xml', '<Types xmlns="' + ns + '/package/2006/content-types">' +
      '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>' +
      '<Default Extension="xml" ContentType="application/xml"/>' +
      '<Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>');
    zip.file('_rels/.rels', '<Relationships xmlns="' + ns + '/package/2006/relationships">' +
      '<Relationship Id="rId1" Type="' + ns + '/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>');
    zip.file('word/document.xml', '<w:document xmlns:w="' + ns + '/wordprocessingml/2006/main"><w:body>' +
      '<w:p><w:r><w:rPr><w:b/></w:rPr><w:t>课题</w:t></w:r><w:r><w:t>第一课</w:t></w:r></w:p>' +
      '<w:p><w:r><w:t>第二段</w:t></w:r></w:p><w:p><w:r><w:t>换行</w:t><w:br/><w:t>保留</w:t></w:r></w:p>' +
      '<w:sectPr><w:pgSz w:w="11906" w:h="16838"/><w:pgMar w:top="1440" w:bottom="1440" w:left="1440" w:right="1440"/></w:sectPr>' +
      '</w:body></w:document>');
    zip.file('customXml/item1.xml', '<keep/>');
    return await zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE' });
  }
  try {
    await check('Bridge rejects incomplete files and drops canceled requests', async () => {
      assert(!api.begin(0) && !api.begin(48 * 1024 * 1024 + 1), 'Invalid size accepted');
      assert(api.begin(4) && !api.append('MTIzNDU='), 'Buffer overrun');
      await rejects(api.open('docx', 0), 'Incomplete file accepted');
      send(await wordBytes());
      const request = api.open('docx', 0);
      api.discard();
      assert(api.status(request) === 'error' && !api.take(request, 0, 50), 'Canceled response is visible');
    });
    await check('DOCX edits survive export and reopening with styles and unrelated XML intact', async () => {
      send(await wordBytes());
      const [pages, index, page] = await run(api.open('docx', 99));
      assert(pages === 1 && index === 0, 'Page range');
      (await getBitmap(page[0])).close();
      api.commit();
      const [count, paragraphs] = await run(api.paragraphs(0));
      assert(count === 2 && paragraphs[0] === '课题第一课', 'Run join or unsafe paragraph selection');
      await rejects(api.replaceParagraph(0, 'a\nb', 0), 'Multiline edit was accepted');
      const text = '课题第 <&> 二课 💡';
      await run(api.replaceParagraph(0, text, 0));
      send(utf8('invalid file'));
      await rejects(api.open('docx', 0), 'Invalid archive accepted');
      api.discard();
      const data = decode(await run(api.wordFile()));
      const zip = await JSZip.loadAsync(data);
      const xml = new DOMParser().parseFromString(await zip.file('word/document.xml').async('string'), 'application/xml');
      assert(!xml.querySelector('parsererror') && xml.getElementsByTagNameNS('*', 'b').length === 1, 'Style or XML corrupted');
      assert(await zip.file('customXml/item1.xml').async('string') === '<keep/>', 'Lost unrelated part');
      api.close();
      send(data);
      await run(api.open('docx', 0));
      api.commit();
      const [, rows] = await run(api.paragraphs(0));
      assert(rows[0] === text && rows[1] === '第二段', 'Lost edits');
    });
    await check('PowerPoint sections preserve the main slide order and reject a missing slide relationship', async () => {
      const zip = new JSZip();
      const ns = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships';
      const xml = '<p:presentation xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:r="' +
        ns + '" xmlns:p14="http://schemas.microsoft.com/office/powerpoint/2010/main">' +
        '<p:sldIdLst><p:sldId id="257" r:id="r2"/><p:sldId id="256" r:id="r1"/></p:sldIdLst>' +
        '<p:extLst><p:ext><p14:sectionLst><p14:section><p14:sldIdLst><p14:sldId id="256"/></p14:sldIdLst>' +
        '</p14:section></p14:sectionLst></p:ext></p:extLst></p:presentation>';
      zip.file('ppt/presentation.xml', xml);
      zip.file('ppt/_rels/presentation.xml.rels', '<Relationships>' +
        '<Relationship Id="r1" Type="' + ns + '/slide" Target="slides/slide1.xml"/>' +
        '<Relationship Id="r2" Type="' + ns + '/slide" Target="slides/slide2.xml"/></Relationships>');
      const paths = await officeContent.slides(zip);
      assert(paths.join('|') === 'ppt/slides/slide2.xml|ppt/slides/slide1.xml', 'Section was mistaken for a slide');
      zip.file('ppt/presentation.xml', xml.replace('r:id="r1"', 'r:id="missing"'));
      const rejected = await officeContent.slides(zip).then(() => false, () => true);
      assert(rejected, 'Missing primary slide relationship was ignored');
    });

    await check('PPTX creation, rendering, text, page navigation and fingerprints', async () => {
      const pptx = await run(api.createSlides('# 第一课\n- Simple text\n# 第二课\n- End of lesson'));
      send(decode(pptx));
      const [pages, index, first] = await run(api.open('pptx', 0));
      assert(pages === 2 && index === 0, 'Incorrect slide count');
      api.commit();
      (await getBitmap(first[0])).close();
      const second = await run(api.page(1, 0));
      (await getBitmap(second[0])).close();
      const text = (await run(api.textPage(1))).join(' ');
      assert(second[0] !== first[0] && text.includes('第二课') && text.includes('End of lesson'), 'Wrong slide');
      const rows = await run(api.fingerprints(0, 2));
      assert(rows.length === 2 && decode(rows[0]).length === 32 * 24 && rows[0] !== rows[1], 'Invalid fingerprints');
      await rejects(api.page(2, 0), 'Out of range page accepted');
    });
    await check('PDF editable ink, layers, contours and third-party annotation preservation', async () => {
      const doc = await PDFLib.PDFDocument.create();
      const page = doc.addPage([200, 300]);
      for (const label of ['Ink Canvas ink test', 'Foreign']) {
        page.node.addAnnot(doc.context.register(doc.context.obj({ Type: 'Annot', Subtype: 'Ink',
          Rect: [0, 0, 50, 50], InkList: [[0, 0, 25, 25, 50, 50]], Contents: PDFLib.PDFHexString.fromText(label) })));
      }
      send(utf8(JSON.stringify([{ key: 'test', layer: 2, data: 'AQID', contours: [3, 3] }])));
      await run(api.pdfInk('stage'));
      send(await doc.save());
      send(decode(await run(api.pdfInk('write'))));
      const ink = await run(api.pdfInk('read'));
      assert(ink.length === 1 && ink[0].data === 'AQID' && ink[0].page === 0 &&
        decode(ink[0].layers)[0] === 2 && new DataView(decode(ink[0].contours).buffer).getInt32(4, true) === 2, 'Ink mismatch');
      const stripped = await PDFLib.PDFDocument.load(decode(await run(api.stripPdfInk([0]))));
      const annotations = stripped.getPage(0).node.Annots();
      assert(annotations.size() === 1 && annotations.lookup(0).lookup(PDFLib.PDFName.of('Contents')).decodeText() === 'Foreign',
        'Lost third-party annotation');
    });
    await check('UInk preserves an empty layer, view, stroke and a transformed PNG companion', async () => {
      const icon = document.createElement('canvas');
      icon.width = 64; icon.height = 32;
      icon.getContext('2d').fillRect(0, 0, 20, 28);
      const png = icon.toDataURL('image/png').split(',')[1];
      const page = { Background: 'Grid', InkLayerCount: 3, ViewTransform: [1.25, 0, 0, 1.25, -80, -50],
        Images: [{ Data: png, ContentType: 'image/png', Width: 64, Height: 32, Opacity: 0.65,
          Left: 10, Top: 5, Transform: [0, 1, -1, 0, 60, 40], LayerOrder: 1 }],
        Strokes: [{ Points: [[10, 4, 0.5, 2], [64, 20, 0.7, 4]], Width: 3, Color: 0xff3366cc, InkLayerIndex: 2 }],
        Media: [] };
      send(utf8(JSON.stringify({ Pages: [page] })));
      const [file, companion] = await run(api.writeUink());
      assert(file && companion, 'Missing UInk document or companion');
      send(decode(file));
      await rejects(api.readUink(false), 'Missing image resource ignored');
      send(decode(companion));
      await run(api.stageUinkResources());
      send(decode(file));
      const [restored] = (await run(api.readUink(true))).Pages;
      assert(restored.InkLayerCount === 3 && restored.Strokes.length === 1 && restored.Strokes[0].InkLayerIndex === 2,
        'UInk stroke moved between layers');
      assert(restored.ViewTransform.join(',') === page.ViewTransform.join(','), 'UInk viewport changed');
      const [image] = restored.Images;
      assert(image.Data === png, 'UInk image bytes changed');
      assert(Math.abs(image.Opacity - 0.65) < 1e-6, 'UInk opacity changed to ' + image.Opacity);
      assert(image.Transform?.join(',') === '0,1,-1,0,55,50' && image.Left === 0 && image.Top === 0,
        'UInk image origin changed to ' + JSON.stringify([image.Transform, image.Left, image.Top]));
      send(decode(file));
      await rejects(api.readUink(true), 'Previous companion leaked into next document');
    });
    await check('GGB construction preserves dependencies, ordered arguments and visibility under import', async () => {
      const zip = new JSZip();
      zip.file('geogebra.xml', `<geogebra><construction>
        <element type="point" label="A"><coords x="2" y="8" z="2"/></element>
        <element type="point" label="B"><coords x="4" y="1" z="1"/><show object="false"/></element>
        <element type="numeric" label="r"><value val="2.5"/></element>
        <command name="Midpoint"><input a1="B" a0="A"/><output a0="M"/></command>
        <command name="Line"><input a0="A" a1="B"/><output a0="l"/></command>
        <command name="Vector"><input a1="M" a0="A"/><output a0="v"/></command>
        <command name="Circle"><input a0="M" a1="r"/><output a0="c"/></command>
        <command name="Intersect"><input a0="l" a1="c"/><output a0="I" a1="J"/></command>
        <command name="Unsupported"><input a0="M"/><output a0="X"/></command>
      </construction></geogebra>`);
      send(await zip.generateAsync({ type: 'uint8array' }));
      const model = await run(api.readGgb());
      const point = label => model.points.find(p => p.label === label);
      const shape = label => model.shapes.find(s => s.label === label);
      assert(point('A').x === 1 && point('A').y === 4 && !point('B').visible, 'Point scaling or visibility');
      assert(point('M').inputs.join(',') === 'A,B', 'Attribute order changed the command');
      assert(shape('v').kind === 'vector' && shape('v').inputs.join(',') === 'A,M', 'Vector direction lost');
      assert(shape('c').inputs[1] === '2.5', 'Radius not resolved');
      assert(point('I').kind === 'intersection' && point('J').branch === 1 && model.skipped === 1, 'Intersection branches');
      zip.file('geogebra.xml', '<geogebra><construction><broken></construction></geogebra>');
      send(await zip.generateAsync({ type: 'uint8array' }));
      await rejects(api.readGgb(), 'Malformed construction accepted');
    });
    await check('Paper detection, perspective crop, grayscale and crossed-corner rejection', async () => {
      const canvas = document.createElement('canvas');
      canvas.width = 600; canvas.height = 400;
      const context = canvas.getContext('2d');
      context.fillStyle = '#202020'; context.fillRect(0, 0, 600, 400);
      context.fillStyle = '#ffffff';
      context.beginPath(); context.moveTo(50, 40); context.lineTo(510, 55);
      context.lineTo(560, 360); context.lineTo(65, 330); context.fill();
      context.fillStyle = '#cc1122'; context.fillRect(190, 130, 200, 120);
      send(decode(canvas.toDataURL().split(',')[1]));
      const [, width, height, points] = await run(api.openScan());
      assert(width === 600 && height === 400 && points[0] > 0.05 && points[0] < 0.12 && points[5] < 0.95,
        'Page corners not detected');
      await rejects(api.renderScan([0, 0, 1, 1, 1, 0, 0, 1], 1), 'Crossed corners were accepted');
      const [image, w, h] = await run(api.renderScan(points, 2));
      assert(w > 450 && w < width && h > 260 && h < height, 'Unexpected perspective correction');
      const bitmap = await getBitmap(image);
      context.drawImage(bitmap, 0, 0);
      bitmap.close();
      const [r, g, b] = context.getImageData(w / 2, h / 2, 1, 1).data;
      assert(Math.abs(r - g) < 4 && Math.abs(b - g) < 4 && g < 150, 'Expected grayscale center');
      api.closeScan();
      await rejects(api.renderScan(points, 0), 'Image retained after close');
    });
    await check('Scanner rotates, mirrors, brightens uneven paper and preserves dark ink', async () => {
      const paper = document.createElement('canvas');
      paper.width = 360; paper.height = 240;
      const ctx = paper.getContext('2d');
      const gradient = ctx.createLinearGradient(0, 0, paper.width, 0);
      gradient.addColorStop(0, '#777777'); gradient.addColorStop(1, '#ffffff');
      ctx.fillStyle = gradient; ctx.fillRect(0, 0, 360, 240);
      ctx.fillStyle = '#000000'; ctx.fillRect(22, 36, 80, 5);
      ctx.fillStyle = '#ef1818'; ctx.fillRect(42, 48, 30, 36);
      const corners = [0, 0, 1, 0, 1, 1, 0, 1];
      send(decode(paper.toDataURL().split(',')[1]));
      await run(api.openScan());
      const sample = async (filter, turn, mirror) => {
        const [data, w, h] = await run(api.renderScan(corners, filter, turn, mirror));
        const bitmap = await getBitmap(data);
        assert(bitmap.width === w && bitmap.height === h, 'Wrong photo dimensions');
        const output = document.createElement('canvas');
        output.width = w; output.height = h;
        const context = output.getContext('2d');
        context.drawImage(bitmap, 0, 0); bitmap.close();
        return { data, w, h, at: (x, y) => context.getImageData(x, y, 1, 1).data };
      };
      const rotated = await sample(0, 1, false);
      assert(rotated.w === 240 && rotated.h === 360 && rotated.at(178, 55)[1] < 50, 'Clockwise rotation mismatch');
      const mirrored = await sample(0, 1, true);
      assert(mirrored.at(61, 55)[1] < 50 && mirrored.at(178, 55)[1] > 100, 'Mirror mismatch');
      const bright = await sample(3, 0, false);
      assert(bright.at(20, 150)[0] > 228 && bright.at(40, 38)[0] < 40, 'Uneven paper was not normalized');
      const binary = await sample(4, 0, false);
      assert(binary.at(20, 150)[0] > 248 && binary.at(40, 38)[0] < 8, 'Bad adaptive monochrome');
      const inverted = await sample(5, 0, false);
      assert(inverted.at(345, 150)[0] < 20 && inverted.at(40, 38)[0] > 246, 'Inversion mismatch');
      await rejects(api.renderScan(corners, 9, 0, false), 'Unknown filter was accepted');
      await rejects(api.renderScan(corners, 0, 0.5, false), 'Non-quarter rotation was accepted');
      api.closeScan();
    });
    await check('Scanner comparison preserves two or four picks, letterboxes portraits and saves full-size PNG', async () => {
      const page = document.createElement('canvas');
      page.width = 168;
      page.height = 240;
      const context = page.getContext('2d');
      const pages = ['#ff0000', '#00ff00', '#0000ff', '#ffffff'].map(color => {
        context.fillStyle = color;
        context.fillRect(0, 0, page.width, page.height);
        return page.toDataURL('image/jpeg').split(',')[1];
      });
      for (const count of [1, 2, 4]) {
        send(utf8(JSON.stringify(pages.slice(0, count))));
        const [png, width, height] = await run(api.scanImage(true));
        assert(png.startsWith('iVBORw0K'), 'PNG export format');
        const bmp = await createImageBitmap(new Blob([decode(png)], { type: 'image/png' }));
        assert(width === bmp.width && height === bmp.height && Math.max(width, height) <= 1920, 'Export dimensions');
        if (count === 1) assert(width === 168 && height === 240, 'Single photo resampled');
        page.width = width; page.height = height;
        context.drawImage(bmp, 0, 0);
        bmp.close();
        for (let i = 0; i < count; i++) {
          const cx = count === 1 ? 0.5 : (i % 2 + 0.5) / 2;
          const cy = count === 4 ? (Math.floor(i / 2) + 0.5) / 2 : 0.5;
          const pixel = context.getImageData(cx * width, cy * height, 1, 1).data;
          assert([0, 1, 2].every(c => (c === i || i === 3) ? pixel[c] > 240 : pixel[c] < 15), 'Wrong slot or tint');
        }
        if (count === 2) assert(context.getImageData(0, 0, 1, 1).data[1] > 245, 'Portrait cropped or stretched');
        if (count > 1) {
          send(utf8(JSON.stringify(pages.slice(0, count))));
          const [jpeg, w, h] = await run(api.scanImage(false));
          assert(jpeg.startsWith('/9j/') && w === width && h === height, 'Board preview disagrees with PNG');
        }
      }
      for (const invalid of [[], pages.slice(0, 3), [...pages, pages[0]], ['not-an-image']]) {
        send(utf8(JSON.stringify(invalid)));
        await rejects(api.scanImage(true), 'Unsupported layout accepted');
      }
      assert(api.begin(100), 'Partial scan image could not begin');
      await rejects(api.scanImage(false), 'Incomplete comparison accepted');
    });
    await check('Scanner gallery exports a mixed orientation PDF in page order and rejects partial batches', async () => {
      const makePage = (w, h, fill) => {
        const canvas = document.createElement('canvas');
        canvas.width = w; canvas.height = h;
        const context = canvas.getContext('2d');
        context.fillStyle = fill; context.fillRect(0, 0, w, h);
        return canvas.toDataURL('image/jpeg').split(',')[1];
      };
      const pages = [makePage(120, 240, '#ffcc77'), makePage(320, 240, '#5577cc')];
      send(utf8(JSON.stringify(pages)));
      const pdf = await PDFLib.PDFDocument.load(decode(await run(api.scanPdf())));
      assert(pdf.getPageCount() === 2, 'Wrong gallery length');
      const [first, second] = pdf.getPages();
      assert(Math.abs(first.getWidth() / first.getHeight() - 0.5) < 0.001 &&
        Math.abs(second.getWidth() / second.getHeight() - 4 / 3) < 0.001, 'Gallery order or aspect ratio changed');
      for (const page of [first, second]) {
        const images = page.node.Resources().lookup(PDFLib.PDFName.of('XObject'));
        assert(images.keys().length === 1, 'Empty scan page');
      }
      for (const invalid of [[], [pages[0], 'not an image'], Array(25).fill(pages[0])]) {
        send(utf8(JSON.stringify(invalid)));
        await rejects(api.scanPdf(), 'Invalid scan batch accepted');
      }
      assert(api.begin(100), 'Partial scan test could not begin');
      await rejects(api.scanPdf(), 'Truncated gallery accepted');
    });
    if (typeof window.checkOfficeCorpus === 'function') {
      report.office = await window.checkOfficeCorpus({ api, assert, send, run, decode, utf8, getBitmap });
    } else {
      await check('Shared GGB export and reopen', async () => { await globalThis.verifyGgbRoundtrip(); });
    }
  } catch (error) {
    report.error = (report.error ?? '') + '\n' + error.stack;
  }
  await fetch('report', { method: 'POST', body: JSON.stringify(report) });
})();
