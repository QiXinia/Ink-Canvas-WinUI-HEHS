// SmartArt's last saved drawing (MS-ODRAWXML 1.3.4). Both Office hosts paint the same
// local cache. No layout program, external resource, embedded object or event is executed.
(() => {
  'use strict';
  const diagram = 'http://schemas.openxmlformats.org/drawingml/2006/diagram';
  const drawing = 'http://schemas.microsoft.com/office/drawing/2008/diagram';
  const refs = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships';
  const cacheType = 'http://schemas.microsoft.com/office/2007/relationships/diagramDrawing';
  const child = (node, key) => Array.from(node?.children ?? []).find(item => item.localName === key);
  const children = (node, key) => Array.from(node?.children ?? []).filter(item => item.localName === key);
  const first = (node, key) => node?.getElementsByTagNameNS('*', key)[0];
  const flag = (node, key) => /^(?:1|true|on)$/i.test(node?.getAttribute(key));
  const attr = (source, key, fallback = 0) => {
    const value = source?.getAttribute(key);
    return value && Number.isFinite(+value) && Math.abs(+value) <= 1e9 ? +value : fallback;
  };
  const check = current => { if (!current()) throw new Error('请求已取消'); };
  const hidden = shape => flag(child(child(shape, 'nvSpPr'), 'cNvPr'), 'hidden');
  const area = bounds => bounds ? Math.ceil(bounds.w) * Math.ceil(bounds.h) : 0;
  const budget = () => ({ diagrams: 96, xml: 12 * 1024 * 1024, shapes: 4096, text: 200000,
    pixels: 40 * 1024 * 1024, paint: 160 * 1024 * 1024, bytes: 12 * 1024 * 1024, reads: 256, start: performance.now() });

  // Declared sizes have already been checked at the package boundary. Charge every reference,
  // including repeated links, before expanding or parsing any extra part.
  async function part(zip, link, type, pool) {
    if (link?.type !== type || --pool.reads < 0 || !/\.xml$/i.test(link.target)) return;
    const size = zip.file(link.target)?._data?.uncompressedSize;
    if (!(size > 0 && size <= 2 * 1024 * 1024 && size <= pool.xml)) return;
    pool.xml -= size;
    try {
      const doc = await officeContent.read(zip, link.target);
      if (doc?.getElementsByTagName('*').length <= 32000) return doc.documentElement;
    } catch { /* A damaged optional drawing does not invalidate the rest of a document. */ }
  }

  function sourceRef(frame) {
    const data = child(child(frame, 'graphic'), 'graphicData');
    const ids = child(data, 'relIds');
    if (data?.getAttribute('uri') !== diagram || ids?.namespaceURI !== diagram) return;
    return ids.getAttributeNS(refs, 'dm');
  }

  function textLines(body, pool) {
    const rows = [];
    for (const paragraph of children(body, 'p')) {
      const props = child(paragraph, 'pPr');
      let text = '';
      for (const item of paragraph.children) {
        if (item.localName === 'br') text += '\n';
        if (item.localName === 'r' || item.localName === 'fld') {
          const t = child(item, 't');
          if (t && !t.childElementCount) text += t.textContent;
        }
      }
      if (!text.trim()) continue;
      if (text.length > 4096 || text.length > pool.text || rows.length >= 256) break;
      pool.text -= text.length;
      rows.push({ text, props, run: child(child(paragraph, 'r'), 'rPr') ?? child(props, 'defRPr') });
    }
    return rows;
  }

  function modelText(data, pool) {
    const rows = [];
    for (const point of children(child(data, 'ptLst'), 'pt')) {
      if (!['node', 'asst'].includes(point.getAttribute('type') || 'node') ||
          flag(child(point, 'prSet'), 'phldr')) continue;
      for (const line of textLines(child(point, 't'), pool)) {
        if (rows.length >= 512) return rows;
        rows.push(line.text);
      }
    }
    return rows;
  }

  function box(transform, scale) {
    const origin = child(transform, 'off'), size = child(transform, 'ext');
    const w = attr(size, 'cx') * scale, h = attr(size, 'cy') * scale;
    if (!(w > 0 && h > 0 && w <= 8192 && h <= 8192)) return;
    return { x: attr(origin, 'x') * scale, y: attr(origin, 'y') * scale, w, h,
      angle: attr(transform, 'rot') * Math.PI / 10800000,
      flipH: flag(transform, 'flipH'), flipV: flag(transform, 'flipV') };
  }

  function move(ctx, bounds, flip) {
    const { x, y, w, h, angle } = bounds;
    ctx.translate(x + w / 2, y + h / 2);
    ctx.rotate(angle);
    if (flip) ctx.scale(bounds.flipH ? -1 : 1, bounds.flipV ? -1 : 1);
    ctx.translate(-w / 2, -h / 2);
  }

  function paint(node, style, palette) {
    if (child(node, 'noFill')) return;
    const source = child(node, 'solidFill') ?? first(child(node, 'gradFill'), 'gs') ??
      (attr(style, 'idx') > 0 ? style : null);
    const color = officeTables.color(source, palette);
    if (!color) return;
    const alpha = Math.min(1, Math.max(0, attr(first(source, 'alpha'), 'val', 100000) / 100000));
    return color + Math.round(alpha * 255).toString(16).padStart(2, '0');
  }

  function geometry(ctx, shape, props, bounds, scale, palette) {
    const preset = child(props, 'prstGeom')?.getAttribute('prst');
    const path = officeWordShapes.path(preset);
    if (!path) return false;
    const style = child(shape, 'style'), ln = child(props, 'ln');
    const fill = paint(props, child(style, 'fillRef'), palette);
    const border = paint(ln, child(style, 'lnRef'), palette);
    if (!fill && !border) return false;
    ctx.save();
    move(ctx, bounds, true);
    const outline = new Path2D();
    outline.addPath(new Path2D(path), new DOMMatrix([bounds.w / 100, 0, 0, bounds.h / 100, 0, 0]));
    if (fill) {
      ctx.fillStyle = fill;
      ctx.fill(outline);
    }
    if (border) {
      ctx.strokeStyle = border;
      ctx.lineWidth = Math.min(64, Math.max(.25, attr(ln, 'w', 12700) * scale));
      ctx.lineJoin = 'round';
      ctx.stroke(outline);
    }
    ctx.restore();
    return true;
  }

  // Each text box can have its own absolute offset, size and rotation independent of the
  // visible outline. Measure by words and CJK characters rather than rebuilding prefixes.
  function label(ctx, shape, lines, bounds, scale, palette) {
    const body = child(child(shape, 'txBody'), 'bodyPr');
    const fontRef = child(child(shape, 'style'), 'fontRef');
    const primary = officeTables.color(fontRef, palette) || palette.tx1 || '#161616';
    const vertical = body?.getAttribute('vert');
    const turn = vertical === 'vert270' ? -1 : vertical === 'vert' || vertical === 'eaVert' ? 1 : 0;
    const w = turn ? bounds.h : bounds.w, h = turn ? bounds.w : bounds.h;
    const rows = [];
    let height = 0;
    ctx.save();
    move(ctx, bounds, false);
    if (turn) {
      ctx.translate(bounds.w / 2, bounds.h / 2);
      ctx.rotate(turn * Math.PI / 2);
      ctx.translate(-w / 2, -h / 2);
    }
    const inset = key => Math.max(0, attr(body, key) * scale);
    const left = Math.min(w / 3, inset('lIns')), top = Math.min(h / 3, inset('tIns'));
    const width = w - left - Math.min(w / 3, inset('rIns'));
    const available = h - top - Math.min(h / 3, inset('bIns'));
    for (const { text, run, props } of lines) {
      const size = Math.min(240, Math.max(4, attr(run, 'sz', 1400) * 127 * scale));
      const font = (flag(run, 'i') ? 'italic ' : '') + (flag(run, 'b') ? 'bold ' : '') + size +
        'px Arial, Roboto, "HarmonyOS Sans", "Noto Sans", sans-serif';
      const color = officeTables.color(child(run, 'solidFill'), palette) || primary;
      const rtl = flag(props, 'rtl');
      const alignment = props?.getAttribute('algn') || (rtl ? 'r' : 'ctr');
      const append = text => {
        if (!text || rows.length >= 512) return;
        rows.push({ text, font, color, rtl, alignment, size });
        height += size * 1.14;
      };
      ctx.font = font;
      const bullet = child(props, 'buChar')?.getAttribute('char')?.slice(0, 3);
      for (const line of ((bullet ? bullet + ' ' : '') + text).split('\n')) {
        let value = '', advance = 0;
        for (const token of line.split(/(\s+|[\u3040-\u30ff\u3400-\u9fff\uac00-\ud7a3])/u)) {
          if (!token) continue;
          const amount = ctx.measureText(token).width;
          if (value && advance + amount > width && token.trim()) {
            append(value.trimEnd());
            value = '';
            advance = 0;
          }
          value += token;
          advance += amount;
        }
        append(value.trimEnd());
      }
    }
    const fit = height > available ? available / height : 1;
    const anchor = body?.getAttribute('anchor');
    let y = top + (available - height * fit) * (anchor === 'b' ? 1 : anchor === 't' ? 0 : .5);
    ctx.scale(fit, fit);
    ctx.textBaseline = 'middle';
    for (const row of rows) {
      ctx.font = row.font;
      ctx.direction = row.rtl ? 'rtl' : 'ltr';
      ctx.fillStyle = row.color;
      const fraction = row.alignment === 'l' ? 0 : row.alignment === 'r' ? 1 : .5;
      ctx.textAlign = fraction === 0 ? 'left' : fraction === 1 ? 'right' : 'center';
      ctx.fillText(row.text, (left + width * fraction) / fit, y / fit + row.size * .57, width / fit);
      y += row.size * 1.14 * fit;
    }
    ctx.restore();
  }

  function preview(shapes, extent, palette, pool, labels = []) {
    const w = attr(extent, 'cx'), h = attr(extent, 'cy');
    if (!(w > 0 && h > 0) || pool.bytes <= 0 || (!shapes.length && !labels.length) ||
        shapes.length > 512 || shapes.length > pool.shapes) return;
    const scale = Math.min(1800 / Math.max(w, h), 2 / 9525);
    const width = Math.round(w * scale), height = Math.round(h * scale);
    if (width < 8 || height < 8 || width * height > pool.pixels) return;
    pool.shapes -= shapes.length;
    pool.pixels -= width * height;
    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;
    try {
      const ctx = canvas.getContext('2d');
      const rows = labels.slice();
      let visible = false;
      if (rows.length) {
        // A diagram without a cached layout can still show the author's semantic text.
        // No shape, connector or hierarchy is guessed from the layout program.
        label(ctx, null, rows.map(text => ({ text })), { x: 0, y: 0, w: width, h: height, angle: 0 }, scale, palette);
        visible = true;
      }
      for (const shape of shapes) {
        if (hidden(shape)) continue;
        const props = child(shape, 'spPr');
        const frame = box(child(props, 'xfrm'), scale);
        const target = box(child(shape, 'txXfrm'), scale) ?? frame;
        // A large pile of overlapping shapes can cost far more than the final canvas.
        pool.paint -= area(frame) + area(target);
        if (pool.paint < 0) return;
        if (frame && geometry(ctx, shape, props, frame, scale, palette)) visible = true;
        const lines = textLines(child(shape, 'txBody'), pool);
        if (lines.length && target) {
          label(ctx, shape, lines, target, scale, palette);
          for (const line of lines) if (rows.length < 2000) rows.push(line.text);
          visible = true;
        }
      }
      if (!visible) return;
      const src = canvas.toDataURL('image/png').split(',')[1];
      if (!src || src.length > pool.bytes) return;
      pool.bytes -= src.length;
      return { src, rows };
    } catch { return; } finally {
      canvas.width = canvas.height = 0;
    }
  }

  function alternate(frame) {
    for (let node = frame, depth = 0; node && depth < 8; node = node.parentElement, depth++) {
      if (node.localName === 'Choice' && node.parentElement?.localName === 'AlternateContent') return node.parentElement;
    }
  }

  // Existing package pictures take precedence over a plain list of semantic labels. Only
  // preserve a reference that resolves inside this package through the filtered relationship map.
  function fallback(zip, frame, links) {
    const node = child(alternate(frame), 'Fallback');
    const id = first(node, 'blip')?.getAttributeNS(refs, 'embed') ?? first(node, 'imagedata')?.getAttributeNS(refs, 'id');
    const link = links.get(id);
    if (link?.type !== refs + '/image' || !/\.(?:png|jpe?g|gif|bmp|webp)$/i.test(link.target)) return;
    return zip.file(link.target) ? id : undefined;
  }

  async function resolve(zip, frame, extent, links, palette, pool, current) {
    check(current);
    const id = sourceRef(frame);
    if (!id || --pool.diagrams < 0) return;
    if (performance.now() - pool.start > 24) {
      await new Promise(resolve => setTimeout(resolve, 0));
      check(current);
      pool.start = performance.now();
    }
    const data = await part(zip, links.get(id), refs + '/diagramData', pool);
    check(current);
    if (data?.localName !== 'dataModel' || data.namespaceURI !== diagram) return;
    const ext = data.getElementsByTagNameNS(drawing, 'dataModelExt')[0];
    const link = links.get(ext?.getAttribute('relId'));
    const saved = await part(zip, link, cacheType, pool);
    check(current);
    if (saved?.localName === 'drawing' && saved.namespaceURI === drawing) {
      const shapes = children(child(saved, 'spTree'), 'sp');
      const image = preview(shapes, extent, palette, pool);
      // Semantic points may also describe hidden nodes. Never fall back to those labels.
      if (shapes.some(hidden)) return image ?? { omit: true, rows: [] };
      if (image) {
        if (!image.rows.length) image.rows = modelText(data, pool);
        return image;
      }
    }
    const rows = modelText(data, pool);
    const picture = fallback(zip, frame, links);
    return picture ? { rows, fallback: picture } : preview([], extent, palette, pool, rows) ?? { rows };
  }

  function unwrap(frame) {
    const wrapper = alternate(frame);
    if (wrapper && frame.parentElement.localName === 'Choice') wrapper.replaceWith(frame);
  }

  async function word(zip, main, theme, current) {
    const models = new Map();
    if (!first(main, 'relIds')) return models;
    check(current);
    const pool = budget();
    const links = await officeContent.relations(zip, 'word/document.xml');
    const themeLink = [...links.values()].find(link => link.type === refs + '/theme');
    const palette = theme ?? await part(zip, themeLink, refs + '/theme', pool);
    const colors = officeSlides.schemeColors(first(palette, 'clrScheme'));
    const body = child(main.documentElement, 'body');
    for (const drawing of body?.getElementsByTagNameNS('*', 'drawing') ?? []) {
      if (drawing.closest('del,txbxContent')) continue;
      const wrapper = child(drawing, 'anchor') ?? child(drawing, 'inline');
      if (!sourceRef(wrapper)) continue;
      const model = await resolve(zip, wrapper, child(wrapper, 'extent'), links, colors, pool, current);
      if (model && (model.omit || model.src || model.rows.length || model.fallback)) models.set(drawing, model);
      if (pool.diagrams <= 0) break;
    }
    return models;
  }

  function mount(box, model, image) {
    if (model.omit) return;
    const text = model.rows.join('\n');
    const preview = model.src ? document.createElement('img') : image;
    if (preview) {
      if (model.src) preview.src = 'data:image/png;base64,' + model.src;
      preview.alt = text;
      Object.assign(preview.style, { display: 'block', width: '100%', height: '100%' });
      box.append(preview);
    }
    const linear = document.createElement('span');
    if (preview) {
      linear.setAttribute('data-html2canvas-ignore', 'true');
      linear.setAttribute('aria-hidden', 'true');
      Object.assign(linear.style, { fontSize: '0', lineHeight: '0', color: 'transparent', position: 'absolute' });
    } else {
      Object.assign(box.style, { overflow: 'hidden', whiteSpace: 'pre-wrap', fontSize: '11pt', lineHeight: 'normal' });
    }
    linear.textContent = text;
    box.append(linear);
  }

  window.officeDiagrams = { budget, resolve, sourceRef, unwrap, word, mount };
})();
