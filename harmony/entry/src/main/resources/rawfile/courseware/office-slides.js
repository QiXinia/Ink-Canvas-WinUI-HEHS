// Shared by the Android and HarmonyOS hosts. Load before pptxviewjs, which installs a namesake
// for the browser's FileReader even when the viewer is constructed with autoExposeGlobals off.
(() => {
  'use strict';
  const browserReader = window.FileReader;
  const drawing = 'http://schemas.openxmlformats.org/drawingml/2006/main';
  const relation = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships';
  const compatibility = 'http://schemas.openxmlformats.org/markup-compatibility/2006';
  const all = (node, name) => Array.from(node?.getElementsByTagNameNS('*', name) ?? []);
  const direct = (node, name) => Array.from(node?.children ?? []).find(child => child.localName === name);
  const flagOff = value => /^(?:0|false|off)$/i.test(value);
  const tree = doc => direct(direct(doc?.documentElement, 'cSld'), 'spTree');
  const description = node => Array.from(node.children).find(child => /^nv.+Pr$/.test(child.localName));
  const placeholder = node => direct(direct(description(node), 'nvPr'), 'ph');
  const kind = ph => ph?.getAttribute('type') || 'obj';

  // A layout is identified by a relationship, never by its file number. Template prompts are
  // placeholders, not content. Retain explicitly added text and tables in visible master shapes.
  async function parent(zip, part, type, cache) {
    if (!part) return null;
    const key = type + ':' + part;
    if (cache.has(key)) return cache.get(key);
    const link = [...(await officeContent.relations(zip, part)).values()].find(item => item.type?.endsWith('/' + type));
    const entry = link && zip.file(link.target);
    const path = 'part:' + link?.target;
    if (entry && !cache.has(path)) cache.set(path, await officeContent.read(zip, link.target));
    const value = entry ? { part: link.target, doc: cache.get(path) } : null;
    cache.set(key, value);
    return value;
  }

  function textBody(body, mathBudget) {
    const counters = [];
    const lines = [];
    for (const paragraph of body?.children ?? []) {
      if (paragraph.localName !== 'p') continue;
      const props = direct(paragraph, 'pPr');
      const level = Math.min(8, Math.max(0, Number.parseInt(props?.getAttribute('lvl'), 10) || 0));
      counters.length = level + 1;
      const number = direct(props, 'buAutoNum');
      let prefix = '';
      if (number) {
        const type = number.getAttribute('type') || 'arabicPeriod';
        const first = Number(number.getAttribute('startAt')) || 1;
        const previous = counters[level];
        const next = previous?.type === type && previous.first === first ? previous.value + 1 : first;
        counters[level] = { type, first, value: next };
        const format = { arabic: 'decimal', alphaLc: 'lowerLetter', alphaUc: 'upperLetter',
          romanLc: 'lowerRoman', romanUc: 'upperRoman' };
        const pattern = /^(arabic|alphaLc|alphaUc|romanLc|romanUc)(Period|ParenR|ParenBoth|Plain)$/.exec(type);
        if (pattern) {
          const label = officeContent.numeral(next, format[pattern[1]]);
          if (label) prefix = (pattern[2] === 'ParenBoth' ? '(' : '') + label +
            (pattern[2] === 'Period' ? '. ' : pattern[2] === 'Plain' ? ' ' : ') ');
        }
      } else counters[level] = null;
      const content = Array.from(paragraph.children).map(item => {
        if (item.localName === 'br') return '\n';
        if (item.localName === 'tab') return '\t';
        if (mathBudget && ['m', 'oMath', 'oMathPara'].includes(item.localName)) {
          const value = officeTables.mathText(item, mathBudget);
          if (value) return value;
        }
        return all(item, 't').map(t => t.textContent === '\n\u200b' ? '\n' : t.textContent).join('');
      }).join('');
      if (content.trim()) lines.push(prefix + content);
    }
    return lines.join('\n');
  }

  function labelBounds(shape, body) {
    const transform = direct(direct(shape, 'spPr'), 'xfrm');
    const style = direct(body, 'bodyPr');
    if (!transform || Number(transform.getAttribute('rot')) || (style?.getAttribute('vert') || 'horz') !== 'horz' ||
        all(body, 'pPr').some(p => /^(1|true|on)$/.test(p.getAttribute('rtl')))) return;
    const off = direct(transform, 'off'), ext = direct(transform, 'ext');
    if (!off || !ext) return;
    const x = Number(off.getAttribute('x')), y = Number(off.getAttribute('y'));
    const w = Number(ext.getAttribute('cx')), h = Number(ext.getAttribute('cy'));
    if (w > 0 && h > 0 && [x, y, w, h].every(Number.isFinite)) return { x, y, w, h };
  }

  function shapeText(group, template, output, chartRows) {
    const mathBudget = officeMath.budget();
    let row = [];
    function flush() {
      // Animated diagrams can replace the labels in a row of cells, one iteration at a
      // time. Read each cell's history together, retaining z-order at equal positions.
      // Do not reorder ordinary text boxes, overlapping spans, or grouped diagrams.
      const ordered = row.slice().sort((a, b) => a.x - b.x);
      const stacks = new Set();
      const distinct = ordered.every((cell, i) => {
        if (i === 0) return true;
        const prior = ordered[i - 1];
        if (cell.x === prior.x && cell.w === prior.w) { stacks.add(cell.x); return true; }
        return cell.x >= prior.x + prior.w;
      });
      for (const cell of distinct && stacks.size >= 2 ? ordered : row) output.push(cell.text);
      row = [];
    }
    for (const item of group?.children ?? []) {
      const id = direct(description(item), 'cNvPr');
      if (/^(?:1|true|on)$/i.test(id?.getAttribute('hidden')) || (template && placeholder(item))) continue;
      const chart = chartRows?.get(id?.getAttribute('id'));
      if (chart || item.localName === 'grpSp' || item.localName === 'graphicFrame') flush();
      if (chart) output.push(...chart);
      if (item.localName === 'grpSp') {
        shapeText(item, template, output, chartRows);
      } else if (item.localName === 'sp' || item.localName === 'cxnSp') {
        const body = direct(item, 'txBody');
        const text = textBody(body);
        if (text.trim()) {
          const box = labelBounds(item, body);
          if (row.length && (!box || row[0].y !== box.y || row[0].h !== box.h || row.length >= 256)) flush();
          if (box) row.push({ ...box, text });
          else output.push(text);
        }
      } else if (item.localName === 'graphicFrame') {
        for (const table of all(item, 'tbl')) {
          for (const row of all(table, 'tr')) {
            const cells = all(row, 'tc').map(cell => textBody(direct(cell, 'txBody'), mathBudget).replace(/\n/g, ' '));
            if (cells.some(cell => cell.trim())) output.push(cells.join('\t'));
          }
        }
      }
    }
    flush();
  }

  async function textPage(zip, part) {
    const doc = await officeContent.read(zip, part);
    if (!doc) throw new Error('找不到当前幻灯片');
    const blocks = [];
    const cache = new Map();
    const layout = await parent(zip, part, 'slideLayout', cache);
    if (layout) {
      if (!flagOff(doc.documentElement.getAttribute('showMasterSp')) &&
          !flagOff(layout.doc.documentElement.getAttribute('showMasterSp'))) {
        const master = await parent(zip, layout.part, 'slideMaster', cache);
        shapeText(tree(master?.doc), true, blocks);
      }
      shapeText(tree(layout.doc), true, blocks);
    }
    const labels = new Map(officeCharts.rows(zip, part));
    for (const [id, rows] of officeMath.rows(zip, part) ?? []) labels.set(id, rows);
    shapeText(tree(doc), false, blocks, labels);
    let size = 0;
    return blocks.filter(text => (size += text.length) <= 4 * 1024 * 1024).slice(0, 2000);
  }

  function placeholders(doc) {
    return Array.from(tree(doc)?.children ?? []).filter(shape => shape.localName === 'sp' && placeholder(shape));
  }

  function fieldKey(shape) {
    const id = direct(description(shape), 'cNvPr')?.getAttribute('id');
    const bounds = direct(direct(shape, 'spPr'), 'xfrm');
    const off = direct(bounds, 'off'), ext = direct(bounds, 'ext');
    if (!/^\d{1,10}$/.test(id) || !off || !ext) return;
    const box = [off.getAttribute('x'), off.getAttribute('y'), ext.getAttribute('cx'), ext.getAttribute('cy')];
    if (!box.every(v => /^-?\d{1,10}$/.test(v)) || +box[2] <= 0 || +box[3] <= 0) return;
    return [id, ...box].join(':');
  }

  // A converted binary deck can carry one fixed date across several layouts. The title
  // may retain the "*" field marker while its identical, populated box is on a sibling.
  // Only share an unambiguous literal under the same master, shape ID, type and bounds.
  async function fieldDefaults(zip, parts, cache, current) {
    const seen = new Set(), dates = new Map();
    const doc = await officeContent.read(zip, 'ppt/presentation.xml');
    const start = doc?.documentElement.getAttribute('firstSlideNum');
    const first = /^\d{1,7}$/.test(start) ? Number(start) : 1;
    for (const part of parts) {
      if (!current()) throw new Error('请求已取消');
      const layout = await parent(zip, part, 'slideLayout', cache);
      if (!layout || seen.has(layout.part)) continue;
      seen.add(layout.part);
      const master = await parent(zip, layout.part, 'slideMaster', cache);
      if (!direct(master?.doc.documentElement, 'hf')) continue;
      for (const shape of placeholders(layout.doc)) {
        if (kind(placeholder(shape)) !== 'dt' || dates.size >= 256) continue;
        const body = direct(shape, 'txBody');
        const key = fieldKey(shape);
        if (!body || !key || all(body, 'fld').length || all(body, 't').length !== 1) continue;
        const date = textBody(body).trim();
        if (!/\d/.test(date) || !/^[\p{L}\p{N}\s./,:-]{3,56}$/u.test(date)) continue;
        const scoped = master.part + ':' + key;
        dates.set(scoped, !dates.has(scoped) || dates.get(scoped) === date ? date : null);
      }
    }
    return { first, dates, remaining: 2048 };
  }

  function restoreFields(doc, layout, master, fields, page) {
    const shapes = tree(doc);
    if (!shapes) return false;
    let changed = false;
    const existing = new Set();
    for (const shape of placeholders(doc)) {
      const type = kind(placeholder(shape));
      existing.add(type);
      if (type !== 'sldNum') continue;
      for (const field of all(shape, 'fld')) {
        const text = direct(field, 't');
        if (field.getAttribute('type') === 'slidenum' && text && !/[\p{L}\p{N}]/u.test(text.textContent)) {
          text.textContent = String(fields.first + page);
          changed = true;
        }
      }
    }
    const setting = direct(master?.doc.documentElement, 'hf');
    if (!layout || !setting || fields.remaining <= 0) return changed;
    const local = direct(layout.doc.documentElement, 'hf');
    const markers = placeholders(master.doc).filter(s => textBody(direct(s, 'txBody')).trim() === '*');
    if (!markers.length) return changed;
    const sources = placeholders(layout.doc);
    for (const type of ['dt', 'ftr', 'sldNum']) {
      if (fields.remaining <= 0 || existing.has(type) || !markers.some(s => kind(placeholder(s)) === type) ||
          flagOff(local?.getAttribute(type) ?? setting.getAttribute(type))) continue;
      const candidates = sources.filter(shape => kind(placeholder(shape)) === type);
      if (candidates.length !== 1) continue; // A blank override on title layouts suppresses the field.
      const shape = candidates[0];
      const key = fieldKey(shape);
      if (!key || shape.getElementsByTagName('*').length > 128 ||
          all(doc, 'cNvPr').some(n => n.getAttribute('id') === key.split(':')[0])) continue;
      const body = direct(shape, 'txBody');
      const value = textBody(body).trim();
      if (!value || value.length > 256 || all(body, 't').length !== 1 ||
          all(shape, '*').some(node => Array.from(node.attributes).some(a => a.namespaceURI === relation))) continue;
      let replacement = value;
      if (type === 'sldNum' && all(body, 'fld').some(field => field.getAttribute('type') === 'slidenum')) {
        replacement = String(fields.first + page);
      } else if (value === '*') {
        replacement = type === 'dt' && fields.dates.get(master.part + ':' + key);
      }
      if (!replacement) continue;
      const copy = doc.importNode(shape, true);
      all(copy, 't')[0].textContent = replacement;
      shapes.insertBefore(copy, direct(shapes, 'extLst') ?? null);
      fields.remaining--;
      changed = true;
    }
    return changed;
  }

  function inheritAttribute(target, attribute, sources) {
    if (!target || target.hasAttribute(attribute)) return false;
    for (const source of sources) {
      if (!source?.hasAttribute(attribute)) continue;
      // Only short numbers and enum values are inherited. Bound expansion from repeated defaults.
      const value = source.getAttribute(attribute);
      if (value.length > 64) continue;
      target.setAttribute(attribute, value);
      return true;
    }
    return false;
  }

  function ensure(node, name) {
    const current = direct(node, name);
    if (current) return current;
    const value = node.ownerDocument.createElementNS(drawing, 'a:' + name);
    node.prepend(value);
    return value;
  }

  // A layout's list style can override e.g. only the gap before a paragraph. Resolve each
  // spacing choice separately and copy only its number, never untrusted descendant trees.
  const spacingKeys = ['lnSpc', 'spcBef', 'spcAft'];
  function inheritSpacing(props, defaults) {
    let changed = false;
    for (const key of spacingKeys) {
      if (direct(props, key)) continue;
      const source = defaults.map(d => direct(d, key)).find(Boolean)?.firstElementChild;
      if (!source || !['spcPts', 'spcPct'].includes(source.localName)) continue;
      const value = source.getAttribute('val');
      if (!/^[0-9]{1,7}$/.test(value) || Number(value) > 400000) continue;
      const amount = pElement(props, source.localName);
      amount.setAttribute('val', value);
      const spacing = pElement(props, key);
      spacing.append(amount);
      const after = Array.from(props.children).find(child => {
        const index = spacingKeys.indexOf(child.localName);
        return index < 0 || index > spacingKeys.indexOf(key);
      });
      props.insertBefore(spacing, after ?? null);
      changed = true;
    }
    return changed;
  }

  function pElement(node, name) {
    return node.ownerDocument.createElementNS(drawing, 'a:' + name);
  }

  function applyParagraphStyle(p, props, defaults, budget, colors) {
    let changed = false;
    for (const attr of ['algn', 'marL', 'indent']) {
      if (inheritAttribute(props, attr, defaults)) changed = true;
    }
    const fonts = [direct(props, 'defRPr'), ...defaults.map(d => direct(d, 'defRPr'))];
    const latin = fonts.map(f => direct(f, 'latin')).find(Boolean)?.getAttribute('typeface');
    const inherited = colors && direct(fonts.find(hasPaint), 'solidFill');
    const ink = inherited && !inherited.firstElementChild?.childElementCount && officeTables.color(inherited, colors);
    if (budget && budget.paragraphs-- > 0 && inheritSpacing(props, defaults)) changed = true;
    for (const run of p.children) {
      if (!['r', 'fld'].includes(run.localName)) continue;
      if (budget) {
        if (budget.list <= 0) break;
        budget.list--;
      }
      const rPr = ensure(run, 'rPr');
      if (ink && !hasPaint(rPr) && !direct(rPr, 'hlinkClick')) {
        const fill = pElement(rPr, 'solidFill');
        const rgb = pElement(rPr, 'srgbClr');
        rgb.setAttribute('val', ink.slice(1));
        fill.append(rgb);
        const outline = direct(rPr, 'ln');
        rPr.insertBefore(fill, outline ? outline.nextSibling : rPr.firstChild);
        changed = true;
      }
      for (const attr of ['sz', 'b', 'i', 'u', 'spc']) {
        if (inheritAttribute(rPr, attr, fonts)) changed = true;
      }
      if (latin && /^[\p{L}\p{N} ._-]{1,90}$/u.test(latin) && !direct(rPr, 'latin')) {
        const family = pElement(rPr, 'latin');
        family.setAttribute('typeface', latin);
        const after = Array.from(rPr.children).find(c =>
          ['ea', 'cs', 'sym', 'hlinkClick', 'hlinkMouseOver', 'rtl', 'extLst'].includes(c.localName));
        rPr.insertBefore(family, after ?? null);
        changed = true;
      }
    }
    return changed;
  }

  function inheritPlaceholder(shape, layouts, masters, styles, budget, colors) {
    const ph = placeholder(shape);
    const idx = ph.getAttribute('idx') ?? '0';
    const layout = layouts.find(other => (placeholder(other).getAttribute('idx') ?? '0') === idx &&
      kind(placeholder(other)) === kind(ph)) ?? layouts.find(other => placeholder(other).getAttribute('idx') === idx);
    const type = kind(layout ? placeholder(layout) : ph);
    const title = ['title', 'ctrTitle'].includes(type);
    const group = title ? 'title' : ['obj', 'subTitle'].includes(type) ? 'body' : type;
    const master = masters.find(other => kind(placeholder(other)) === group);
    const parents = [layout, master].filter(Boolean);
    const local = direct(shape, 'spPr');
    let changed = false;
    if (local && !direct(local, 'xfrm')) {
      const xfrm = parents.map(item => direct(direct(item, 'spPr'), 'xfrm')).find(Boolean);
      if (xfrm) {
        local.prepend(xfrm.cloneNode(true));
        changed = true;
      }
    }
    const body = direct(shape, 'txBody');
    if (!body) return changed;
    const bodies = parents.map(item => direct(item, 'txBody'));
    const props = bodies.map(item => direct(item, 'bodyPr'));
    const bodyPr = ensure(body, 'bodyPr');
    for (const key of ['anchor', 'lIns', 'rIns', 'tIns', 'bIns', 'wrap', 'vert', 'vertOverflow', 'spcFirstLastPara']) {
      if (inheritAttribute(bodyPr, key, props)) changed = true;
    }
    const defaults = direct(styles, group === 'title' || group === 'body' ? group + 'Style' : 'otherStyle');
    for (const p of Array.from(body.children).filter(node => node.localName === 'p')) {
      const pPr = ensure(p, 'pPr');
      const level = Number(pPr.getAttribute('lvl') || 0) + 1;
      const key = 'lvl' + level + 'pPr';
      const paragraph = [body, ...bodies].map(value => direct(direct(value, 'lstStyle'), key));
      paragraph.push(direct(defaults, key));
      if (applyParagraphStyle(p, pPr, paragraph, budget, colors)) changed = true;
    }
    return changed;
  }

  // Pasting a placeholder as an ordinary shape moves its default size and bullet to
  // the text body's local list style. No layout or master is needed to recover them.
  function localListStyle(shape, budget) {
    if (placeholder(shape)) return false;
    const body = direct(shape, 'txBody');
    const style = direct(body, 'lstStyle');
    if (!style?.childElementCount || style.childElementCount > 16) return false;
    let changed = false;
    const list = ['buNone', 'buBlip', 'buChar', 'buAutoNum'];
    for (const p of body.children) {
      if (p.localName !== 'p') continue;
      if (budget.list <= 0) break;
      budget.list--;
      const local = direct(p, 'pPr');
      const level = Number(local?.getAttribute('lvl') || 0);
      if (!Number.isInteger(level) || level < 0 || level > 8) continue;
      const defaults = [direct(style, 'lvl' + (level + 1) + 'pPr'), direct(style, 'defPPr')].filter(Boolean);
      if (!defaults.length || defaults.some(d => d.childElementCount > 24)) continue;
      const pPr = local || ensure(p, 'pPr');
      if (applyParagraphStyle(p, pPr, defaults, budget)) changed = true;
      if (!list.some(name => direct(pPr, name))) {
        const bullet = defaults.flatMap(d => Array.from(d.children)).find(n => list.includes(n.localName));
        if (bullet && bullet.localName !== 'buBlip' && !bullet.firstChild &&
            bullet.attributes.length <= 2 && Array.from(bullet.attributes).every(a => a.value.length <= 64)) {
          pPr.insertBefore(bullet.cloneNode(false), direct(pPr, 'defRPr') ?? null);
          changed = true;
        }
      }
    }
    return changed;
  }

  // A converted binary PPT can express nested group boxes in EMUs while keeping
  // sibling shapes and the parent chOff/chExt in 576-per-inch master units. Only
  // correct a grossly oversized box when all four coordinates match this grid
  // and conversion places it within the parent's child coordinate space.
  function groupUnitScale(item, box, u, v, cw, ch, sx, sy) {
    if (item.localName !== 'grpSp' || sx < 100 || sy < 100 ||
        box[2] < 100 * cw && box[3] < 100 * ch) return 1;
    const ratio = 914400 / 576;
    if (!box.every(x => Math.abs(Math.round(x / ratio) * ratio - x) <= 1)) return 1;
    const [x, y, w, h] = box.map(x => x / ratio);
    return w > 0 && h > 0 && Math.abs(x + w / 2 - u) + w / 2 <= cw * .55 &&
      Math.abs(y + h / 2 - v) + h / 2 <= ch * .55 ? ratio : 1;
  }

  // The canvas viewer parses group-relative bounds but frequently paints from the raw
  // child transform. Bake each affine mapping into the children, outermost first. Keep
  // group nodes and IDs to preserve compositing order, inherited styles and animation targets.
  function centerGroup(group) {
    const transform = direct(direct(group, 'grpSpPr'), 'xfrm');
    if (!transform) return false;
    const flip = (node, axis) => /^(?:true|1|on)$/i.test(node.getAttribute(axis)) ? -1 : 1;
    const rotation = Number(transform.getAttribute('rot') ?? 0);
    const fx = flip(transform, 'flipH'), fy = flip(transform, 'flipV');
    const offset = direct(transform, 'off'), extent = direct(transform, 'ext');
    const origin = direct(transform, 'chOff'), range = direct(transform, 'chExt');
    if (!offset || !extent || !origin || !range) return false;
    const w = Number(extent.getAttribute('cx')), h = Number(extent.getAttribute('cy'));
    const x = Number(offset.getAttribute('x')) + w / 2, y = Number(offset.getAttribute('y')) + h / 2;
    const cw = Number(range.getAttribute('cx')), ch = Number(range.getAttribute('cy'));
    const u = Number(origin.getAttribute('x')) + cw / 2, v = Number(origin.getAttribute('y')) + ch / 2;
    if (![w, h, cw, ch].every(size => size > 0 && size < 1e9) || ![x, y, u, v, rotation].every(Number.isFinite)) return false;
    if (!rotation && fx === 1 && fy === 1 && x === u && y === v && w === cw && h === ch) return false;
    const rad = rotation * Math.PI / (180 * 60000);
    const c = Math.cos(rad), s = Math.sin(rad);
    const updates = [];
    for (const item of group.children) {
      if (['nvGrpSpPr', 'grpSpPr', 'extLst'].includes(item.localName)) continue;
      const props = direct(item, 'spPr') || direct(item, 'grpSpPr') || item;
      const matrix = direct(props, 'xfrm'), at = direct(matrix, 'off'), size = direct(matrix, 'ext');
      if (!matrix || !at || !size) return false;
      const box = [Number(at.getAttribute('x')), Number(at.getAttribute('y')),
        Number(size.getAttribute('cx')), Number(size.getAttribute('cy'))];
      const units = groupUnitScale(item, box, u, v, cw, ch, w / cw, h / ch);
      const [left, top, width, height] = box.map(t => t / units);
      const dx = fx * (left + width / 2 - u) * w / cw;
      const dy = fy * (top + height / 2 - v) * h / ch;
      const angle = rotation + fx * fy * Number(matrix.getAttribute('rot') ?? 0);
      if (![dx, dy, width * w / cw, height * h / ch, angle].every(t => Number.isFinite(t) && Math.abs(t) <= 1e9)) return false;
      updates.push(() => {
        at.setAttribute('x', Math.round(x + c * dx - s * dy - width * w / cw / 2));
        at.setAttribute('y', Math.round(y + s * dx + c * dy - height * h / ch / 2));
        size.setAttribute('cx', Math.round(width * w / cw));
        size.setAttribute('cy', Math.round(height * h / ch));
        if (angle || matrix.hasAttribute('rot')) matrix.setAttribute('rot', Math.round(angle));
        if (fx < 0) matrix.setAttribute('flipH', flip(matrix, 'flipH') < 0 ? '0' : '1');
        if (fy < 0) matrix.setAttribute('flipV', flip(matrix, 'flipV') < 0 ? '0' : '1');
      });
    }
    if (!updates.length) return false;
    for (const apply of updates) apply();
    for (const attr of ['rot', 'flipH', 'flipV']) transform.removeAttribute(attr);
    for (const key of ['x', 'y']) origin.setAttribute(key, offset.getAttribute(key));
    for (const key of ['cx', 'cy']) range.setAttribute(key, extent.getAttribute(key));
    return true;
  }

  // OLE objects such as legacy charts can carry an ordinary raster preview. Show just that
  // embedded picture, never open the OLE stream or follow a link to its source application.
  function usePreview(frame, links, zip) {
    const data = direct(direct(frame, 'graphic'), 'graphicData');
    const picture = direct(direct(data, 'oleObj'), 'pic');
    if (!picture) return false;
    const blip = direct(direct(picture, 'blipFill'), 'blip');
    const embed = blip?.getAttributeNS('http://schemas.openxmlformats.org/officeDocument/2006/relationships', 'embed')
      || blip?.getAttribute('r:embed');
    const link = links.get(embed);
    if (!link?.type?.endsWith('/image') || !/\.(?:png|jpe?g|gif|bmp|webp)$/i.test(link.target) || !zip.file(link.target)) return false;
    const nv = direct(description(frame), 'cNvPr');
    const pn = direct(description(picture), 'cNvPr');
    if (nv && pn) pn.replaceWith(nv.cloneNode(true));
    const from = direct(frame, 'xfrm'), to = direct(picture, 'spPr');
    if (from && to) {
      const bounds = frame.ownerDocument.createElementNS(drawing, 'a:xfrm');
      for (const attr of ['rot', 'flipH', 'flipV']) if (from.hasAttribute(attr)) bounds.setAttribute(attr, from.getAttribute(attr));
      for (const child of from.children) bounds.append(child.cloneNode(true));
      direct(to, 'xfrm')?.remove();
      to.prepend(bounds);
    }
    frame.replaceWith(picture);
    return true;
  }

  // InkML content parts have a picture fallback with the author's exact bounds and transparency.
  // Prefer that local image in a read-only viewer. Do not interpret arbitrary custom XML.
  async function inkPictures(doc, zip, part, budget) {
    const alternates = Array.from(doc.getElementsByTagNameNS(compatibility, 'AlternateContent'));
    if (!alternates.length || alternates.length > budget.ink) return false;
    budget.ink -= alternates.length;
    let links, changed = false;
    for (const item of alternates) {
      if (!['spTree', 'grpSp'].includes(item.parentElement?.localName)) continue;
      const content = direct(direct(item, 'Choice'), 'contentPart');
      const fallback = direct(item, 'Fallback');
      const picture = direct(fallback, 'pic');
      if (!content || !picture || fallback.childElementCount !== 1 ||
          picture.namespaceURI !== doc.documentElement.namespaceURI) continue;
      const blip = direct(direct(picture, 'blipFill'), 'blip');
      if (!blip || blip.hasAttributeNS(relation, 'link') || !direct(direct(picture, 'spPr'), 'xfrm')) continue;
      links ??= await officeContent.relations(zip, part);
      const ink = links.get(content.getAttributeNS(relation, 'id'));
      const image = links.get(blip.getAttributeNS(relation, 'embed'));
      if (!ink?.type?.endsWith('/customXml') || !/^ppt\/ink\/[^/]+\.xml$/i.test(ink.target) ||
          !zip.file(ink.target) || !image?.type?.endsWith('/image') ||
          !/^ppt\/media\/[^/]+\.(?:png|jpe?g|webp)$/i.test(image.target) || !zip.file(image.target)) continue;
      const id = direct(direct(content, 'nvContentPartPr'), 'cNvPr')?.getAttribute('id');
      const target = direct(description(picture), 'cNvPr');
      if (target && /^\d{1,10}$/.test(id)) target.setAttribute('id', id);
      item.replaceWith(picture);
      changed = true;
    }
    return changed;
  }

  // Resolve references into the presentation's format scheme for ordinary shapes.
  // Explicit slide properties (including noFill) always take precedence. Avoid
  // copying media, external relationships or large subtrees out of the theme.
  const hasPaint = node => Array.from(node?.children ?? []).some(item =>
    ['noFill', 'solidFill', 'gradFill', 'pattFill', 'blipFill', 'grpFill'].includes(item.localName));

  // A text rectangle without paint or a theme fill reference is transparent. Otherwise the
  // viewer paints it with the first accent colour, obscuring pictures and text underneath.
  function clearTextBox(shape, budget) {
    if (budget.boxes <= 0 || placeholder(shape) || !direct(shape, 'txBody')?.textContent.trim()) return false;
    const props = direct(shape, 'spPr');
    const fill = direct(direct(shape, 'style'), 'fillRef');
    if (!props || hasPaint(props) || (fill && fill.getAttribute('idx') !== '0') ||
        direct(props, 'prstGeom')?.getAttribute('prst') !== 'rect') return false;
    budget.boxes--;
    props.insertBefore(pElement(props, 'noFill'), direct(props, 'ln') || direct(props, 'effectLst') || null);
    return true;
  }

  function schemeColors(scheme, mapping) {
    const colors = Object.create(null);
    for (const color of scheme?.children ?? []) {
      const hex = officeTables.color(color, colors);
      if (hex) colors[color.localName] = hex;
    }
    for (const [key, fallback] of Object.entries({ tx1: 'dk1', tx2: 'dk2', bg1: 'lt1', bg2: 'lt2' })) {
      colors[key] = colors[mapping?.getAttribute(key) || fallback];
    }
    return colors;
  }

  function fromStyle(ref, formats, group, colors, doc) {
    let index = Number(ref?.getAttribute('idx'));
    if (!Number.isInteger(index) || index <= 0) return;
    if (group === 'fillStyleLst' && index > 1000) { index -= 1000; group = 'bgFillStyleLst'; }
    const entry = direct(formats, group)?.children[index - 1];
    if (!entry || !['ln', 'solidFill', 'gradFill', 'noFill'].includes(entry.localName) ||
        entry.getElementsByTagName('*').length > 80 || all(entry, 'blip').length || all(entry, 'extLst').length) return;
    const copy = doc.importNode(entry, true);
    const resolved = { ...colors, phClr: officeTables.color(ref, colors) };
    for (const source of all(copy, 'schemeClr')) {
      const hex = officeTables.color(source.parentNode, resolved);
      if (!hex) return;
      const target = doc.createElementNS(drawing, 'a:srgbClr');
      target.setAttribute('val', hex.slice(1));
      const alpha = direct(source, 'alpha');
      if (alpha) target.appendChild(alpha.cloneNode(true));
      source.replaceWith(target);
    }
    return copy;
  }

  // A PPT converter can flatten secondary masters to layouts but preserve the main
  // master's dark/light colour names. Require two matching, unambiguous shape ids.
  function layoutPalette(layout, maps, colors, mapping) {
    if (!layout || !maps?.size || mapping?.localName !== 'clrMap') return;
    const ids = new Set();
    let roles;
    for (const node of all(layout.doc, 'cNvPr')) {
      const id = Number(node.getAttribute('id'));
      if (!maps.has(id)) continue;
      const value = maps.get(id);
      if (!value || ids.has(id) || (roles && roles !== value)) return;
      roles = value;
      ids.add(id);
    }
    if (ids.size < 2 || roles.length !== 4) return;
    const keys = ['bg1', 'tx1', 'bg2', 'tx2'];
    const from = keys.map(key => mapping.getAttribute(key));
    if (from.every((key, i) => key === roles[i])) return;
    if (![from, roles].every(list => new Set(list).size === 4 &&
        list.every(name => /^(?:dk|lt)[12]$/.test(name) && colors[name]))) return;
    const result = Object.assign(Object.create(null), colors);
    keys.forEach((key, i) => { result[key] = result[from[i]] = colors[roles[i]]; });
    return result;
  }

  function layoutBackground(doc, bg, layout, colors) {
    if (bg !== direct(direct(layout.doc.documentElement, 'cSld'), 'bg')) return false;
    const source = direct(direct(bg, 'bgPr'), 'solidFill');
    const theme = direct(source, 'schemeClr');
    if (!theme || theme.childElementCount) return false;
    const color = officeTables.color(source, colors);
    if (!color) return false;
    const fill = pElement(doc.documentElement, 'solidFill');
    const rgb = pElement(fill, 'srgbClr');
    rgb.setAttribute('val', color.slice(1));
    fill.append(rgb);
    return setBackground(doc, fill);
  }

  // bgRef carries a colour for phClr in the theme format matrix. A title layout often
  // reverses the master colour map. Keep all explicit backgrounds ahead of that default.
  function templateBackground(doc, ref, formats, colors) {
    const fill = fromStyle(ref, formats, 'fillStyleLst', colors, doc);
    return fill?.localName === 'solidFill' && setBackground(doc, fill);
  }

  function setBackground(doc, fill) {
    const content = direct(doc.documentElement, 'cSld');
    if (!content) return false;
    const bg = doc.createElementNS(doc.documentElement.namespaceURI, 'p:bg');
    const props = doc.createElementNS(doc.documentElement.namespaceURI, 'p:bgPr');
    props.append(fill);
    bg.append(props);
    const own = direct(content, 'bg');
    if (own) own.replaceWith(bg);
    else content.prepend(bg);
    return true;
  }

  function styleShape(shape, formats, colors, budget) {
    const style = direct(shape, 'style'), props = direct(shape, 'spPr');
    if (!style || !props || budget.styles <= 0 || placeholder(shape)) return false;
    const doc = shape.ownerDocument;
    let changed = false;
    if (!hasPaint(props)) {
      const ref = direct(style, 'fillRef');
      // DrawingML defines both zero indices as having no fill. Materialize
      // that choice before the viewer can paint the default accent.
      const fill = ['0', '1000'].includes(ref?.getAttribute('idx')) ? pElement(props, 'noFill') :
        fromStyle(ref, formats, 'fillStyleLst', colors, doc);
      if (fill) {
        props.insertBefore(fill, direct(props, 'ln') || direct(props, 'effectLst') || null);
        changed = true;
      }
    }
    const line = direct(props, 'ln');
    if (!hasPaint(line)) {
      const inherited = fromStyle(direct(style, 'lnRef'), formats, 'lnStyleLst', colors, doc);
      if (inherited) {
        if (!line) props.insertBefore(inherited, direct(props, 'effectLst') || null);
        else {
          inheritAttribute(line, 'w', [inherited]);
          const color = direct(inherited, 'solidFill') ?? direct(inherited, 'noFill');
          if (color) line.prepend(color.cloneNode(true));
        }
        changed = true;
      }
    }
    const font = direct(style, 'fontRef');
    const hex = officeTables.color(font, colors);
    const text = direct(shape, 'txBody');
    if (text && hex) {
      for (const p of text.children) {
        if (p.localName !== 'p' || !p.textContent.trim() || budget.runs <= 0) continue;
        const local = direct(p, 'pPr');
        const level = 'lvl' + (Number(local?.getAttribute('lvl') || 0) + 1) + 'pPr';
        const levelProps = direct(direct(text, 'lstStyle'), level);
        if (hasPaint(direct(levelProps, 'defRPr')) || hasPaint(direct(local, 'defRPr'))) continue;
        for (const run of p.children) {
          if (run.localName !== 'r' || hasPaint(direct(run, 'rPr')) || budget.runs <= 0) continue;
          const fill = doc.createElementNS(drawing, 'a:solidFill');
          const value = doc.createElementNS(drawing, 'a:srgbClr');
          value.setAttribute('val', hex.slice(1));
          fill.appendChild(value);
          ensure(run, 'rPr').prepend(fill);
          budget.runs--;
          changed = true;
        }
      }
    }
    if (changed) budget.styles--;
    return changed;
  }

  // The viewer wraps newlines in text runs, but ignores DrawingML's standalone a:br.
  // Keep a single paragraph so paragraph spacing, numbering and hanging indents are unchanged.
  function inlineBreaks(doc, budget) {
    const breaks = Array.from(doc.getElementsByTagNameNS(drawing, 'br'));
    if (!breaks.length || breaks.length > budget.breaks) return false;
    budget.breaks -= breaks.length;
    let changed = false;
    for (const br of breaks) {
      const paragraph = br.parentElement;
      const body = paragraph?.parentElement;
      if (paragraph?.localName !== 'p' || body?.localName !== 'txBody' ||
          !['sp', 'cxnSp'].includes(body.parentElement?.localName)) continue;
      const run = doc.createElementNS(drawing, 'a:r');
      const props = direct(br, 'rPr');
      if (props) run.append(props);
      const text = doc.createElementNS(drawing, 'a:t');
      // A final forced break reserves an empty line for bottom- and centre-anchored text.
      // The viewer drops empty trailing strings. Preserve the line with a zero-width glyph.
      const next = br.nextElementSibling;
      text.textContent = !next || next.localName === 'endParaRPr' ? '\n\u200b' : '\n';
      run.append(text);
      br.replaceWith(run);
      changed = true;
    }
    return changed;
  }

  // Both OOXML's integer representation (thousandths of a percent) and its
  // percent-string form occur in exported files. Unsupported values stay untouched.
  function percentage(value) {
    if (/^\d{1,7}$/.test(value)) return Number(value);
    if (/^\d{1,3}(?:\.\d{1,3})?%$/.test(value)) return Math.round(parseFloat(value) * 1000);
    return NaN;
  }

  function autoFit(body, budget) {
    const fit = direct(direct(body, 'bodyPr'), 'normAutofit');
    if (!fit || budget.fit <= 0) return false;
    const scale = percentage(fit.getAttribute('fontScale'));
    const reduction = percentage(fit.getAttribute('lnSpcReduction'));
    const resize = scale > 0 && scale < 100000;
    const tighten = reduction > 0 && reduction <= 100000;
    if (!resize && !tighten) return false;
    const runs = resize ? ['rPr', 'endParaRPr', 'defRPr'].flatMap(tag => all(body, tag)) : [];
    const rows = tighten ? Array.from(body.children).filter(c => c.localName === 'p') : [];
    if (runs.length + rows.length > budget.fit) return false;
    budget.fit -= runs.length + rows.length;
    let changed = false;
    for (const props of runs) {
      const size = Number(props.getAttribute('sz'));
      if (!Number.isInteger(size) || size < 100 || size > 400000) continue;
      props.setAttribute('sz', String(Math.max(100, Math.round(size * scale / 100000))));
      changed = true;
    }
    for (const p of rows) {
      const props = ensure(p, 'pPr');
      const line = ensure(props, 'lnSpc');
      if (direct(line, 'spcPts')) continue; // Absolute point spacing is unaffected.
      const amount = ensure(line, 'spcPct');
      const initial = percentage(amount.getAttribute('val') ?? '100000');
      if (!(initial > 0 && initial <= 400000)) continue;
      amount.setAttribute('val', String(Math.max(1, initial - reduction)));
      changed = true;
    }
    // Bake only into the temporary viewer package. Reopening a prepared slide
    // must not shrink the same run again.
    if (changed && resize) fit.removeAttribute('fontScale');
    if (changed && tighten) fit.removeAttribute('lnSpcReduction');
    return changed;
  }

  // Legacy Symbol glyphs use the font's byte value in U+F000..U+F0FF.
  // Project only the Greek alphabet in explicitly Symbol-formatted runs.
  // https://www.unicode.org/Public/MAPPINGS/VENDORS/ADOBE/symbol.txt
  const symbolUpper = 'ΑΒΧΔΕΦΓΗΙϑΚΛΜΝΟΠΘΡΣΤΥςΩΞΨΖ';
  const symbolLower = 'αβχδεφγηιϕκλμνοπθρστυϖωξψζ';
  // The BaKoMa CMSY10 Windows cmap uses Latin-1 slots for math symbols.
  // Interpret verified slots only when the run explicitly names that font.
  const cmMath = {
    0xa1: '−', 0xa2: '·', 0xa3: '×', 0xa4: '∗', 0xa5: '÷', 0xa7: '±',
    0xa8: '∓', 0xa9: '⊕', 0xad: '⊗', 0xb1: '◦', 0xb2: '•', 0xb4: '≡',
    0xb5: '⊆', 0xb6: '⊇', 0xb8: '≥', 0xbb: '∼', 0xbc: '≈', 0xbd: '⊂',
    0xbe: '⊃', 0xc1: '≺', 0xc3: '←', 0xc4: '♠'
  };
  function symbolRuns(doc) {
    let changed = false;
    for (const run of all(doc, 'r')) {
      const text = direct(run, 't');
      if (!text) continue;
      const value = text.textContent;
      const props = direct(run, 'rPr');
      const symbol = direct(props, 'sym') || direct(props, 'latin');
      const face = symbol?.getAttribute('typeface');
      let decoded;
      if (/^cmsy10$/i.test(face) && value.length && value.length <= 2048) {
        const glyphs = [...value];
        if (glyphs.every(c => /\s/.test(c) || cmMath[c.codePointAt(0)]))
          decoded = glyphs.map(c => cmMath[c.codePointAt(0)] || c).join('');
      } else if (/^Symbol(?: MT)?$/i.test(face) && /[\uf041-\uf05a\uf061-\uf07a]/.test(value) &&
          !/[\uf000-\uf040\uf05b-\uf060\uf07b-\uf0ff]/.test(value)) {
        decoded = value.replace(/[\uf041-\uf05a\uf061-\uf07a]/g, glyph => {
          const id = glyph.charCodeAt(0);
          return id < 0xf061 ? symbolUpper[id - 0xf041] : symbolLower[id - 0xf061];
        });
      }
      if (!decoded || decoded === value) continue;
      text.textContent = decoded;
      // Once Unicode is available, use the normal paragraph font. Loading
      // Symbol again would leave the text blank on some mobile WebViews.
      symbol.remove();
      changed = true;
    }
    return changed;
  }

  async function prepare(zip, parts, original, current = () => true, patterns, colorMaps) {
    if (!parts.length || parts.length > 1000) throw new Error('Invalid slide count');
    const cache = new Map();
    const charts = officeCharts.budget();
    const equations = officeMath.budget();
    const themeBudget = { styles: 4096, runs: 20000, breaks: 20000, list: 20000, paragraphs: 20000,
      fit: 40000, ink: 4096, boxes: 20000 };
    const fields = await fieldDefaults(zip, parts, cache, current);
    let changed = false;
    for (const [page, part] of parts.entries()) {
      if (!current()) throw new Error('请求已取消');
      const doc = await officeContent.read(zip, part);
      if (!doc) throw new Error('缺少幻灯片内容');
      let update = officeMath.selectChoices(doc, equations);
      if (symbolRuns(doc)) update = true;
      if (await inkPictures(doc, zip, part, themeBudget)) update = true;
      for (const shape of all(doc, 'sp')) {
        if (themeBudget.list <= 0 && themeBudget.boxes <= 0) break;
        if (clearTextBox(shape, themeBudget)) update = true;
        if (themeBudget.list > 0 && localListStyle(shape, themeBudget)) update = true;
      }
      const shapes = placeholders(doc);
      const layout = await parent(zip, part, 'slideLayout', cache);
      const master = await parent(zip, layout?.part, 'slideMaster', cache);
      const hideMaster = flagOff(doc.documentElement.getAttribute('showMasterSp')) ||
        flagOff(layout?.doc.documentElement.getAttribute('showMasterSp'));
      if (hideMaster && doc.documentElement.getAttribute('showMasterSp') !== '0') {
        doc.documentElement.setAttribute('showMasterSp', '0');
        update = true;
      }
      const bg = [doc, layout?.doc, master?.doc].map(d => direct(direct(d?.documentElement, 'cSld'), 'bg')).find(Boolean);
      const ref = direct(bg, 'bgRef');
      const theme = await parent(zip, master?.part, 'theme', cache);
      const formats = all(theme?.doc, 'fmtScheme')[0];
      const mapping = all(doc, 'overrideClrMapping')[0] || all(layout?.doc, 'overrideClrMapping')[0] ||
        direct(master?.doc?.documentElement, 'clrMap');
      const colors = schemeColors(all(theme?.doc, 'clrScheme')[0], mapping);
      const palette = layoutPalette(layout, colorMaps, colors, mapping);
      if (palette && layoutBackground(doc, bg, layout, palette)) update = true;
      if (ref && formats && templateBackground(doc, ref, formats, colors)) update = true;
      if (shapes.length) {
        const layouts = placeholders(layout?.doc);
        const masters = placeholders(master?.doc);
        const styles = direct(master?.doc?.documentElement, 'txStyles');
        for (const shape of shapes) {
          if (inheritPlaceholder(shape, layouts, masters, styles, themeBudget, palette || colors)) update = true;
        }
      }
      if (restoreFields(doc, layout, master, fields, page)) update = true;
      if (formats && themeBudget.styles > 0 && all(doc, 'style').length) {
        for (const shape of all(doc, 'sp')) if (styleShape(shape, formats, colors, themeBudget)) update = true;
      }
      for (const body of all(doc, 'txBody')) {
        if (body.parentElement?.localName === 'sp' && autoFit(body, themeBudget)) update = true;
      }
      for (const group of all(doc, 'grpSp')) if (centerGroup(group)) update = true;
      if (await officeDrawing.prepare(doc, zip, part, patterns, hideMaster ? null : master)) update = true;
      const frames = all(doc, 'graphicFrame');
      if (frames.length) {
        if (all(doc, 'tbl').length) {
          await officeTables.load(zip, part, master?.doc);
        }
        const links = await officeContent.relations(zip, part);
        for (const frame of frames) if (usePreview(frame, links, zip)) update = true;
        if (all(doc, 'chart').length || all(doc, 'relIds').length) {
          const palette = all(theme?.doc, 'clrScheme')[0];
          if (await officeCharts.prepare(zip, part, frames, links, palette, charts, current, mapping)) update = true;
        }
      }
      if (doc.getElementsByTagNameNS('*', 'oMath').length) {
        const scheme = all(theme?.doc, 'clrScheme')[0];
        if (await officeMath.prepareSlide(zip, part, doc, equations, scheme, mapping, current)) update = true;
      }
      // The equation compositor interprets the original break elements itself.
      if (inlineBreaks(doc, themeBudget)) update = true;
      for (const geometry of all(doc, 'custGeom')) if (officeDrawing.resolveGuidePoints(geometry)) update = true;
      if (update) {
        zip.file(part, officeContent.serialize(doc));
        changed = true;
      }
    }
    if (!current()) throw new Error('请求已取消');
    await officeCharts.finish(zip, charts);
    return changed || !original ? await zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE', compressionOptions: { level: 1 } }) : original;
  }

  window.officeSlides = {
    restoreBrowserReader: () => { if (browserReader) window.FileReader = browserReader; },
    textPage, prepare, schemeColors
  };
})();
