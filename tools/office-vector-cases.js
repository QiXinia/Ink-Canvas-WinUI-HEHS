// Only injected by --office-vector. Metafile records are constructed in memory. No public or
// user Office files are loaded here, only the locally generated Word/PowerPoint test templates.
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

  function concat(...parts) {
    const data = new Uint8Array(parts.reduce((total, row) => total + row.length, 0));
    let offset = 0;
    for (const part of parts) { data.set(part, offset); offset += part.length; }
    return data;
  }
  function numbers(bytes, values, method) {
    const out = new Uint8Array(bytes * values.length);
    const view = new DataView(out.buffer);
    values.forEach((value, i) => view[method](i * bytes, value, true));
    return out;
  }
  const u16 = (...v) => numbers(2, v, 'setUint16');
  const u32 = (...v) => numbers(4, v, 'setUint32');
  const float = (...v) => numbers(4, v, 'setFloat32');
  const wide = s => u16(...Array.from(s, c => c.charCodeAt(0)));
  const pad = (data, n) => concat(data, new Uint8Array((n - data.length % n) % n));
  const color = (r, g, b) => r + g * 256 + b * 65536;
  const red = [199, 43, 35], blue = [25, 78, 169], green = [25, 149, 92], white = [255, 255, 255];

  function em(type, ...parts) {
    const payload = pad(concat(...parts), 4);
    return concat(u32(type, 8 + payload.length), payload);
  }
  function emf(records) {
    const data = concat(...records, em(14, u32(0, 16, 20)));
    return concat(em(1, u32(0, 0, 319, 179, 0, 0, 8467, 4762, 0x464d4520, 0x10000, 88 + data.length,
      records.length + 2, 32, 0, 0, 0, 1920, 1080, 508, 286)), data);
  }
  const select = id => em(37, u32(id));
  const nullPen = select(0x80000008);
  const brush = (id, rgb) => em(39, u32(id, 0, color(...rgb), 0));
  const rect = (...args) => em(43, u32(...args));
  const ellipse = (...args) => em(42, u32(...args));
  const diagram = () => emf([
    em(10, u32(100, 70)), em(9, u32(320, 180)), em(11, u32(320, 180)), nullPen,
    brush(1, red), select(1), rect(100, 70, 260, 250),
    brush(2, blue), select(2), ellipse(260, 70, 420, 250)
  ]);

  function wm(type, ...parts) {
    const body = pad(concat(...parts), 2);
    return concat(u32(3 + body.length / 2), u16(type), body);
  }
  function wmf(records, placeable = true) {
    const rows = [...records, wm(0)];
    const size = rows.reduce((n, row) => n + row.length / 2, 9);
    const max = Math.max(...rows.map(row => row.length / 2));
    const core = concat(u16(1, 9, 0x300), u32(size), u16(32), u32(max), u16(0), ...rows);
    if (!placeable) return core;
    const header = concat(u32(0x9ac6cdd7), u16(0, 0, 0, 320, 180, 96), u32(0));
    const view = new DataView(header.buffer);
    let sum = 0;
    for (let i = 0; i < 20; i += 2) sum ^= view.getUint16(i, true);
    return concat(header, u16(sum), core);
  }
  const wbrush = rgb => wm(0x2fc, u16(0), u32(color(...rgb)), u16(0));
  const wselect = id => wm(0x12d, u16(id));
  const wdiagram = placeable => wmf([
    wm(0x20b, u16(-30, -80)), wm(0x20c, u16(180, 320)), wselect(0x8008),
    wbrush(red), wselect(0), wm(0x41b, u16(150, 80, -30, -80)),
    wbrush(blue), wselect(1), wm(0x418, u16(150, 240, -30, 80))
  ], placeable);

  async function zipFromOffice(template, name, data, vml = false) {
    const word = template === 'docx';
    const path = word ? 'word/document.xml' : 'ppt/slides/slide1.xml';
    const rels = word ? 'word/_rels/document.xml.rels' : 'ppt/slides/_rels/slide1.xml.rels';
    const response = await fetch('office/' + (word ? 'word-image.docx' : 'slides-image.pptx'));
    assert(response.ok, 'Local synthetic Office fixtures have to be generated first');
    const zip = await JSZip.loadAsync(await response.arrayBuffer());
    const xml = await zip.file(rels).async('string');
    assert(xml.includes('image1.png'), 'Image relation missing in template');
    zip.file(rels, xml.replace('image1.png', name));
    zip.remove((word ? 'word' : 'ppt') + '/media/image1.png');
    zip.file((word ? 'word' : 'ppt') + '/media/' + name, data);
    const extension = name.split('.').pop().toLowerCase();
    const types = await zip.file('[Content_Types].xml').async('string');
    zip.file('[Content_Types].xml', types.replace('</Types>', '<Default Extension="' + extension +
      '" ContentType="image/x-' + extension + '"/></Types>'));
    if (vml) {
      const doc = await zip.file(path).async('string');
      const ref = /<a:blip r:embed="([^"]+)"/.exec(doc)[1];
      const picture = '<w:pict><v:shape xmlns:v="urn:schemas-microsoft-com:vml" style="width:280pt;height:157.5pt">' +
        '<v:imagedata r:id="' + ref + '"/></v:shape></w:pict>';
      zip.file(path, doc.replace(/<w:drawing>[\s\S]*?<\/w:drawing>/, picture));
    }
    return zip;
  }

  const relPath = 'word/_rels/document.xml.rels';
  function example(data, type = 'emf') {
    const zip = new JSZip();
    zip.file('[Content_Types].xml', '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">' +
      '<Default Extension="' + type + '" ContentType="image/x-' + type + '"/></Types>');
    zip.file('word/media/graphic.' + type, data);
    const relation = '<Relationship Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image" ' +
      'Target="media/graphic.' + type + '" Id="';
    zip.file(relPath, '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">' +
      relation + 'rId1"/>' + relation + 'rId2"/></Relationships>');
    return zip;
  }
  async function preview(source, type = 'emf') {
    const zip = example(source, type);
    const original = await zip.file(relPath).async('string');
    const view = await officeContent.localView(zip);
    assert(view !== zip && (await zip.file(relPath).async('string')) === original, 'Original changed or no preview');
    const links = await officeContent.relations(view, 'word/document.xml');
    const image = links.get('rId1').target;
    assert(image.endsWith('.png') && links.get('rId2').target === image, 'PNG not reused');
    assert(!zip.file(image) && (await view.file('[Content_Types].xml').async('string')).includes('image/png'),
      'Content types or package isolation');
    return await view.file(image).async('uint8array');
  }

  async function raster(bytes) {
    const bitmap = await createImageBitmap(new Blob([bytes], { type: bytes[0] === 0xff ? 'image/jpeg' : 'image/png' }));
    const canvas = document.createElement('canvas');
    const w = canvas.width = bitmap.width, h = canvas.height = bitmap.height;
    const ctx = canvas.getContext('2d', { willReadFrequently: true });
    ctx.drawImage(bitmap, 0, 0);
    bitmap.close();
    const data = ctx.getImageData(0, 0, w, h).data;
    canvas.width = canvas.height = 0;
    return {
      w, h,
      sample(x, y, expected) {
        const offset = (Math.floor(y * h) * w + Math.floor(x * w)) * 4;
        const actual = data.subarray(offset, offset + 4);
        assert(expected.every((v, i) => Math.abs(v - actual[i]) <= 14),
          'Pixel ' + [x, y] + ' expected ' + expected + ', got ' + [...actual]);
      },
      dark(x, y, width, height) {
        let count = 0;
        for (let v = Math.floor(y * h); v < (y + height) * h; v++) {
          for (let u = Math.floor(x * w); u < (x + width) * w; u++) {
            const at = (v * w + u) * 4;
            if (data[at + 3] > 128 && Math.max(...data.subarray(at, at + 3)) < 65) count++;
          }
        }
        return count;
      }
    };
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
  async function open(zip, type) {
    const data = await zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE' });
    assert(api.begin(data.length), 'begin');
    for (let i = 0; i < data.length; i += 16384) {
      assert(api.append(btoa(String.fromCharCode(...data.subarray(i, i + 16384)))), 'append');
    }
    const [count, , frame] = await receive(api.open(type, 0));
    api.commit();
    assert(count === 1, 'Unexpected page overflow');
    return await raster(Uint8Array.from(atob(frame[0]), c => c.charCodeAt(0)));
  }

  for (const [label, source, type] of [
    ['EMF', diagram, 'emf'],
    ['Placeable WMF', () => wdiagram(true), 'wmf'],
    ['Standard WMF', () => wdiagram(false), 'WMF']
  ]) {
    await test(label + ' origin, scale, brush handles, ellipse, transparency and relationship reuse', async () => {
      const image = await raster(await preview(source(), type));
      assert(image.w / image.h === 16 / 9 && image.w <= 1600, 'Invalid aspect ratio');
      image.sample(0.25, 0.5, red);
      image.sample(0.75, 0.5, blue);
      image.sample(0.98, 0.02, [0, 0, 0, 0]);
    });
  }

  await test('EMF saves and restores world transforms, clip and fill', async () => {
    const data = emf([
      nullPen, brush(1, red), select(1), rect(0, 0, 320, 180), em(33),
      em(35, float(1, 0, 0, 1, 90, 10)), em(30, u32(0, 0, 100, 200)),
      brush(2, green), select(2), rect(0, 0, 200, 170), em(34, u32(-1)),
      brush(3, blue), select(3), rect(240, 40, 310, 160)
    ]);
    const image = await raster(await preview(data));
    image.sample(0.1, 0.4, red);
    image.sample(0.4, 0.5, green);
    image.sample(0.68, 0.5, red);
    image.sample(0.9, 0.5, blue);
  });

  await test('Compact EMF polygons and Bézier paths preserve curves and fills', async () => {
    const bounds = u32(0, 0, 320, 180);
    const image = await raster(await preview(emf([
      nullPen, brush(1, blue), select(1),
      em(86, bounds, u32(3), u16(10, 160, 70, 10, 130, 160)),
      brush(2, red), select(2), em(59), em(27, u32(150, 160)),
      em(88, bounds, u32(3), u16(150, 0, 300, 0, 300, 160)), em(61), em(60), em(62, bounds)
    ])));
    image.sample(0.2, 0.55, blue);
    image.sample(0.7, 0.65, red);
    image.sample(0.5, 0.1, [0, 0, 0, 0]);
  });

  await test('EMF UTF-16 and WMF ANSI text paint inside the intended region', async () => {
    const phrase = 'Room 42';
    const font = concat(u32(2, -26, 0, 0, 0, 700), new Uint8Array(8), wide('Arial'), new Uint8Array(54));
    const text = em(84, u32(0, 0, 319, 179, 1), float(1, 1), u32(100, 122, phrase.length, 76, 0, 0, 0, 0, 0, 0), wide(phrase));
    const sources = [
      [emf([em(82, font), select(2), em(22, u32(24)), em(18, u32(1)), text]), 'emf'],
      [wmf([wm(0x102, u16(1)), wm(0x12e, u16(24)),
        wm(0x521, u16(phrase.length), pad(new TextEncoder().encode(phrase), 2), u16(122, 100))]), 'wmf']
    ];
    for (const [data, type] of sources) {
      const image = await raster(await preview(data, type));
      assert(image.dark(0.28, 0.47, 0.42, 0.25) > 80, type + ' missing text');
      assert(image.dark(0, 0, 0.95, 0.4) === 0, type + ' baseline mismatch');
    }
  });

  await test('EMF and WMF uncompressed DIBs use BGR byte order, scanline padding and orientation', async () => {
    const header = u32(40, 2, 2, 0x00180001, 0, 16, 0, 0, 0, 0);
    const bgr = rgb => [...rgb].reverse();
    const bits = new Uint8Array([...bgr(blue), ...bgr(white), 0, 0, ...bgr(red), ...bgr(green), 0, 0]);
    const emfData = emf([em(81, u32(0, 0, 319, 179, 0, 0, 0, 0, 2, 2, 80, 40, 120, 16, 0, 0xcc0020, 320, 180),
      header, bits)]);
    const wmfData = wmf([wm(0xf43, u32(0xcc0020), u16(0, 2, 2, 0, 0, 180, 320, 0, 0), header, bits)]);
    for (const [data, type] of [[emfData, 'emf'], [wmfData, 'wmf']]) {
      const image = await raster(await preview(data, type));
      image.sample(0.2, 0.2, red);
      image.sample(0.8, 0.2, green);
      image.sample(0.2, 0.8, blue);
      image.sample(0.8, 0.8, white);
    }
  });


  // Construct strip TIFFs from explicit pixels. Literal LZW codes cross all three TIFF width
  // boundaries without relying on a second compressed image bundled with the application.
  function literalLzw(input) {
    let width = 9, next = 258, bits = 0, buffer = 0;
    const bytes = [];
    function pack(code) {
      buffer = buffer << width | code;
      bits += width;
      while (bits >= 8) { bits -= 8; bytes.push((buffer >>> bits) & 255); }
    }
    pack(256);
    for (const [i, value] of input.entries()) {
      pack(value);
      if (i && ++next === (1 << width) - 1 && width < 12) width++;
    }
    pack(257);
    if (bits) bytes.push((buffer << (8 - bits)) & 255);
    return Uint8Array.from(bytes);
  }

  function tiff({ little = true, compression = 1, predictor = 1, orientation = 1, alpha = 0, raw } = {}) {
    const samples = alpha ? 4 : 3;
    const w = 64, h = 24, stripRows = 12;
    const rgba = (x, y) => {
      const color = x < w / 2 ? red : blue;
      if (!alpha) return color;
      return alpha === 1 ? [...color.map(c => Math.round(c / 2)), 128] : [...color, 128];
    };
    const strips = [0, 1].map(i => {
      if (raw) return raw;
      const row = Uint8Array.from(Array.from({ length: w }, (_, x) => rgba(x, i)).flat());
      if (predictor === 2) for (let j = row.length - 1; j >= samples; j--) row[j] -= row[j - samples];
      const data = concat(...Array(stripRows).fill(row));
      if (compression === 5) return literalLzw(data);
      if (compression === 32773) {
        const parts = [];
        for (let offset = 0; offset < data.length; offset += 64) {
          parts.push(Uint8Array.of(63), data.subarray(offset, offset + 64));
        }
        return concat(...parts);
      }
      return data;
    });
    const fields = [[256, [w]], [257, [h]], [258, Array(samples).fill(8)], [259, [compression]], [262, [2]],
      [273, [0, 0], 4], [274, [orientation]], [277, [samples]], [278, [stripRows]], [279, strips.map(x => x.length), 4],
      [284, [1]], [317, [predictor]]];
    if (alpha) fields.push([338, [alpha]]);
    const dataStart = 8 + 2 + fields.length * 12 + 4 + 2 * samples + 16;
    fields[5][1] = [dataStart, dataStart + strips[0].length];
    const data = new Uint8Array(dataStart);
    const view = new DataView(data.buffer);
    const short = (at, value) => view.setUint16(at, value, little);
    const long = (at, value) => view.setUint32(at, value, little);
    short(0, little ? 0x4949 : 0x4d4d);
    short(2, 42); long(4, 8); short(8, fields.length);
    let offset = 14 + fields.length * 12;
    fields.forEach(([tag, values, type = 3], i) => {
      const at = 10 + 12 * i;
      short(at, tag); short(at + 2, type); long(at + 4, values.length);
      const stride = type === 3 ? 2 : 4;
      const total = values.length * stride;
      const start = total > 4 ? offset : at + 8;
      if (total > 4) { long(at + 8, offset); offset += total; }
      values.forEach((v, j) => (stride === 2 ? short : long)(start + stride * j, v));
    });
    return concat(data, ...strips);
  }

  for (const [label, options] of [
    ['II LZW', { compression: 5 }], ['II LZW predictor', { compression: 5, predictor: 2 }],
    ['MM RGBA premultiplied', { little: false, alpha: 1 }], ['MM RGBA straight', { little: false, alpha: 2 }],
    ['MM PackBits', { compression: 32773, little: false }]
  ]) {
    await test('TIFF ' + label + ' uses both strips and preserves color and opacity', async () => {
      const bitmap = await raster(await preview(tiff(options), 'tiff'));
      assert(bitmap.w === 64 && bitmap.h === 24, 'Unexpected dimensions');
      bitmap.sample(.1, .25, [...red, options.alpha ? 128 : 255]);
      bitmap.sample(.9, .75, [...blue, options.alpha ? 128 : 255]);
    });
  }
  await test('TIFF rotations use source sample order, including sideways images', async () => {
    const bitmap = await raster(await preview(tiff({ orientation: 6 }), 'tif'));
    assert(bitmap.w === 24 && bitmap.h === 64, 'Orientation did not swap dimensions');
    bitmap.sample(.4, .1, red);
    bitmap.sample(.4, .9, blue);
  });
  await test('Invalid TIFF strips, LZW codes, dimensions and tag pointers fail without preview', async () => {
    const oversized = tiff(), truncated = tiff().subarray(0, 64), overlap = tiff(), pointer = tiff();
    new DataView(oversized.buffer).setUint16(18, 65535, true);
    const offsets = new DataView(overlap.buffer), strip = offsets.getUint32(10 + 12 * 5 + 8, true);
    offsets.setUint32(strip + 4, offsets.getUint32(strip, true), true);
    new DataView(pointer.buffer).setUint32(10 + 12 * 2 + 8, 0x7ffffffe, true);
    for (const data of [oversized, truncated, overlap, pointer, tiff({ compression: 17 }),
      tiff({ compression: 5, raw: Uint8Array.of(128, 127, 255, 255) }),
      tiff({ compression: 32773, raw: Uint8Array.of(127) })]) {
      const source = example(data, 'tif');
      assert(await officeContent.localView(source) === source, 'Unexpected TIFF accepted');
    }
  });
  await test('TIFF respects cancellation and the decoded-pixel budget before drawing', async () => {
    let charged = 0, failed = 0;
    for (const budget of [0, 64 * 24]) {
      try {
        await officeTiff.render(tiff(), () => false, pixels => {
          charged += pixels;
          if (pixels > budget) throw Error('budget');
        });
      } catch { failed++; }
    }
    assert(charged === 2 * 64 * 24 && failed === 2, 'Cancellation or budget ignored');
  });

  for (const [type, extension, data, vml] of [
    ['docx', 'tif', tiff({ compression: 5 }), false], ['pptx', 'tiff', tiff({ little: false }), false],
    ['docx', 'emf', diagram(), true], ['docx', 'wmf', wdiagram(false), false],
    ['pptx', 'wmf', wdiagram(true), false], ['pptx', 'emf', diagram(), false]
  ]) {
    await test(type + ' ' + (vml ? 'VML' : 'DrawingML') + ' paints embedded ' + extension + ' at page coordinates', async () => {
      const filename = 'drawing.' + extension;
      const zip = await zipFromOffice(type, filename, data, vml);
      const image = await open(zip, type);
      if (type === 'docx') {
        const dom = document.querySelector('#word article img');
        assert(dom?.src.startsWith('data:image/png;') && dom.naturalWidth > 0, 'Missing embedded preview');
        const page = dom.closest('section.docx').getBoundingClientRect();
        const bounds = dom.getBoundingClientRect();
        const x = (bounds.left - page.left) / page.width, w = bounds.width / page.width;
        const y = (bounds.top - page.top + bounds.height / 2) / page.height;
        assert(w > 0.4 && w < 0.5 && y > 0.15 && y < 0.6, 'Document geometry changed');
        image.sample(x + 0.25 * w, y, red);
        image.sample(x + 0.75 * w, y, blue);
        const saved = await JSZip.loadAsync(await receive(api.wordFile()), { base64: true });
        const bytes = await saved.file('word/media/' + filename).async('uint8array');
        assert(bytes.length === data.length && bytes.every((b, i) => b === data[i]), 'Original image changed');
        assert((await saved.file(relPath).async('string')).includes(filename) &&
          !Object.keys(saved.files).some(name => name.includes('icVector')), 'Generated previews leaked into export');
      } else {
        image.sample(0.29, 0.49, red);
        image.sample(0.64, 0.49, blue);
      }
    });
  }

  await test('Physical mapping, signed coordinates and a filled path with joined line segments', async () => {
    const bounds = u32(0, 0, 320, 180);
    const data = emf([
      em(17, u32(3)), em(12, u32(0, 180)), nullPen, brush(2, green), select(2),
      em(59), em(27, u32(0, 0)), em(54, u32(4233, 0)), em(54, u32(4233, 2383)),
      em(54, u32(0, 2383)), em(61), em(60), em(62, bounds)
    ]);
    const image = await raster(await preview(data));
    image.sample(0.25, 0.75, green);
    image.sample(0.25, 0.25, [0, 0, 0, 0]);
    image.sample(0.7, 0.75, [0, 0, 0, 0]);
  });

  await test('WMF with no placeable header or mapping records derives a viewport from its geometry', async () => {
    const data = wmf([
      wselect(0x8008), wbrush(green), wselect(0), wm(0x41b, u16(0, 160, -180, -160)),
      wbrush(blue), wselect(1), wm(0x324, u16(3, -160, 0, 0, -180, 160, 0))
    ], false);
    const image = await raster(await preview(data, 'wmf'));
    image.sample(0.5, 0.75, blue);
    image.sample(0.1, 0.1, green);
  });

  await test('A hidden extension with MIME override and an escaped local relationship is decoded once', async () => {
    const source = example(wdiagram(true), 'bin');
    const types = await source.file('[Content_Types].xml').async('string');
    source.file('[Content_Types].xml', types.replace('</Types>',
      '<Override PartName="/word/media/photo%201.bin" ContentType="image/x-wmf"/></Types>'));
    source.file('word/media/photo 1.bin', wdiagram(true));
    const rel = await source.file(relPath).async('string');
    source.file(relPath, rel.replaceAll('graphic.bin', 'photo%201.bin'));
    const view = await officeContent.localView(source);
    const links = await officeContent.relations(view, 'word/document.xml');
    assert(links.get('rId1').target === links.get('rId2').target && links.get('rId1').target.endsWith('.png'),
      'Incorrect preview part mapping');
    assert(Object.keys(view.files).filter(path => path.endsWith('.png')).length === 1, 'Repeated PNG payload');
    const image = await raster(await view.file(links.get('rId1').target).async('uint8array'));
    image.sample(0.75, 0.5, blue);
  });

  await test('Invalid record lengths, counts, payload offsets and graphics state fail without partial images', async () => {
    const backdrop = [nullPen, brush(1, red), select(1), rect(0, 0, 319, 179)];
    const invalid = [
      diagram().slice(0, -1),
      wdiagram(true).slice(0, -2),
      emf([...backdrop, em(86, u32(0, 0, 319, 179, 10000000))]),
      emf([...backdrop, em(84, u32(0, 0, 319, 179, 1), float(1, 1),
        u32(50, 50, 10, 4096, 0, 0, 0, 0, 0, 0))]),
      emf([...backdrop, em(35, float(Infinity, 0, 0, 1, 0, 0))]),
      emf([...backdrop, brush(90000, blue)]),
      emf([...backdrop, ...Array.from({ length: 35 }, () => em(33))]),
      emf([...backdrop, em(81, u32(0, 0, 319, 179, 0, 0, 0, 0, 2, 2, 80, 40, 120, 16, 0, 0xcc0020, 320, 180),
        u32(40, 90000, 90000, 0x00180001, 0, 16, 0, 0, 0, 0), new Uint8Array(16))])
    ];
    for (const data of invalid) {
      const zip = example(data);
      assert((await officeContent.localView(zip)) === zip, 'Malformed image changed the package');
    }
  });

  await test('External relationships, unsupported escapes and comment-only data never request a resource', async () => {
    const fetchOriginal = window.fetch;
    let requests = 0;
    window.fetch = async () => { requests++; throw new Error('Offline test'); };
    try {
      const link = 'https://offline-fixture.invalid/file.emf';
      const payload = new TextEncoder().encode(link);
      for (const [data, type] of [
        [wmf([wm(0x626, u16(15, payload.length), payload)]), 'wmf'],
        [emf([em(70, u32(payload.length), payload)]), 'emf']
      ]) {
        const source = example(data, type);
        assert((await officeContent.localView(source)) === source, 'Comment or escape created a preview');
      }
      const zip = example(diagram());
      const rels = await zip.file(relPath).async('string');
      zip.file(relPath, rels.replaceAll('Target="media/graphic.emf"', 'TargetMode="External" Target="' + link + '"'));
      const view = await officeContent.localView(zip);
      assert(!(await view.file(relPath).async('string')).includes(link), 'External link not removed');
      assert(!Object.keys(view.files).some(name => name.endsWith('.png')), 'External link became an image');
      assert(requests === 0, 'Unexpected network call');
    } finally { window.fetch = fetchOriginal; }
  });

  await test('Cancellation between relationship discovery and conversion preserves the old document', async () => {
    const source = example(diagram());
    const original = await source.file(relPath).async('string');
    let checks = 0, failed = false;
    try { await officeContent.localView(source, () => ++checks <= 1); }
    catch { failed = true; }
    assert(failed && checks > 1 && (await source.file(relPath).async('string')) === original,
      'Canceled conversion overwrote original image references');
  });

  await fetch('report', { method: 'POST', body: JSON.stringify(report) });
})();
