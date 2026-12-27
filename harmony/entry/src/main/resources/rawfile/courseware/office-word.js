// Pagination and DrawingML/VML compatibility for both embedded web renderers. The original
// package remains intact, including parts that are intentionally not executed (OLE, macros).
(() => {
  'use strict';
  const all = (root, name) => Array.from(root?.getElementsByTagNameNS('*', name) ?? []);
  const child = (root, name) => Array.from(root?.children ?? []).find(node => node.localName === name);
  const attribute = (node, name) => node?.getAttribute('w:' + name) ?? node?.getAttribute(name);
  const off = value => /^(?:0|false|off|f)$/i.test(value);
  const px = text => Number.parseFloat(text) || 0;
  const limit = 1000;

  function imageUri(src) {
    // JSZip blobs may have no MIME type. Chromium displays those, while html2canvas silently
    // leaves them blank in the exported page. Only promote known embedded image signatures.
    const match = /^data:(?:application\/octet-stream)?;base64,/.exec(src);
    if (!match) return src;
    const data = src.slice(match[0].length);
    const type = data.startsWith('iVBORw0K') ? 'png' : data.startsWith('/9j/') ? 'jpeg' :
      data.startsWith('R0lGOD') ? 'gif' : data.startsWith('Qk') ? 'bmp' :
      data.startsWith('UklGR') && data.slice(12, 16) === 'RUJQ' ? 'webp' : '';
    return type ? 'data:image/' + type + ';base64,' + data : src;
  }

  function vmlStyles(node) {
    const style = new Map();
    for (const pair of (node?.getAttribute('style') ?? '').split(';')) {
      const divider = pair.indexOf(':');
      if (divider < 0) continue;
      style.set(pair.slice(0, divider).trim().toLowerCase(), pair.slice(divider + 1).trim());
    }
    return style;
  }

  const cssLength = value => /^-?\d{1,7}(?:\.\d+)?(?:pt|px|mm|cm|in|%)?$/.test(value) ? value : '';
  const emu = value => Number.isFinite(Number(value)) && Math.abs(Number(value)) < 1e10 ?
    Number(value) / 12700 + 'pt' : '';
  const color = value => /^#(?:[\da-f]{3}|[\da-f]{6})$/i.test(value) ? value : '';
  const rgb = element => color('#' + child(child(element, 'solidFill'), 'srgbClr')?.getAttribute('val'));

  // Parse only absolute units. Group coordinates are projected before
  // a line is drawn. Arbitrary VML styles are never copied to the DOM.
  const vmlLength = (() => {
    const scale = { '': 1, px: 1, pt: 4 / 3, in: 96, mm: 96 / 25.4, cm: 96 / 2.54 };
    const length = part => {
      const match = /^(-?(?:\d{1,6}(?:\.\d{1,9})?|\.\d{1,9}))(pt|in|mm|cm|px)?$/.exec(part.trim());
      return match ? Number(match[1]) * scale[match[2] ?? ''] : NaN;
    };
    return length;
  })();

  function vmlLine(line, a, b) {
    const point = name => (line.getAttribute(name) || '').split(',').map(vmlLength);
    a ??= point('from');
    b ??= point('to');
    if (a.length !== 2 || b.length !== 2 || !a.concat(b).every(n => Math.abs(n) <= 16384)) return;
    const dx = b[0] - a[0], dy = b[1] - a[1];
    const distance = Math.hypot(dx, dy);
    if (!distance || distance > 16384) return;
    const style = child(line, 'stroke')?.getAttribute('dashstyle')?.toLowerCase() || '';
    const dash = style.includes('dash') ? 'dashed' : style.includes('dot') ? 'dotted' : 'solid';
    const thick = vmlLength(line.getAttribute('strokeweight') || '0.75pt');
    const weight = thick > 0 && thick <= 128 ? thick : 1;
    return { left: a[0] + 'px', top: a[1] - weight / 2 + 'px', width: distance + 'px',
      angle: Math.atan2(dy, dx), weight, dash };
  }

  function paintSegment(box, legacy, segment) {
    if (!off(legacy.getAttribute('stroked')) && !off(child(legacy, 'stroke')?.getAttribute('on'))) {
      const stroke = color(legacy.getAttribute('strokecolor')) || '#000';
      // A dashed border on a zero-content strip can disappear when the
      // canvas exporter clips its border path. Keep geometry vector-based
      // until the final scale, using only numeric values and validated RGB.
      const img = document.createElement('img');
      const w = px(segment.width), h = segment.weight;
      const pattern = segment.dash === 'dashed' ? [3, 2] : segment.dash === 'dotted' ? [1, 1] : null;
      const dash = pattern ? ' stroke-dasharray="' + pattern.map(n => n * h).join(' ') + '"' : '';
      img.alt = '';
      img.src = 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(
        '<svg xmlns="http://www.w3.org/2000/svg" width="' + w + '" height="' + h +
        '"><path d="M0 ' + h / 2 + 'H' + w + '" stroke="' + stroke + '" stroke-width="' + h + '"' + dash + '/></svg>');
      Object.assign(img.style, { display: 'block', width: '100%', height: '100%' });
      box.style.minHeight = '0';
      box.style.fontSize = '0';
      box.dataset.officeLine = segment.dash;
      box.append(img);
      if (segment.angle) {
        box.style.transformOrigin = 'left center';
        box.style.transform = 'rotate(' + segment.angle + 'rad)';
      }
    }
  }

  function shapeBox(holder, xml, anchors, paint, diagrams) {
    // A v:shape often occurs in the Fallback of the same AlternateContent as a modern wps:wsp.
    // Process one slot and prefer DrawingML when both representations are present.
    const grouped = xml.localName === 'AlternateContent';
    const drawing = grouped ? all(xml, 'drawing')[0] : xml.localName === 'drawing' ? xml : null;
    const diagram = diagrams.get(drawing);
    const pict = grouped ? all(xml, 'pict')[0] : xml.localName === 'pict' ? xml : null;
    const legacy = Array.from(pict?.children ?? []).find(x => ['rect', 'roundrect', 'oval', 'shape', 'line', 'group'].includes(x.localName));
    const props = vmlStyles(legacy);
    const anchor = child(drawing, 'anchor');
    const size = child(anchor ?? child(drawing, 'inline'), 'extent');
    const segment = !drawing && legacy?.localName === 'line' && props.get('position') === 'absolute' && vmlLine(legacy);
    const width = segment ? segment.width : size ? emu(size.getAttribute('cx')) : cssLength(props.get('width'));
    const height = segment ? segment.weight + 'px' : size ? emu(size.getAttribute('cy')) : cssLength(props.get('height'));
    const positioned = anchor || props.get('position') === 'absolute';
    const group = all(drawing, 'wgp')[0];
    const vmlGroup = !drawing && legacy?.localName === 'group';
    const shape = all(drawing, 'wsp')[0];
    const shapeProps = child(shape, 'spPr');
    const preset = child(shapeProps, 'prstGeom')?.getAttribute('prst') ?? legacy?.localName;
    const image = holder.querySelector('img');
    const altImage = holder.querySelector('svg image');
    const text = all(shape ?? legacy, 'txbxContent')[0];
    if (!width || !height) return;
    if (!segment && !diagram && !group && !vmlGroup && !image && !altImage && !text && !['rect', 'roundRect', 'roundrect', 'ellipse', 'oval'].includes(preset)) return;
    const box = document.createElement('span');
    Object.assign(box.style, { display: 'inline-block', boxSizing: 'border-box', width, height, textIndent: '0px' });
    if (positioned) {
      const paragraph = holder.closest('p');
      if (!paragraph) return;
      paragraph.style.position = 'relative';
      const h = child(anchor, 'positionH');
      const v = child(anchor, 'positionV');
      const left = segment?.left || emu(child(h, 'posOffset')?.textContent) || cssLength(props.get('margin-left'));
      const top = segment?.top || emu(child(v, 'posOffset')?.textContent) || cssLength(props.get('margin-top'));
      Object.assign(box.style, { position: 'absolute', left: left || '0', top: top || '0', lineHeight: 'normal' });
      const x = h?.getAttribute('relativeFrom') || props.get('mso-position-horizontal-relative');
      const y = v?.getAttribute('relativeFrom') || props.get('mso-position-vertical-relative');
      // The document order of anchored objects is not their drawing order. Keep
      // background artwork below ordinary runs, even if it is the last object.
      const behind = /^(?:1|true|on)$/i.test(anchor?.getAttribute('behindDoc'));
      const rank = Number(anchor?.getAttribute('relativeHeight') ?? props.get('z-index') ?? 0);
      const order = Number.isFinite(rank) ? Math.min(1000000000, Math.max(-100000000, Math.trunc(rank))) : 0;
      box.style.zIndex = String(behind ? order - 1100000000 : order || 1);
      anchors.push({ box, x, y, horizontal: child(h,'align')?.textContent, vertical: child(v,'align')?.textContent });
    }
    if (image && drawing && !group && !diagram && !shape) {
      const picture = all(drawing, 'pic')[0];
      if (picture && paint.picture(box, picture, image, !positioned)) {
        holder.replaceWith(box);
        return;
      }
    }
    if (!positioned && image && !diagram) return;
    if (segment) {
      paintSegment(box, legacy, segment);
      holder.replaceWith(box);
      return;
    }
    if (diagram && (diagram.src || !diagram.fallback || (!image && !altImage))) {
      officeDiagrams.mount(box, diagram);
      holder.replaceWith(box);
      return;
    }
    if (vmlGroup && paint.vmlGroup(box, legacy, { styles: vmlStyles, length: vmlLength, line: vmlLine, segment: paintSegment, color })) {
      holder.replaceWith(box);
      return;
    }
    if (group && paint.group(box, group)) {
      holder.replaceWith(box);
      return;
    }
    if (image || altImage) {
      const img = image ?? document.createElement('img');
      if (!image) {
        const uri = altImage.href?.baseVal || altImage.getAttribute('href') || '';
        if (!uri.startsWith('data:')) return;
        img.src = imageUri(uri);
      }
      Object.assign(img.style, { width: '100%', height: '100%', display: 'block' });
      if (diagram) officeDiagrams.mount(box, diagram, img);
      else box.append(img);
    } else {
      const fill = rgb(shapeProps) || color(legacy?.getAttribute('fillcolor')) || '';
      const line = child(shapeProps, 'ln');
      if (fill && !child(shapeProps, 'noFill') && !off(legacy?.getAttribute('filled'))) box.style.backgroundColor = fill;
      if (!child(line, 'noFill') && !off(legacy?.getAttribute('stroked'))) {
        const stroke = rgb(line) || color(legacy?.getAttribute('strokecolor')) || '#233448';
        const weight = emu(line?.getAttribute('w') ?? undefined) || cssLength(legacy?.getAttribute('strokeweight')) || '0.75pt';
        box.style.border = weight + ' solid ' + stroke;
      }
      if (['ellipse', 'oval'].includes(preset)) box.style.borderRadius = '50%';
      if (['roundRect', 'roundrect'].includes(preset)) {
        const guide = all(shapeProps, 'gd').find(item => item.getAttribute('name') === 'adj');
        const adjust = /^val (\d+)$/.exec(guide?.getAttribute('fmla'));
        const radius = adjust ? Math.min(0.5, Number(adjust[1]) / 100000) : 1 / 6;
        box.style.borderRadius = width.endsWith('pt') && height.endsWith('pt')
          ? Math.min(px(width), px(height)) * radius + 'pt' : '14%';
      }
      if (text) paint.text(box, shape ?? legacy);
      if (shapeProps) paint.transform(box, child(shapeProps, 'xfrm'));
    }
    holder.replaceWith(box);
  }

  async function bindMargins(model, zip, current, gridFooter) {
    const records = [];
    for (const part of model.parts) {
      if (!['header', 'footer'].includes(part.rootElement?.type) || !part.path || records.length >= 192) continue;
      if (!current()) throw new Error('请求已取消');
      const doc = await officeContent.read(zip, part.path);
      if (!doc) continue;
      officeWordMargins.bindFields(part.rootElement, doc);
      if (part.rootElement.type === 'footer') footerPageFrame(part.rootElement, doc, gridFooter);
      const holder = part.rootElement.children?.find(c => c.type === 'paragraph');
      if (!holder) continue;
      const drawings = drawingSources(doc);
      if (!drawings.length) continue;
      (holder.cssStyle ??= {})['$data-office-margin'] = String(records.length);
      records.push(drawings);
    }
    return records;
  }

  function footerPageFrame(model, doc, gridFooter) {
    const paras = [...doc.documentElement.children];
    if (paras.length < 2 || paras.some(p => p.localName !== 'p') || model.children.length !== paras.length) return;
    const frame = child(child(paras[0], 'pPr'), 'framePr');
    const align = attribute(frame, 'xAlign');
    if (attribute(frame, 'vAnchor') !== 'text' || attribute(frame, 'hAnchor') !== 'margin' ||
        !['left', 'center', 'right'].includes(align) ||
        !all(paras[0], 'instrText').some(n => /^\s*PAGE(?:\s|$)/i.test(n.textContent)) ||
        paras.slice(1).some(p => Array.from(p.children).some(n => n.localName !== 'pPr'))) return;
    // A margin-aligned page number floats on its anchor. In the Chinese
    // line grid the two occupy one footer line. Retain the existing band
    // height for other page layouts until the full frame placement is known.
    if (gridFooter) model.children = model.children.slice(0, 1);
    (model.children[0].cssStyle ??= {})['text-align'] = align;
  }

  function drawingSources(body) {
    const xml = [];
    const slots = new Set();
    for (const source of body.querySelectorAll('drawing,pict')) {
      if (source.closest('txbxContent,del')) continue;
      const slot = source.closest('AlternateContent') ?? source;
      if (!slots.has(slot)) { slots.add(slot); xml.push(slot); }
    }
    return xml;
  }

  // Legacy SHAPE results can include an empty, full-size preview beside
  // the editable group. Suppress it only inside the matching field and
  // only when the previous group actually rendered.
  function emptyShapePreview(item, previous) {
    if (item?.localName !== 'pict' || !child(previous, 'group')) return false;
    const run = item.parentElement, before = previous.parentElement;
    if (run.localName !== 'r' || run.previousElementSibling !== before) return false;
    const image = child(child(item, 'shape'), 'imagedata');
    if (!image || [...image.attributes].some(a => ['id', 'src', 'relid'].includes(a.localName))) return false;
    const separate = before.previousElementSibling;
    return attribute(child(separate, 'fldChar'), 'fldCharType') === 'separate' &&
      /^\s*SHAPE\b/i.test(child(separate.previousElementSibling, 'instrText')?.textContent || '') &&
      attribute(child(run.nextElementSibling, 'fldChar'), 'fldCharType') === 'end';
  }

  function drawingSlots(root, body, theme, diagrams, pictures, margins) {
    const paint = officeWordShapes.create(theme, pictures);
    const anchors = [];
    const xml = drawingSources(body);
    const html = Array.from(root.querySelectorAll('article p > span > div')).filter(node => !node.closest('svg'));
    // Never pair a drawing with an unrelated paragraph if the viewer skipped an unsupported object.
    // A legacy SHAPE field can put a redundant preview in the same
    // run as fldChar=end. docx-preview suppresses the entire field run.
    const visible = html.length === xml.length ? xml : xml.filter(slot => {
      const run = slot.closest('r');
      return !child(run, 'fldChar') && !child(run, 'instrText');
    });
    if (html.length === visible.length) html.forEach((box, index) => {
      if (index && emptyShapePreview(visible[index], visible[index - 1]) &&
          html[index - 1].parentElement == null && box.parentElement?.previousElementSibling?.querySelector('[data-office-vml-group]')) {
        box.remove();
        return;
      }
      shapeBox(box, visible[index], anchors, paint, diagrams);
    });
    for (const band of root.querySelectorAll('section.docx > header, section.docx > footer')) {
      const record = margins[band.querySelector('[data-office-margin]')?.dataset.officeMargin];
      if (!record) continue;
      const boxes = [...band.querySelectorAll('p > span > div')].filter(n => !n.closest('svg'));
      if (boxes.length !== record.length) continue;
      boxes.forEach((holder, i) => {
        const at = anchors.length;
        shapeBox(holder, record[i], anchors, paint, diagrams);
        if (anchors.length > at) anchors[at].box.dataset.officeMarginAnchor = String(at);
      });
    }
    for (const image of root.querySelectorAll('img')) {
      const src = image.getAttribute('src') || '';
      const uri = imageUri(src);
      if (uri !== src) image.src = uri;
    }
    return { anchors, picturesReady: paint.picturesReady };
  }

  function positionAnchors(root, anchors) {
    // Automatic page breaks clone headers and footers. Recompute each copy
    // relative to its own page once the final heights and margins are known.
    const copies = [];
    for (const box of root.querySelectorAll('[data-office-margin-anchor]')) {
      const source = anchors[box.dataset.officeMarginAnchor];
      if (source && box !== source.box) copies.push({ ...source, box });
    }
    for (const { box, x, y, horizontal, vertical } of [...anchors, ...copies]) {
      const page = box.closest('section.docx');
      const paragraph = box.closest('p');
      if (!page || !paragraph) continue;
      page.style.zIndex = '0';
      const origin = paragraph.getBoundingClientRect();
      const frame = page.getBoundingClientRect();
      const css = getComputedStyle(page);
      if (x === 'page' || x === 'margin') {
        const start = x === 'margin' ? px(css.paddingLeft) : 0;
        const end = x === 'margin' ? px(css.paddingRight) : 0;
        const room = frame.width - start - end - box.offsetWidth;
        const shift = horizontal === 'right' ? room : horizontal === 'center' ? room / 2 : 0;
        box.style.marginLeft = frame.left - origin.left + start + shift + 'px';
      }
      if (y === 'page' || y === 'margin') {
        const start = y === 'margin' ? px(css.paddingTop) : 0;
        const end = y === 'margin' ? px(css.paddingBottom) : 0;
        const room = frame.height - start - end - box.offsetHeight;
        const shift = vertical === 'bottom' ? room : vertical === 'center' ? room / 2 : 0;
        box.style.marginTop = frame.top - origin.top + start + shift + 'px';
      }
    }
  }

  function borderWidths(body, styles) {
    const byId = new Map(all(styles, 'style').map(s => [attribute(s, 'styleId'), s]));
    const widths = new WeakMap();
    for (const table of all(body, 'tbl')) {
      const props = child(table, 'tblPr');
      let border = child(child(props, 'tblBorders'), 'insideH');
      let style = byId.get(attribute(child(props, 'tblStyle'), 'val'));
      const seen = new Set();
      while (!border && style && !seen.has(style) && seen.size < 64) {
        seen.add(style);
        border = child(child(child(style, 'tblPr'), 'tblBorders'), 'insideH');
        style = byId.get(attribute(child(style, 'basedOn'), 'val'));
      }
      if (attribute(border, 'val') === 'single') widths.set(table, Number(attribute(border, 'sz')) / 6);
    }
    return widths;
  }

  // Word specifies horizontal borders in eighths of a point. Browsers round sub-pixel rules up to
  // a device pixel. Subtract only that excess once per cell, without shrinking the visible stroke.
  function borderExcess(cell, xml, widths) {
    if (!cell || cell.childElementCount !== 1 || cell.rowSpan > 1) return 0;
    const edge = child(child(child(xml, 'tcPr'), 'tcBorders'), 'bottom');
    const width = edge ? (attribute(edge, 'val') === 'single' ? Number(attribute(edge, 'sz')) / 6 : 0) :
      widths.get(xml?.closest('tbl'));
    if (!(width > 0 && width < 1)) return 0;
    const actual = px(getComputedStyle(cell).borderBottomWidth);
    return actual > width && actual <= 1 ? actual - width : 0;
  }

  // For tables anchored in the line of text, Word's text wrapping distances are not
  // offsets. Align against the containing text area or the physical sheet (horzAnchor).
  // The table can legitimately protrude into both margins. Keep flow and row splitting.
  function positionTables(root, body) {
    const sources = all(body, 'tbl').filter(t => !t.parentElement?.closest('tbl,txbxContent,del,moveFrom'));
    const tables = root.querySelectorAll('article > table');
    if (sources.length !== tables.length) return;
    const positions = [];
    tables.forEach((table, i) => {
      const props = child(sources[i], 'tblPr');
      const floating = child(props, 'tblpPr');
      const indent = child(props, 'tblInd');
      if (!floating && !indent) return;
      const page = table.closest('section.docx');
      if (!page) return;
      const rtl = child(props, 'bidiVisual');
      const rtlTable = rtl && !off(attribute(rtl, 'val'));
      const area = table.parentElement.getBoundingClientRect();
      const sheet = page.getBoundingClientRect();
      const width = table.getBoundingClientRect().width;
      if (!(area.width > 0 && width > 0 && width < sheet.width * 2)) return;
      let left;
      let gridWidth;
      if (floating) {
        const box = attribute(floating, 'horzAnchor') === 'page' ? sheet : area;
        const align = attribute(floating, 'tblpXSpec');
        const explicit = attribute(floating, 'tblpX');
        const offset = align === 'center' ? (box.width - width) / 2 :
          align === 'right' ? box.width - width : align === 'left' ? 0 :
            explicit != null && !align ? Number(explicit) / 15 : NaN;
        left = box.left - area.left + offset;
      } else {
        const align = attribute(child(props, 'jc'), 'val');
        if (align && align !== 'start' && align !== (rtlTable ? 'right' : 'left')) return;
        if ((attribute(indent, 'type') || 'dxa') !== 'dxa') return;
        let offset = Number(attribute(indent, 'w')) / 15;
        // Legacy auto-fit grids may specify the full text width plus cell padding.
        // Their indent measures the first text position, not the outside rule.
        if (offset === 0 && !rtlTable && attribute(child(props, 'tblW'), 'type') === 'auto' &&
            attribute(child(props, 'tblLayout'), 'type') === 'auto') {
          const grid = child(sources[i], 'tblGrid');
          const columns = Array.from(grid?.children ?? []).filter(c => c.localName === 'gridCol');
          const total = columns.reduce((sum, c) => sum + Number(attribute(c, 'w')), 0) / 15;
          const row = table.rows[0];
          if (row?.cells.length && columns.length && total > area.width) {
            const first = getComputedStyle(row.cells[0]);
            const last = getComputedStyle(row.cells[row.cells.length - 1]);
            const padding = px(first.paddingLeft) + px(last.paddingRight);
            if (padding > 0 && Math.abs(total - area.width - padding) < 1) {
              offset -= px(first.paddingLeft) + px(first.borderLeftWidth) / 2;
              gridWidth = total;
            }
          }
        }
        left = rtlTable ? area.width - width - offset : offset;
      }
      // Leave unsupported positioning intact. Ignore nonsensical offsets off the sheet.
      if (Number.isFinite(left) && left + area.left < sheet.right && area.left + left + width > sheet.left)
        positions.push([table, left, gridWidth]);
    });
    for (const [table, left, gridWidth] of positions) {
      if (gridWidth) table.style.width = gridWidth + 'px';
      table.style.marginLeft = left + 'px';
      table.style.marginRight = '0';
      table.style.cssFloat = 'none';
    }
  }

  function normalizeTables(root, body) {
    const sources = new WeakMap();
    // The browser otherwise auto-fits a single wide run even when Word explicitly
    // fixed the grid. This is especially damaging in nested tables: breaking one
    // row changes the column widths, which reflows rows that have already fitted.
    const elements = name => all(body, name).filter(n => !n.closest('txbxContent,del,moveFrom'));
    const tables = elements('tbl');
    const htmlTables = root.querySelectorAll('article table');
    for (let i = 0; i < htmlTables.length && tables.length === htmlTables.length; i++) {
      const props = child(tables[i], 'tblPr');
      if (attribute(child(props, 'tblLayout'), 'type') !== 'fixed') continue;
      const table = htmlTables[i];
      const grid = child(tables[i], 'tblGrid');
      const widths = Array.from(grid?.children ?? []).filter(c => c.localName === 'gridCol')
        .map(c => Number(attribute(c, 'w')));
      const columns = table.querySelectorAll(':scope > colgroup > col');
      if (!widths.length || widths.length !== columns.length || widths.some(n => !(n > 0))) continue;
      const total = widths.reduce((a, b) => a + b, 0);
      if (total > 144000) continue;
      const preferred = child(props, 'tblW');
      const w = Number(attribute(preferred, 'w'));
      const type = attribute(preferred, 'type');
      const twips = type === 'dxa' && w > 0 && w <= 144000 ? w : total;
      table.style.tableLayout = 'fixed';
      if (type !== 'pct' || !table.style.width.endsWith('%')) table.style.width = twips / 20 + 'pt';
      if (table.closest('td')) table.style.maxWidth = '100%';
      table.style.overflowWrap = 'anywhere';
      columns.forEach((col, j) => { col.style.width = widths[j] * 100 / total + '%'; });
    }
    const cells = elements('tc');
    const html = root.querySelectorAll('article td');
    for (let i = 0; i < html.length; i++) {
      const cell = html[i];
      sources.set(cell, cells[i]);
      const tcPr = child(cells[i], 'tcPr');
      // x2t frequently emits the explicit horizontal lrTb flag. It does not mean vertical-lr.
      const direction = attribute(child(tcPr, 'textDirection'), 'val');
      if (direction === 'lrTb' || direction === 'tb') {
        cell.style.writingMode = 'horizontal-tb';
        cell.style.transform = 'none';
      } else if (['tbRlV', 'tbLrV', 'rlV', 'lrV'].includes(direction)) {
        // In an upright vertical cell, paragraph indents run down the column.
        // Keep canvas glyph positioning individual even for uninterrupted runs.
        const rtl = direction === 'tbRlV' || direction === 'rlV';
        cell.style.writingMode = rtl ? 'vertical-rl' : 'vertical-lr';
        cell.style.textOrientation = 'upright';
        cell.style.letterSpacing = '0.01px';
        for (const p of cell.querySelectorAll(':scope > p')) {
          const style = p.style;
          const before = style.marginTop;
          const after = style.marginBottom;
          style.marginTop = style.marginLeft;
          style.marginBottom = style.marginRight;
          style.marginLeft = rtl ? after : before;
          style.marginRight = rtl ? before : after;
        }
      }
      if (!cell.style.paddingTop) cell.style.paddingTop = '0';
      if (!cell.style.paddingBottom) cell.style.paddingBottom = '0';
      if (!cell.style.paddingLeft) cell.style.paddingLeft = '5.4pt';
      if (!cell.style.paddingRight) cell.style.paddingRight = '5.4pt';
    }
    const rows = elements('tr');
    const domRows = root.querySelectorAll('article tr');
    for (let i = 0; i < domRows.length; i++) {
      const style = child(rows[i], 'trPr');
      const repeat = child(style, 'tblHeader');
      if (repeat && !off(attribute(repeat, 'val'))) domRows[i].dataset.repeatHeader = '1';
      const whole = child(style, 'cantSplit');
      const trHeight = child(style, 'trHeight');
      const exact = attribute(trHeight, 'hRule') === 'exact';
      const pixels = Number(attribute(trHeight, 'val')) / 15;
      if (exact && pixels > 0 && pixels <= 4096 && rows.length === domRows.length)
        domRows[i].dataset.officeExact = String(pixels);
      if (whole && off(attribute(whole, 'val'))) domRows[i].dataset.splitAllowed = '1';
      if ((whole && !off(attribute(whole, 'val'))) || exact)
        domRows[i].dataset.wholeRow = '1';
    }
    return sources;
  }

  // A trailing soft break in Word starts a line for the paragraph mark.
  // HTML ends the last line at <br> and omits that final baseline.
  function endSoftBreaks(root) {
    for (const br of root.querySelectorAll('article > p > span:last-child > br:last-child, article > p > br:last-child')) {
      // The importer can leave an empty text node for a trailing w:t.
      if (br.nextSibling?.textContent ||
          (br.parentElement.localName === 'span' && br.parentElement.nextSibling?.textContent)) continue;
      const mark = document.createElement('span');
      mark.setAttribute('aria-hidden', 'true');
      mark.style.cssText = 'display:inline-block;width:0;height:0';
      br.closest('p').append(mark);
    }
  }

  // An anchor moves its drawing out of the text flow, but the paragraph
  // mark still occupies one line. Raised text has the opposite problem:
  // adding the paragraph's normal descender below every raised run creates
  // blank space that was never requested by the author.
  function alignRunBaselines(root, paragraphs) {
    const changes = [];
    for (const p of root.querySelectorAll('article > p')) {
      if (p.style.minHeight || p.dataset.officeLabel) continue;
      if (p.style.position === 'relative' && p.querySelector('[style*="position: absolute"]')) {
        const source = paragraphs[p.dataset.officeSource];
        // Text in a floating box has its own grid. Its wrapping must not
        // determine the height of an otherwise empty anchor paragraph.
        const mark = child(child(source, 'pPr'), 'rPr');
        const size = Number(attribute(child(mark, 'sz'), 'val'));
        const boxOnly = p.dataset.officeGridAnchor && size >= 1 && size <= 800 && source.querySelector('txbxContent') &&
          !all(source, 't').some(t => !t.closest('txbxContent') && t.textContent.trim());
        const lineHeight = getComputedStyle(p).lineHeight;
        changes.push([p, null, boxOnly ? size / 2 + 'pt' : lineHeight]);
        continue;
      }
      if (!p.style.lineHeight || !p.firstElementChild?.style.verticalAlign || p.childElementCount > 256 ||
          p.className.includes('docx-num-') || p.children.length !== p.childNodes.length) continue;
      const runs = [...p.children];
      const position = runs[0].style.verticalAlign;
      if (!/^[0-9.]+(px|pt)$/.test(position) || !(px(position) > 0) ||
          !runs.every(s => s.localName === 'span' && !s.childElementCount &&
            (!s.textContent || s.style.verticalAlign === position))) continue;
      changes.push([p, runs.map(s => [s, getComputedStyle(s).fontSize])]);
    }
    for (const [p, runs, markHeight] of changes) {
      p.style.minHeight = markHeight || p.style.lineHeight;
      if (!runs) continue;
      for (const [s, em] of runs) {
        s.style.fontSize = em;
        s.style.lineHeight = p.style.lineHeight;
      }
      // Remove only the browser's implicit baseline box. A zero-height
      // strut preserves the default baseline for the shifted runs.
      p.style.fontSize = '0';
      p.style.lineHeight = '0';
    }
  }

  // A CSS table treats a row height as a minimum. Word's exact height
  // instead clips the excess. Keep every paragraph for search and export
  // of source text, and constrain only the visible horizontal cell content.
  function constrainRows(root, sources) {
    const changes = [];
    for (const row of root.querySelectorAll('article tr[data-office-exact]')) {
      const height = Number(row.dataset.officeExact);
      if (row.getBoundingClientRect().height <= height + .5) continue;
      for (const cell of row.cells) {
        if (cell.rowSpan !== 1 || !cell.children.length || cell.querySelector('table')) continue;
        const css = getComputedStyle(cell);
        if (css.writingMode !== 'horizontal-tb') continue;
        const borders = (px(css.borderTopWidth) + px(css.borderBottomWidth)) / 2;
        const room = height - px(css.paddingTop) - px(css.paddingBottom) - borders;
        const properties = child(sources.get(cell), 'tcPr');
        const compact = child(properties, 'hideMark');
        // Retain a multi-paragraph body block as a whole if the source
        // expects the paragraph marks to contribute to the required height.
        if ((!compact || off(attribute(compact, 'val'))) &&
            [...cell.children].filter(p => p.textContent.trim()).length > 1) continue;
        const nowrap = child(properties, 'noWrap');
        changes.push([cell, Math.max(0, room), nowrap && !off(attribute(nowrap, 'val'))]);
      }
    }
    for (const [cell, height, nowrap] of changes) {
      const box = document.createElement('div');
      box.style.maxHeight = height + 'px';
      box.style.overflow = 'hidden';
      if (nowrap) {
        for (const part of cell.querySelectorAll('p, p span:not([data-office-tab])'))
          part.style.whiteSpace = 'pre';
      }
      while (cell.firstChild) box.append(cell.firstChild);
      cell.append(box);
    }
  }

  // A paragraph inherits pagination flags from the nearest style, followed by document defaults.
  // In particular, a missing w:widowControl keeps the first and last two lines together.
  function paragraphStyle(styles) {
    const byId = new Map();
    let normal = null;
    const defaults = child(all(styles, 'pPrDefault')[0], 'pPr');
    const runDefaults = child(all(styles, 'rPrDefault')[0], 'rPr');
    for (const style of all(styles, 'style')) {
      if (attribute(style, 'type') !== 'paragraph') continue;
      byId.set(attribute(style, 'styleId'), style);
      if (attribute(style, 'default') && !off(attribute(style, 'default'))) normal = style;
    }
    const cache = new Map();
    return properties => {
      const id = attribute(child(properties, 'pStyle'), 'val');
      if (!cache.has(id)) {
        const paragraphs = [], runs = [];
        const seen = new Set();
        let item = byId.get(id) ?? normal;
        while (item && !seen.has(item) && seen.size < 64) {
          seen.add(item);
          paragraphs.push(child(item, 'pPr'));
          runs.push(child(item, 'rPr'));
          item = byId.get(attribute(child(item, 'basedOn'), 'val'));
        }
        paragraphs.push(defaults);
        runs.push(runDefaults);
        cache.set(id, { paragraphs, runs });
      }
      const { paragraphs, runs } = cache.get(id);
      const property = (direct, chain) => (name, key) => {
        for (let i = -1; i < chain.length; i++) {
          const value = child(i < 0 ? direct : chain[i], name);
          if (value && (!key || attribute(value, key) != null)) return value;
        }
        return undefined;
      };
      const inherited = property(properties, paragraphs);
      inherited.run = property(child(properties, 'rPr'), runs);
      inherited.text = property(null, runs);
      return inherited;
    };
  }

  // Preserve the declared or embedded Office face first. Mobile WebViews can fall back to
  // installed system fonts with similar roles without packaging or downloading font files.
  function fontStack(family) {
    if (!family || /(?:^|,\s*)(?:serif|sans-serif|monospace|system-ui)\s*$/i.test(family)) return family;
    const primary = family.split(',')[0];
    if (/angsana|cordia|leelawadee|browallia|sarabun|tahoma thai/i.test(primary))
      return family + ', Leelawadee, "Leelawadee UI", "Noto Sans Thai", Tahoma, sans-serif';
    if (/cambria math|mathjax|stix/i.test(primary)) return family + ', "STIX Two Math", "Noto Sans Math", math, serif';
    if (/consolas|courier|monaco|lucida console|等距/i.test(primary)) return family + ', "Roboto Mono", "Noto Sans Mono", monospace';
    if (/cambria|times|garamond|georgia|constantia|simsun|songti|mingliu|宋体|宋體|楷体|明体|明朝|仿宋|serif/i.test(primary)) {
      return family + ', Caladea, "Liberation Serif", "Noto Serif", "Noto Serif CJK SC", "Source Han Serif SC", serif';
    }
    const compatible = /calibri/i.test(primary) ? ', Carlito' : /arial/i.test(primary) ? ', Arimo, "Liberation Sans"' : '';
    return family + compatible + ', Roboto, "HarmonyOS Sans", "Noto Sans", "Noto Sans CJK SC", "HarmonyOS Sans SC", sans-serif';
  }

  function applyFontStacks(root) {
    // Resolve theme variables in the mounted document. Batch reads before writes to avoid a
    // layout pass per run. Inline stacks survive both pagination clones and canvas snapshots.
    const cache = new Map(), values = [];
    for (const node of root.querySelectorAll('section.docx, p, span, li, sup, sub, a')) {
      const current = getComputedStyle(node).fontFamily;
      if (!cache.has(current)) cache.set(current, fontStack(current));
      const family = cache.get(current);
      if (family && family !== current) values.push([node, family]);
    }
    for (const [node, family] of values) node.style.fontFamily = family;
  }

  // The preview library implements list markers using CSS counters. Once a page is drawn
  // in isolation those counters restart and are absent from innerText. Resolve supported
  // number formats in document order, before splitting long lists into separate pages.
  function numberLists(root, numbering) {
    if (!numbering) return;
    const val = (node, name) => attribute(child(node, name), 'val');
    const definitions = new Map(all(numbering, 'abstractNum').map(node => [attribute(node, 'abstractNumId'), node]));
    const lists = new Map();
    for (const item of all(numbering, 'num')) {
      const abstract = definitions.get(val(item, 'abstractNumId'));
      if (!abstract) continue;
      const levels = [];
      const overrides = new Map(all(item, 'lvlOverride').map(node => [attribute(node, 'ilvl'), node]));
      for (const level of all(abstract, 'lvl')) {
        const id = attribute(level, 'ilvl');
        if (!/^[0-8]$/.test(id)) continue;
        const override = overrides.get(id);
        const source = child(override, 'lvl') || level;
        const start = Number(val(override, 'startOverride') ?? val(source, 'start') ?? 1);
        levels[Number(id)] = {
          format: val(source, 'numFmt') || 'decimal', pattern: val(source, 'lvlText') || '',
          suffix: val(source, 'suff') || 'tab', start,
          restart: Number(val(source, 'lvlRestart') ?? id),
          legal: !!child(source, 'isLgl') && !off(val(source, 'isLgl'))
        };
      }
      lists.set(attribute(item, 'numId'), { levels, counters: [] });
    }
    const changes = [];
    for (const p of root.querySelectorAll('article p[class*="docx-num-"],article [data-office-number]')) {
      if (p.dataset.officeContinuation) continue;
      const match = p.dataset.officeNumber ? /^(\d+)-([0-8])$/.exec(p.dataset.officeNumber) :
        /(?:^|\s)docx-num-(\d+)-([0-8])(?:$|\s)/.exec(p.className);
      const list = match && lists.get(match[1]);
      const depth = match && Number(match[2]);
      const level = list?.levels[depth];
      if (!level) continue;
      const { counters, levels } = list;
      counters[depth] = (counters[depth] ?? (level.start - 1)) + 1;
      for (let i = depth + 1; i < levels.length; i++) {
        if (levels[i]?.restart > depth) counters[i] = undefined;
      }
      if (!/%[1-9]/.test(level.pattern) || level.pattern.length > 128) continue;
      let valid = true;
      const label = level.pattern.replace(/%([1-9])/g, (_, key) => {
        const k = Number(key) - 1;
        const fmt = levels[k];
        const value = fmt && officeContent.numeral(counters[k] ?? fmt.start, level.legal ? 'decimal' : fmt.format);
        if (!value) valid = false;
        return value || '';
      });
      if (!valid || !label) continue;
      const pseudo = getComputedStyle(p, '::before');
      const indent = parseFloat(getComputedStyle(p).textIndent);
      const marker = document.createElement('span');
      marker.textContent = label + (level.suffix === 'nothing' ? '' : ' ');
      marker.style.whiteSpace = 'pre';
      marker.style.fontFamily = pseudo.fontFamily;
      marker.style.fontSize = pseudo.fontSize;
      marker.style.color = pseudo.color;
      if (level.suffix === 'tab' && indent < 0) {
        marker.style.display = 'inline-block';
        marker.style.minWidth = -indent + 'px';
        marker.style.textIndent = '0';
      }
      changes.push([p, marker]);
    }
    if (!changes.length && !root.querySelector('[data-office-continuation]')) return;
    const styles = document.createElement('style');
    styles.textContent = 'section.docx article p[data-office-continuation] { list-style: none; }' +
      'section.docx article p:is([data-office-label],[data-office-continuation])::before { content: none !important; }';
    root.append(styles);
    for (const [paragraph, marker] of changes) {
      paragraph.dataset.officeLabel = '1';
      paragraph.style.listStyleType = 'none';
      paragraph.prepend(marker);
    }
  }

  // CSS balances the final two columns by default. The last section of a Word document
  // normally fills the first column to the bottom margin before flowing to the next one.
  function flowLastColumns(page) {
    const article = page.querySelector(':scope > article:last-of-type');
    if (!article || !(Number(getComputedStyle(article).columnCount) > 1)) return;
    const style = getComputedStyle(page);
    const footer = page.querySelector(':scope > footer');
    const foot = footer ? Math.max(0, footer.offsetHeight + px(getComputedStyle(footer).marginBottom)) : 0;
    const bottom = page.getBoundingClientRect().top + px(style.minHeight) - px(style.paddingBottom) - foot;
    const available = bottom - article.getBoundingClientRect().top;
    if (available <= 0) return;
    const original = article.style.cssText;
    article.style.columnFill = 'auto';
    article.style.height = available + 'px';
    // Preserve our existing paginated flow if the content would create an off-page column.
    if (article.scrollWidth > article.clientWidth + 2 || article.scrollHeight > article.clientHeight + 2) {
      article.style.cssText = original;
    }
  }

  // Convert actual w:tab nodes in the preview model into measurable placeholders.
  // A literal em space in the content must not gain tab behaviour. docx-preview's
  // experimental tabs run on a delayed timer, after the first raster has been returned.
  function markTabs(model, styles) {
    const paragraphs = model.stylesPart?.styles?.filter(style => style.target === 'p') || [];
    const normal = paragraphs.find(style => style.isDefault);
    const byId = new Map(paragraphs.map(style => [style.id, style]));
    const defaults = child(child(all(styles, 'pPrDefault')[0], 'pPr'), 'tabs');
    const base = all(defaults, 'tab').map(tab => ({
      style: attribute(tab, 'val'), position: Number(attribute(tab, 'pos')) / 20 + 'pt', leader: attribute(tab, 'leader')
    }));
    // Paragraph tabs are additive. A clear entry removes the inherited stop at exactly that position.
    // https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.tabs
    const stops = new Map(), sets = [];
    function stopsFor(p) {
      if (stops.has(p)) return stops.get(p);
      const seen = new Set(), levels = [p.tabs];
      let style = byId.get(p.styleName) || normal;
      while (style && !seen.has(style) && seen.size < 64) {
        seen.add(style);
        levels.push(style.paragraphProps?.tabs);
        style = byId.get(style.basedOn);
      }
      levels.push(base);
      const merged = new Map();
      for (const level of levels.reverse()) {
        for (const entry of level ?? []) {
          const pos = parseFloat(entry.position) * (String(entry.position).endsWith('px') ? 1 : 4 / 3);
          if (!Number.isFinite(pos) || Math.abs(pos) > 4096) continue;
          if (entry.style === 'clear') merged.delete(pos);
          else if (entry.style !== 'bar') merged.set(pos, { pos, style: entry.style, leader: entry.leader });
        }
      }
      const index = sets.length;
      sets.push([...merged.values()].sort((a, b) => a.pos - b.pos));
      stops.set(p, index);
      return index;
    }
    // Bound per-paragraph measurements and keep the original preview fallback for
    // excessive tabs. Ordinary spaces and tabs above the limit remain visible.
    let available = 32768;
    const counts = new WeakMap();
    function visit(node, p) {
      if (!node?.children) return;
      if (node.type === 'paragraph') p = node;
      for (const [i, item] of node.children.entries()) {
        if (p && item.type === 'tab' && available > 0 && (counts.get(p) ?? 0) < 128) {
          available--;
          counts.set(p, (counts.get(p) ?? 0) + 1);
          node.children[i] = { type: 'run', children: [{ type: 'text', text: '\t' }], cssStyle: {
            '$data-office-tab': String(stopsFor(p)), display: 'inline-block', width: '0', whiteSpace: 'pre',
            fontSize: '0', lineHeight: '0', textIndent: '0', height: '0', 'min-height': '0', overflow: 'hidden'
          } };
        } else visit(item, p);
      }
    }
    visit(model.documentPart.body);
    for (const part of model.parts) {
      if (part.rootElement) visit(part.rootElement);
      for (const note of part.notes ?? []) visit(note);
    }
    return sets;
  }

  // Some East Asian documents request half/full-width balancing. In the desktop
  // references each space in a consecutive gap advances by half an em, while single
  // word separators keep their normal proportional width. Preserve the text itself.
  // https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.balancesinglebytedoublebytewidth
  function balanceSpaces(root, settings) {
    const option = all(settings, 'balanceSingleByteDoubleByteWidth')[0];
    if (!option || off(attribute(option, 'val'))) return;
    const walk = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
    const texts = [];
    while (walk.nextNode()) {
      const node = walk.currentNode;
      if (node.data.includes('  ') && node.parentElement?.closest('p') && !node.parentElement.closest('svg')) texts.push(node);
    }
    let budget = 32768;
    for (const node of texts) {
      const fragment = document.createDocumentFragment();
      let cursor = 0;
      for (const match of node.data.matchAll(/ {2,64}/g)) {
        if (!budget--) return;
        const span = document.createElement('span');
        span.textContent = match[0];
        Object.assign(span.style, { display: 'inline-block', width: match[0].length / 2 + 'em',
          height: '0', overflow: 'hidden', whiteSpace: 'pre', textIndent: '0', fontSize: 'inherit' });
        fragment.append(node.data.slice(cursor, match.index), span);
        cursor = match.index + match[0].length;
      }
      fragment.append(node.data.slice(cursor));
      node.replaceWith(fragment);
    }
  }

  function tabFields(p, decimal) {
    const fields = [];
    const walk = document.createTreeWalker(p, NodeFilter.SHOW_TEXT | NodeFilter.SHOW_ELEMENT);
    let field;
    while (walk.nextNode()) {
      const node = walk.currentNode;
      const tab = node.nodeType === Node.ELEMENT_NODE && node.hasAttribute('data-office-tab');
      if (tab || node.nodeName === 'BR') {
        if (field) field.range.setEndBefore(node);
        field = null;
        if (tab) {
          const range = document.createRange();
          range.selectNodeContents(p);
          range.setStartAfter(node);
          fields.push(field = { tab: node, range });
        }
      } else if (field && !field.beforeDecimal && node.nodeType === Node.TEXT_NODE) {
        const point = node.data.indexOf(decimal);
        if (point >= 0) {
          field.beforeDecimal = field.range.cloneRange();
          field.beforeDecimal.setEnd(node, point);
        }
      }
    }
    return fields;
  }

  function alignTabs(root, sets, settings) {
    if (!sets.length) return;
    const interval = Number(attribute(all(settings, 'defaultTabStop')[0], 'val')) / 15;
    const gap = interval > 0 && interval <= 4096 ? interval : 48;
    const decimal = attribute(all(settings, 'decimalSymbol')[0], 'val') || '.';
    // Legacy forms may intentionally use the default tab sequence between
    // the first line origin and a hanging indent.
    const noTabHangInd = all(settings, 'noTabHangInd')[0];
    const implicitStop = !noTabHangInd || off(attribute(noTabHangInd, 'val'));
    const borders = { dot: '1.5px dotted', hyphen: '1px dashed', underscore: '1px solid',
      heavy: '2px solid', middleDot: '1.5px dotted' };
    const paragraphs = new Set(Array.from(root.querySelectorAll('[data-office-tab]'), tab => tab.closest('p')));
    let rows = [];
    for (const p of paragraphs) {
      if (!p) continue;
      const style = getComputedStyle(p);
      const rtl = style.direction === 'rtl';
      const margin = px(rtl ? style.marginRight : style.marginLeft);
      const indent = px(style.textIndent);
      rows.push({ p, fields: tabFields(p, decimal), rtl, margin, indent });
    }
    // Measure each column as a batch after the previous one has been placed. This handles
    // formatted runs, repeated tabs and line breaks without a forced reflow per paragraph.
    for (let col = 0; rows.length; col++) {
      const changes = [];
      for (const { p, fields, rtl, margin, indent } of rows) {
        const { tab, range, beforeDecimal } = fields[col];
        const line = p.getBoundingClientRect(), rect = tab.getBoundingClientRect();
        const cursor = margin + (rtl ? line.right - rect.right : rect.left - line.left);
        let stop = sets[Number(tab.dataset.officeTab)].find(stop => stop.pos > cursor + .25);
        if (implicitStop && indent < 0 && cursor < margin - .25 && (!stop || margin < stop.pos)) stop = { pos: margin };
        const pos = stop?.pos ?? (Math.floor((cursor + .25) / gap) + 1) * gap;
        const kind = stop?.style;
        let adjust = 0;
        if (kind === 'decimal') adjust = (beforeDecimal ?? range).getBoundingClientRect().width;
        else if (kind === 'center') adjust = range.getBoundingClientRect().width / 2;
        else if (kind === 'end' || kind === (rtl ? 'left' : 'right')) adjust = range.getBoundingClientRect().width;
        const width = Math.max(0, Math.min(line.width + margin - cursor, pos - cursor - adjust));
        changes.push([tab, width, stop?.leader]);
      }
      for (const [tab, width, leader] of changes) {
        tab.style.width = width + 'px';
        if (borders[leader]) {
          tab.style.borderBottom = borders[leader] + ' currentColor';
          tab.style.verticalAlign = leader === 'middleDot' ? '0.35rem' : '1px';
        }
      }
      rows = rows.filter(row => row.fields.length > col + 1);
    }
  }

  // Office themes frequently leave a:ea empty and provide a face for each script
  // in a:font instead. Selecting the browser's UI face changes both widths and
  // line ascent in multilingual tables. Keep the fallback stack for missing faces.
  function themeFonts(theme, settings, styles) {
    const language = attribute(all(settings, 'themeFontLang')[0], 'eastAsia') ||
      attribute(child(child(all(styles, 'rPrDefault')[0], 'rPr'), 'lang'), 'eastAsia') || '';
    if (!theme) return () => '';
    const names = new Map();
    const complexLanguage = attribute(all(settings, 'themeFontLang')[0], 'bidi');
    for (const variant of ['major', 'minor']) {
      const scheme = all(theme, variant + 'Font')[0];
      if (!scheme) continue;
      const faces = new Map();
      for (const item of all(scheme, 'font'))
        faces.set(item.getAttribute('script'), item.getAttribute('typeface'));
      const cs = child(scheme, 'cs')?.getAttribute('typeface');
      names.set(variant + 'Bidi', lang => {
        const key = (lang || complexLanguage || '').toLowerCase().split(/[-_]/)[0];
        const script = { ar: 'Arab', fa: 'Arab', ur: 'Arab', he: 'Hebr', yi: 'Hebr', th: 'Thai', lo: 'Laoo',
          hi: 'Deva', mr: 'Deva', ne: 'Deva', bn: 'Beng', my: 'Mymr', km: 'Khmr', ta: 'Taml', te: 'Telu' };
        return cs || faces.get(script[key]);
      });
      const ea = child(scheme, 'ea')?.getAttribute('typeface');
      names.set(variant + 'EastAsia', lang => ea || faces.get(/^ja/i.test(lang) ? 'Jpan' :
        /^ko/i.test(lang) ? 'Hang' : /^zh[-_](?:Hant|HK|TW|MO)/i.test(lang) ? 'Hant' :
          /^zh/i.test(lang) ? 'Hans' : ''));
    }
    return (properties, run, complexTheme) => {
      const fonts = child(properties, 'rFonts');
      const token = complexTheme || attribute(fonts, 'eastAsiaTheme') || attribute(fonts, 'asciiTheme');
      if (!names.has(token)) return '';
      if (!complexTheme && attribute(fonts, 'asciiTheme') !== token &&
          (attribute(fonts, 'ascii') || attribute(fonts, 'asciiTheme')) && !eastAsian.test(run.textContent)) return '';
      const lang = child(properties, 'lang');
      const face = names.get(token)(token.endsWith('Bidi') ? attribute(lang, 'bidi') :
        attribute(lang, 'eastAsia') || language);
      return face && face.length < 128 && /^[\p{L}\p{N} _.-]+$/u.test(face) ? '"' + face + '"' : '';
    };
  }

  // The preview parser skips ruby inside a text run. Insert inert run placeholders
  // in model order, including a base surrounded by ordinary text or page breaks.
  // Refuse ambiguous mixed fields, leaving the parser's original text untouched.
  function bindRuby(run, source, readings) {
    if (!child(source, 'ruby')) return;
    const items = Array.from(source.children).filter(node => node.localName !== 'rPr');
    if (!items.every(node => ['ruby', 't', 'br', 'tab', 'lastRenderedPageBreak', 'noBreakHyphen'].includes(node.localName)) ||
        items.filter(node => node.localName !== 'ruby').length !== run.children.length) return;
    let i = 0;
    run.children = items.map(node => {
      if (node.localName !== 'ruby') return run.children[i++];
      const base = child(node, 'rubyBase');
      const fallback = all(base, 't').filter(t => !t.closest('del,moveFrom')).map(t => t.textContent).join('');
      const slot = { type: 'run', cssStyle: {}, children: [] };
      if (readings.length < 16384 && base) {
        slot.cssStyle['$data-office-reading'] = String(readings.length);
        readings.push(node);
      } else if (fallback) slot.children.push({ type: 'text', text: fallback });
      return slot;
    });
  }

  // Word stores complex-script fonts independently of the Latin/East Asian
  // face. A paragraph style specifying Latin only must not mask the inherited cs.
  function complexRunStyle(styles, themeFont) {
    const base = child(all(styles, 'rPrDefault')[0], 'rPr');
    const byId = new Map(all(styles, 'style').map(item => [attribute(item, 'styleId'), item]));
    const parents = new Map();
    function lineage(id) {
      if (parents.has(id)) return parents.get(id);
      const chain = [], seen = new Set();
      let item = byId.get(id);
      while (item && !seen.has(item) && chain.length < 64) {
        seen.add(item);
        chain.push(child(item, 'rPr'));
        item = byId.get(attribute(child(item, 'basedOn'), 'val'));
      }
      parents.set(id, chain);
      return chain;
    }
    return (run, node, props, paragraphId) => {
      const rtl = child(props, 'rtl');
      const cs = child(props, 'cs');
      if (!(rtl && !off(attribute(rtl, 'val'))) && !(cs && !off(attribute(cs, 'val'))) &&
          !/[\p{Script=Arabic}\p{Script=Hebrew}]/u.test(node.textContent)) return;
      const chain = [props, ...lineage(attribute(child(props, 'rStyle'), 'val')), ...lineage(paragraphId), base];
      const css = run.cssStyle ??= {};
      for (const item of chain) {
        const font = child(item, 'rFonts');
        if (!font) continue;
        const token = attribute(font, 'cstheme') || attribute(font, 'csTheme');
        if (token) {
          const name = themeFont(props, node, token);
          if (name) css['font-family'] = name;
          break;
        }
        const face = attribute(font, 'cs');
        if (face) {
          if (face.length < 128 && /^[\p{L}\p{N} _.-]+$/u.test(face)) css['font-family'] = '"' + face + '"';
          break;
        }
      }
      for (const item of chain) {
        const size = Number(attribute(child(item, 'szCs'), 'val'));
        if (size >= 1 && size <= 800) {
          css['font-size'] = size / 2 + 'pt';
          break;
        }
        if (child(item, 'sz')) break;
      }
      if (rtl && !off(attribute(rtl, 'val'))) {
        css.direction = 'rtl';
        css.unicodeBidi = 'embed';
      }
    };
  }

  // Bind the source before breaking the render model. A single Word paragraph can
  // produce multiple DOM paragraphs, and VML may contain a second, hidden text box.
  function bindParagraphs(model, body, themeFont, allowCached, readings, styles, resolveStyle, chineseGrid) {
    const xml = all(body, 'p').filter(p => !p.closest('txbxContent,del,moveFrom'));
    const blocks = [];
    function visit(node) {
      // Some converted DOC borders already have a leading # before parsing.
      // A doubled prefix makes the browser discard the entire border rule.
      if (node.type === 'cell' && node.cssStyle) {
        for (const key of ['border-top', 'border-right', 'border-bottom', 'border-left'])
          if (typeof node.cssStyle[key] === 'string') node.cssStyle[key] = node.cssStyle[key].replace(/##([0-9a-f]{6})$/i, '#$1');
      }
      if (node.type === 'paragraph') blocks.push(node);
      else if (node.type !== 'run' && node.children) node.children.forEach(visit);
    }
    visit(model);
    if (blocks.length !== xml.length) return xml;
    const normal = all(styles, 'style').find(s => attribute(s, 'type') === 'paragraph' &&
      attribute(s, 'default') && !off(attribute(s, 'default')));
    const paragraphId = attribute(normal, 'styleId');
    const hasNormalFont = !!child(child(normal, 'rPr'), 'rFonts');
    const complexStyle = complexRunStyle(styles, themeFont);
    let section = 0;
    blocks.forEach((block, index) => {
      const source = xml[index];
      const style = block.cssStyle ??= {};
      style['$data-office-source'] = String(index);
      style['$data-office-section'] = String(section);
      if (child(child(source, 'pPr'), 'sectPr')) section++;
      const pPr = child(source, 'pPr');
      const bidi = child(pPr, 'bidi');
      if (bidi && !off(attribute(bidi, 'val'))) {
        const align = attribute(child(pPr, 'jc'), 'val');
        if (align === 'left' || align === 'right') style['text-align'] = align === 'left' ? 'start' : 'end';
        const ind = child(pPr, 'ind');
        // Newer docx-preview versions already use margin-inline on both
        // writing directions. Physical zeroes would override those indents.
        if (ind && (style['margin-left'] || style['margin-right']) &&
            !attribute(ind, 'start') && !attribute(ind, 'end')) {
          const right = style['margin-right'] || '0';
          style['margin-right'] = style['margin-left'] || '0';
          style['margin-left'] = right;
        }
      }
      const inTable = !!source.closest('tc');
      // Unstyled runs otherwise fall back to docDefaults. In tables preserve the
      // existing table style unless the normal paragraph declares a font.
      if (!block.styleName && paragraphId && (!inTable || hasNormalFont)) block.styleName = paragraphId;
      const runs = block.children.filter(c => c.type === 'run');
      const original = Array.from(source.children).filter(c => c.localName === 'r');
      if (runs.length !== original.length) return;
      if (runs.some(run => run.fieldRun)) officeWordText.bindOverstrikes(original, runs, readings);
      const font = resolveStyle(pPr).text;
      const inherited = font('rFonts');
      const latinFace = attribute(font('rFonts', 'ascii'), 'ascii');
      const eastFace = attribute(font('rFonts', 'eastAsia'), 'eastAsia');
      const safeFace = name => name && name.length < 128 && /^[\p{L}\p{N} _.-]+$/u.test(name);
      const hasLatin = item => ['ascii', 'asciiTheme', 'hAnsi', 'hAnsiTheme'].some(key => attribute(item, key));
      runs.forEach((run, i) => {
        const properties = child(original[i], 'rPr');
        bindRuby(run, original[i], readings);
        const direct = child(properties, 'rFonts');
        // A style may override only the East Asian face. Its family must
        // not replace the inherited Latin face in an English paragraph.
        // Preserve explicit run fonts, character styles and mixed scripts.
        const latin = attribute(direct, 'eastAsia') ? direct : inherited;
        const useLatin = safeFace(latinFace) &&
          !child(properties, 'rStyle') && !hasLatin(direct) && attribute(latin, 'eastAsia') && !hasLatin(latin) &&
          original[i].textContent && !/[^\p{Script=Latin}\p{Script=Common}\p{Script=Inherited}]/u.test(original[i].textContent);
        let face = useLatin ? '"' + latinFace + '"' : themeFont(properties, original[i]);
        const east = attribute(direct, 'eastAsia') || eastFace;
        const western = attribute(direct, 'ascii') || attribute(direct, 'hAnsi') || latinFace;
        const content = original[i].textContent;
        if (!face && chineseGrid && songFace(east) && /\p{Script=Han}/u.test(content) && !child(properties, 'rStyle')) {
          // The Latin face does not carry CJK glyphs in many Word files.
          // Keep the authored East Asian face available before the UI font.
          face = '"' + east + '"';
          if (/\p{Script=Latin}/u.test(content) && safeFace(western) && western !== east)
            face = '"' + western + '", ' + face + ', serif';
        }
        if (face) (run.cssStyle ??= {})['font-family'] = face;
        complexStyle(run, original[i], properties, block.styleName);
        if (inTable) {
          if (allowCached && child(original[i], 'lastRenderedPageBreak') &&
              Array.from(original[i].children).find(c => c.localName !== 'rPr')?.localName === 'lastRenderedPageBreak')
            (run.cssStyle ??= {})['$data-office-page-start'] = '1';
          return;
        }
        const spacing = Number(attribute(child(properties, 'spacing'), 'val'));
        if (spacing && Math.abs(spacing) <= 1440) (run.cssStyle ??= {}).letterSpacing = spacing / 15 + 'px';
        if (off(attribute(child(properties, 'snapToGrid'), 'val')))
          (run.cssStyle ??= {})['$data-office-free-run'] = '1';
      });
    });
    return xml;
  }

  // Word table cells accumulate the line gap of a replacement font over many
  // rows. Keep known single-line metrics when the substitute is taller, and
  // leave author-set line heights, grid spacing and drawing runs alone.
  function tableFontMetrics() {
    const context = document.createElement('canvas').getContext('2d');
    const widths = new Map();
    const thaiLetters = Array.from({ length: 46 }, (_, i) => String.fromCharCode(0xe01 + i)).join('');
    return (run, css) => {
      const declared = run.style.fontFamily || css.fontFamily;
      const face = declared.split(',')[0].trim().replace(/["']/g, '').toLowerCase();
      const thai = face === 'leelawadee';
      if (!thai && face !== 'times new roman' && face !== 'century') return null;
      // Source WinAscent + WinDescent, divided by unitsPerEm.
      const height = face === 'times new roman' ? 1.107 : thai ? 1.196 : 1.202;
      const text = run.textContent;
      if (face !== 'century' && eastAsian.test(text)) return null;
      if (face === 'century' || css.letterSpacing !== 'normal' ||
        !(thai ? /\p{Script=Thai}/u : /\p{Script=Latin}/u).test(text)) return { height };
      const key = face + '/' + css.fontStyle + '/' + css.fontWeight + '/' + css.fontFamily;
      if (!widths.has(key)) {
        // Average advance in em of the source face's alphabet. No per-document
        // measurements. Limit tracking so a very different face stays legible.
        const bold = Number(css.fontWeight) >= 600;
        const target = thai ? (bold ? .682 : .596) : (bold ? .489 : .459);
        const probe = thai ? thaiLetters : 'abcdefghijklmnopqrstuvwxyz';
        context.font = css.fontStyle + ' ' + css.fontWeight + ' 128px ' + css.fontFamily;
        const width = context.measureText(probe).width / (128 * probe.length);
        widths.set(key, width > target + .01 ? Math.max(-.065, target - width) : 0);
      }
      return { height, spacing: widths.get(key) * px(css.fontSize) };
    };
  }

  // Older CJK fonts may lack contextual half-width punctuation (chws).
  // Keep glyphs intact and remove only the unused advance between marks.
  function compactTableMarks(root, settings) {
    const mode = attribute(all(settings, 'characterSpacingControl')[0], 'val');
    if (mode !== 'compressPunctuation' && mode !== 'compressPunctuationAndJapaneseKana') return;
    const g = document.createElement('canvas').getContext('2d');
    const edits = [];
    let budget = 4096;
    const mark = /[）】〕〉》」』、。，．](?=[）】〕〉》」』、。，．])/g;
    scan: for (const run of root.querySelectorAll('article td p > span')) {
      const node = run.firstChild;
      if (!node || node.nodeType !== 3 || node.nextSibling || node.data.search(mark) < 0) continue;
      const css = getComputedStyle(run);
      if (css.writingMode !== 'horizontal-tb' || css.direction === 'rtl' || css.letterSpacing !== 'normal') continue;
      const em = px(css.fontSize);
      if (!(em > 0)) continue;
      // Probe at the output size. Contextual alternates can switch at small sizes.
      g.font = css.fontStyle + ' ' + css.fontWeight + ' ' + css.fontSize + ' ' + css.fontFamily;
      for (const { index } of node.data.matchAll(mark)) {
        if (!budget--) break scan;
        const a = g.measureText(node.data[index]), b = g.measureText(node.data[index + 1]);
        const pair = g.measureText(node.data.slice(index, index + 2)).width;
        const gap = a.width - a.actualBoundingBoxRight - b.actualBoundingBoxLeft;
        const trim = Math.min(.5, gap / em - .10);
        if (pair >= em * 1.95 && trim >= .125) edits.push([node, index, trim]);
      }
    }
    for (const [node, index, trim] of edits.reverse()) {
      node.splitText(index + 1);
      const glyph = node.splitText(index);
      const span = document.createElement('span');
      span.style.font = 'inherit';
      span.style.letterSpacing = -trim + 'em';
      glyph.before(span);
      span.append(glyph);
    }
  }

  function fontHeight() {
    const context = document.createElement('canvas').getContext('2d');
    const ratios = new Map();
    return family => {
      if (!ratios.has(family)) {
        // Use a large em to avoid accumulating integer-pixel rounding from a CSS line box per row.
        context.font = '256px ' + family;
        const metrics = context.measureText('Mg');
        const ratio = (metrics.fontBoundingBoxAscent + metrics.fontBoundingBoxDescent) / 256;
        ratios.set(family, ratio >= 0.8 && ratio <= 2 ? ratio : 1.15);
      }
      return ratios.get(family);
    };
  }

  const eastAsian = /[\p{Script=Han}\p{Script=Hiragana}\p{Script=Katakana}\p{Script=Hangul}\p{Script=Bopomofo}]/u;
  const songFace = name => /^(?:n?simsun|宋体|宋體|新宋体|新宋體)$/i.test(name?.normalize('NFKC') ?? '');

  // Older Office files may assign a Western typeface to East Asian runs. The
  // font signature supplies its supported code pages. Use script-appropriate
  // local fallback faces only when this metadata confirms a mismatch.
  // https://learn.microsoft.com/en-us/typography/opentype/spec/os2#ulcodepagerange1
  async function legacyEastAsianFaces(zip, settings, styles) {
    const mode = all(settings, 'compatSetting').find(s => attribute(s, 'name') === 'compatibilityMode');
    const version = Number(attribute(mode, 'val'));
    const balance = all(settings, 'balanceSingleByteDoubleByteWidth')[0];
    if (!(version > 0 && version <= 12 && balance && !off(attribute(balance, 'val')))) return;
    const normal = all(styles, 'style').find(s => attribute(s, 'type') === 'paragraph' &&
      attribute(s, 'default') && !off(attribute(s, 'default')));
    const defaults = child(all(styles, 'rPrDefault')[0], 'rPr');
    const lang = props => attribute(child(props, 'lang'), 'eastAsia');
    const language = lang(child(normal, 'rPr')) || lang(defaults);
    const table = await officeContent.read(zip, 'word/fontTable.xml');
    const signatures = new Map();
    for (const font of all(table, 'font')) {
      const name = attribute(font, 'name');
      const mask = attribute(child(font, 'sig'), 'csb0');
      if (name && /^[a-f0-9]{8}$/i.test(mask)) signatures.set(name.toLowerCase(), parseInt(mask, 16));
    }
    if (!signatures.size) return;
    return (family, source) => {
      const mask = signatures.get(family.split(',')[0].trim().replace(/["']/g, '').toLowerCase());
      if (!mask) return;
      const locale = all(source, 'lang').map(item => attribute(item, 'eastAsia')).find(Boolean) || language || '';
      const profile = /^zh[-_](?:Hant|HK|TW|MO)/i.test(locale) ? [20, 'MingLiU, "Noto Serif CJK TC"'] :
        /^zh[-_](?:Hans|CN|SG)/i.test(locale) ? [18, '"Microsoft YaHei", "Noto Sans CJK SC"'] :
          /^ja/i.test(locale) ? [17, '"MS Mincho", "Noto Serif CJK JP"'] :
            /^ko/i.test(locale) ? [19, 'Batang, "Noto Serif CJK KR"'] : null;
      if (!profile || mask & (1 << profile[0])) return;
      return profile[1];
    };
  }

  // Word's automatic spacing uses the document grid where requested. CSS's unitless line
  // spacing is relative to the font size instead, progressively moving the text upwards.
  function applyGrid(root, body, settings, styles, sources, paragraphs, fallback, resolveStyle, chineseGrid) {
    const borders = borderWidths(body, styles);
    const lineRatio = fontHeight();
    const tableMetric = tableFontMetrics();
    const sections = all(body, 'sectPr');
    const tableFlag = all(settings, 'adjustLineHeightInTable')[0];
    const adjustTable = tableFlag && !off(attribute(tableFlag, 'val'));
    const balance = all(settings, 'balanceSingleByteDoubleByteWidth')[0];
    const balanced = balance && !off(attribute(balance, 'val'));
    const oldBreaks = all(settings, 'useWord97LineBreakRules')[0];
    const legacyGrid = balanced && oldBreaks && !off(attribute(oldBreaks, 'val'));
    const changes = [];
    let pageIndex = 0;
    let paragraphIndex = 0;
    const letters = [];
    const indents = [];
    const margins = [];
    const normal = all(styles, 'style').find(s => attribute(s, 'type') === 'paragraph' &&
      ((attribute(s, 'default') && !off(attribute(s, 'default'))) || attribute(s, 'styleId') === 'Normal'));
    const defaultSize = child(child(all(styles, 'rPrDefault')[0], 'rPr'), 'sz');
    const normalSize = Number(attribute(child(child(normal, 'rPr'), 'sz') ?? defaultSize, 'val')) * 2 / 3;
    const defaultFace = attribute(child(child(normal, 'rPr'), 'rFonts'), 'ascii') ||
      attribute(child(child(all(styles, 'rPrDefault')[0], 'rPr'), 'rFonts'), 'ascii');
    const normalFace = attribute(child(child(normal, 'rPr'), 'rFonts'), 'eastAsia') ||
      attribute(child(child(all(styles, 'rPrDefault')[0], 'rPr'), 'rFonts'), 'eastAsia');
    function compactFace(source, family) {
      const compact = name => /^["']?ms\s*p?(?:mincho|gothic|明朝|ゴシック)["']?\s*(?:,|$)/i.test(name.normalize('NFKC'));
      // The CSS family may only identify the Latin face (e.g. Times New Roman).
      // Author-set East Asian run fonts take precedence over the default.
      const explicit = all(source, 'rFonts').map(node => attribute(node, 'eastAsia')).filter(Boolean);
      if (explicit.length) return explicit.every(compact) || (chineseGrid && explicit.every(songFace));
      return compact(family) || (normalFace && compact(normalFace)) || (chineseGrid && songFace(normalFace));
    }
    for (const page of root.querySelectorAll('section.docx')) {
      const pageSection = pageIndex++;
      for (const p of page.querySelectorAll('article p')) {
        if (p.closest('svg')) continue;
        const index = paragraphIndex++;
        const source = paragraphs[p.dataset.officeSource ?? index];
        const sect = sections[Math.min(p.dataset.officeSection ?? pageSection, sections.length - 1)];
        const grid = child(sect, 'docGrid');
        const pitch = Number(attribute(grid, 'linePitch')) / 15; // twips to CSS px
        const gridType = attribute(grid, 'type');
        const enabled = ['lines', 'linesAndChars', 'snapToChars'].includes(gridType) && pitch >= 2 && pitch < 256;
        const properties = child(source, 'pPr');
        const inherited = resolveStyle(properties);
        const flag = name => {
          const item = inherited(name);
          return item && !off(attribute(item, 'val'));
        };
        if (off(attribute(inherited('widowControl'), 'val'))) p.dataset.widowsOff = '1';
        if (flag('keepNext')) p.dataset.keepNext = '1';
        if (flag('keepLines')) p.dataset.keepLines = '1';
        // An inline page break creates a second fragment of one paragraph. Its
        // space-before belongs to the first fragment, not both of them.
        if (pageSection && !p.previousElementSibling && p.parentElement.localName === 'article' &&
            all(source, 'br').some(br => attribute(br, 'type') === 'page'))
          margins.push([p, 'marginTop', 0]);
        const cell = p.closest('td');
        const inTable = !!cell;
        const useGrid = enabled && (!inTable || adjustTable) && !off(attribute(inherited('snapToGrid'), 'val'));
        // Word may select the East Asian face for ambiguous punctuation even
        // when all surrounding words use Latin letters.
        const punctuation = useGrid && /[\u2010-\u2027\u2030-\u203b]/.test(p.textContent) &&
          (balanced || all(source, 'rFonts').some(node => attribute(node, 'hint') === 'eastAsia'));
        const mixed = !inTable && (eastAsian.test(p.textContent) || punctuation);
        if (useGrid && !inTable && ['linesAndChars', 'snapToChars'].includes(gridType)) {
          // charSpace is the additional pitch in 1/4096 pt. Explicit run spacing
          // is in twips, and snapToGrid=0 opts only that run out of the grid.
          const extra = Number(attribute(grid, 'charSpace')) / 3072;
          if (extra && Math.abs(extra) < 128) {
            // With adjustRightInd (on by default), keep only whole grid cells
            // across the section, before applying the paragraph's own indents.
            const step = normalSize + extra;
            if (step >= 2 && step < 256 && !off(attribute(inherited('adjustRightInd'), 'val'))) {
              const width = p.parentElement.getBoundingClientRect().width;
              const unit = Math.floor((width + .01) / step);
              const slack = width - unit * step;
              if (unit > 1 && slack > .01) indents.push([p, slack + px(getComputedStyle(p).marginRight)]);
            }
            for (const run of p.querySelectorAll(':scope > span, :scope > a > span')) {
              if (!run.dataset.officeFreeRun && run.textContent && run.style.position !== 'absolute') {
                let spacing = extra + px(run.style.letterSpacing);
                // Fixed-pitch East Asian runs smaller than the normal face
                // still occupy one grid cell. Proportional faces retain
                // their measured glyph advances and explicit tracking.
                if (balanced && !legacyGrid && step > 0 && eastAsian.test(run.textContent)) {
                  const css = getComputedStyle(run);
                  if (/^["']?ms\s*(?:mincho|gothic|明朝|ゴシック)["']?\s*(?:,|$)/i.test(css.fontFamily.normalize('NFKC'))) {
                    const em = px(css.fontSize);
                    if (em >= normalSize * .8 && em < normalSize) spacing += normalSize - em;
                  }
                }
                letters.push([run, spacing]);
              }
            }
          }
        }
        const spacing = inherited('spacing');
        const styleId = attribute(child(properties, 'pStyle'), 'val');
        // A named paragraph style takes precedence over table paragraph spacing.
        // A more specific table selector in docx-preview can otherwise win in CSS.
        if (inTable && styleId && spacing && spacing.parentElement?.parentElement?.localName === 'style' &&
            attribute(spacing.parentElement.parentElement, 'styleId') === styleId) {
          for (const [key, css] of [['before', 'marginTop'], ['after', 'marginBottom']]) {
            const raw = attribute(spacing, key);
            const value = Number(raw);
            if (raw != null && value >= 0 && value <= 31680 && !p.style[css]) margins.push([p, css, value / 15]);
          }
        }
        if (flag('contextualSpacing') && source) {
          const sameStyle = node => node?.localName === 'p' &&
            attribute(child(child(node, 'pPr'), 'pStyle'), 'val') === styleId;
          if (sameStyle(source.previousElementSibling)) margins.push([p, 'marginTop', 0]);
          if (sameStyle(source.nextElementSibling)) margins.push([p, 'marginBottom', 0]);
        }
        // Space before/after and line spacing inherit independently. In
        // particular, overriding just the paragraph gap must not turn an
        // inherited atLeast minimum into additional CSS leading.
        const lineSpacing = inherited('spacing', 'line');
        const rule = attribute(spacing, 'lineRule') ?? attribute(lineSpacing, 'lineRule');
        const fixed = rule === 'exact' || rule === 'atLeast';
        const height = Number(attribute(lineSpacing, 'line')) / 15;
        const mark = child(properties, 'rPr');
        const pointSize = Number(attribute(child(mark, 'sz'), 'val')) / 2;
        const blank = mark && pointSize >= .5 && pointSize <= 400 && !p.textContent.trim() &&
          !p.querySelector('img,svg,div,math,object');
        // Empty paragraphs still have a paragraph mark. CSS line-height alone
        // cannot size an empty block, and the web UI fallback may be taller
        // than the Word face. Use the mark or document default for Latin text.
        if (!useGrid && rule !== 'exact' && (!inTable || pointSize > 0) && !p.textContent && !p.querySelector('img,svg,math,br,div,object')) {
          const face = attribute(child(mark, 'rFonts'), 'ascii') || (inTable ? null : defaultFace);
          if (/^(?:arial|times(?: new roman)?|calibri|cambria|courier new)$/i.test(face)) {
            const css = getComputedStyle(p);
            const em = blank ? pointSize * 4 / 3 : px(css.fontSize);
            const multiple = fixed ? 1 : px(css.lineHeight) / px(css.fontSize) || 1;
            if (em > 0 && multiple >= .5 && multiple <= 5) {
              const natural = em * Math.max(1.15, lineRatio('"' + face + '"')) * multiple;
              changes.push([p, fixed ? Math.max(height || 0, natural) : natural, em, face, true]);
              continue;
            }
          }
        }
        const plain = !useGrid && !inTable && !mixed && !blank;
        if (!fixed && plain && getComputedStyle(p).lineHeight !== 'normal') continue;
        const minCjk = inTable && rule === 'atLeast' && height === 0 && eastAsian.test(p.textContent);
        if (fixed && !minCjk && !(height > 0 && height < 4096)) continue;
        const style = getComputedStyle(p);
        const ratio = px(style.lineHeight) / px(style.fontSize) || 1;
        if (!fixed && !(ratio >= 0.5 && ratio <= 5)) continue;
        // Empty cells and paragraphs use the font of the paragraph mark. Fallback
        // to the body size would, for example, expand a one-point separator row.
        let size = blank ? pointSize * 4 / 3 : 0;
        let family = blank ? style.fontFamily : '';
        const fit = inTable && !useGrid && style.direction !== 'rtl' && style.writingMode === 'horizontal-tb' &&
          !p.querySelector('img,svg,math,sub,sup,ruby,div,[data-office-tab]') && !source?.querySelector('rPr > spacing');
        let originalHeight = 0;
        for (const run of p.querySelectorAll('span')) {
          if (run.textContent.trim() && run.style.position !== 'absolute' && !run.querySelector('span:not([data-office-tab])')) {
            const metrics = getComputedStyle(run);
            if (fit) {
              const face = tableMetric(run, metrics);
              if (px(metrics.fontSize) > size) originalHeight = face?.height || 0;
              if (face?.spacing) letters.push([run, face.spacing]);
            }
            if (px(metrics.fontSize) > size) {
              size = px(metrics.fontSize);
              family = metrics.fontFamily;
            }
          }
        }
        // An empty line or a line with only an inline picture / equation
        // still has a Word paragraph mark. Avoid the larger WebView UI
        // font strut underneath the picture and around manual line breaks.
        if (rule === 'atLeast' && !size && !useGrid && !inTable && !mixed) {
          const em = Number(attribute(inherited.run('sz'), 'val')) * 2 / 3;
          const face = attribute(inherited.run('rFonts', 'ascii'), 'ascii');
          if (em >= 1 && em <= 512 && /^(?:arial|times(?: new roman)?|calibri|cambria|courier new|georgia)$/i.test(face)) {
            size = em;
            family = fontStack('"' + face + '"');
          }
        }
        if (fixed) {
          // A fixed Word line uses the same baseline interval irrespective of the
          // table's default font. Chromium otherwise adds a strut from the parent.
          const metric = lineRatio(family || style.fontFamily);
          // A zero minimum permits single spacing. Latin fallback ascent/descent
          // alone misses the additional leading of East Asian table text.
          const natural = (size || px(style.fontSize)) * (minCjk ? Math.max(1.3, metric) : metric);
          const line = rule === 'exact' ? height : Math.max(height, natural);
          if (!inTable && style.textAlign === 'justify' && style.direction === 'ltr' &&
              style.wordSpacing === '0px' && !p.style.wordSpacing && !mixed &&
              /\p{Script=Latin} \p{Script=Latin}/u.test(p.textContent) &&
              !p.querySelector('sub,sup,img,svg,math,ruby,div,[data-office-tab]')) p.dataset.officeJustify = '1';
          if (!inTable && line > natural && p.textContent.trim() &&
              !p.querySelector('sub,sup,img,svg,math,ruby,div,[data-office-tab]'))
            p.dataset.officeLineGap = String(line - natural);
          changes.push([p, line, size, family, true]);
          continue;
        }
        if (!useGrid && (!size || !family)) continue;
        // Word's line gap belongs to the run font, not the UI's CJK default.
        // Ungridded East Asian prose needs more leading than the Latin face alone.
        const latinCell = inTable && !/[^\p{Script=Latin}\p{Script=Common}\p{Script=Inherited}]/u.test(p.textContent);
        const alternate = mixed && !useGrid && fallback?.(family, source);
        // Approximate the additional baseline clearance of mixed East Asian
        // faces in binary-compatible documents. Keep the grid and exact line
        // rules authoritative and cap the estimate for tall fallback fonts.
        const leading = alternate ? 1.3 * Math.min(1.33, Math.max(1, lineRatio(alternate))) : 4 / 3;
        // The fixed-pitch Mincho, Gothic and SimSun families fit a one-em line. A taller substitute
        // (or adding the CJK paragraph gap on top of the grid) can double the
        // line count. Other East Asian faces keep their original leading.
        const compactGrid = useGrid && mixed && compactFace(source, family);
        const factor = mixed && !compactGrid ? Math.max(useGrid ? 1.5 : leading, lineRatio(family)) :
          useGrid ? 1.13 : (plain || latinCell) ? Math.max(1.15, lineRatio(family)) : lineRatio(family);
        const heightFactor = originalHeight && lineRatio(family) > originalHeight + .025 && factor * ratio < 1.7 ?
          Math.max(originalHeight, latinCell ? 1.15 : 0) : factor;
        const natural = (size || px(style.fontSize)) * heightFactor;
        // A large font can occupy two or more grid lines. The grid supplies the
        // minimum height, not an extra multiplier on the paragraph's line spacing.
        const line = useGrid ? Math.max(Math.ceil(natural / pitch) * pitch, Math.max(natural, pitch) * ratio) : natural * ratio;
        // Approximate small proportional Japanese runs in legacy Word grids.
        // They use proportional advances and can have a shorter baseline
        // interval than the surrounding fixed-pitch form. Keep explicit
        // grid opt-ins, headings, non-text objects and large fonts intact.
        if (legacyGrid && useGrid && gridType === 'linesAndChars' && !inherited('snapToGrid') &&
            size && size <= normalSize + .01 && ratio <= 1.01 && eastAsian.test(p.textContent) &&
            /^["']?ms\s*p(?:mincho|gothic|明朝|ゴシック)["']?\s*(?:,|$)/i.test(family.normalize('NFKC')) &&
            !p.querySelector('ruby,sub,sup,img,svg,div,math,[data-office-tab]')) {
          const bodySize = pointSize > 0 ? Math.max(size * .9, Math.min(pointSize * 4 / 3, size)) : size;
          changes.push([p, Math.min(line, bodySize * 1.3), size, family, true]);
          continue;
        }
        const excess = p.offsetHeight <= line * 1.35 ? borderExcess(cell, sources.get(cell), borders) : 0;
        changes.push([p, line - excess, size, family, false, useGrid]);
      }
    }
    for (const [p, right] of indents) p.style.marginRight = right + 'px';
    for (const [p, key, value] of margins) p.style[key] = value + 'px';
    for (const [run, distance] of letters) run.style.letterSpacing = distance + 'px';
    for (const [p, line, size, family, fixed, grid] of changes) {
      // Empty grid lines have no CSS baseline but still occupy a full Word grid step.
      if (fixed || (grid && !p.textContent.trim())) p.style.minHeight = line + 'px';
      // The paragraph mark in ungridded prose includes natural font leading.
      if (grid && p.style.position === 'relative') p.dataset.officeGridAnchor = '1';
      // Mixed fallback faces can shift the line baseline even if each span has
      // the same line height. Use a common line top for plain text. Preserve
      // superscripts, embedded objects and changes in the run's own baseline.
      if (fixed && !p.querySelector('sub,sup,img,svg,math,ruby,div,[data-office-tab]')) {
        const spans = p.querySelectorAll(':scope > span, :scope > a > span');
        if ([...spans].every(run => !run.style.verticalAlign && !run.style.position)) {
          for (const run of spans) run.style.verticalAlign = 'top';
        }
      }
      // The line box otherwise inherits the browser's default font as an invisible strut.
      // Its baseline can add several pixels to every line of a long document.
      p.style.lineHeight = line + 'px';
      if (size && family) {
        p.style.fontSize = size + 'px';
        p.style.fontFamily = family;
      }
    }
  }

  // Use the actual shaped text fragments. Counting characters would misplace mixed-size runs
  // and CJK paragraphs. The same bound is used by the binary search below to preserve inline styles.
  function paragraphBottom(block, bottom) {
    if (block.dataset.widowsOff) return bottom;
    const walk = document.createTreeWalker(block, NodeFilter.SHOW_TEXT);
    const range = document.createRange();
    const lines = [];
    while (walk.nextNode()) {
      if (!walk.currentNode.length) continue;
      range.selectNodeContents(walk.currentNode);
      for (const fragment of range.getClientRects()) {
        if (!fragment.width || !fragment.height) continue;
        const last = lines[lines.length - 1];
        if (last && (fragment.top + fragment.bottom) / 2 < last.bottom && fragment.bottom > last.top) {
          last.bottom = Math.max(last.bottom, fragment.bottom);
          last.top = Math.min(last.top, fragment.top);
        } else {
          lines.push({ top: fragment.top, bottom: fragment.bottom });
        }
        if (lines.length > 1 && lines[lines.length - 2].bottom > bottom) {
          return lines.length < 4 ? -Infinity : bottom;
        }
      }
    }
    const index = lines.findIndex(line => line.bottom > bottom);
    if (index < 0) return bottom;
    if (index < 2 || lines.length < 4) return -Infinity;
    return lines.length - index === 1 ? lines[index - 2].bottom : bottom;
  }

  function textBreak(block, bottom, capacity) {
    if ((block.dataset.keepLines && block.getBoundingClientRect().height <= capacity) ||
      block.querySelector('img,svg,math,table,[style*="position: absolute"]')) return null;
    // Vertical writing advances down a column. The horizontal widow/orphan
    // rule counts line rectangles and would reject a whole vertical column.
    if (getComputedStyle(block).writingMode === 'horizontal-tb') bottom = paragraphBottom(block, bottom);
    if (!Number.isFinite(bottom)) return null;
    const nodes = document.createTreeWalker(block, NodeFilter.SHOW_TEXT);
    const range = document.createRange();
    let last = null;
    let offset = 0;
    while (nodes.nextNode()) {
      const text = nodes.currentNode;
      if (!text.length) continue;
      range.selectNodeContents(text);
      if (range.getBoundingClientRect().bottom <= bottom) {
        last = text;
        offset = text.length;
        continue;
      }
      let low = 0;
      let high = text.length;
      while (low < high) {
        const mid = (low + high + 1) >> 1;
        range.setEnd(text, mid);
        if (range.getBoundingClientRect().bottom <= bottom) low = mid;
        else high = mid - 1;
      }
      if (low > 0) {
        last = text;
        offset = low;
        if (offset < text.length && /[\uDC00-\uDFFF]/.test(text.data[offset])) offset--;
      }
      break;
    }
    if (!last || offset <= 0) return null;
    range.selectNodeContents(block);
    range.setStart(last, offset);
    if (!range.toString().trim()) return null;
    return () => {
      const continuation = block.cloneNode(false);
      continuation.append(range.extractContents());
      block.style.marginBottom = '0';
      continuation.style.marginTop = '0';
      continuation.style.textIndent = '0';
      return continuation;
    };
  }

  // Plan the whole row before moving any nodes. Mutating one cell while measuring the
  // next can change its column width, text wrapping, and the location of a nested table.
  function blockBreak(block, bottom, capacity, depth = 0) {
    if (block.tagName === 'P') return textBreak(block, bottom, capacity);
    if (block.tagName === 'TABLE' && depth < 12) return tableBreak(block, bottom, capacity, depth);
    return null;
  }

  function cellBreak(cell, bottom, capacity, depth) {
    const css = getComputedStyle(cell);
    const blocks = Array.from(cell.children);
    let split = blocks.length;
    let cut = null;
    if (blocks.length && css.display !== 'none') {
      const bounds = cell.getBoundingClientRect();
      const top = bounds.top + px(css.paddingTop) + px(css.borderTopWidth) / 2;
      const edge = bottom - px(css.paddingBottom) - px(css.borderBottomWidth) / 2;
      // A middle-aligned label can be below the break solely because another cell is
      // taller. Let the table center it in this page's fragment if it already fits.
      const start = blocks[0].getBoundingClientRect().top;
      const vertical = css.writingMode === 'horizontal-tb' ? null : document.createRange();
      const lift = vertical || css.verticalAlign === 'top' ? 0 : Math.max(0, start - top);
      const limit = edge + lift;
      const index = blocks.findIndex(block => {
        // A vertical paragraph box spans the cell even if its glyphs fit.
        if (vertical && block.tagName === 'P') {
          vertical.selectNodeContents(block);
          return vertical.getBoundingClientRect().bottom > limit;
        }
        return block.getBoundingClientRect().bottom > limit;
      });
      if (index >= 0) {
        split = index;
        if (blocks[index].getBoundingClientRect().top < limit)
          cut = blockBreak(blocks[index], limit, capacity, depth + 1);
        if (cut) split++;
        else while (split > 0 && blocks[split - 1].dataset.keepNext) split--;
      }
    }
    return {
      // A split row needs real progress on both sides. Merely duplicating empty
      // rectangles would let the pagination loop run until the document page limit.
      divided: split > 0 && (!!cut || split < blocks.length),
      move() {
        const next = cell.cloneNode(false);
        if (cut) next.append(cut());
        for (let i = split; i < blocks.length; i++) next.append(blocks[i]);
        return next;
      }
    };
  }

  function rowBreak(row, bottom, capacity, depth) {
    const box = row.getBoundingClientRect();
    if (box.top >= bottom || (row.dataset.wholeRow && box.height <= capacity)) return null;
    // A row can grow beyond its authored minimum. Do not start that row in a
    // smaller gap when a fresh page has room for its entire minimum height.
    const height = row.style.height;
    const authored = height.endsWith('pt') ? px(height) * 4 / 3 :
      height.endsWith('px') ? px(height) : px(getComputedStyle(row).minHeight);
    const available = bottom - box.top;
    if (authored <= capacity && available + 0.5 < authored) return null;
    const cells = Array.from(row.cells);
    const parts = cells.map(c => cellBreak(c, bottom, capacity, depth));
    // An unbroken row should simply start on the next page. A vertical merge alone
    // is not a reason to subdivide every intervening row.
    if (!parts.some((part, i) => part.divided && (cells[i].rowSpan === 1 || box.height > capacity))) return null;
    return () => {
      const next = row.cloneNode(false);
      row.style.height = Math.min(authored, available) + 'px';
      next.style.height = Math.max(0, authored - available) + 'px';
      for (let i = 0; i < cells.length; i++) {
        const continued = parts[i].move();
        if (cells[i].rowSpan > 1) cells[i].rowSpan = 1;
        next.append(continued);
      }
      return next;
    };
  }

  // docx-preview leaves hidden cells at the covered grid slots of each vertical merge.
  // Replace the first such slot after the cut with a real continuation. Its text moves
  // once, its colspan is preserved, and subsequent rows retain their covered slots.
  function continuedMerges(rows, split, inside, bottom, capacity, depth) {
    const result = [];
    for (let i = 0; i < split; i++) {
      let column = 0;
      for (const cell of rows[i].cells) {
        if (i + cell.rowSpan > split) {
          const count = cell.rowSpan - (split - i);
          const part = cellBreak(cell, bottom, capacity, depth);
          const slot = column;
          result.push(first => {
            const next = part.move();
            next.rowSpan = count;
            cell.rowSpan = split - i + (inside ? 1 : 0);
            let at = 0;
            for (const covered of first.cells) {
              if (at >= slot) {
                if (at === slot && covered.style.display === 'none') covered.replaceWith(next);
                else covered.before(next);
                return;
              }
              at += covered.colSpan;
            }
            first.append(next);
          });
        }
        column += cell.colSpan;
      }
    }
    return result;
  }

  // A page cached by Word can cut through the last row while the browser fits
  // that row just above the margin. Restore it only on an overflowing page with
  // independent markers in multiple cells, near the actual page boundary. An
  // isolated or stale marker must not manufacture an extra page or split an image.
  function cachedTableEnd(table, bottom, capacity) {
    const rows = Array.from(table.rows);
    const row = rows.at(-1);
    if (!row || row.dataset.repeatHeader || row.dataset.wholeRow || row.style.height ||
        !row.querySelector('[data-office-page-start]')) return null;
    const rect = row.getBoundingClientRect();
    const gap = bottom - rect.bottom;
    if (gap < -1 || gap > Math.min(rect.height, capacity / 10) || rect.height > capacity ||
        row.querySelector('td[rowspan],table,div,svg,img,math,[data-office-label]')) return null;
    const headers = [];
    for (const head of rows) {
      if (!head.dataset.repeatHeader) break;
      if (head.querySelector('td[rowspan]')) return null;
      headers.push(head);
    }
    if (headers.length + 1 >= rows.length) return null;
    const cuts = [];
    let partial = false;
    for (const cell of row.cells) {
      const run = cell.querySelector(':scope > p > span[data-office-page-start]');
      if (!run) { cuts.push(null); continue; }
      const block = run.parentElement;
      if (block.dataset.keepLines || block.dataset.keepNext) return null;
      const before = document.createRange();
      before.selectNodeContents(block);
      before.setEndBefore(run);
      const inside = !!before.toString().trim();
      const range = document.createRange();
      range.selectNodeContents(cell);
      range.setStartBefore(inside ? run : block);
      if (!range.toString().trim()) return null;
      partial ||= inside || block !== cell.firstElementChild;
      cuts.push({ range, inside, block });
    }
    if (!partial || cuts.filter(Boolean).length < 2) return null;
    return () => {
      const continuation = table.cloneNode(false);
      for (const col of table.querySelectorAll(':scope > colgroup,:scope > col')) continuation.append(col.cloneNode(true));
      for (const head of headers) continuation.append(head.cloneNode(true));
      const next = row.cloneNode(false);
      [...row.cells].forEach((cell, i) => {
        const c = cell.cloneNode(false);
        const cut = cuts[i];
        if (cut) {
          c.append(cut.range.extractContents());
          if (cut.inside) {
            cut.block.style.marginBottom = '0';
            c.firstElementChild.style.marginTop = '0';
            c.firstElementChild.style.textIndent = '0';
          }
          for (const marker of c.querySelectorAll('[data-office-page-start]')) delete marker.dataset.officePageStart;
        }
        next.append(c);
      });
      continuation.append(next);
      return continuation;
    };
  }

  function tableBreak(table, bottom, capacity, depth) {
    const rows = Array.from(table.rows);
    let split = rows.findIndex(row => row.getBoundingClientRect().bottom > bottom);
    if (split < 0) return null;
    let heads = 0;
    while (heads < rows.length && rows[heads].dataset.repeatHeader) heads++;
    // Malformed headers that consume all content or merge into the body cannot repeat.
    if (heads === rows.length || rows.slice(0, heads).some((row, index) =>
      Array.from(row.cells).some(c => index + c.rowSpan > heads))) heads = 0;
    const headerHeight = heads ? rows[heads].getBoundingClientRect().top - rows[0].getBoundingClientRect().top : 0;
    if (headerHeight >= capacity) heads = 0;
    // Move the table as a unit when even its complete heading does not fit.
    if (heads > split) return null;
    const room = capacity - (heads ? headerHeight : 0);
    // A vertical heading can determine the height of a whole group of rows.
    // Truncating its rowspan here would make the first fragment grow off-page.
    let keepGroup = false;
    for (let i = heads; i <= split; i++) {
      if (Array.from(rows[i].cells).some(cell => cell.rowSpan > 1 && i + cell.rowSpan > split &&
        getComputedStyle(cell).writingMode !== 'horizontal-tb' && cell.getBoundingClientRect().height <= room)) {
        split = i;
        keepGroup = true;
        break;
      }
    }
    // Word may start the next sheet with a complete, non-splittable
    // row, while the replacement font lets that row fit just above the
    // margin. Use its leading marker only on a real overflow, when its
    // full remainder fits the next sheet and no merge crosses the cut.
    const previous = rows[split - 1];
    if (!keepGroup && split > heads + 1 && previous.dataset.wholeRow &&
        previous.cells[0]?.querySelector(':scope > p:first-child > span:first-child[data-office-page-start]')) {
      const bounds = previous.getBoundingClientRect();
      if (bottom - bounds.bottom <= capacity / 10 && rows.at(-1).getBoundingClientRect().bottom - bounds.top <= room &&
          !rows.slice(0, split - 1).some((r, index) => [...r.cells].some(c => index + c.rowSpan >= split))) {
        split--;
        keepGroup = true;
      }
    }
    // Avoid a last page containing only the tail of a record under a
    // repeated heading with its row label left behind. Honor explicit
    // split permission, cached breaks, and rows too tall for a fresh page.
    const row = rows[split];
    if (heads && split > heads && split === rows.length - 1 && table.classList.contains('first-col') &&
        !row.dataset.splitAllowed && row.cells.length > 1 && row.getBoundingClientRect().height <= room &&
        !row.querySelector('[data-office-page-start]') && Array.from(row.cells).every(c => c.rowSpan === 1)) {
      const label = row.cells[0];
      if (label.colSpan === 1 && label.childElementCount === 1 && label.firstElementChild.tagName === 'P' &&
          label.textContent.trim() && label.firstElementChild.getBoundingClientRect().bottom <= bottom) keepGroup = true;
    }
    const cut = keepGroup ? null : rowBreak(rows[split], bottom, room, depth);
    if (!cut && split <= heads) return null;
    // Chromium may assign almost all of a tall merge to its final row. Let
    // the earlier rows grow to the printable edge as the merge is divided.
    const merges = continuedMerges(rows, split, !!cut, bottom, room, depth);
    return () => {
      const continuation = table.cloneNode(false);
      for (const col of table.querySelectorAll(':scope > colgroup,:scope > col')) continuation.append(col.cloneNode(true));
      for (let i = 0; i < heads; i++) continuation.append(rows[i].cloneNode(true));
      const first = cut ? cut() : rows[split];
      for (const resume of merges) resume(first);
      continuation.append(first);
      for (let i = split + 1; i < rows.length; i++) continuation.append(rows[i]);
      return continuation;
    };
  }

  // Bind the preview library's rendered note bodies to their references before page breaks
  // move paragraphs. A list marker alone does not survive text extraction or rasterization.
  async function bindNotes(root, body, settings, zip) {
    const refs = [...all(body, 'footnoteReference'), ...all(body, 'endnoteReference')];
    if (!refs.length) return null;
    const superscripts = [...root.querySelectorAll('article sup')]
      .filter(node => !node.querySelector('sup') && /^\d+$/.test(node.textContent.trim()));
    const items = [...root.querySelectorAll('section.docx > ol > li')];
    // Preserve the library's markup if custom marks, missing definitions, or unrelated numeric
    // superscripts make this mapping ambiguous.
    if (refs.length !== superscripts.length || refs.length !== items.length ||
      refs.some(ref => /^(1|true|on)$/i.test(attribute(ref, 'customMarkFollows')))) return null;
    refs.sort((a, b) => a === b ? 0 : (a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING ? -1 : 1));
    const endStart = refs.filter(ref => ref.localName === 'footnoteReference').length;
    const sets = { footnote: items.slice(0, endStart), endnote: items.slice(endStart) };
    const positions = { footnote: 0, endnote: 0 };
    const entries = [], endnotes = [];
    const sections = all(body, 'sectPr');
    let section = 0;
    const counts = { footnote: 0, endnote: 0 };
    const last = { footnote: -1, endnote: -1 };
    for (const [index, ref] of refs.entries()) {
      while (section < sections.length - 1 &&
        (sections[section].compareDocumentPosition(ref) & Node.DOCUMENT_POSITION_FOLLOWING)) section++;
      const name = ref.localName === 'footnoteReference' ? 'footnote' : 'endnote';
      const local = child(sections[section], name + 'Pr');
      const defaults = child(settings?.documentElement, name + 'Pr');
      const property = key => attribute(child(local, key) || child(defaults, key), 'val');
      const format = property('numFmt') || (name === 'footnote' ? 'decimal' : 'lowerRoman');
      const restart = property('numRestart');
      const start = Number(property('numStart') || 1);
      if (last[name] < 0 || (restart === 'eachSect' && last[name] !== section)) counts[name] = start;
      last[name] = section;
      const number = counts[name]++;
      if (!officeContent.numeral(number, format)) return null;
      const item = sets[name][positions[name]++];
      const entry = { item, name, number, format, start, perPage: restart === 'eachPage',
        reference: superscripts[index], label: document.createElement('sup') };
      entries.push(entry);
      if (name === 'endnote') endnotes.push(entry);
    }
    for (const [index, entry] of entries.entries()) {
      entry.reference.dataset.noteIndex = index;
      entry.item.style.listStyleType = 'none';
      const first = entry.item.querySelector('p') || entry.item;
      first.prepend(entry.label);
      entry.label.textContent = officeContent.numeral(entry.number, entry.format) + ' ';
      entry.reference.textContent = entry.label.textContent.trim();
    }
    const separators = new Set();
    for (const name of ['footnote', 'endnote']) {
      if (!sets[name].length) continue;
      const part = await officeContent.read(zip, 'word/' + name + 's.xml');
      if (all(part, name).some(entry => attribute(entry, 'type') === 'separator' && all(entry, 'separator').length)) {
        separators.add(name);
      }
    }
    return { entries, endnotes, separators };
  }

  function arrangeNotes(page, notes, lastPage) {
    if (!notes) return;
    for (const list of page.querySelectorAll(':scope > ol')) list.remove();
    const footnotes = [];
    for (const marker of page.querySelectorAll('article sup[data-note-index]')) {
      const entry = notes.entries[Number(marker.dataset.noteIndex)];
      if (entry?.name !== 'footnote') continue;
      if (entry.perPage) {
        const label = officeContent.numeral(entry.start + footnotes.length, entry.format);
        marker.textContent = label;
        entry.label.textContent = label + ' ';
      }
      footnotes.push(entry);
    }
    const footer = page.querySelector(':scope > footer');
    for (const entries of [footnotes, lastPage ? notes.endnotes : []]) {
      if (!entries.length) continue;
      const list = document.createElement('ol');
      list.style.paddingInlineStart = '0';
      for (const entry of entries) {
        entry.item.querySelector(':scope > .office-note-rule')?.remove();
        list.append(entry.item);
      }
      // Let the first note own the separator so its height is included by noteSpace()
      // and the separator follows the note when a paragraph flows onto another page.
      if (notes.separators.has(entries[0].name)) {
        list.style.marginBottom = '0';
        const rule = document.createElement('span');
        rule.className = 'office-note-rule';
        // Word's default run style may put a one-em minimum height on every span.
        Object.assign(rule.style, { display: 'block', width: '2in', maxWidth: '100%', height: '0.5pt',
          minHeight: '0', marginBottom: '3pt', backgroundColor: 'currentColor' });
        entries[0].item.prepend(rule);
      }
      page.insertBefore(list, footer);
    }
  }

  function noteSpace(page, notes, bottom) {
    let height = 0;
    if (!notes) return height;
    let count = 0;
    for (const marker of page.querySelectorAll('article sup[data-note-index]')) {
      const entry = notes.entries[Number(marker.dataset.noteIndex)];
      if (entry?.name !== 'footnote') continue;
      // The final paragraph's margin may collapse outside its li. Measure the
      // interval to the next note (or the list edge) so it is reserved once.
      const list = entry.item.parentElement;
      const css = getComputedStyle(list);
      const extra = count ? 0 : px(css.marginTop) + px(css.marginBottom);
      const start = (count ? entry.item : list).getBoundingClientRect().top;
      const end = entry.item.nextElementSibling?.getBoundingClientRect().top ?? list.getBoundingClientRect().bottom;
      const space = Math.max(0, end - start) + extra;
      const location = marker.getBoundingClientRect();
      if (location.top >= bottom - height) break;
      if (location.bottom > bottom - height - space) return bottom - location.top + 1;
      height += space;
      count++;
    }
    return height;
  }

  // Browsers wrap at the natural word width, then justify. Permit a
  // modest reduction of spaces only when it actually saves a line of
  // fixed-height prose. Batch measurements to avoid relayout per paragraph.
  function fitJustified(root) {
    const pending = new Map();
    for (const p of root.querySelectorAll('article > p[data-office-justify]')) {
      const height = p.getBoundingClientRect().height;
      if (height > px(p.style.lineHeight) * 1.5) pending.set(p, height);
    }
    for (const spacing of ['-0.02em', '-0.04em']) {
      if (!pending.size) break;
      for (const p of pending.keys()) p.style.wordSpacing = spacing;
      for (const [p, height] of pending) {
        if (height - p.getBoundingClientRect().height > px(p.style.lineHeight) / 2) pending.delete(p);
      }
    }
    for (const p of pending.keys()) p.style.wordSpacing = '';
  }

  // w:suppressTopSpacing removes the extra leading above the first line
  // of each sheet, including automatic continuations. Preserve space-before.
  function suppressTopSpacing(page) {
    const article = page.querySelector(':scope > article');
    const first = article?.firstElementChild;
    if (!first?.dataset.officeLineGap) return;
    const style = getComputedStyle(first);
    const gap = Number(first.dataset.officeLineGap) / 2;
    if (gap > 0 && style.writingMode === 'horizontal-tb') first.style.marginTop = px(style.marginTop) - gap + 'px';
    // At the lower margin only the remaining half-leading may overhang.
    // Never trim glyphs, paragraph spacing, borders, or floating objects.
    const last = article.lastElementChild;
    if (article.nextElementSibling?.matches('article,ol') || !last.dataset.officeLineGap ||
        Number(last.dataset.officeLineGap) <= 0) return;
    const tail = getComputedStyle(last);
    if (px(tail.marginBottom) || px(tail.borderBottomWidth) || px(tail.paddingBottom)) return;
    const css = getComputedStyle(page);
    const bottom = page.getBoundingClientRect().top + px(css.minHeight) - px(css.paddingBottom);
    const overflow = last.getBoundingClientRect().bottom - bottom;
    if (overflow <= 0 || overflow > Number(last.dataset.officeLineGap) / 2) return;
    const range = document.createRange();
    range.selectNodeContents(last);
    if (range.getBoundingClientRect().bottom <= bottom + .5) {
      last.style.marginBottom = -overflow + 'px';
      last.dataset.officeTail = '1';
    }
  }

  function splitPage(page, notes) {
    const css = getComputedStyle(page);
    const height = px(css.minHeight);
    if (!height || page.getBoundingClientRect().height <= height + 1) return null;
    const footer = page.querySelector(':scope > footer');
    const footerHeight = footer ? Math.max(0, footer.offsetHeight + px(getComputedStyle(footer).marginBottom)) : 0;
    const margin = page.getBoundingClientRect().top + height - px(css.paddingBottom) - footerHeight + 0.75;
    const bottom = margin - noteSpace(page, notes, margin);
    for (const article of page.querySelectorAll(':scope > article')) {
      const blocks = Array.from(article.children);
      let split = blocks.findIndex(block => block.getBoundingClientRect().bottom +
        (block.dataset.officeTail ? px(block.style.marginBottom) : 0) > bottom);
      if (split < 0) continue;
      // Trailing, unpainted paragraphs following a table (including empty spans
      // emitted for a Word page break) should not create an extra blank sheet.
      if (split > 0 && !article.nextElementSibling?.matches('article') && blocks.slice(split).every(block => {
        if (block.tagName !== 'P' || block.textContent.trim() || block.dataset.officeLabel ||
          block.querySelector('img,svg,math,table,br,[style*="position: absolute"]')) return false;
        const style = getComputedStyle(block);
        return !px(style.borderTopWidth) && !px(style.borderBottomWidth) && !px(style.borderLeftWidth) &&
          !px(style.borderRightWidth) && style.backgroundImage === 'none' &&
          (style.backgroundColor === 'rgba(0, 0, 0, 0)' || style.backgroundColor === 'transparent');
      })) {
        for (const block of blocks.slice(split)) block.style.display = 'none';
        return null;
      }
      // A final paragraph keeps its bottom margin when its successor moves
      // to another page. Ignoring it can push the footer off the sheet.
      const previous = blocks[split - 1];
      if (previous?.tagName === 'P' && previous.getBoundingClientRect().bottom +
          px(getComputedStyle(previous).marginBottom) > bottom) {
        if (footerHeight) split--;
        // On a footerless sheet the trailing whitespace can be discarded
        // without moving a line which already fits in the printable area.
        else previous.style.marginBottom = '0';
      }
      const capacity = bottom - page.getBoundingClientRect().top - px(css.paddingTop);
      let cut;
      for (let i = split - 1; i >= 0; i--) {
        const previous = blocks[i];
        if (bottom - previous.getBoundingClientRect().bottom > capacity / 10) break;
        if (previous.tagName !== 'TABLE') continue;
        cut = cachedTableEnd(previous, bottom, capacity);
        if (cut) split = i;
        break;
      }
      cut ??= blockBreak(blocks[split], bottom, capacity);
      const continuation = cut ? cut() : null;
      if (continuation) split++;
      else {
        while (split > 1 && blocks[split - 1].dataset.keepNext) split--;
        // An indivisible illustration may be larger than a page. Keep it visible and paginate the remainder.
        if (!split && !article.previousElementSibling?.matches('article')) split = 1;
      }
      if (split === blocks.length && !continuation) return null;
      const next = page.cloneNode(false);
      const header = page.querySelector(':scope > header');
      if (header) next.append(header.cloneNode(true));
      const content = article.cloneNode(false);
      if (continuation) content.append(continuation);
      for (let i = split; i < blocks.length; i++) content.append(blocks[i]);
      next.append(content);
      while (article.nextElementSibling && article.nextElementSibling !== footer) next.append(article.nextElementSibling);
      if (footer) next.append(footer.cloneNode(true));
      page.after(next);
      return next;
    }
    return null;
  }

  // LastRenderedPageBreak records a previous print layout. In a single column
  // of text an incomplete set is often left over from a different font or a
  // previous edit. Let the content flow in that case. Explicit page breaks stay
  // in force. Tables and sections can legitimately lack a mark on each page.
  async function usableBreaks(zip, body) {
    const marks = all(body, 'lastRenderedPageBreak').length;
    if (!marks || all(body, 'sectPr').length > 1 || all(body, 'tbl').length ||
        Number(attribute(all(body, 'cols')[0], 'num')) > 1) return true;
    const app = await officeContent.read(zip, 'docProps/app.xml');
    const pages = Number(all(app, 'Pages')[0]?.textContent);
    const explicit = all(body, 'br').filter(br => attribute(br, 'type') === 'page').length +
      all(body, 'pageBreakBefore').filter(flag => !off(attribute(flag, 'val'))).length;
    return !(Number.isInteger(pages) && pages <= limit && pages > marks + explicit + 1);
  }

  function prepareBreaks(body, allowCached) {
    const blocks = [];
    // A sectPr ends its own section, but its type determines how that
    // section *starts* relative to the preceding one (ISO 29500 §17.6.22).
    const sections = body.children.map(p => p.sectionProps).filter(Boolean);
    sections.push(body.props);
    let section = 0;
    const breaks = [];
    const forceBefore = () => {
      const previous = blocks[blocks.length - 1];
      if (!previous || previous.sectionProps || previous.type !== 'paragraph') return false;
      const runs = previous.children;
      if (!runs.some(run => run.children?.some(item => item.break === 'page'))) {
        runs.push({ type: 'run', children: [{ type: 'break', break: 'page' }] });
        breaks.push(null);
      }
      return true;
    };

    for (const block of body.children) {
      if (block.type !== 'paragraph') {
        blocks.push(block);
        continue;
      }
      if (block.pageBreakBefore) forceBefore();
      let current = [];
      let fragment = block;
      for (const run of block.children) {
        if (run.type !== 'run') {
          current.push(run);
          continue;
        }
        let start = 0;
        for (let i = 0; i < run.children.length; i++) {
          const item = run.children[i];
          const cached = item.break === 'lastRenderedPageBreak';
          if (item.break !== 'page' && !(cached && allowCached)) continue;
          const children = run.children.slice(start, i);
          start = i + 1;
          if (cached && !current.length && !children.length) {
            forceBefore();
            continue;
          }
          // The bundled renderer looks for only the first page break in each paragraph.
          // Splitting the render model keeps nested formatting and the original XML intact.
          children.push({ type: 'break', break: 'page' });
          current.push({ ...run, children });
          blocks.push({ ...fragment, children: current, sectionProps: undefined });
          // This is still the same paragraph. The first-line indent and
          // list label have already been printed on the previous sheet.
          fragment = { ...block, cssStyle: { ...block.cssStyle, 'text-indent': '0',
            'margin-top': '0', '$data-office-continuation': '1' } };
          breaks.push(null);
          if (breaks.length >= limit) throw new Error('Too many Word pages');
          current = [];
        }
        if (start < run.children.length || !start) current.push(start ? { ...run, children: run.children.slice(start) } : run);
      }
      if (current.length || !block.children.length || block.sectionProps) {
        blocks.push({ ...fragment, children: current });
        if (block.sectionProps) breaks.push(sections[++section]?.type === 'continuous');
      }
    }
    body.children = blocks;
    return breaks;
  }

  function joinSections(pages, breaks) {
    if (breaks.length !== pages.length - 1) return;
    for (let i = breaks.length - 1; i >= 0; i--) {
      if (!breaks[i]) continue;
      const before = pages[i], after = pages[i + 1];
      if ((before.style.width && after.style.width && before.style.width !== after.style.width) ||
        (before.style.minHeight && after.style.minHeight && before.style.minHeight !== after.style.minHeight)) continue;
      const first = after.querySelector(':scope > article');
      if (!first) continue;
      for (const article of before.querySelectorAll(':scope > article')) {
        article.style.marginBottom = '0';
        first.before(article);
      }
      before.remove();
      pages.splice(i, 1);
    }
  }

  // A page break (null) keeps the current section. A section break (true for
  // continuous, false otherwise) advances it. Articles survive joins and their
  // data attributes also survive cloneNode(false) when a page is split.
  function pageBorderSections(body, pages, breaks) {
    const sections = all(body, 'sectPr').filter(section => section.parentElement === body ||
      (section.parentElement?.localName === 'pPr' && section.parentElement.parentElement?.parentElement === body));
    const borders = sections.map(section => child(section, 'pgBorders'));
    let index = 0, section = 0;
    for (const page of pages) {
      for (const article of page.querySelectorAll(':scope > article')) {
        article.dataset.officeSection = String(section);
        if (breaks[index++] != null) ++section;
      }
    }
    return borders.some(Boolean) ? borders : undefined;
  }

  function pageBorderSide(edge, fallback) {
    const value = attribute(edge, 'val');
    if (!value || value === 'none' || value === 'nil') return;
    const style = value === 'dotted' ? 'dotted' :
      /dash/i.test(value) ? 'dashed' : /double|triple|thinThick|thickThin/i.test(value) ? 'double' : 'solid';
    const color = attribute(edge, 'color');
    const size = Math.min(96, Number(attribute(edge, 'sz')) || 4);
    // w:sz is in eighths of a point, w:space in whole points. The browser
    // rounds CSS borders to whole pixels and needs three for two strokes.
    const width = Math.max(style === 'double' ? 3 : 1, Math.round(size / 6));
    return { width, space: Math.max(0, Number(attribute(edge, 'space')) || 0) * 4 / 3,
      stroke: width + 'px ' + style + ' ' + (/^[\da-f]{6}$/i.test(color) ? '#' + color : fallback) };
  }

  // Paint only after pagination. The layer uses the section's existing containing
  // block, never a CSS border on the page itself, so it cannot move body text.
  function paintPageBorders(pages, borders) {
    if (!borders) return;
    const seen = new Set();
    const layers = [];
    for (const page of pages) {
      const articles = [...page.querySelectorAll(':scope > article')];
      const id = articles[0]?.dataset.officeSection;
      const first = !seen.has(id);
      for (const article of articles) seen.add(article.dataset.officeSection);
      const border = borders[id];
      if (!border) continue;
      const display = attribute(border, 'display');
      if ((display === 'firstPage' && !first) || (display === 'notFirstPage' && first)) continue;
      const fromPage = attribute(border, 'offsetFrom') === 'page';
      const back = attribute(border, 'zOrder') === 'back';
      const css = getComputedStyle(page);
      const layer = document.createElement('div');
      layer.className = 'office-page-border';
      layer.setAttribute('aria-hidden', 'true');
      Object.assign(layer.style, { position: 'absolute', pointerEvents: 'none', boxSizing: 'border-box',
        zIndex: back ? '-1' : '2' });
      let visible = false;
      for (const name of ['Top', 'Right', 'Bottom', 'Left']) {
        const side = name.toLowerCase();
        const edge = pageBorderSide(child(border, side), css.color);
        const half = (side === 'left' || side === 'right' ? page.clientWidth : page.clientHeight) / 2;
        const width = edge?.width || 0;
        const space = edge?.space || 0;
        const inset = fromPage ? space : px(css['padding' + name]) - space - width;
        layer.style[side] = Math.max(0, Math.min(half - width, inset)) + 'px';
        if (edge && width <= half) {
          layer.style['border' + name] = edge.stroke;
          visible = true;
        }
      }
      if (visible) layers.push({ page, layer, back });
    }
    // Read all margins first, so a long document does not reflow once per border.
    for (const { page, layer, back } of layers) {
      if (back) page.style.zIndex = '0';
      page.appendChild(layer);
    }
  }

  async function load(bytes, zip, allowCached = true, current = () => true) {
    const local = await officeContent.localView(zip, current);
    const xml = await officeContent.read(local, 'word/document.xml');
    const styles = await officeContent.read(local, 'word/styles.xml');
    const resolveStyle = paragraphStyle(styles);
    const equations = await officeMath.prepareWord(local, xml, current, properties =>
      Number(attribute(resolveStyle(properties).run('sz'), 'val')) * 2 / 3);
    const view = equations.view;
    if (view !== zip) {
      bytes = await view.generateAsync({ type: 'uint8array', compression: 'DEFLATE' });
      zip = view;
    }
    if (!current()) throw new Error('请求已取消');
    const root = document.createElement('div');
    const body = child(xml?.documentElement, 'body');
    if (!body) throw new Error('Missing Word document');
    const settings = await officeContent.read(zip, 'word/settings.xml');
    const numbering = await officeContent.read(zip, 'word/numbering.xml');
    const fallback = await legacyEastAsianFaces(zip, settings, styles);
    const options = { breakPages: true, useBase64URL: true, renderAltChunks: false };
    const documentModel = await docx.parseAsync(bytes, options);
    const theme = await officeContent.read(zip, 'word/theme/theme1.xml');
    // A linked paragraph/character pair must target different element types.
    // x2t can emit a paragraph link to the default paragraph instead. Rendering
    // that link a second time would overwrite headings with the body style.
    const styleList = documentModel.stylesPart?.styles || [];
    const styleMap = new Map(styleList.map(s => [s.id, s]));
    for (const s of styleList) {
      if (s.linked && styleMap.get(s.linked)?.target === s.target) s.linked = null;
    }
    const readings = [];
    if (allowCached) allowCached = await usableBreaks(zip, body);
    const normal = all(styles, 'style').find(s => attribute(s, 'type') === 'paragraph' &&
      (attribute(s, 'styleId') === 'Normal' || (attribute(s, 'default') && !off(attribute(s, 'default')))));
    const eastAsiaLanguage = attribute(all(settings, 'themeFontLang')[0], 'eastAsia') ||
      attribute(child(child(normal, 'rPr'), 'lang'), 'eastAsia') ||
      attribute(child(child(all(styles, 'rPrDefault')[0], 'rPr'), 'lang'), 'eastAsia') || '';
    const chineseGrid = /^zh(?:-|$)/i.test(eastAsiaLanguage);
    const paragraphs = bindParagraphs(documentModel.documentPart.body, body,
      themeFonts(theme, settings, styles), allowCached, readings, styles, resolveStyle, chineseGrid);
    const breaks = prepareBreaks(documentModel.documentPart.body, allowCached);
    const sections = all(body, 'sectPr');
    const gridFooter = chineseGrid && sections.length && sections.every(section =>
      attribute(child(section, 'type'), 'val') !== 'continuous' &&
      ['lines', 'linesAndChars'].includes(attribute(child(section, 'docGrid'), 'type')));
    const margins = await bindMargins(documentModel, zip, current, gridFooter);
    const tabs = markTabs(documentModel, styles);
    const bands = officeWordMargins.prepare(documentModel.documentPart.body, settings);
    await docx.renderDocument(documentModel, root, root, options);
    if (!current()) throw new Error('请求已取消');
    for (const anchor of root.querySelectorAll('a[href]')) anchor.removeAttribute('href');
    const templates = bands.collect(root);
    const pages = [...root.querySelectorAll('section.docx')];
    const notes = await bindNotes(root, body, settings, zip);
    const borders = pageBorderSections(body, pages, breaks);
    joinSections(pages, breaks);
    if (notes) pages.forEach((page, i) => arrangeNotes(page, notes, i === pages.length - 1));
    if (!pages.length || pages.length > limit) throw new Error('Invalid Word page count');
    const diagrams = await officeDiagrams.word(zip, xml, theme, current);
    const pictures = await officeWordShapes.pictures(zip, body, current);
    root.append(...templates);
    const { anchors, picturesReady } = drawingSlots(root, body, theme, diagrams, pictures, margins);
    if (readings.length) officeWordText.readings(root, readings);
    const sources = normalizeTables(root, body);
    // Keep the committed document untouched until the new document has fully paginated.
    const measure = document.createElement('div');
    Object.assign(measure.style, { position: 'fixed', inset: '0', opacity: '0', pointerEvents: 'none', overflow: 'hidden' });
    measure.append(root);
    document.body.append(measure);
    try {
      endSoftBreaks(root);
      applyFontStacks(root);
      officeMath.mountWord(root, equations);
      await picturesReady();
      await Promise.allSettled([...root.querySelectorAll('img')].map(image => image.decode()));
      root.getBoundingClientRect();
      await document.fonts.ready;
      if (!current()) throw new Error('请求已取消');
      templates.forEach(t => t.remove());
      positionTables(root, body);
      applyGrid(root, body, settings, styles, sources, paragraphs, fallback, resolveStyle, chineseGrid);
      compactTableMarks(root, settings);
      balanceSpaces(root, settings);
      numberLists(root, numbering);
      alignRunBaselines(root, paragraphs);
      alignTabs(root, tabs, settings);
      fitJustified(root);
      constrainRows(root, sources);
      const suppressTop = all(settings, 'suppressTopSpacing')[0];
      for (let i = 0; i < pages.length; i++) {
        bands.place(pages, i);
        if (suppressTop && !off(attribute(suppressTop, 'val'))) suppressTopSpacing(pages[i]);
        const continuation = splitPage(pages[i], notes);
        if (!continuation) continue;
        if (pages.length >= limit) throw new Error('Too many Word pages');
        pages.splice(i + 1, 0, continuation);
        arrangeNotes(pages[i], notes, false);
        arrangeNotes(continuation, notes, i + 2 === pages.length);
      }
      if (!notes) flowLastColumns(pages[pages.length - 1]);
      bands.number(pages);
      positionAnchors(root, anchors);
      paintPageBorders(pages, borders);
      return { root, pages, count: pages.length };
    } finally {
      measure.remove();
    }
  }

  window.officeWord = { load };
})();
