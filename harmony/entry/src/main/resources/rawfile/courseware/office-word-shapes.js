// Word 2010 DrawingML groups. A group's child offset and extents establish a new coordinate
// system. Text remains in the DOM for search and selection, separate from vector geometry.
(() => {
  'use strict';
  const first = (node, name) => node?.getElementsByTagNameNS('*', name)[0];
  const child = (node, name) => Array.from(node?.children ?? []).find(x => x.localName === name);
  const num = (node, name, other = 0) => {
    const value = node?.getAttribute(name);
    if (!value) return other;
    const amount = Number(value);
    return Number.isFinite(amount) && Math.abs(amount) < 1e10 ? amount : other;
  };
  const hex = s => /^[0-9a-f]{6}$/i.test(s) ? '#' + s : '';
  const value = node => node?.getAttribute('w:val') ?? node?.getAttribute('val');
  const on = node => !!node && !/^(0|off|false)$/i.test(value(node));
  const span = (parent, style) => {
    const box = document.createElement('span');
    Object.assign(box.style, style);
    parent.append(box);
    return box;
  };
  const paths = new Map(Object.entries({
    rect: 'M0 0H100V100H0Z',
    roundRect: 'M12 0H88Q100 0 100 12V88Q100 100 88 100H12Q0 100 0 88V12Q0 0 12 0Z',
    ellipse: 'M50 0A50 50 0 1 1 49.999 0Z',
    diamond: 'M50 0L100 50 50 100 0 50Z',
    triangle: 'M50 0L100 100H0Z',
    rtTriangle: 'M0 0L100 100H0Z',
    parallelogram: 'M20 0H100L80 100H0Z',
    chevron: 'M0 0H75L100 50 75 100H0L25 50Z',
    rightArrow: 'M0 25H75V0L100 50 75 100V75H0Z',
    leftArrow: 'M100 25H25V0L0 50 25 100V75H100Z',
    upArrow: 'M25 100V25H0L50 0 100 25H75V100Z',
    downArrow: 'M25 0V75H0L50 100 100 75H75V0Z',
    leftRightArrow: 'M0 50L25 0V25H75V0L100 50 75 100V75H25V100Z',
    pentagon: 'M50 0L100 38 81 100 19 100 0 38Z',
    hexagon: 'M25 0H75L100 50 75 100H25L0 50Z',
    star5: 'M50 0L62 38H100L69 62 81 100 50 77 19 100 31 62 0 38H38Z',
    line: 'M0 0L100 100',
    straightConnector1: 'M0 0L100 100'
  }));
  function themeColors(theme) {
    const scheme = first(theme, 'clrScheme');
    const colors = new Map(Object.entries({ dk1: '#000000', lt1: '#ffffff', accent1: '#4472c4' }));
    for (const item of scheme?.children ?? []) {
      const col = hex(child(item, 'srgbClr')?.getAttribute('val')) ||
        hex(child(item, 'sysClr')?.getAttribute('lastClr'));
      if (col) colors.set(item.localName, col);
    }
    colors.set('tx1', colors.get('dk1'));
    colors.set('bg1', colors.get('lt1'));
    return colors;
  }
  function paint(node, palette) {
    if (!node) return '';
    if (child(node, 'noFill')) return 'none';
    const fill = child(node, 'solidFill') ?? node;
    return hex(child(fill, 'srgbClr')?.getAttribute('val')) ||
      palette.get(child(fill, 'schemeClr')?.getAttribute('val')) || '';
  }
  function geometry(parent, preset, props, style, colors, width, height) {
    const path = paths.get(preset);
    if (!path) return;
    const fill = paint(props, colors) || paint(child(style, 'fillRef'), colors) || 'none';
    const line = child(props, 'ln');
    const stroke = paint(line, colors) || paint(child(style, 'lnRef'), colors) || (line ? '#233448' : 'none');
    if (stroke === 'none' && fill === 'none') return;
    const weight = Math.min(36, Math.max(0, num(line, 'w', 9525) / 9525));
    // Only fixed paths, validated RGB and bounded numeric values enter this generated SVG.
    const svg = '<svg xmlns="http://www.w3.org/2000/svg" width="' + width + '" height="' + height +
      '" viewBox="0 0 100 100" preserveAspectRatio="none"><path d="' + path + '" fill="' + fill +
      '" stroke="' + stroke + '" stroke-width="' + weight +
      '" vector-effect="non-scaling-stroke" stroke-linejoin="round"/></svg>';
    const image = document.createElement('img');
    image.alt = '';
    image.src = 'data:image/svg+xml;base64,' + btoa(svg);
    Object.assign(image.style, { position: 'absolute', inset: 0, width: '100%', height: '100%' });
    parent.append(image);
  }
  function text(parent, shape, colors, budget) {
    const source = first(shape, 'txbxContent');
    if (!source) return;
    const props = child(shape, 'bodyPr');
    const inset = (key, fallback) => Math.min(144, Math.max(0, num(props, key, fallback) / 12700)) + 'pt';
    const color = paint(child(child(shape, 'style'), 'fontRef'), colors);
    const frame = span(parent, { position: 'absolute', inset: 0, boxSizing: 'border-box',
      paddingLeft: inset('lIns', 91440), paddingRight: inset('rIns', 91440),
      paddingTop: inset('tIns', 45720), paddingBottom: inset('bIns', 45720),
      display: 'flex', flexDirection: 'column', justifyContent: props?.getAttribute('anchor') === 'ctr' ?
        'center' : props?.getAttribute('anchor') === 'b' ? 'flex-end' : 'flex-start',
      color: color || '#000', font: '11pt sans-serif', whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' });
    officeWordText.render(frame, source, budget);
  }

  // Decode only package-local group pictures. Bound compressed and expanded work
  // separately, including the dimensions declared in a tiny raster header.
  function rasterInfo(bytes) {
    if (bytes.length < 24) return;
    const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    if (view.getUint32(0) === 0x89504e47 && view.getUint32(4) === 0x0d0a1a0a &&
        view.getUint32(12) === 0x49484452) return ['png', view.getUint32(16), view.getUint32(20)];
    if (view.getUint16(0) !== 0xffd8) return;
    for (let at = 2; at + 10 < bytes.length && bytes[at] === 255;) {
      const code = bytes[at + 1];
      if (code === 255) { at++; continue; }
      if (code === 218 || code === 217) break;
      const len = view.getUint16(at + 2);
      if (len < 2 || at + 2 + len > bytes.length) break;
      if ([192,193,194].includes(code) && len >= 8)
        return ['jpeg', view.getUint16(at + 7), view.getUint16(at + 5)];
      at += 2 + len;
    }
  }

  async function picture(entry, budget) {
    const limit = Math.min(4 * 1024 * 1024, budget.bytes);
    if (!entry || limit < 24 || entry._data?.uncompressedSize > limit) return;
    const chunks = [];
    let length = 0;
    const complete = await new Promise((resolve, reject) => {
      const stream = entry.internalStream('uint8array');
      stream.on('data', bytes => {
        budget.bytes -= bytes.length;
        if ((length += bytes.length) > limit) { stream.pause(); resolve(false); return; }
        chunks.push(bytes);
      });
      stream.on('error', reject);
      stream.on('end', () => resolve(true));
      stream.resume();
    });
    if (!complete) return;
    const data = new Uint8Array(length);
    let offset = 0;
    for (const chunk of chunks) { data.set(chunk, offset); offset += chunk.length; }
    const info = rasterInfo(data);
    if (!info) return;
    const [format, width, height] = info;
    if (!width || !height || width > 8192 || height > 8192 || width * height > budget.pixels) return;
    budget.pixels -= width * height;
    const encoded = [];
    for (let i = 0; i < length; i += 16384)
      encoded.push(String.fromCharCode(...data.subarray(i, i + 16384)));
    return 'data:image/' + format + ';base64,' + btoa(encoded.join(''));
  }

  async function pictures(zip, root, current) {
    const sources = new WeakMap();
    if (!first(root, 'wgp') && !first(root, 'txbxContent') && !first(root, 'group')) return sources;
    const rels = await officeContent.relations(zip, 'word/document.xml');
    const cache = new Map(), budget = { bytes: 12 * 1024 * 1024, pixels: 24 * 1024 * 1024 };
    let count = 0;
    for (const item of root.querySelectorAll('pic, imagedata')) {
      const legacy = item.localName === 'imagedata';
      if (!item.closest(legacy ? 'group' : 'wgp,txbxContent') || item.closest('Fallback,del,moveFrom')) continue;
      if (++count > 2048) break;
      if (!current()) throw new Error('请求已取消');
      const blip = legacy ? item : first(item, 'blip');
      const embed = Array.from(blip?.attributes ?? []).find(x => x.localName === (legacy ? 'id' : 'embed'));
      const link = embed && rels.get(embed.value);
      if (!link?.type?.endsWith('/image')) continue;
      if (!cache.has(link.target) && cache.size < 128) {
        let src;
        try { src = await picture(zip.file(link.target), budget); }
        catch { /* A damaged picture must not mask the rest of the group. */ }
        cache.set(link.target, src);
      }
      if (cache.get(link.target)) sources.set(item, cache.get(link.target));
    }
    return sources;
  }

  function mountPicture(parent, node, uri) {
    const crop = first(node, 'srcRect');
    const cut = (side) => Math.min(.98, Math.max(-2, num(crop, side) / 100000));
    const width = Math.max(.02, 1 - cut('l') - cut('r'));
    const height = Math.max(.02, 1 - cut('t') - cut('b'));
    const image = document.createElement('img');
    image.src = uri;
    image.alt = '';
    parent.style.overflow = 'hidden';
    Object.assign(image.style, { position: 'absolute', left: -100 * cut('l') / width + '%',
      top: -100 * cut('t') / height + '%', width: 100 / width + '%', height: 100 / height + '%',
      maxWidth: 'none', maxHeight: 'none' });
    parent.append(image);
  }

  function transform(frame, xfrm) {
    const rot = (num(xfrm, 'rot') / 60000) % 360;
    const sx = /^(1|true)$/.test(xfrm?.getAttribute('flipH')) ? -1 : 1;
    const sy = /^(1|true)$/.test(xfrm?.getAttribute('flipV')) ? -1 : 1;
    if (rot || sx < 0 || sy < 0) frame.style.transform = 'rotate(' + rot + 'deg) scale(' + sx + ', ' + sy + ')';
  }

  // v:group sets a local origin and extent for its descendants. A group
  // can have a negative origin and different horizontal / vertical scales.
  // https://learn.microsoft.com/en-us/windows/win32/vml/msdn-online-vml-coordorigin-attribute
  // https://learn.microsoft.com/en-us/windows/win32/vml/msdn-online-vml-coordsize-attribute
  function vmlGroup(parent, group, tools, colors, budget, depth = 0) {
    if (depth > 12) return;
    const { styles, length, line, segment, color } = tools;
    const point = (item, name, fallback) => {
      const raw = item.getAttribute(name);
      if (!raw) return fallback;
      const values = raw.trim().split(/\s*,\s*|\s+/);
      if (values.length !== 2 || !values.every(v => /^-?(?:\d{1,9}(?:\.\d*)?|\.\d+)$/.test(v))) return;
      return values.map(Number);
    };
    const w = length(parent.style.width), h = length(parent.style.height);
    if (!(w > 0 && h > 0 && w <= 16384 && h <= 16384)) return;
    const origin = point(group, 'coordorigin', [0, 0]);
    const extent = point(group, 'coordsize', [w, h]);
    if (!origin || !extent || extent.some(n => n <= 0)) return;
    const sx = w / extent[0], sy = h / extent[1];
    const project = ([x, y]) => [(x - origin[0]) * sx, (y - origin[1]) * sy];
    for (const shape of group.children) {
      if (--budget.vml < 0) break;
      const kind = shape.localName;
      if (!['line', 'shape', 'rect', 'roundrect', 'oval', 'group'].includes(kind)) continue;
      const props = styles(shape);
      if (props.get('visibility') === 'hidden' || props.get('display') === 'none') continue;
      const flip = props.get('flip') || '';
      if (kind === 'line') {
        const start = point(shape, 'from'), end = point(shape, 'to');
        if (!start || !end) continue;
        const a = project(start), b = project(end);
        if (flip.includes('x')) [a[0], b[0]] = [b[0], a[0]];
        if (flip.includes('y')) [a[1], b[1]] = [b[1], a[1]];
        const path = line(shape, a, b);
        if (!path) continue;
        const frame = span(parent, { position: 'absolute', display: 'block', left: path.left, top: path.top,
          width: path.width, height: path.weight + 'px' });
        segment(frame, shape, path);
        continue;
      }
      const [x, y] = project([Number(props.get('left') || 0), Number(props.get('top') || 0)]);
      const width = Number(props.get('width')) * sx, height = Number(props.get('height')) * sy;
      if (!(width > 0 && height > 0 && [x, y, width, height].every(n => Math.abs(n) <= 16384))) continue;
      const frame = span(parent, { position: 'absolute', display: 'block', boxSizing: 'border-box',
        left: x + 'px', top: y + 'px', width: width + 'px', height: height + 'px', minHeight: '0' });
      const rotation = Number(props.get('rotation')) % 360;
      if (rotation || flip) frame.style.transform = 'rotate(' + (rotation || 0) + 'deg) scale(' +
        (flip.includes('x') ? -1 : 1) + ',' + (flip.includes('y') ? -1 : 1) + ')';
      if (kind === 'group') {
        vmlGroup(frame, shape, tools, colors, budget, depth + 1);
        continue;
      }
      const disabled = key => /^(?:0|f|false|off)$/i.test(shape.getAttribute(key));
      const fill = disabled('filled') ? '' : color(shape.getAttribute('fillcolor'));
      // VML shape type 6 is a right triangle. A rectangular background
      // would hide the axes underneath the shaded region in a diagram.
      const triangle = /(?:^|#)_x0000_t6$/i.test(shape.getAttribute('type'));
      if (triangle && fill) {
        const svg = '<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100" viewBox="0 0 100 100" preserveAspectRatio="none">' +
          '<path d="' + paths.get('rtTriangle') + '" fill="' + fill + '"' +
          (child(shape, 'fill')?.getAttribute('type') === 'pattern' ? ' fill-opacity=".6"' : '') + '/></svg>';
        const image = document.createElement('img');
        image.alt = '';
        image.src = 'data:image/svg+xml;base64,' + btoa(svg);
        Object.assign(image.style, { width: '100%', height: '100%', display: 'block' });
        frame.append(image);
      } else if (fill) frame.style.backgroundColor = fill;
      if (kind === 'roundrect' || kind === 'oval') frame.style.borderRadius = kind === 'oval' ? '50%' : '14%';
      if (!triangle && !disabled('stroked') && (kind !== 'shape' || shape.hasAttribute('strokecolor'))) {
        const weight = length(shape.getAttribute('strokeweight') || '0.75pt');
        const stroke = color(shape.getAttribute('strokecolor')) || '#000';
        frame.style.border = (weight > 0 && weight <= 128 ? weight : 1) + 'px solid ' + stroke;
      }
      const picture = child(shape, 'imagedata');
      if (picture && budget.pictures.has(picture)) mountPicture(frame, picture, budget.pictures.get(picture));
      if (child(shape, 'textbox')) text(frame, shape, colors, budget);
    }
  }

  function create(theme, sources = new WeakMap()) {
    const colors = themeColors(theme);
    const budget = { count: 150000, pictures: sources, vml: 8192 };
    const pictureJobs = [];
    let rotatedPixels = 12 * 1024 * 1024;
    let remaining = 2048;
    function group(parent, node, depth) {
      if (depth > 12) return;
      const basis = child(child(node, 'grpSpPr'), 'xfrm');
      const origin = child(basis, 'chOff');
      const scale = child(basis, 'chExt') ?? child(basis, 'ext');
      const w = num(scale, 'cx'), h = num(scale, 'cy');
      if (w <= 0 || h <= 0) return;
      transform(parent, basis);
      for (const shape of node.children) {
        const nested = ['grpSp', 'wgp'].includes(shape.localName);
        const image = sources.get(shape);
        if (!nested && shape.localName !== 'wsp' && !image) continue;
        if (--remaining < 0) return;
        const props = child(shape, nested ? 'grpSpPr' : 'spPr');
        const xfrm = child(props, 'xfrm');
        const off = child(xfrm, 'off'), dim = child(xfrm, 'ext');
        if (!dim) continue;
        const x = (num(off, 'x') - num(origin, 'x')) / w;
        const y = (num(off, 'y') - num(origin, 'y')) / h;
        const width = num(dim, 'cx') / w, height = num(dim, 'cy') / h;
        if (width < 0 || height < 0 || Math.max(Math.abs(x), Math.abs(y), width, height) > 32) continue;
        const frame = span(parent, { position: 'absolute', left: 100 * x + '%', top: 100 * y + '%',
          width: width ? 100 * width + '%' : '1px', height: height ? 100 * height + '%' : '1px' });
        if (nested) group(frame, shape, depth + 1);
        else {
          transform(frame, xfrm);
          if (image) { mountPicture(frame, shape, image); continue; }
          const px = k => Math.max(1, Math.min(1024, Math.round(num(dim, k) / 9525)));
          geometry(frame, child(props, 'prstGeom')?.getAttribute('prst') ?? 'rect', props,
            child(shape, 'style'), colors, px('cx'), px('cy'));
          text(frame, shape, colors, budget);
        }
      }
    }
    return {
      transform,
      picturesReady() { return Promise.allSettled(pictureJobs); },
      picture(box, node, image, inline) {
        const props = child(node, 'spPr'), xfrm = child(props, 'xfrm');
        const degrees = num(xfrm, 'rot') / 60000 % 360;
        const outline = child(props, 'ln');
        const stroke = paint(outline, colors);
        if (!degrees && !xfrm?.hasAttribute('flipH') && !xfrm?.hasAttribute('flipV') &&
            !first(node, 'srcRect') && !stroke) return false;
        const w = parseFloat(box.style.width) * 4 / 3, h = parseFloat(box.style.height) * 4 / 3;
        if (!(w > 0 && h > 0 && Math.max(w, h) <= 16384) || !image.src.startsWith('data:')) return false;
        let target = box;
        if (inline) {
          // An inline drawing consumes the rotated bounds. An anchored
          // drawing keeps its unrotated origin and pivots about its center.
          const rad = degrees * Math.PI / 180;
          const c = Math.abs(Math.cos(rad)), s = Math.abs(Math.sin(rad));
          const width = w * c + h * s, height = h * c + w * s;
          Object.assign(box.style, { position: 'relative', width: width + 'px', height: height + 'px' });
          if (degrees && !first(node, 'srcRect') && !stroke && rotatedPixels >= 1) {
            const scale = Math.min(2, 2000 / Math.max(width, height));
            const pw = Math.ceil(width * scale), ph = Math.ceil(height * scale);
            if (pw * ph <= rotatedPixels) {
              rotatedPixels -= pw * ph;
              const result = document.createElement('img');
              result.alt = image.alt || '';
              Object.assign(result.style, { display: 'block', width: '100%', height: '100%' });
              box.append(result);
              // html2canvas clips the corner of a transformed overflow box
              // against its unrotated bounds. Bake this isolated image only.
              pictureJobs.push((async () => {
                try {
                  await image.decode();
                  const canvas = document.createElement('canvas');
                  canvas.width = pw;
                  canvas.height = ph;
                  try {
                    const ctx = canvas.getContext('2d');
                    ctx.translate(pw / 2, ph / 2);
                    ctx.scale(pw / width, ph / height);
                    ctx.rotate(rad);
                    ctx.scale(/^(1|true)$/.test(xfrm?.getAttribute('flipH')) ? -1 : 1,
                      /^(1|true)$/.test(xfrm?.getAttribute('flipV')) ? -1 : 1);
                    ctx.drawImage(image, -w / 2, -h / 2, w, h);
                    result.src = canvas.toDataURL('image/png');
                  } finally {
                    canvas.width = canvas.height = 0;
                  }
                } catch {
                  result.src = image.src;
                }
              })());
              return true;
            }
          }
          target = span(box, { position: 'absolute', left: (width - w) / 2 + 'px', top: (height - h) / 2 + 'px',
            width: w + 'px', height: h + 'px' });
        }
        if (stroke && stroke !== 'none') {
          target.style.boxSizing = 'border-box';
          target.style.border = Math.min(36, Math.max(0, num(outline, 'w', 9525) / 9525)) + 'px solid ' + stroke;
        }
        transform(target, xfrm);
        mountPicture(target, node, image.src);
        return true;
      },
      vmlGroup(box, node, tools) {
        if (!box.style.position) box.style.position = 'relative';
        vmlGroup(box, node, tools, colors, budget);
        if (!box.childElementCount) return false;
        box.dataset.officeVmlGroup = '1';
        return true;
      },
      group(box, node) {
        if (!box.style.position) box.style.position = 'relative';
        group(box, node, 0);
        return !!box.childElementCount;
      },
      text(box, node) {
        if (!box.style.position) box.style.position = 'relative';
        text(box, node, colors, budget);
      }
    };
  }
  globalThis.officeWordShapes = { create, pictures, path: preset => paths.get(preset) };
})();
