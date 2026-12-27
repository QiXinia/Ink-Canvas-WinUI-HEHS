// WordprocessingML inside DrawingML/VML text boxes. Keep these elements out of the
// normal article paragraph/table selectors used by the main pagination pass.
(() => {
  'use strict';
  const child = (node, key) => [...(node?.children ?? [])].find(x => x.localName === key);
  const attr = (node, key) => node?.getAttribute('w:' + key) ?? node?.getAttribute(key);
  const val = (node, key) => attr(child(node, key), 'val');
  const rgb = s => /^[a-f0-9]{6}$/i.test(s) ? '#' + s : '';
  const number = (s, min, max, fallback = 0) => {
    const n = Number(s);
    return Number.isFinite(n) && n >= min && n <= max ? n : fallback;
  };
  const enabled = (node, name) => child(node, name) && !/^(0|false|off)$/i.test(val(node, name));
  const span = (parent, css) => {
    const element = document.createElement('span');
    Object.assign(element.style, css);
    parent.append(element);
    return element;
  };
  const pt = twips => number(twips, -4800, 48000) / 20 + 'pt';

  function runStyle(props) {
    const result = {};
    if (!props) return result;
    const color = rgb(val(props, 'color'));
    if (color) result.color = color;
    const size = number(val(props, 'sz') ?? val(props, 'szCs'), 2, 800);
    if (size) result.fontSize = size / 2 + 'pt';
    const fonts = child(props, 'rFonts');
    const font = attr(fonts, 'eastAsia') || attr(fonts, 'ascii');
    if (font && /^[\p{L}\p{N} ._-]{1,80}$/u.test(font)) {
      const fallback = /明朝|宋体|SimSun|Mincho/.test(font) ? 'serif' : 'sans-serif';
      result.fontFamily = '"' + font + '", ' + fallback;
    }
    if (enabled(props, 'b')) result.fontWeight = 'bold';
    if (enabled(props, 'i')) result.fontStyle = 'italic';
    const spacing = val(props, 'spacing');
    if (spacing) result.letterSpacing = pt(spacing);
    if (enabled(props, 'strike')) result.textDecoration = 'line-through';
    else if (val(props, 'u') && val(props, 'u') !== 'none') result.textDecoration = 'underline';
    const align = val(props, 'vertAlign');
    if (align === 'superscript' || align === 'subscript') result.verticalAlign = align === 'superscript' ? 'super' : 'sub';
    return result;
  }

  // Older East Asian Word documents store furigana, fill-in labels and
  // circled marks as uncached EQ overstrikes. Recognize literal pairs only.
  // https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/11164872-33dd-4c56-b88f-1fefc6858094
  function overstrike(code) {
    let rest = code.trim();
    if (!/^EQ\s/i.test(rest)) return;
    rest = rest.slice(2).trimStart();
    let size = 0;
    for (let i = 0; i < 3; i++) {
      const format = /^\\\*\s*(?:jc[0-5]|"Font:[^"\r\n\\]{1,128}"|hps(\d{1,3}))\s+/i.exec(rest);
      if (!format) break;
      if (format[1]) size = number(format[1], 1, 400);
      rest = rest.slice(format[0].length);
    }
    const pair = /^\\o\s*(?:\\(a[cdlr]))?\s*\(([^,;]{1,512})[,;]([^\\(),;\x00-\x1f]{1,256})\)$/i.exec(rest);
    if (!pair) return;
    const raised = /^\\s\s*\\up\s*\d{1,3}\s*\(([^\\(),;\x00-\x1f]{1,256})\)$/i.exec(pair[2].trim());
    if (raised) return { base: pair[3], reading: raised[1], size };
    if (!/^[^\\(),;\x00-\x1f]{1,256}$/.test(pair[2])) return;
    return { base: pair[3], under: pair[2], align: (pair[1] || 'ac').toLowerCase() };
  }

  // Do not reinterpret cached results, hidden text, nested fields or other
  // commands. An end and the next begin may share a run in converted DOCs.
  function bindOverstrikes(originals, runs, readings) {
    let depth = 0, valid = false, slot, code;
    for (let i = 0; i < originals.length; i++) {
      const source = originals[i], props = child(source, 'rPr');
      const hidden = enabled(props, 'vanish') || enabled(props, 'webHidden');
      for (const node of source.children) {
        if (node.localName === 'rPr') continue;
        if (node.localName === 'fldChar') {
          const type = attr(node, 'fldCharType');
          if (type === 'begin') {
            const lock = attr(node, 'fldLock') || attr(node, 'lock');
            valid = ++depth === 1 && !hidden && (!lock || /^(0|false|off)$/i.test(lock));
            code = '';
            slot = null;
          } else if (type === 'end' && depth) {
            if (--depth || !valid || !slot || hidden || readings.length >= 16384) continue;
            const entry = overstrike(code);
            if (!entry) continue;
            slot.fieldRun = false;
            slot.children = [];
            (slot.cssStyle ??= {})['$data-office-reading'] = String(readings.length);
            readings.push(entry);
          } else valid = false;
        } else if (depth && valid) {
          if (hidden || node.localName !== 'instrText' || !runs[i].fieldRun ||
              code.length + node.textContent.length > 1024) { valid = false; continue; }
          slot ??= runs[i];
          code += node.textContent;
        }
      }
    }
  }

  function drawOverstrike(slot, value) {
    if (value.reading) {
      const label = document.createElement('ruby');
      const guide = document.createElement('rt');
      label.textContent = value.base;
      guide.textContent = value.reading;
      guide.style.fontSize = value.size ? value.size / 2 + 'pt' : '50%';
      guide.style.lineHeight = '1';
      label.style.whiteSpace = 'nowrap';
      label.append(guide);
      slot.append(label);
      return;
    }
    Object.assign(slot.style, { display: 'inline-grid', textIndent: '0', whiteSpace: 'pre' });
    for (const literal of [value.under, value.base]) {
      const layer = span(slot, { gridArea: '1 / 1', whiteSpace: 'pre',
        textAlign: value.align === 'al' ? 'left' : value.align === 'ar' ? 'right' : 'center' });
      if (value.align === 'ad' && literal.trim().length > 1) {
        layer.style.textAlignLast = 'justify';
        layer.style.textJustify = 'inter-character';
      }
      layer.textContent = literal;
    }
  }

  function ruby(parent, node, budget) {
    const base = child(node, 'rubyBase'), guide = child(node, 'rt');
    if (!base) return;
    if (!guide) { inline(parent, base, budget, 1); return; }
    const props = child(node, 'rubyPr');
    const holder = document.createElement('ruby');
    holder.style.rubyPosition = 'over';
    holder.style.whiteSpace = 'nowrap';
    const reading = document.createElement('rt');
    // The OOXML order is phonetic text then base. DOM reading order is base then guide.
    // Use native ruby layout so kana do not consume horizontal space as ordinary text.
    inline(holder, base, budget, 1);
    inline(reading, guide, budget, 1);
    const size = number(val(props, 'hps'), 1, 400);
    reading.style.fontSize = size ? size / 2 + 'pt' : '50%';
    reading.style.lineHeight = '1';
    holder.append(reading);
    parent.append(holder);
  }

  function inline(parent, source, budget, depth = 0) {
    if (depth > 12) return;
    for (const node of source.children) {
      if (--budget.count < 0) return;
      const name = node.localName;
      if (name === 'r') {
        const props = child(node, 'rPr');
        if (enabled(props, 'vanish') || enabled(props, 'webHidden')) continue;
        inline(span(parent, runStyle(props)), node, budget, depth + 1);
      } else if (name === 'ruby' && !node.parentElement.closest('ruby')) ruby(parent, node, budget);
      else if (name === 'br' || name === 'cr') parent.append(document.createElement('br'));
      else if (name === 'drawing') {
        const inline = child(node, 'inline');
        const pic = inline?.getElementsByTagNameNS('*', 'pic')[0];
        const uri = pic && budget.pictures.get(pic);
        if (!uri) continue;
        const extent = child(inline, 'extent');
        const width = number(extent?.getAttribute('cx'), 1, 78028800) / 9525;
        const height = number(extent?.getAttribute('cy'), 1, 78028800) / 9525;
        if (width && height) {
          const image = document.createElement('img');
          image.src = uri;
          image.alt = '';
          Object.assign(image.style, { width: width + 'px', height: height + 'px', verticalAlign: 'middle' });
          parent.append(image);
        }
      } else if (name === 't') parent.append(node.textContent);
      else if (name === 'tab') parent.append('\t');
      else if (name === 'noBreakHyphen') parent.append('\u2011');
      else if (['hyperlink', 'smartTag', 'ins', 'moveTo', 'sdt', 'sdtContent', 'fldSimple', 'customXml'].includes(name))
        inline(parent, node, budget, depth + 1);
    }
  }

  function paragraph(parent, node, budget) {
    const props = child(node, 'pPr');
    const spacing = child(props, 'spacing');
    const align = val(props, 'jc');
    const indent = child(props, 'ind');
    const block = span(parent, {
      display: 'block', flexShrink: '0',
      textAlign: ['start', 'end', 'center', 'right', 'left'].includes(align) ? align : align === 'both' ? 'justify' : 'start',
      textIndent: pt(attr(indent, 'firstLine') ?? -Number(attr(indent, 'hanging'))),
      marginLeft: pt(attr(indent, 'left')), marginRight: pt(attr(indent, 'right')),
      marginTop: pt(attr(spacing, 'before')), marginBottom: pt(attr(spacing, 'after'))
    });
    const fonts = child(props, 'rPr');
    // Size the line from actual runs. A paragraph mark is a fallback, not an
    // extra eleven-point strut ahead of every small table label.
    const runs = [...node.getElementsByTagNameNS('*', 'r')].filter(r => !r.closest('rt,del,moveFrom'));
    let largest = 0;
    for (const run of runs) {
      const rPr = child(run, 'rPr');
      largest = Math.max(largest, number(val(rPr, 'sz') ?? val(rPr, 'szCs'), 2, 800));
    }
    if (!largest) largest = number(val(fonts, 'sz') ?? val(fonts, 'szCs'), 2, 800, 22);
    block.style.fontSize = largest / 2 + 'pt';
    const line = number(attr(spacing, 'line'), 1, 12000);
    const rule = attr(spacing, 'lineRule');
    if (line && rule === 'exact') block.style.lineHeight = pt(line);
    else if (line && rule === 'atLeast') block.style.lineHeight = Math.max(line / 20, largest * 0.58) + 'pt';
    else block.style.lineHeight = String(1.16 * (line ? line / 240 : 1));
    const list = child(props, 'numPr');
    const id = val(list, 'numId'), level = val(list, 'ilvl') ?? '0';
    if (/^[1-9]\d{0,8}$/.test(id) && /^[0-8]$/.test(level)) block.dataset.officeNumber = id + '-' + level;
    inline(block, node, budget);
    if (!block.hasChildNodes()) block.append(document.createElement('br'));
  }

  // An anchored table has its own local coordinate system. A grid preserves
  // vertical merges without inserting table elements into the article paginator.
  const children = (node, name) => [...(node?.children ?? [])].filter(item => item.localName === name);
  function border(edge) {
    const style = attr(edge, 'val');
    if (!style || ['none', 'nil'].includes(style)) return 'none';
    const kind = ['double','dashed','dotted'].includes(style) ? style : 'solid';
    const width = number(attr(edge, 'sz'), 1, 192, 4) / 8;
    return width + 'pt ' + kind + ' ' + (rgb(attr(edge, 'color')) || '#222');
  }
  function table(parent, node, budget, depth) {
    const props = child(node, 'tblPr');
    const edges = child(props, 'tblBorders');
    const margins = child(props, 'tblCellMar');
    const grid = children(child(node, 'tblGrid'), 'gridCol').map(col => number(attr(col, 'w'), 1, 200000));
    const total = grid.reduce((a, b) => a + b, 0);
    const tableWidth = child(props, 'tblW');
    const type = attr(tableWidth, 'type');
    const width = number(attr(tableWidth, 'w'), 1, 200000);
    const rows = children(node, 'tr');
    if (depth > 5 || grid.length > 256 || rows.length > 2048) return;
    const combined = cell => number(val(child(cell, 'tcPr'), 'gridSpan'), 1, 256, 1);
    const cols = grid.length || Math.max(0, ...rows.map(row =>
      children(row, 'tc').reduce((sum, cell) => sum + combined(cell), 0)));
    if (!Number.isInteger(cols) || !cols || cols > 256) return;
    const host = span(parent, {
      display: 'grid', gridTemplateColumns: total ? grid.map(w => 'minmax(0,' + (w || 1) + 'fr)').join(' ') :
        'repeat(' + cols + ', minmax(0,1fr))', width: type === 'pct' && width ? Math.min(200, width / 50) + '%' :
        type === 'dxa' && width ? pt(width) : '100%', flexShrink: '0'
    });
    host.dataset.officeTextTable = '1';
    const cells = [], tracks = [];
    let above = new Map();
    for (const [index, row] of rows.entries()) {
      const properties = child(row, 'trPr');
      const rowHeight = child(properties, 'trHeight');
      const height = pt(number(attr(rowHeight, 'val'), 1, 48000));
      tracks.push(attr(rowHeight, 'hRule') === 'exact' ? height : 'minmax(' + height + ',auto)');
      const parts = children(row, 'tc');
      const next = new Map();
      let start = number(val(properties, 'gridBefore'), 0, cols);
      for (const part of parts) {
        if (--budget.count < 0) return;
        const tc = child(part, 'tcPr');
        const count = combined(part);
        const merge = child(tc, 'vMerge');
        const last = start + count;
        if (last > 256 || !Number.isInteger(last)) break;
        const prev = above.get(start);
        if (merge && prev && attr(merge, 'val') !== 'restart' && prev.last === last) {
          prev.cell.style.gridRowEnd = String(index + 2);
          const bottom = child(child(tc, 'tcBorders'), 'bottom');
          if (bottom || index === rows.length - 1) prev.cell.style.borderBottom = border(bottom ?? child(edges, 'bottom'));
          next.set(start, prev);
          start = last;
          continue;
        }
        const vAlign = val(tc, 'vAlign');
        const cell = span(host, {
          display: 'flex', flexDirection: 'column', boxSizing: 'border-box',
          gridColumn: (start + 1) + '/' + (last + 1), gridRow: (index + 1) + '/' + (index + 2),
          minWidth: '0', minHeight: '0', position: 'relative',
          backgroundColor: rgb(attr(child(tc, 'shd'), 'fill')) || 'transparent',
          justifyContent: vAlign === 'center' ? 'center' : vAlign === 'bottom' ? 'flex-end' : 'flex-start'
        });
        const margin = child(tc, 'tcMar');
        const outlines = child(tc, 'tcBorders');
        for (const [direction, inside, outer] of [
          ['top', 'insideH', index === 0], ['bottom', 'insideH', index === rows.length - 1],
          ['left', 'insideV', start === 0], ['right', 'insideV', last >= cols]
        ]) {
          const side = direction[0].toUpperCase() + direction.slice(1);
          const pad = child(margin, direction) ?? child(margins, direction);
          cell.style['padding' + side] = pad ? pt(attr(pad, 'w')) : inside === 'insideH' ? '0' : '3pt';
          cell.style['border' + side] = border(child(outlines, direction) ?? child(edges, outer ? direction : inside));
        }
        cells.push({ cell, part });
        if (merge) next.set(start, { cell, last });
        start = last;
      }
      above = next;
    }
    host.style.gridTemplateRows = tracks.join(' ');
    for (const { cell, part } of cells) blocks(cell, part, budget, depth + 1);
  }

  function blocks(parent, node, budget, depth) {
    if (depth > 10) return;
    for (const item of node.children) {
      if (--budget.count < 0) return;
      if (item.localName === 'p') paragraph(parent, item, budget);
      else if (item.localName === 'tbl') table(parent, item, budget, depth);
      else if (['sdt','sdtContent','customXml','ins','moveTo'].includes(item.localName)) blocks(parent, item, budget, depth + 1);
    }
  }
  globalThis.officeWordText = {
    bindOverstrikes,
    readings(root, sources) {
      const budget = { count: 250000, pictures: new Map() };
      for (const slot of root.querySelectorAll('article [data-office-reading]')) {
        const source = sources[slot.dataset.officeReading];
        if (source?.localName === 'ruby') ruby(slot, source, budget);
        else if (source) drawOverstrike(slot, source);
      }
    },
    render: (frame, node, budget) => blocks(frame, node, budget, 0)
  };
})();
