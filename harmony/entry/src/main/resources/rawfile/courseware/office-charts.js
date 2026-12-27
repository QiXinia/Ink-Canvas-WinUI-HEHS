// In-package DrawingML chart caches. Captured before pptxviewjs installs its own globals.
(() => {
  'use strict';
  const ChartJS = window.Chart;
  const drawings = 'http://schemas.openxmlformats.org/drawingml/2006/main';
  const refs = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships';
  const all = (node, name) => Array.from(node?.getElementsByTagNameNS('*', name) ?? []);
  const direct = (node, name) => Array.from(node?.children ?? []).find(child => child.localName === name);
  const value = (node, name) => direct(node, name)?.getAttribute('val');
  const enabled = node => !!node && !/^(?:0|false|off)$/i.test(node.getAttribute('val'));
  const defaults = ['#4f81bd', '#c0504d', '#9bbb59', '#8064a2', '#4bacc6', '#f79646'];
  const formats = new Map([
    ['barChart', 'bar'], ['lineChart', 'line'], ['pieChart', 'pie'], ['doughnutChart', 'doughnut'],
    ['areaChart', 'line'], ['radarChart', 'radar'], ['scatterChart', 'scatter'], ['bubbleChart', 'bubble']
  ]);
  const labels = new WeakMap();
  const maxPoints = 4096;

  function rgb(node) {
    const hex = value(node, 'srgbClr');
    return /^[0-9a-f]{6}$/i.test(hex) ? '#' + hex : null;
  }

  function color(node, palette) {
    const fill = direct(node, 'solidFill');
    const accent = /^accent([1-6])$/.exec(value(fill, 'schemeClr'));
    return rgb(fill) || (accent && palette[Number(accent[1]) - 1]);
  }

  function caption(node) {
    if (!node) return '';
    const parts = all(node, 'p').map(p => all(p, 't').map(t => t.textContent).join(''));
    return (parts.length ? parts.join(' ') : all(node, 'v')[0]?.textContent || '').trim().slice(0, 1000);
  }

  // Use the displayed data cache, without evaluating formulas or opening embedded workbooks.
  // Preserve original point indices so a missing observation remains a gap in its series.
  function cache(node) {
    const output = [];
    for (const pt of all(node, 'pt')) {
      const index = Number(pt.getAttribute('idx'));
      if (!Number.isInteger(index) || index < 0 || index >= maxPoints) continue;
      const item = direct(pt, 'v')?.textContent ?? '';
      if (item) output[index] = item.slice(0, 1000);
    }
    return output;
  }

  function readChart(doc, theme) {
    const chart = direct(doc.documentElement, 'chart');
    const plot = direct(chart, 'plotArea');
    const series = all(plot, 'ser');
    if (!series.length || series.length > 64) return;
    const family = node => node.localName.replace('3DChart', 'Chart');
    const palette = defaults.map((fallback, index) => rgb(direct(theme, 'accent' + (index + 1))) || fallback);
    const categories = [], datasets = [], entries = [];
    let points = 0;
    for (const [i, ser] of series.entries()) {
      const group = ser.parentElement;
      const type = formats.get(family(group));
      if (!type) return;
      const circular = type === 'pie' || type === 'doughnut';
      const scatter = type === 'scatter' || type === 'bubble';
      const x = cache(direct(ser, scatter ? 'xVal' : 'cat'));
      const y = cache(direct(ser, scatter ? 'yVal' : 'val'));
      const radii = type === 'bubble' ? cache(direct(ser, 'bubbleSize')) : [];
      points += y.length;
      if (points > 16384) return;
      if (!y.length) continue;
      const label = caption(direct(ser, 'tx'));
      for (let n = 0; n < x.length; n++) if (x[n] && !categories[n]) categories[n] = x[n];
      const props = direct(ser, 'spPr');
      const line = color(direct(props, 'ln'), palette);
      const fill = color(props, palette) || line || palette[i % palette.length];
      const colors = Array.from({ length: y.length }, (_, n) =>
        circular || enabled(direct(group, 'varyColors')) ? palette[n % palette.length] : fill);
      for (const point of all(ser, 'dPt')) {
        const index = Number(value(point, 'idx'));
        if (!Number.isInteger(index) || index < 0 || index >= colors.length) continue;
        const override = color(direct(point, 'spPr'), palette);
        if (override) colors[index] = override;
      }
      const data = Array.from({ length: y.length }, (_, n) => {
        if (!Number.isFinite(Number(y[n]))) return null;
        if (!scatter) return Number(y[n]);
        const xv = Number(x[n]);
        if (!Number.isFinite(xv)) return null;
        const radius = Math.min(40, Math.sqrt(Math.abs(Number(radii[n])) || 0));
        return type === 'bubble' ? { x: xv, y: Number(y[n]), r: radius } : { x: xv, y: Number(y[n]) };
      });
      const area = family(group) === 'areaChart';
      const drawLine = type === 'line' || type === 'radar' || (scatter && /^line|^smooth/.test(value(group, 'scatterStyle')));
      const dataLabels = direct(ser, 'dLbls') || direct(group, 'dLbls');
      const marker = value(direct(ser, 'marker'), 'symbol');
      datasets.push({ type, label, data, fill: area, backgroundColor: drawLine ? fill : colors,
        borderColor: drawLine ? line || fill : circular ? '#fff' : line || fill,
        borderWidth: drawLine ? 3 : circular ? 1 : 0, pointRadius: marker === 'none' || area ? 0 : 4,
        showLine: !!drawLine, tension: enabled(direct(ser, 'smooth')) ? 0.3 : 0 });
      entries.push({ label, x, y, dataLabels });
    }
    if (!datasets.length) return;
    return { type: datasets[0].type, group: series[0].parentElement, chart, plot, title: caption(direct(chart, 'title')),
      entries, categories, datasets, palette };
  }

  function chartFont(node, base, unit, title = false) {
    const properties = direct(node, 'txPr') ?? (title ? direct(node, 'tx') : undefined);
    const run = all(properties, 'rPr')[0] ?? all(properties, 'defRPr')[0];
    const size = Number(run?.getAttribute('sz'));
    const family = direct(run, 'latin')?.getAttribute('typeface');
    const specified = size >= 100 && size <= 12000;
    const weight = /^(?:1|true|on)$/i.test(run?.getAttribute('b')) ? 'bold' : 'normal';
    return {
      size: Math.max(7, Math.round(specified ? size / 100 * unit : base.size)),
      family: family && /^[\p{L}\p{N} ._-]{1,90}$/u.test(family) ? '"' + family + '", ' + base.family : base.family,
      weight
    };
  }

  function chartLine(node, model, unit) {
    const line = direct(direct(node, 'spPr'), 'ln');
    const width = Number(line?.getAttribute('w'));
    return {
      display: !direct(line, 'noFill') && !(line?.hasAttribute('w') && width === 0),
      color: color(line, model.palette) || '#333333',
      width: Math.max(1, Math.round((width > 0 && width < 127000 ? width / 12700 : .75) * unit))
    };
  }

  function axisOptions(node, font, model, unitScale) {
    const scale = direct(node, 'scaling');
    const title = caption(direct(node, 'title'));
    const unit = Number(value(node, 'majorUnit'));
    const major = direct(node, 'majorGridlines');
    const lines = chartLine(major, model, unitScale);
    const axis = chartLine(node, model, unitScale);
    const ticks = chartFont(node, font, unitScale);
    const result = {
      display: !enabled(direct(node, 'delete')), reverse: value(scale, 'orientation') === 'maxMin',
      title: { display: !!title, text: title, font: chartFont(direct(node, 'title'), ticks, unitScale, true) },
      border: axis,
      grid: { display: !!major || value(node, 'majorTickMark') === 'out',
        drawOnChartArea: !!major && lines.display, drawTicks: value(node, 'majorTickMark') !== 'none',
        color: lines.color, lineWidth: lines.width, tickLength: Math.max(3, Math.round(ticks.size / 3)),
        tickWidth: axis.width, tickColor: axis.color },
      ticks: { display: value(node, 'tickLblPos') !== 'none', font: ticks, color: '#202020',
        padding: Math.round(ticks.size * .3), maxTicksLimit: 12 }
    };
    for (const bound of ['min', 'max']) {
      const num = Number(value(scale, bound));
      if (Number.isFinite(num)) result[bound] = num;
    }
    if (Number.isFinite(unit) && unit > 0) result.ticks.stepSize = unit;
    return result;
  }

  function drawLabels(model, font) {
    return {
      id: 'officeLabels',
      afterDatasetsDraw(chart) {
        const ctx = chart.ctx;
        ctx.save();
        ctx.font = font.size + 'px sans-serif';
        ctx.textAlign = 'center';
        ctx.fillStyle = '#222';
        for (const [i, entry] of model.entries.entries()) {
          const labels = entry.dataLabels;
          const percent = enabled(direct(labels, 'showPercent'));
          const name = enabled(direct(labels, 'showCatName'));
          const amount = enabled(direct(labels, 'showVal'));
          if (!percent && !name && !amount) continue;
          const total = entry.y.reduce((sum, item) => sum + Math.abs(Number(item) || 0), 0);
          const circular = ['pie', 'doughnut'].includes(model.datasets[i].type);
          const geometry = chart.getDatasetMeta(i).data;
          for (const [index, point] of geometry.entries()) {
            if (!point || point.skip || !entry.y[index]) continue;
            const at = point.tooltipPosition(true);
            const caption = [
              name ? entry.x[index] : '', amount ? entry.y[index] : '',
              percent && total ? Math.round(100 * Math.abs(Number(entry.y[index])) / total) + '%' : ''
            ].filter(Boolean).join(' ');
            if (caption) ctx.fillText(caption, at.x, at.y + (circular ? font.size / 3 : -4));
          }
        }
        ctx.restore();
      }
    };
  }

  // In an overlaid legend the plot keeps its original width. Chart.js normally reserves
  // an entire column. Place a vertical legend inside the plot before the canvas is drawn.
  function overlayLegend(position) {
    return { id: 'officeLegend', afterLayout({ legend, chartArea }) {
      if (!legend || !chartArea || !legend.width) return;
      legend.left = position === 'left' ? chartArea.left : Math.max(chartArea.left, chartArea.right - legend.width);
      legend.right = legend.left + legend.width;
      legend.top = chartArea.top;
      legend.bottom = chartArea.bottom;
      legend.height = chartArea.height;
    } };
  }

  function config(model, font, unit) {
    const { type, chart, group, plot, title, categories, datasets } = model;
    const legend = direct(chart, 'legend');
    const titleNode = direct(chart, 'title');
    const titleFont = chartFont(titleNode, { ...font, size: font.size * 1.2 }, unit, true);
    const legendFont = chartFont(legend, font, unit);
    const position = { t: 'top', b: 'bottom', l: 'left', r: 'right', tr: 'right' }[value(legend, 'legendPos')] || 'right';
    const overlay = legend && ['left', 'right'].includes(position) &&
      (!direct(legend, 'overlay') || enabled(direct(legend, 'overlay')));
    const options = {
      animation: false, responsive: false, maintainAspectRatio: false, events: [], devicePixelRatio: 1,
      layout: { padding: Math.round(font.size * 0.65) },
      plugins: {
        tooltip: { enabled: false },
        title: { display: !!title, text: title, color: '#202020', font: titleFont },
        legend: { display: !!legend, position: overlay ? 'chartArea' : position,
          labels: { font: legendFont, color: '#202020', boxWidth: legendFont.size * .75, boxHeight: legendFont.size * .75 } }
      }
    };
    if (type === 'pie' || type === 'doughnut') {
      options.rotation = Number(value(group, 'firstSliceAng')) || 0;
      if (type === 'doughnut') options.cutout = Math.min(95, Math.max(10, Number(value(group, 'holeSize')) || 50)) + '%';
    } else if (type !== 'radar') {
      const horizontal = value(group, 'barDir') === 'bar';
      const stacked = /^(stacked|percentStacked)$/.test(value(group, 'grouping'));
      const axes = all(plot, 'valAx');
      const category = direct(plot, 'catAx') || direct(plot, 'dateAx') || (axes.length > 1 && axes[0]);
      const values = axes[axes.length - 1];
      const numeric = axisOptions(values, font, model, unit);
      const labels = axisOptions(category, font, model, unit);
      numeric.stacked = labels.stacked = stacked;
      if (type === 'bar') {
        numeric.beginAtZero = true;
        if (numeric.max === undefined) numeric.grace = '5%';
        const gap = Number(value(group, 'gapWidth'));
        options.categoryPercentage = gap >= 0 ? Math.min(1, datasets.length / (datasets.length + gap / 100)) : 0.58;
        options.barPercentage = 1;
      }
      options.indexAxis = horizontal ? 'y' : 'x';
      options.scales = horizontal ? { x: numeric, y: labels } : { x: labels, y: numeric };
      if (value(group, 'grouping') === 'percentStacked') {
        const totals = [];
        for (const { data } of datasets) {
          for (let i = 0; i < data.length; i++) totals[i] = (totals[i] || 0) + Math.abs(data[i] || 0);
        }
        for (const series of datasets) {
          series.data = series.data.map((y, index) => y === null || !totals[index] ? null : y / totals[index]);
        }
        numeric.ticks.callback = tick => Math.round(tick * 100) + '%';
      }
    }
    const plugins = [drawLabels(model, font)];
    if (overlay) plugins.push(overlayLegend(position));
    return { type, data: { labels: categories, datasets }, options, plugins };
  }

  function textRows(model, ticks) {
    const category = model.categories.filter(Boolean);
    const rows = [...ticks];
    if (!['pie', 'doughnut'].includes(model.type)) rows.push(category.join('\t'));
    rows.push(model.title);
    if (['pie', 'doughnut'].includes(model.type)) rows.push(category.join('\t'));
    for (const entry of model.entries) rows.push(entry.label);
    for (const entry of model.entries) rows.push(entry.y.map(item => item || '').join('\t'));
    return rows.filter(Boolean);
  }

  // Render into a bounded, temporary PNG at the frame's original position in the shape tree.
  // This keeps normal clipping, rotation, entrance timing and objects in front of the chart.
  function raster(model, transform, budget) {
    if (!ChartJS || budget.charts <= 0 || budget.bytes <= 0) return;
    const extent = direct(transform, 'ext');
    const w = Number(extent?.getAttribute('cx')), h = Number(extent?.getAttribute('cy'));
    if (!(w > 0 && h > 0 && w < 1e9 && h < 1e9)) return;
    const resolution = Math.min(1800 / Math.max(w, h), 2 / 9525);
    const width = Math.max(1, Math.round(w * resolution)), height = Math.max(1, Math.round(h * resolution));
    if (width < 30 || height < 30 || width * height > budget.pixels) return;
    budget.charts--;
    budget.pixels -= width * height;
    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;
    const unit = 12700 * resolution;
    const base = { size: Math.max(9, Math.round(11 * unit)), family: 'Arial, Roboto, "HarmonyOS Sans", "Noto Sans", "Noto Sans CJK SC", sans-serif' };
    let instance;
    try {
      const font = chartFont(model.chart.parentElement, base, unit);
      instance = new ChartJS(canvas, config(model, font, unit));
      const ticks = [];
      for (const axis of Object.values(instance.scales)) {
        if (!axis.options.display || axis.type === 'category') continue;
        if (axis.options.title?.display) ticks.push(String(axis.options.title.text));
        for (const tick of axis.ticks) if (tick.label != null) ticks.push(String(tick.label));
      }
      const src = canvas.toDataURL('image/png').split(',')[1];
      if (!src || src.length > budget.bytes) return;
      budget.bytes -= src.length;
      return { src, ticks };
    } catch {
      // An unsupported chart still retains its source frame for the presentation viewer.
      return;
    } finally {
      (instance || ChartJS.getChart(canvas))?.destroy();
      canvas.width = canvas.height = 0;
    }
  }

  function picture(frame, nv, relId) {
    const doc = frame.ownerDocument;
    const create = (node, name) => {
      const element = doc.createElementNS(name.startsWith('p:') ? frame.namespaceURI : drawings, name);
      node.append(element);
      return element;
    };
    const picture = doc.createElementNS(frame.namespaceURI, 'p:pic');
    const props = create(picture, 'p:nvPicPr');
    props.append(nv.cloneNode(true));
    create(props, 'p:cNvPicPr');
    create(props, 'p:nvPr');
    const fill = create(picture, 'p:blipFill');
    create(fill, 'a:blip').setAttributeNS(refs, 'r:embed', relId);
    create(create(fill, 'a:stretch'), 'a:fillRect');
    const style = create(picture, 'p:spPr');
    const bounds = create(style, 'a:xfrm');
    const original = direct(frame, 'xfrm');
    for (const attr of ['rot', 'flipH', 'flipV']) if (original.hasAttribute(attr)) bounds.setAttribute(attr, original.getAttribute(attr));
    for (const child of original.children) bounds.append(child.cloneNode(true));
    const preset = create(style, 'a:prstGeom');
    preset.setAttribute('prst', 'rect');
    create(preset, 'a:avLst');
    frame.replaceWith(picture);
  }

  async function prepare(zip, part, frames, links, theme, budget, current = () => true, mapping) {
    const split = part.lastIndexOf('/');
    const relPart = part.slice(0, split + 1) + '_rels/' + part.slice(split + 1) + '.rels';
    const rels = await officeContent.read(zip, relPart);
    if (!rels) return false;
    const known = new Set(all(rels, 'Relationship').map(rel => rel.getAttribute('Id')));
    let update = false;
    const rows = new Map();
    const parent = part.split('/').slice(0, -1);
    const media = parent[0] === 'ppt' ? '../'.repeat(parent.length - 1) + 'media/' : '../'.repeat(parent.length) + 'ppt/media/';
    const palette = officeSlides.schemeColors(theme, mapping);
    for (const frame of frames) {
      const nv = direct(direct(frame, 'nvGraphicFramePr'), 'cNvPr');
      if (!nv) continue;
      let image;
      if (officeDiagrams.sourceRef(frame)) {
        const transform = direct(frame, 'xfrm');
        if (!transform || !direct(transform, 'ext')) continue;
        const model = await officeDiagrams.resolve(zip, frame, direct(transform, 'ext'),
          links, palette, budget.diagrams, current);
        if (!model) continue;
        if (model.omit) {
          officeDiagrams.unwrap(frame);
          frame.remove();
          update = true;
          continue;
        }
        rows.set(nv.getAttribute('id'), model.rows);
        if (!model.src && !model.fallback) continue;
        officeDiagrams.unwrap(frame);
        if (model.fallback) {
          picture(frame, nv, model.fallback);
          update = true;
          continue;
        }
        image = model;
      } else {
        const ref = direct(direct(direct(frame, 'graphic'), 'graphicData'), 'chart');
        const link = links.get(ref?.getAttributeNS(refs, 'id') || ref?.getAttribute('r:id'));
        if (!link?.type?.endsWith('/chart') || !zip.file(link.target) || budget.reads <= 0) continue;
        budget.reads--;
        const doc = await officeContent.read(zip, link.target);
        const model = doc && readChart(doc, theme);
        if (!model) continue;
        image = raster(model, direct(frame, 'xfrm'), budget);
        rows.set(nv.getAttribute('id'), textRows(model, image?.ticks ?? []));
      }
      if (!image) continue;
      let id, path;
      do {
        id = 'icChart' + (++budget.counter);
        path = 'ppt/media/' + id + '.png';
      } while (known.has(id) || zip.file(path));
      known.add(id);
      zip.file(path, image.src, { base64: true, compression: 'STORE' });
      const rel = rels.createElementNS(rels.documentElement.namespaceURI, 'Relationship');
      rel.setAttribute('Id', id);
      rel.setAttribute('Type', refs + '/image');
      rel.setAttribute('Target', media + id + '.png');
      rels.documentElement.append(rel);
      picture(frame, nv, id);
      update = true;
    }
    if (rows.size) {
      if (!labels.has(zip)) labels.set(zip, new Map());
      labels.get(zip).set(part, rows);
    }
    if (update) zip.file(relPart, officeContent.serialize(rels));
    return update;
  }

  async function finish(zip, budget) {
    if (!budget.counter) return;
    const types = await officeContent.read(zip, '[Content_Types].xml');
    if (!types || all(types, 'Default').some(node => node.getAttribute('Extension')?.toLowerCase() === 'png')) return;
    const def = types.createElementNS(types.documentElement.namespaceURI, 'Default');
    def.setAttribute('Extension', 'png');
    def.setAttribute('ContentType', 'image/png');
    types.documentElement.append(def);
    zip.file('[Content_Types].xml', officeContent.serialize(types));
  }

  window.officeCharts = {
    prepare, finish, rows: (zip, part) => labels.get(zip)?.get(part),
    budget: () => ({ charts: 128, reads: 256, pixels: 80 * 1024 * 1024, bytes: 16 * 1024 * 1024, counter: 0,
      diagrams: officeDiagrams.budget() })
  };
})();
