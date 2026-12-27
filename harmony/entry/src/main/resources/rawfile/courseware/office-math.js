// Offline Office Math (OMML) for the two WebView hosts. The same measured boxes drive
// Word inline images, equation-bearing PowerPoint text boxes and their readable labels.
// https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.math.officemath
(() => {
  'use strict';
  const math = 'http://schemas.openxmlformats.org/officeDocument/2006/math';
  const strictMath = 'http://purl.oclc.org/ooxml/officeDocument/math';
  const compatibility = 'http://schemas.openxmlformats.org/markup-compatibility/2006';
  const word = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main';
  const drawing = 'http://schemas.openxmlformats.org/drawingml/2006/main';
  const refs = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships';
  const mathFamily = '"Cambria Math", "STIX Two Math", "Noto Sans Math", "Times New Roman", "Noto Serif", serif';
  const textFamily = 'Arial, Roboto, "HarmonyOS Sans", "Noto Sans CJK SC", sans-serif';
  const measure = document.createElement('canvas').getContext('2d');
  const children = node => Array.from(node?.children ?? []);
  const direct = (node, name) => children(node).find(child => child.localName === name);
  const all = (node, name) => Array.from(node?.getElementsByTagNameNS('*', name) ?? []);
  const isMath = node => node && (node.namespaceURI === math || node.namespaceURI === strictMath);
  const attr = (node, key) => node?.getAttributeNS(node.namespaceURI, key) ?? node?.getAttribute(key);
  const option = (node, key) => attr(direct(node, key), 'val');
  const glyph = (props, key) => {
    const value = option(props, key);
    check(!value || value.length <= 4);
    return value;
  };
  const on = (node, key) => !!direct(node, key) && !/^(?:0|false|off)$/i.test(option(node, key));
  const color = hex => /^[0-9a-f]{6}$/i.test(hex) ? '#' + hex : null;
  const atom = value => /^(?:[∫∬∭∮∑∏∐]|[\p{L}\p{N}.]+|\([^()]+\))$/u.test(value) ? value : '(' + value + ')';
  const limit = (x, lo, hi) => Math.max(lo, Math.min(x, hi));
  const check = value => { if (!value) throw new Error('Unsupported Office equation'); };
  const budget = () => ({ count: 1024, nodes: 65536, text: 192 * 1024,
    pixels: 32 * 1024 * 1024, encoded: 16 * 1024 * 1024, part: 0 });
  const charge = (pool, key, n = 1) => {
    check(Number.isSafeInteger(n) && n >= 0 && n <= pool[key]);
    pool[key] -= n;
  };

  function fontProps(pr, inherited) {
    if (!pr) return inherited;
    const pt = Number(option(pr, 'sz')) / 2 || Number(pr.getAttribute('sz')) / 100;
    const fill = direct(pr, 'solidFill');
    const ink = officeTables.color(fill, inherited.palette ?? {}) || color(option(pr, 'color'));
    const flag = (key, fallback) => direct(pr, key) ? on(pr, key) :
      pr.hasAttribute(key) ? /^(?:1|true|on)$/i.test(pr.getAttribute(key)) : fallback;
    const face = key => {
      const name = direct(pr, key)?.getAttribute('typeface');
      return name && /^[\p{L}\p{N} ._-]{1,90}$/u.test(name) ? '"' + name + '"' : null;
    };
    return {
      ...inherited, size: pt > 0 ? limit(pt * 4 / 3, 6, 192) : inherited.size,
      ink: ink || inherited.ink, bold: flag('b', inherited.bold), italic: flag('i', inherited.italic),
      latin: face('latin') || inherited.latin, eastAsia: face('ea') || inherited.eastAsia
    };
  }

  // Box coordinates are relative to the baseline. Every child carries its real ascent and
  // descent so that a matrix or fraction nested in a script or a root can grow independently.
  const empty = { width: 0, up: 0, down: 0, text: '', paint() {} };
  function label(text, style, normal = false) {
    if (!text) return empty;
    check(text.length <= 4096);
    const { size, ink, bold, italic } = style;
    const families = normal ? [style.latin, style.eastAsia, textFamily].filter(Boolean).join(', ') : mathFamily;
    const font = (italic ? 'italic ' : '') + (bold ? 'bold ' : '') + size + 'px ' + families;
    measure.font = font;
    const metrics = measure.measureText(text);
    const left = Math.max(0, metrics.actualBoundingBoxLeft || 0);
    const width = Math.max(metrics.width, metrics.actualBoundingBoxRight || 0) + left;
    const up = Math.max(size * 0.77, metrics.actualBoundingBoxAscent || 0);
    const down = Math.max(size * 0.22, metrics.actualBoundingBoxDescent || 0);
    return { width, up, down, text, paint(ctx, x, y) {
      ctx.fillStyle = ink;
      ctx.font = font;
      ctx.fillText(text, x + left, y);
    } };
  }

  function path(ctx, style, x, y, points, weight = 0.052) {
    ctx.strokeStyle = style.ink;
    ctx.lineWidth = Math.max(0.65, weight * style.size);
    ctx.lineJoin = 'round';
    ctx.lineCap = 'round';
    ctx.beginPath();
    for (const [i, p] of points.entries()) {
      if (i === 0) ctx.moveTo(x + p[0], y + p[1]);
      else if (p.length === 6) ctx.bezierCurveTo(x + p[0], y + p[1], x + p[2], y + p[3], x + p[4], y + p[5]);
      else ctx.lineTo(x + p[0], y + p[1]);
    }
    ctx.stroke();
  }

  function row(items, gap = 0, separator = '') {
    const boxes = items.filter(item => item && (item.width || item.text));
    if (!boxes.length) return empty;
    if (boxes.length === 1) return boxes[0];
    let width = 0, up = 0, down = 0;
    for (const item of boxes) {
      width += item.width + gap;
      up = Math.max(up, item.up);
      down = Math.max(down, item.down);
    }
    return { width: width - gap, up, down, text: boxes.map(b => b.text).join(separator), paint(ctx, x, y) {
      for (const child of boxes) { child.paint(ctx, x, y); x += child.width + gap; }
    } };
  }

  function fraction(top, bottom, style, kind) {
    const em = style.size;
    if (kind === 'lin') return row([top, label('/', style), bottom], em * 0.06);
    const text = atom(top.text) + '/' + atom(bottom.text);
    if (kind === 'skw') {
      const shift = em * 0.22;
      const width = top.width + bottom.width + em * 0.42;
      return { width, up: Math.max(top.up + shift, bottom.up - shift), down: Math.max(bottom.down + shift, top.down - shift),
        text, paint(ctx, x, y) {
          top.paint(ctx, x, y - shift);
          bottom.paint(ctx, x + width - bottom.width, y + shift);
          path(ctx, style, x + top.width, y, [[0, 0.35 * em], [0.42 * em, -0.9 * em]]);
        } };
    }
    const axis = -em * 0.24, gap = em * 0.135;
    const width = Math.max(top.width, bottom.width) + em * 0.34;
    const a = axis - gap - top.down, b = axis + gap + bottom.up;
    return { width, up: top.up - a, down: bottom.down + b,
      text: kind === 'noBar' ? top.text + '; ' + bottom.text : text, paint(ctx, x, y) {
        top.paint(ctx, x + (width - top.width) / 2, y + a);
        bottom.paint(ctx, x + (width - bottom.width) / 2, y + b);
        if (kind !== 'noBar') path(ctx, style, x, y, [[0, axis], [width, axis]]);
      } };
  }

  function radical(base, index, style) {
    const em = style.size;
    const left = Math.max(0, index.width - 0.32 * em), start = left + em * 0.86;
    const width = start + base.width + em * 0.1;
    const top = -base.up - 0.12 * em;
    const indexY = Math.min(-0.43 * em, top / 2) - index.down;
    return { width, up: Math.max(-top + 0.07 * em, index.up - indexY), down: base.down + 0.05 * em,
      text: (index.text ? index.text : '') + '√(' + base.text + ')', paint(ctx, x, y) {
        index.paint(ctx, x, y + indexY);
        base.paint(ctx, x + start, y);
        const foot = base.down * 0.68;
        path(ctx, style, x + left, y, [[0, -0.24 * em], [0.15 * em, -0.34 * em], [0.34 * em, foot],
          [0.74 * em, top], [width - left, top]], 0.065);
      } };
  }

  function scripts(base, low, high, style, before = false) {
    if (!low.width && !high.width) return base;
    const em = style.size, gap = em * 0.045;
    const side = Math.max(low.width, high.width);
    const lowY = Math.max(0.32 * em, base.down + em * 0.17);
    const highY = -Math.max(0.46 * em, base.up - 0.35 * em + high.down,
      low.width ? low.up + high.down + em * 0.1 - lowY : 0);
    const suffix = (low.text ? '_' + atom(low.text) : '') + (high.text ? '^' + atom(high.text) : '');
    return { width: base.width + gap + side,
      up: Math.max(base.up, high.width ? high.up - highY : 0), down: Math.max(base.down, low.width ? low.down + lowY : 0),
      text: before ? suffix + base.text : atom(base.text) + suffix, paint(ctx, x, y) {
        base.paint(ctx, x + (before ? side + gap : 0), y);
        low.paint(ctx, x + (before ? side - low.width : base.width + gap), y + lowY);
        high.paint(ctx, x + (before ? side - high.width : base.width + gap), y + highY);
      } };
  }

  function limits(base, low, high, style) {
    const width = Math.max(base.width, low.width, high.width);
    const gap = style.size * 0.08;
    const highY = -base.up - gap - high.down, lowY = base.down + gap + low.up;
    return { width, up: high.width ? high.up - highY : base.up, down: low.width ? low.down + lowY : base.down,
      text: base.text + (low.text ? '_' + atom(low.text) : '') + (high.text ? '^' + atom(high.text) : ''), paint(ctx, x, y) {
        base.paint(ctx, x + (width - base.width) / 2, y);
        low.paint(ctx, x + (width - low.width) / 2, y + lowY);
        high.paint(ctx, x + (width - high.width) / 2, y + highY);
      } };
  }

  function largeOperator(symbol, style, stacked) {
    const em = style.size;
    const integral = ['∫', '∬', '∭', '∮'].includes(symbol);
    const repeats = symbol === '∬' ? 2 : symbol === '∭' ? 3 : 1;
    if (!integral && !['∑', '∏', '∐'].includes(symbol)) return label(symbol, { ...style, size: em * 1.4 });
    const width = em * (integral ? 0.7 + 0.36 * (repeats - 1) : 1.08);
    const up = em * (integral ? 1.16 : stacked ? 0.96 : 0.88);
    const down = up - em * 0.46;
    return { width, up, down, text: symbol, paint(ctx, x, y) {
      const l = 0.1 * em, r = width - 0.1 * em;
      if (integral) {
        for (let n = 0; n < repeats; n++) {
          path(ctx, style, x + 0.36 * n * em, y, [[em * 0.61, -up + em * 0.08],
            [em * 0.24, -up - em * 0.32, em * 0.46, down + em * 0.25, em * 0.11, down - em * 0.07]], 0.088);
        }
        if (symbol === '∮') {
          ctx.beginPath();
          ctx.arc(x + width / 2, y - em * 0.23, em * 0.25, 0, 2 * Math.PI);
          ctx.lineWidth = em * 0.045;
          ctx.stroke();
        }
      } else if (symbol === '∑') {
        path(ctx, style, x, y, [[r, -up + em * 0.2], [r - l * 0.35, -up], [l, -up],
          [width * 0.61, -em * 0.23], [l, down], [r, down], [r + l * 0.25, down - em * 0.19]], 0.078);
      } else {
        const top = symbol === '∏' ? -up : down;
        path(ctx, style, x, y, [[0, top], [width, top]], 0.075);
        for (const side of [l * 2, r - l]) path(ctx, style, x, y, [[side, -up], [side, down]], 0.095);
      }
    } };
  }

  function grid(rows, style, lines = false) {
    if (!rows.length) return empty;
    const em = style.size, gap = em * 0.6, pitch = em * 0.19;
    const widths = [], heights = [];
    let h = 0;
    for (const cells of rows) {
      let up = 0, down = 0;
      cells.forEach((cell, c) => {
        widths[c] = Math.max(widths[c] || 0, cell.width);
        up = Math.max(up, cell.up);
        down = Math.max(down, cell.down);
      });
      heights.push(h + up);
      h += up + down + pitch;
    }
    const width = widths.reduce((a, w) => a + w + gap, 0) - gap;
    h -= pitch;
    const up = h / 2 + em * 0.23;
    return { width, up, down: h - up, text: rows.map(cells => cells.map(cell => cell.text).join(',')).join(lines ? '\n' : ';'),
      paint(ctx, x, y) {
        rows.forEach((cells, r) => {
          let left = x;
          cells.forEach((cell, c) => {
            cell.paint(ctx, left + (widths[c] - cell.width) / 2, y - up + heights[r]);
            left += widths[c] + gap;
          });
        });
      } };
  }

  function fence(symbol, base, style) {
    if (!symbol) return empty;
    const em = style.size, up = base.up + em * 0.05, down = base.down + em * 0.05;
    const width = symbol === '|' ? em * 0.26 : em * 0.47;
    if (!'()[]{}|‖⌊⌋⌈⌉⟨⟩'.includes(symbol)) return label(symbol, style);
    const flip = ')]}⌋⌉⟩'.includes(symbol);
    return { width, up, down, text: symbol, paint(ctx, x, y) {
      const l = em * 0.1, r = width - l, bottom = down, top = -up;
      const mid = (bottom + top) / 2;
      ctx.save();
      ctx.translate(x + (flip ? width : 0), y);
      if (flip) ctx.scale(-1, 1);
      if ('[]⌊⌋⌈⌉'.includes(symbol)) {
        path(ctx, style, 0, 0, [['⌊⌋'.includes(symbol) ? l : r, top], [l, top], [l, bottom],
          ['⌈⌉'.includes(symbol) ? l : r, bottom]]);
      } else if ('()'.includes(symbol)) {
        path(ctx, style, 0, 0, [[r, top], [0, (top + mid) / 2, 0, (bottom + mid) / 2, r, bottom]]);
      } else if ('{}'.includes(symbol)) {
        path(ctx, style, 0, 0, [[r, top], [l, top, r, mid, l, mid], [r, mid, l, bottom, r, bottom]]);
      } else if ('⟨⟩'.includes(symbol)) {
        path(ctx, style, 0, 0, [[r, top], [l, mid], [r, bottom]]);
      } else {
        path(ctx, style, 0, 0, [[l, top], [l, bottom]]);
        if (symbol === '‖') path(ctx, style, 0, 0, [[r, top], [r, bottom]]);
      }
      ctx.restore();
    } };
  }

  function accent(base, style, glyph, below) {
    const em = style.size, arrow = ['⃗', '→'].includes(glyph);
    const mark = ({ '̂': '^', '̃': '~', '̇': '˙', '̈': '¨' })[glyph] || glyph;
    const line = ['̅', '¯', '_'].includes(glyph) || arrow;
    const symbol = line ? null : label(mark, { ...style, size: em * 0.75 });
    const width = Math.max(base.width, symbol?.width ?? 0);
    const amount = line ? em * 0.23 : symbol.up + symbol.down;
    return { width, up: base.up + (below ? 0 : amount), down: base.down + (below ? amount : 0),
      text: base.text + glyph, paint(ctx, x, y) {
        base.paint(ctx, x + (width - base.width) / 2, y);
        const at = below ? base.down + em * 0.1 : -base.up - em * 0.1;
        if (symbol) symbol.paint(ctx, x + (width - symbol.width) / 2, y + at + (below ? symbol.up : -symbol.down));
        else {
          path(ctx, style, x, y, [[0, at], [width, at]]);
          if (arrow) path(ctx, style, x, y, [[width - em * 0.18, at - em * 0.1], [width, at],
            [width - em * 0.18, at + em * 0.1]]);
        }
      } };
  }

  function mathStyle(node, fallback) {
    const candidates = all(node, 'rPr').filter(n => !isMath(n));
    const props = candidates.find(n => direct(n, 'sz') || n.hasAttribute('sz')) ||
      candidates.find(n => direct(n, 'color') || direct(n, 'solidFill'));
    return fontProps(props, fallback);
  }

  function layout(node, fallback, pool) {
    charge(pool, 'count');
    const original = mathStyle(node, fallback);
    let remaining = 3072;
    function build(item, factor = 1, depth = 0) {
      if (!item) return empty;
      check(depth <= 36 && --remaining >= 0);
      charge(pool, 'nodes');
      if (!isMath(item)) return empty;
      const type = item.localName;
      const props = direct(item, type + 'Pr');
      const local = fontProps(direct(direct(props, 'ctrlPr'), 'rPr'), original);
      const style = { ...local, size: local.size * Math.max(0.4, factor) };
      const em = style.size;
      const render = (child, multiplier = 1) => build(child, factor * multiplier, depth + 1);
      const part = (name, multiplier = 1) => render(direct(item, name), multiplier);
      const list = name => children(item).filter(n => n.localName === name);
      if (type === 'r') {
        const text = list('t').filter(t => isMath(t) && !t.childElementCount).map(t => t.textContent).join('');
        if (!text) return empty;
        check(text.length <= 4096);
        charge(pool, 'text', text.length);
        const fmt = list('rPr').find(isMath), code = option(fmt, 'sty');
        const properties = list('rPr').find(n => !isMath(n));
        const run = fontProps(properties, original);
        const italic = code ? ['i', 'bi'].includes(code) : !on(fmt, 'nor') && /^[a-zA-Zα-ωΑ-Ω]$/.test(text);
        return label(text, { ...run, size: run.size * Math.max(0.4, factor),
          italic: run.italic ?? italic, bold: run.bold || ['b', 'bi'].includes(code) });
      }
      switch (type) {
        case 'f': {
          const kind = option(props, 'type') || 'bar';
          // Inline fractions use script-sized numerators and denominators.
          // Display equations allow a larger stack on a separate line.
          const scale = kind === 'lin' ? 1 : node.localName === 'oMath' ? 0.73 : 0.86;
          return fraction(part('num', scale), part('den', scale), style, kind);
        }
        case 'rad': return radical(part('e'), on(props, 'degHide') ? empty : part('deg', 0.55), style);
        case 'sSup': case 'sSub': case 'sSubSup': case 'sPre':
          return scripts(part('e'), part('sub', 0.67), part('sup', 0.67), style, type === 'sPre');
        case 'limLow': return limits(part('e'), part('lim', 0.68), empty, style);
        case 'limUpp': return limits(part('e'), empty, part('lim', 0.68), style);
        case 'nary': {
          const symbol = glyph(props, 'chr') || '∫';
          const setting = option(props, 'limLoc');
          const stacked = setting ? setting === 'undOvr' : !'∫∬∭∮'.includes(symbol);
          const low = on(props, 'subHide') ? empty : part('sub', 0.6);
          const high = on(props, 'supHide') ? empty : part('sup', 0.6);
          const sign = largeOperator(symbol, style, stacked);
          const op = stacked ? limits(sign, low, high, style) : scripts(sign, low, high, style);
          return row([op, part('e')], em * 0.15, ' ');
        }
        case 'm': {
          const rows = list('mr');
          check(rows.length <= 64);
          return grid(rows.map(r => {
            const cells = children(r).filter(n => n.localName === 'e');
            check(cells.length > 0 && cells.length <= 64);
            return cells.map(cell => render(cell, 0.92));
          }), style);
        }
        case 'd': {
          const args = list('e').map(n => render(n));
          const base = row(args);
          const parts = [fence(glyph(props, 'begChr') ?? '(', base, style)];
          args.forEach((arg, i) => {
            if (i) parts.push(fence(glyph(props, 'sepChr') ?? '|', base, style));
            parts.push(arg);
          });
          parts.push(fence(glyph(props, 'endChr') ?? ')', base, style));
          return row(parts, em * 0.05);
        }
        case 'acc': case 'bar': case 'groupChr':
          return accent(part('e'), style, glyph(props, 'chr') || (type === 'bar' ? '̅' : '̂'), option(props, 'pos') === 'bot');
        case 'func': return row([part('fName'), part('e')], em * 0.08);
        case 'eqArr': return grid(list('e').map(r => [render(r)]), style, true);
        case 'oMathPara': {
          const equations = list('oMath');
          return equations.length === 1 ? render(equations[0]) : grid(equations.map(r => [render(r)]), style, true);
        }
        case 'oMath': case 'e': case 'num': case 'den': case 'sup': case 'sub': case 'deg':
        case 'lim': case 'fName': case 'box': {
          const items = children(item).filter(child => isMath(child) && !child.localName.endsWith('Pr'));
          return row(items.map(n => render(n)));
        }
        default: throw new Error('Unsupported Office math element');
      }
    }
    const box = build(node);
    check(box.width > 0 && box.width <= 16384 && box.up + box.down > 0 && box.up + box.down <= 4096);
    return box;
  }


  // Only locally drawn, transparent bitmaps enter the viewer. Never import a document
  // fragment as HTML, execute field instructions or resolve a font/image URL here.
  function bitmap(width, height, pool, draw) {
    check(width > 0 && height > 0 && width <= 16384 && height <= 16384);
    const scale = Math.min(3, 3072 / Math.max(width, height), Math.sqrt(3 * 1024 * 1024 / (width * height)));
    const w = Math.ceil(width * scale), h = Math.ceil(height * scale);
    charge(pool, 'pixels', w * h);
    const canvas = document.createElement('canvas');
    try {
      canvas.width = w;
      canvas.height = h;
      const ctx = canvas.getContext('2d');
      ctx.scale(w / width, h / height);
      ctx.textBaseline = 'alphabetic';
      ctx.textAlign = 'left';
      draw(ctx);
      const uri = canvas.toDataURL('image/png');
      check(uri.startsWith('data:image/png;base64,'));
      charge(pool, 'encoded', uri.length);
      return uri;
    } finally {
      canvas.width = canvas.height = 0;
    }
  }

  function equations(scope) {
    const results = new Set();
    for (const eq of all(scope, 'oMath')) {
      if (!isMath(eq)) continue;
      const p = eq.parentElement;
      results.add(isMath(p) && p.localName === 'oMathPara' ? p : eq);
    }
    return Array.from(results);
  }

  // Office sometimes keeps an older-format image as mc:Fallback. Preserve it if
  // the choice contains an unsupported expression, and never render both variants.
  function selectChoices(doc, pool) {
    const choices = new Map();
    for (const eq of equations(doc)) {
      let parent = eq.parentElement;
      for (let depth = 0; parent && depth < 48; depth++, parent = parent.parentElement) {
        if (parent.namespaceURI !== compatibility || parent.localName !== 'Choice') continue;
        const alternate = parent.parentElement;
        if (alternate?.localName === 'AlternateContent' && !choices.has(alternate)) choices.set(alternate, parent);
      }
    }
    let changed = false;
    for (const [alternate, choice] of choices) {
      const fallback = direct(alternate, 'Fallback');
      let selected = choice;
      if (fallback && (all(fallback, 'blip').length || all(fallback, 'imagedata').length)) {
        try {
          for (const eq of equations(choice)) layout(eq, { size: 16, ink: '#111' }, pool);
        } catch {
          selected = fallback;
        }
      }
      const fragment = doc.createDocumentFragment();
      while (selected.firstChild) fragment.append(selected.firstChild);
      alternate.replaceWith(fragment);
      changed = true;
    }
    return changed;
  }

  // docx-preview builds MathML, which the bitmap capture layer cannot paint. Give
  // that renderer inert run markers, then bind them to measured boxes before layout.
  // The working package is forked so editing a different paragraph round-trips OMML.
  async function prepareWord(zip, main, current, paragraphSize) {
    let view = zip;
    const pool = budget(), entries = new Map();
    const prefix = 'omml' + Math.random().toString(36).slice(2) + '_';
    async function prepare(doc, path) {
      if (!doc) return;
      let changed = selectChoices(doc, pool), started = performance.now();
      for (const node of equations(doc)) {
        if (!node.isConnected) continue;
        if (performance.now() - started > 16) {
          await new Promise(resolve => setTimeout(resolve, 0));
          started = performance.now();
        }
        if (!current()) throw new Error('请求已取消');
        let paragraph = node.parentElement;
        while (paragraph && paragraph.localName !== 'p') paragraph = paragraph.parentElement;
        if (!paragraph) continue;
        const ns = paragraph.namespaceURI || word;
        const text = doc.createElementNS(ns, 'w:t');
        const pr = direct(direct(paragraph, 'pPr'), 'rPr');
        try {
          const inherited = paragraphSize?.(direct(paragraph, 'pPr'));
          const size = inherited > 0 ? limit(inherited, 6, 192) : 16;
          const box = layout(node, fontProps(pr, { size, ink: '#111' }), pool);
          const pad = 2, width = box.width + pad * 2, height = box.up + box.down + pad * 2;
          const uri = bitmap(width, height, pool, ctx => box.paint(ctx, pad, pad + box.up));
          const key = prefix + entries.size;
          let align = null;
          if (node.localName === 'oMathPara' && !all(paragraph, 't').some(t => !isMath(t) && t.textContent.trim())) {
            const jc = option(direct(node, 'oMathParaPr'), 'jc');
            align = jc === 'left' || jc === 'right' ? jc : 'center';
          }
          entries.set(key, { uri, width, height, down: box.down, pad, text: box.text, align });
          text.textContent = key;
        } catch {
          // No supported image fallback was supplied. Do not pass through a malformed
          // tree or present its concatenated operand text as if it were an equation.
          text.textContent = '〔无法显示公式〕';
        }
        if (node.parentElement.localName === 'r') node.replaceWith(text);
        else {
          const run = doc.createElementNS(ns, 'w:r');
          run.append(text);
          node.replaceWith(run);
        }
        changed = true;
      }
      if (!changed) return;
      if (view === zip) view = officeContent.fork(zip);
      view.file(path, officeContent.serialize(doc));
    }
    await prepare(main, 'word/document.xml');
    for (const path of Object.keys(zip.files)) {
      if (!/^word\/(?:(?:header|footer)\d*|(?:foot|end)notes)\.xml$/.test(path)) continue;
      if (!current()) throw new Error('请求已取消');
      const part = await zip.file(path).async('string');
      if (part.includes('oMath')) await prepare(await officeContent.read(zip, path), path);
    }
    return { view, entries, prefix };
  }

  function mountWord(root, equations) {
    if (!equations.entries.size) return;
    const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
    const matches = [];
    for (let node; (node = walker.nextNode()); ) {
      if (node.data.startsWith(equations.prefix) && equations.entries.has(node.data)) matches.push(node);
    }
    for (const node of matches) {
      const item = equations.entries.get(node.data);
      const paragraph = node.parentElement.closest('p');
      const scale = Math.min(1, (paragraph?.clientWidth || item.width) / item.width);
      if (item.align && paragraph) paragraph.style.textAlign = item.align;
      const span = document.createElement('span');
      span.setAttribute('role', 'math');
      span.setAttribute('aria-label', item.text);
      Object.assign(span.style, { display: 'inline-block', position: 'relative', overflow: 'hidden',
        width: item.width * scale + 'px', height: item.height * scale + 'px',
        // Transparent raster padding prevents clipping on capture. Only
        // the measured math box participates in Word's line height.
        marginBlock: -item.pad * scale + 'px', verticalAlign: -item.down * scale + 'px',
        textIndent: '0', whiteSpace: 'nowrap', lineHeight: '0' });
      const image = document.createElement('img');
      image.src = item.uri;
      image.alt = '';
      Object.assign(image.style, { display: 'inline', verticalAlign: 'top', width: '100%', height: '100%' });
      // Keep the equivalent linear formula selectable and searchable by the same
      // innerText path as other Word runs, with the PNG as its sole visual rendition.
      const linear = document.createElement('span');
      linear.setAttribute('data-html2canvas-ignore', 'true');
      linear.setAttribute('aria-hidden', 'true');
      linear.style.fontSize = '0';
      linear.style.color = 'transparent';
      linear.textContent = item.text;
      span.append(linear, image);
      node.replaceWith(span);
    }
  }

  // pptxviewjs does not keep a MathML/HTML overlay. Paint the affected text body
  // as a unit so surrounding Chinese text, adjacent equations and line breaks keep
  // their order and share a baseline. Unrelated shapes stay native.
  const labels = new WeakMap();
  const px = (node, key, fallback = 0) => node?.hasAttribute(key) ?
    Number(node.getAttribute(key)) / 9525 : fallback;

  function slidePalette(scheme, mapping) {
    const palette = Object.assign(Object.create(null), { dk1: '#000000', lt1: '#ffffff' });
    for (const key of ['dk1', 'lt1', 'dk2', 'lt2', 'accent1', 'accent2', 'accent3', 'accent4', 'accent5',
      'accent6', 'hlink', 'folHlink']) {
      const value = officeTables.color(direct(scheme, key), palette);
      if (value) palette[key] = value;
    }
    for (const [key, base] of Object.entries({ tx1: 'dk1', tx2: 'dk2', bg1: 'lt1', bg2: 'lt2' })) {
      palette[key] = palette[mapping?.getAttribute(key)] || palette[base];
    }
    return palette;
  }

  function slideText(body, bounds, pool, palette) {
    const extent = direct(bounds, 'ext');
    const width = px(extent, 'cx'), height = px(extent, 'cy');
    check(width >= 1 && height >= 1 && width <= 16384 && height <= 16384);
    const props = direct(body, 'bodyPr');
    const font = direct(direct(body.parentElement, 'style'), 'fontRef');
    const base = { size: 24, ink: officeTables.color(font, palette) || palette.tx1, palette };
    const left = limit(px(props, 'lIns', 9.6), 0, width / 4);
    const right = limit(px(props, 'rIns', 9.6), 0, width / 4);
    const top = limit(px(props, 'tIns', 4.8), 0, height / 4);
    const bottom = limit(px(props, 'bIns', 4.8), 0, height / 4);
    const maxWidth = width - left - right, maxHeight = height - top - bottom;
    const wrap = props?.getAttribute('wrap') !== 'none';
    const anchor = props?.getAttribute('anchor');
    const lines = [], text = [];
    let total = 0, widest = 0, expressions = 0;
    const paraPixels = (pr, name) => {
      const value = px(pr, name);
      return Number.isFinite(value) ? limit(value, -maxWidth / 2, maxWidth / 2) : 0;
    };
    const spacing = (pr, name, size) => {
      const metric = direct(pr, name)?.firstElementChild;
      const value = metric?.getAttribute('val');
      if (!/^\d{1,7}$/.test(value)) return null;
      if (metric.localName === 'spcPts') return Math.min(2000, Number(value) / 75);
      if (metric.localName === 'spcPct') return size * Math.min(4, Number(value) / 100000);
      return null;
    };
    for (const p of children(body)) {
      if (p.localName !== 'p') continue;
      charge(pool, 'nodes');
      const pr = direct(p, 'pPr');
      const defaults = fontProps(direct(pr, 'defRPr') || direct(p, 'endParaRPr'), base);
      const align = pr?.getAttribute('algn') || (all(p, 'oMathPara').length ? 'ctr' : 'l');
      const leading = spacing(pr, 'lnSpc', defaults.size);
      const margin = Math.max(0, paraPixels(pr, 'marL'));
      const rightMargin = Math.max(0, paraPixels(pr, 'marR'));
      const indent = paraPixels(pr, 'indent');
      const marker = direct(pr, 'buChar')?.getAttribute('char');
      const bullet = marker && marker.length <= 8 ? label(marker, defaults, true) : null;
      const markerStart = Math.max(-left, margin + Math.min(0, indent));
      const initial = bullet ? Math.max(margin, markerStart + bullet.width + defaults.size * .18) :
        Math.max(-left, margin + indent);
      let tokens = [], used = 0, plain = '', first = true;
      if (lines.length) total += spacing(pr, 'spcBef', defaults.size) ?? 0;
      function flush() {
        const line = tokens.length ? row(tokens) : label(' ', defaults, true);
        const markerBox = first && tokens.length ? bullet : null;
        const start = first ? initial : margin;
        if (lines.length && leading === null) total += defaults.size * .16;
        const up = Math.max(line.up, markerBox?.up ?? 0);
        const down = Math.max(line.down, markerBox?.down ?? 0);
        lines.push({ line, align, start, rightMargin, markerBox, markerStart, y: total + up });
        total += Math.max(up + down, leading ?? 0);
        widest = Math.max(widest, start + line.width + rightMargin);
        first = false;
        tokens = [];
        used = 0;
      }
      function add(box) {
        if (wrap && used > 0 && used + box.width > maxWidth - (first ? initial : margin) - rightMargin) flush();
        if (box.width) tokens.push(box);
        used += box.width;
      }
      for (const item of children(p)) {
        charge(pool, 'nodes');
        const kind = item.localName;
        if (kind === 'br') {
          plain += '\n';
          flush();
        } else if (kind === 'r' || kind === 'fld' || kind === 'tab') {
          // a:fld may contain a cached display string. Read only that string.
          const value = kind === 'tab' ? '\t' : direct(item, 't')?.textContent || '';
          check(value.length <= 16384);
          charge(pool, 'text', value.length);
          plain += value;
          const style = fontProps(direct(item, 'rPr'), defaults);
          for (const token of value.replaceAll('\t', '    ').split(/(\s+|[\u2e80-\u9fff])/u)) {
            if (!token) continue;
            charge(pool, 'nodes');
            add(label(token, style, true));
          }
        } else {
          const nodes = isMath(item) && (kind === 'oMath' || kind === 'oMathPara') ? [item] : equations(item);
          for (const eq of nodes) {
            let box;
            try { box = layout(eq, defaults, pool); }
            catch { box = label('〔无法显示公式〕', defaults, true); }
            expressions++;
            plain += box.text;
            add(box);
          }
        }
      }
      flush();
      total += spacing(pr, 'spcAft', defaults.size) ?? 0;
      if (plain.trim()) text.push(plain);
    }
    check(expressions > 0 && total > 0 && widest > 0);
    const scale = Math.min(1, maxWidth / widest, maxHeight / total);
    const y0 = top + (maxHeight - total * scale) * (anchor === 'ctr' ? 0.5 : anchor === 'b' ? 1 : 0);
    // A single short formula may sit in a slide-wide placeholder. Crop transparent
    // margins to make the page budget depend on ink, not the placeholder size.
    // A transformed shape still needs its full original rotation centre.
    let x0 = width, x1 = 0;
    for (const entry of lines) {
      const offset = entry.align === 'ctr' ? 0.5 : entry.align === 'r' ? 1 : 0;
      const shift = (maxWidth - (entry.start + entry.rightMargin + entry.line.width) * scale) * offset;
      entry.x = left + entry.start * scale + shift;
      entry.bulletX = left + entry.markerStart * scale + shift;
      x0 = Math.min(x0, entry.x, entry.markerBox ? entry.bulletX : width);
      x1 = Math.max(x1, entry.x + entry.line.width * scale,
        entry.markerBox ? entry.bulletX + entry.markerBox.width * scale : 0);
    }
    const off = direct(bounds, 'off');
    const crop = off && !['rot', 'flipH', 'flipV'].some(attr =>
      bounds.hasAttribute(attr) && !/^(0|false|off)$/i.test(bounds.getAttribute(attr)));
    const originX = crop ? Math.max(0, Math.floor(x0 - 2)) : 0;
    const originY = crop ? Math.max(0, Math.floor(y0 - 2)) : 0;
    const w = crop ? Math.min(width, Math.ceil(x1 + 2)) - originX : width;
    const h = crop ? Math.min(height, Math.ceil(y0 + total * scale + 2)) - originY : height;
    const uri = bitmap(w, h, pool, ctx => {
      ctx.translate(-originX, y0 - originY);
      ctx.scale(scale, scale);
      for (const { line, x, y, markerBox, bulletX } of lines) {
        line.paint(ctx, x / scale, y);
        markerBox?.paint(ctx, bulletX / scale, y);
      }
    });
    const imageBounds = bounds.cloneNode(true);
    if (crop) {
      const move = direct(imageBounds, 'off'), size = direct(imageBounds, 'ext');
      move.setAttribute('x', String(Math.round((px(off, 'x') + originX) * 9525)));
      move.setAttribute('y', String(Math.round((px(off, 'y') + originY) * 9525)));
      size.setAttribute('cx', String(Math.round(w * 9525)));
      size.setAttribute('cy', String(Math.round(h * 9525)));
    }
    return { uri, text, imageBounds };
  }

  function picture(shape, nv, bounds, imageBounds, relId, makeId) {
    const doc = shape.ownerDocument;
    const make = name => doc.createElementNS(name.startsWith('p:') ? shape.namespaceURI : drawing, name);
    function add(parent, name) {
      const entry = make(name);
      parent.append(entry);
      return entry;
    }
    const pic = make('p:pic');
    const props = add(pic, 'p:nvPicPr');
    const info = nv.cloneNode(true);
    props.append(info);
    add(props, 'p:cNvPicPr');
    add(props, 'p:nvPr');
    const fill = add(pic, 'p:blipFill');
    add(fill, 'a:blip').setAttributeNS(refs, 'r:embed', relId);
    add(add(fill, 'a:stretch'), 'a:fillRect');
    const style = add(pic, 'p:spPr');
    style.append(imageBounds);
    const outline = add(style, 'a:prstGeom');
    outline.setAttribute('prst', 'rect');
    add(outline, 'a:avLst');

    const original = direct(shape, 'spPr');
    const painted = children(original).some(n => /^(?:solidFill|gradFill|blipFill|pattFill|ln)$/.test(n.localName));
    if (!painted && (!direct(shape, 'style') || direct(original, 'noFill'))) {
      shape.replaceWith(pic);
      return;
    }
    // Keep the existing geometry, background, border and animation identity.
    const group = make('p:grpSp');
    const properties = add(group, 'p:nvGrpSpPr');
    properties.append(nv.cloneNode(true));
    add(properties, 'p:cNvGrpSpPr');
    add(properties, 'p:nvPr');
    const frame = add(add(group, 'p:grpSpPr'), 'a:xfrm');
    const off = direct(bounds, 'off'), ext = direct(bounds, 'ext');
    if (off) frame.append(off.cloneNode(true));
    frame.append(ext.cloneNode(true));
    const origin = add(frame, 'a:chOff'), size = add(frame, 'a:chExt');
    for (const key of ['x', 'y']) {
      origin.setAttribute(key, off?.getAttribute(key) || '0');
      size.setAttribute('c' + key, ext.getAttribute('c' + key));
    }
    nv.setAttribute('id', makeId());
    info.setAttribute('id', makeId());
    direct(shape, 'txBody').remove();
    shape.replaceWith(group);
    group.append(shape, pic);
  }

  async function prepareSlide(zip, part, doc, pool, scheme, mapping, current = () => true) {
    if (!doc.getElementsByTagNameNS('*', 'oMath').length) return false;
    const shapes = all(doc, 'sp').filter(shape => equations(direct(shape, 'txBody')).length);
    if (!shapes.length) return false;
    const palette = slidePalette(scheme, mapping);
    const split = part.lastIndexOf('/');
    const relPart = part.slice(0, split + 1) + '_rels/' + part.slice(split + 1) + '.rels';
    const rels = await officeContent.read(zip, relPart) || document.implementation.createDocument(
      'http://schemas.openxmlformats.org/package/2006/relationships', 'Relationships', null);
    const known = new Set(all(rels, 'Relationship').map(rel => rel.getAttribute('Id')));
    const used = new Set(all(doc, 'cNvPr').map(n => n.getAttribute('id')));
    let next = 1;
    function makeId() {
      while (used.has(String(next))) next++;
      return String(next++);
    }
    const parent = part.split('/').slice(0, -1);
    const media = parent[0] === 'ppt' ? '../'.repeat(parent.length - 1) + 'media/' : '../'.repeat(parent.length) + 'ppt/media/';
    const rows = new Map();
    let changed = false, started = performance.now();
    for (const shape of shapes) {
      if (performance.now() - started > 16) {
        await new Promise(resolve => setTimeout(resolve, 0));
        started = performance.now();
      }
      if (!current()) throw new Error('请求已取消');
      const nv = direct(direct(shape, 'nvSpPr'), 'cNvPr');
      const bounds = direct(direct(shape, 'spPr'), 'xfrm');
      const body = direct(shape, 'txBody');
      let image;
      try {
        check(nv?.hasAttribute('id') && bounds);
        image = slideText(body, bounds, pool, palette);
      } catch {
        // The optional image alternative has already been selected when present.
        // Keep the surrounding runs, but avoid showing a misleading row of operands.
        for (const eq of equations(body)) {
          const run = doc.createElementNS(drawing, 'a:r');
          const text = doc.createElementNS(drawing, 'a:t');
          text.textContent = '〔无法显示公式〕';
          run.append(text);
          const node = eq.parentElement?.localName === 'm' ? eq.parentElement : eq;
          node.replaceWith(run);
        }
        changed = true;
        continue;
      }
      let id, path;
      do {
        id = 'icMath' + (++pool.part);
        path = 'ppt/media/' + id + '.png';
      } while (known.has(id) || zip.file(path));
      known.add(id);
      rows.set(nv.getAttribute('id'), image.text);
      zip.file(path, image.uri.split(',')[1], { base64: true, compression: 'STORE' });
      const rel = rels.createElementNS(rels.documentElement.namespaceURI, 'Relationship');
      rel.setAttribute('Id', id);
      rel.setAttribute('Type', refs + '/image');
      rel.setAttribute('Target', media + id + '.png');
      rels.documentElement.append(rel);
      picture(shape, nv, bounds, image.imageBounds, id, makeId);
      changed = true;
    }
    if (rows.size) {
      if (!labels.has(zip)) labels.set(zip, new Map());
      labels.get(zip).set(part, rows);
      zip.file(relPart, officeContent.serialize(rels));
      if (!pool.png) {
        pool.png = true;
        const types = await officeContent.read(zip, '[Content_Types].xml');
        if (types && !all(types, 'Default').some(node => node.getAttribute('Extension')?.toLowerCase() === 'png')) {
          const def = types.createElementNS(types.documentElement.namespaceURI, 'Default');
          def.setAttribute('Extension', 'png');
          def.setAttribute('ContentType', 'image/png');
          types.documentElement.append(def);
          zip.file('[Content_Types].xml', officeContent.serialize(types));
        }
      }
    }
    return changed;
  }

  // DrawingML tables use the same display list directly. Measure once per formula,
  // reuse the result for wrapping, drawing and search, and share a document budget.
  function measureEquation(node, sizePx, ink, pool = budget(), cell = false) {
    if (!isMath(node) || !['oMath', 'oMathPara'].includes(node.localName) ||
        !Number.isFinite(sizePx) || sizePx <= 0) return null;
    const hex = String(ink || '').replace(/^#/, '');
    const foreground = color(hex) || (/^[0-9a-f]{3}$/i.test(hex) ? '#' + hex : '#111');
    const style = { size: limit(sizePx, 4, 256), ink: foreground };
    let box;
    try { box = layout(node, style, pool); }
    catch {
      if (!cell) return null;
      box = label('⟦…⟧', style, true);
    }
    const pad = limit(sizePx * 0.05, 1, 12);
    return {
      width: box.width + 2 * pad,
      height: box.up + box.down + 2 * pad,
      baseline: box.up + pad,
      text: box.text,
      draw(ctx, x, y) {
        ctx.save();
        try {
          ctx.textAlign = 'left';
          ctx.textBaseline = 'alphabetic';
          box.paint(ctx, x + pad, y + pad + box.up);
        } finally { ctx.restore(); }
      }
    };
  }

  window.officeMath = { budget, equations, measure: measureEquation, prepareWord, mountWord, selectChoices, prepareSlide,
    cell: (node, size, ink, pool) => measureEquation(node, size, ink, pool, true),
    rows: (zip, part) => labels.get(zip)?.get(part) };
})();
