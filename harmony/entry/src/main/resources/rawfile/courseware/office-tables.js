// Draw PresentationML tables at the viewer's current scale, including artwork inside cells.
// The original XML remains available to the text/notes reader and the source file stays untouched.
(() => {
  'use strict';
  const direct = (node, name) => Array.from(node?.children ?? []).find(child => child.localName === name);
  const children = (node, name) => Array.from(node?.children ?? []).filter(child => child.localName === name);
  const truth = (node, key) => /^(?:1|true|on)$/i.test(node?.getAttribute(key));
  const attr = (node, key, fallback) => {
    const value = node?.getAttribute(key);
    return value && Number.isFinite(Number(value)) ? Number(value) : fallback;
  };
  const ratio = 96 / 72;
  const emu = 9525;
  const packages = new WeakMap();
  const standard = '{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}'; // Medium Style 2, Accent 1
  const checkedColor = value => /^#[0-9a-f]{6}$/i.test(value);
  const cssFont = (name, fallback = 'sans-serif') =>
    name && /^[\p{L}\p{N} ._-]{1,90}$/u.test(name) ? '"' + name + '", ' + fallback : fallback;

  async function load(zip, part, master) {
    const defaults = direct(direct(master?.documentElement, 'txStyles'), 'otherStyle');
    const sizes = [];
    for (let level = 1; level <= 9; level++) {
      const props = direct(direct(defaults, 'lvl' + level + 'pPr'), 'defRPr');
      const size = attr(props, 'sz', 1800);
      sizes.push(size > 0 && size <= 400000 ? size : 1800);
    }
    if (packages.has(zip)) {
      packages.get(zip).sizes.set(part, sizes);
      return;
    }
    const doc = await officeContent.read(zip, 'ppt/tableStyles.xml');
    const root = doc?.documentElement;
    const styles = new Map();
    for (const style of children(root, 'tblStyle').slice(0, 512)) {
      const id = style.getAttribute('styleId')?.toUpperCase();
      if (id) styles.set(id, style);
    }
    packages.set(zip, { styles, sizes: new Map([[part, sizes]]), defaultId: root?.getAttribute('def')?.toUpperCase() });
  }

  function mix(hex, amount, target) {
    const position = Math.min(1, Math.max(0, amount));
    return '#' + hex.slice(1).match(/../g).map(value => {
      const fraction = parseInt(value, 16) / 255;
      const linear = fraction < .04045 ? fraction / 12.92 : ((fraction + .055) / 1.055) ** 2.4;
      const result = linear * position + (1 - position) * target;
      const channel = result < .0031308 ? 12.92 * result : 1.055 * result ** (1 / 2.4) - .055;
      return Math.round(channel * 255).toString(16).padStart(2, '0');
    }).join('');
  }

  // Multiplying saturation in HSL preserves the hue and luminance of a theme tint.
  function saturate(hex, factor) {
    const values = hex.slice(1).match(/../g).map(value => parseInt(value, 16));
    const low = Math.min(...values), high = Math.max(...values);
    if (low === high) return hex;
    const mid = (low + high) / 2;
    const gain = Math.min(Math.max(factor, 0), 2 * Math.min(mid, 255 - mid) / (high - low));
    return '#' + values.map(value => Math.round(mid + (value - mid) * gain).toString(16).padStart(2, '0')).join('');
  }

  function color(parent, theme) {
    const node = Array.from(parent?.children ?? []).find(child =>
      ['srgbClr', 'sysClr', 'schemeClr', 'prstClr'].includes(child.localName));
    if (!node) return;
    const name = node.getAttribute('val');
    let result = node.localName === 'schemeClr' ? theme[name] :
      node.localName === 'prstClr' ? ({ black: '#000000', white: '#ffffff' })[name] :
        '#' + (node.getAttribute('lastClr') ?? name);
    if (!checkedColor(result)) return;
    for (const attr of node.children) {
      const value = Number(attr.getAttribute('val')) / 100000;
      if (!Number.isFinite(value)) continue;
      if (attr.localName === 'tint') result = mix(result, value, 1);
      if (attr.localName === 'shade') result = mix(result, value, 0);
      if (attr.localName === 'satMod') result = saturate(result, value);
    }
    return result;
  }

  // Keep opacity separate from the shared six-digit theme palette. A transparent cell
  // overrides the style's background, including the accent fill of converted PPT tables.
  function cellBackground(props, colors, inherited) {
    if (direct(props, 'noFill')) return null;
    const paint = direct(props, 'solidFill');
    const hex = color(paint, colors);
    if (!hex) return inherited;
    let opacity = 1;
    for (const effect of paint.firstElementChild?.children ?? []) {
      const value = effect.getAttribute('val');
      const amount = /^-?\d{1,7}$/.test(value) ? Number(value) / 100000 :
        /^-?\d{1,3}(?:\.\d{1,3})?%$/.test(value) ? parseFloat(value) / 100 : NaN;
      if (!Number.isFinite(amount)) continue;
      if (effect.localName === 'alpha') opacity = amount;
      if (effect.localName === 'alphaMod') opacity *= amount;
      if (effect.localName === 'alphaOff') opacity += amount;
      opacity = Math.max(0, Math.min(1, opacity));
    }
    return opacity === 0 ? null : opacity === 1 ? hex :
      hex + Math.round(opacity * 255).toString(16).padStart(2, '0');
  }

  function lineStyle(props, colors, previous) {
    if (!props) return previous;
    if (direct(props, 'noFill')) return null;
    const width = attr(props, 'w', 12700);
    if (width <= 0) return null;
    return { color: color(direct(props, 'solidFill'), colors) ?? previous?.color ?? colors.dk1,
      width: Math.min(24, width / emu) };
  }

  function cellStyle(model, node, row, col, rows, cols) {
    const { colors, style, flags, preset } = model;
    const header = row === 0 && flags.firstRow;
    const footer = row + 1 === rows && flags.lastRow;
    const left = col === 0 && flags.firstCol;
    const right = col + 1 === cols && flags.lastCol;
    const dark = header || footer || left || right;
    const rowBand = flags.bandRow && !((row + Number(flags.firstRow)) % 2);
    const colBand = flags.bandCol && !((col + Number(flags.firstCol)) % 2);
    let background, ink = colors.dk1, bold = false, italic = false;
    const borders = [null, null, null, null];
    if (!style && preset === standard) {
      ink = dark ? colors.lt1 : colors.dk1;
      bold = dark;
      background = dark ? colors.accent1 : mix(colors.accent1, rowBand || colBand ? .4 : .2, 1);
      borders.fill({ color: colors.lt1, width: ratio });
      if (header) borders[3] = { color: colors.lt1, width: 3 * ratio };
      if (footer) borders[1] = { color: colors.lt1, width: 3 * ratio };
    }
    const layers = ['wholeTbl'];
    if (flags.bandRow) layers.push(rowBand ? 'band1H' : 'band2H');
    if (flags.bandCol) layers.push(colBand ? 'band1V' : 'band2V');
    if (left) layers.push('firstCol');
    if (right) layers.push('lastCol');
    if (footer) layers.push('lastRow');
    if (header) layers.push('firstRow');
    if ((header || footer) && (left || right)) layers.push((header ? 'n' : 's') + (left ? 'w' : 'e') + 'Cell');
    for (const key of layers) {
      const layer = direct(style, key);
      if (!layer) continue;
      const properties = direct(layer, 'tcStyle'), text = direct(layer, 'tcTxStyle');
      const fill = direct(properties, 'fill');
      background = cellBackground(fill, colors, background);
      ink = color(text, colors) ?? ink;
      if (text?.hasAttribute('b')) bold = truth(text, 'b');
      if (text?.hasAttribute('i')) italic = truth(text, 'i');
      const outline = direct(properties, 'tcBdr');
      ['left', 'top', 'right', 'bottom'].forEach((side, i) => {
        const inner = i % 2 ? 'insideH' : 'insideV';
        const touches = [col === 0, row === 0, col === cols - 1, row === rows - 1][i];
        const edge = !touches && key === 'wholeTbl' && direct(outline, inner) || direct(outline, side);
        borders[i] = lineStyle(direct(edge, 'ln'), colors, borders[i]);
      });
    }
    const props = direct(node, 'tcPr');
    background = cellBackground(props, colors, background);
    ['lnL', 'lnT', 'lnR', 'lnB'].forEach((key, i) => {
      borders[i] = lineStyle(direct(props, key), colors, borders[i]);
    });
    return { background, ink, bold, italic, borders };
  }

  function collect(shape, source, theme, sizes) {
    const xml = shape.graphicData?.tableXml;
    if (typeof xml !== 'string' || xml.length > 4 * 1024 * 1024 || /<!\s*(?:DOCTYPE|ENTITY)\b/i.test(xml)) return;
    const table = new DOMParser().parseFromString(xml, 'application/xml').documentElement;
    if (table.localName !== 'tbl') return;
    const properties = direct(table, 'tblPr');
    const preset = direct(properties, 'tableStyleId')?.textContent?.trim().toUpperCase() ?? source?.defaultId;
    const style = direct(properties, 'tableStyle') ?? source?.styles.get(preset);
    const flags = {};
    for (const key of ['bandCol', 'bandRow', 'firstRow', 'lastRow', 'firstCol', 'lastCol']) flags[key] = truth(properties, key);
    const colors = { lt1: '#ffffff', dk1: '#000000', accent1: '#4472c4' };
    for (const [name, value] of Object.entries(theme?.colors ?? {})) {
      if (checkedColor(value) && /^(?:dk|lt|accent|tx|bg)[1-6]$/.test(name)) colors[name] = value;
    }
    const rows = children(table, 'tr'), columns = children(direct(table, 'tblGrid'), 'gridCol');
    if (!rows.length || !columns.length || rows.length * columns.length > 4096) return;
    const columnsAt = [0], rowsAt = [0], cells = [];
    for (const col of columns) columnsAt.push(columnsAt[columnsAt.length - 1] + Math.max(0, attr(col, 'w', 0) / emu));
    for (const row of rows) rowsAt.push(rowsAt[rowsAt.length - 1] + Math.max(0, attr(row, 'h', 0) / emu));
    const width = columnsAt[columnsAt.length - 1], height = rowsAt[rowsAt.length - 1];
    if (!(width > 0 && width < 100000 && height > 0 && height < 100000)) return;
    const model = { style, colors, flags, preset, width, height, cells, sizes, font: cssFont(theme?.fonts?.minor) };
    let budget = 256 * 1024;
    for (let r = 0; r < rows.length; r++) {
      const nodes = children(rows[r], 'tc');
      if (nodes.length > columns.length) return;
      for (let c = 0; c < nodes.length; c++) {
        const node = nodes[c];
        if (truth(node, 'hMerge') || truth(node, 'vMerge')) continue;
        const right = c + attr(node, 'gridSpan', 1), bottom = r + attr(node, 'rowSpan', 1);
        if (!(right > c && bottom > r && columnsAt[right] !== undefined && rowsAt[bottom] !== undefined)) return;
        const body = direct(node, 'txBody');
        budget -= body?.textContent?.length ?? 0;
        if (budget < 0) return;
        const props = direct(node, 'tcPr');
        if (direct(props, 'blipFill') || direct(props, 'gradFill') || direct(props, 'pattFill')) return;
        const x = columnsAt[c], y = rowsAt[r];
        cells.push({ x, y, width: columnsAt[right] - x, height: rowsAt[bottom] - y, body, props,
          style: cellStyle(model, node, r, c, rows.length, columns.length) });
      }
    }
    return model;
  }

  function equations(node) {
    if (node.localName === 'oMath' || node.localName === 'oMathPara') return [node];
    return officeMath.equations(node);
  }

  function mathText(node, budget) {
    const values = equations(node).map(eq => officeMath.cell(eq, 18, '#121212', budget)?.text);
    return values.length && values.every(Boolean) ? values.join(' ') : null;
  }

  function measure(ctx, model, cell, maxWidth, budget) {
    const lines = [];
    let tokens = 0;
    let line;
    const begin = (align, rtl) => {
      line = { width: 0, above: 0, below: 0, align, rtl, runs: [] };
      lines.push(line);
    };
    const add = run => {
      if (++tokens > 16000) throw new Error('Too many text fragments in table cell');
      if (line.runs.length && line.width + run.width > maxWidth + .01) {
        begin(line.align, line.rtl);
        if (!run.draw && !run.text.trim()) return;
      }
      line.runs.push(run);
      line.width += run.width;
      line.above = Math.max(line.above, run.baseline);
      line.below = Math.max(line.below, run.height - run.baseline);
    };
    const { style } = cell;
    for (const p of children(cell.body, 'p')) {
      const props = direct(p, 'pPr');
      const level = Math.max(0, Math.min(8, attr(props, 'lvl', 0))) + 1;
      const defaults = direct(props, 'defRPr') ?? direct(direct(direct(cell.body, 'lstStyle'), 'lvl' + level + 'pPr'), 'defRPr');
      const baseSize = attr(defaults, 'sz', model.sizes?.[level - 1] ?? 1800);
      begin(props?.getAttribute('algn') || 'l', truth(props, 'rtl'));
      const bullet = direct(props, 'buChar')?.getAttribute('char');
      let prefix = bullet ? bullet + ' ' : '';
      for (const r of p.children) {
        if (r.localName === 'br') { begin(line.align, line.rtl); continue; }
        if (r.localName === 'pPr' || r.localName === 'endParaRPr') continue;
        const local = direct(r, 'rPr');
        const size = Math.min(256, Math.max(2, attr(local, 'sz', baseSize) * ratio / 100));
        const get = key => local?.hasAttribute(key) ? truth(local, key) :
          defaults?.hasAttribute(key) ? truth(defaults, key) : key === 'b' ? style.bold : style.italic;
        const ink = color(direct(local, 'solidFill'), model.colors) ?? color(direct(defaults, 'solidFill'), model.colors) ?? style.ink;
        const values = equations(r);
        if (values.length) {
          const measured = values.map(eq => officeMath.cell(eq, size, ink, budget));
          if (measured.every(Boolean)) { for (const box of measured) add(box); continue; }
        }
        const value = prefix + Array.from(r.getElementsByTagNameNS('*', 't')).map(t => t.textContent).join('');
        prefix = '';
        if (!value) continue;
        const family = direct(local, 'latin')?.getAttribute('typeface') ?? direct(defaults, 'latin')?.getAttribute('typeface');
        const font = (get('i') ? 'italic ' : '') + (get('b') ? 'bold ' : '') + size + 'px ' + cssFont(family, model.font);
        ctx.font = font;
        const styleRun = { font, size, ink, height: size * 1.18, baseline: size * .94,
          underline: /^(?:sng|dbl|words)$/.test(local?.getAttribute('u')) };
        const push = text => add({ ...styleRun, text, width: ctx.measureText(text).width });
        const words = value.match(/[\r\n]+|[^\S\r\n]+|[\u3000-\u9fff\uac00-\ud7af]|[^\s\u3000-\u9fff\uac00-\ud7af]+/gu) ?? [];
        for (const word of words) {
          if (/^[\n\r]/.test(word)) begin(line.align, line.rtl);
          else if (word.length > 1 && ctx.measureText(word).width > maxWidth) {
            for (const letter of word) push(letter);
          } else push(word);
        }
      }
      if (!line.runs.length) { line.above = baseSize / 100; line.below = line.above * .2; }
    }
    return lines;
  }

  function text(ctx, model, cell, budget) {
    const { props, width, height } = cell;
    const margin = (side, value) => Math.max(0, attr(props, 'mar' + side, value) / emu);
    const left = margin('L', 91440), top = margin('T', 45720);
    const area = width - left - margin('R', 91440), available = height - top - margin('B', 45720);
    if (area <= 0 || available <= 0) return;
    const lines = cell.lines ?? (cell.lines = measure(ctx, model, cell, area, budget));
    const flow = lines.reduce((total, line) => total + line.above + line.below, 0);
    const maxWidth = lines.reduce((longest, line) => Math.max(longest, line.width), 0);
    const anchor = props?.getAttribute('anchor');
    const fit = Math.min(1, available / Math.max(.1, flow), area / Math.max(.1, maxWidth));
    const gap = Math.max(0, available - flow * fit);
    const offset = anchor === 'ctr' ? gap / 2 : anchor === 'b' ? gap : 0;
    ctx.save();
    try {
      ctx.beginPath();
      ctx.rect(cell.x, cell.y, width, height);
      ctx.clip();
      ctx.translate(cell.x + left, cell.y + top + offset);
      ctx.scale(fit, fit);
      ctx.textBaseline = 'alphabetic';
      ctx.textAlign = 'left';
      let y = 0;
      for (const line of lines) {
        y += line.above;
        const blank = area / fit - line.width;
        let x = line.align === 'ctr' ? blank / 2 : line.align === 'r' || line.rtl ? blank : 0;
        ctx.direction = line.rtl ? 'rtl' : 'ltr';
        const runs = line.rtl ? line.runs.slice().reverse() : line.runs;
        for (const run of runs) {
          if (run.draw) run.draw(ctx, x, y - run.baseline);
          else {
            ctx.font = run.font;
            ctx.fillStyle = run.ink;
            ctx.fillText(run.text, x, y);
            if (run.underline) ctx.fillRect(x, y + run.size * .09, run.width, run.size * .05);
          }
          x += run.width;
        }
        y += line.below;
      }
    } finally { ctx.restore(); }
  }

  function draw(drawing, shape, box, model, budget) {
    const ctx = drawing.graphics?.context;
    if (!ctx || !box || !model || !(box.w > 0 && box.h > 0)) return false;
    ctx.save();
    try {
      ctx.translate(box.x + box.w / 2, box.y + box.h / 2);
      const rotation = shape.properties?.transform?.rotation;
      if (rotation) ctx.rotate(rotation * Math.PI / 180);
      ctx.scale(box.w / model.width, box.h / model.height);
      ctx.translate(-model.width / 2, -model.height / 2);
      const edges = [];
      for (const cell of model.cells) {
        const { x, y, width, height, style } = cell;
        if (style.background) {
          ctx.fillStyle = style.background;
          ctx.fillRect(x, y, width, height);
        }
        text(ctx, model, cell, budget);
        const right = x + width, bottom = y + height;
        const positions = [[x, y, x, bottom], [x, y, right, y], [right, y, right, bottom], [x, bottom, right, bottom]];
        style.borders.forEach((border, index) => { if (border) edges.push([border, positions[index]]); });
      }
      ctx.setLineDash([]);
      for (const [edge, [x1, y1, x2, y2]] of edges.sort((a, b) => a[0].width - b[0].width)) {
        ctx.beginPath();
        ctx.strokeStyle = edge.color;
        ctx.lineWidth = edge.width;
        ctx.moveTo(x1, y1);
        ctx.lineTo(x2, y2);
        ctx.stroke();
      }
      return true;
    } finally { ctx.restore(); }
  }

  function adapter(zip, viewer, parts) {
    const tables = new WeakMap(), sizes = new WeakMap();
    const source = packages.get(zip);
    const theme = viewer.presentation?.theme;
    if (source) {
      viewer.presentation?.slides?.forEach((slide, index) => {
        for (const shape of slide.commonSlideData?.shapeTree ?? []) {
          if (shape.graphicData?.tableXml) sizes.set(shape, source.sizes.get(parts[index]));
        }
      });
    }
    const budget = officeMath.budget();
    return (drawing, shape, box) => {
      if (!tables.has(shape)) {
        const local = drawing.currentSlide?.master?.theme;
        tables.set(shape, collect(shape, source, local?.colors ? local : theme, sizes.get(shape)));
      }
      return draw(drawing, shape, box, tables.get(shape), budget);
    };
  }

  window.officeTables = { load, adapter, mathText, color };
})();
