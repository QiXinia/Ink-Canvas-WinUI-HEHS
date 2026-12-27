// DrawingML corrections shared by the two local WebViews. Keep the bundled viewer unmodified.
(() => {
  'use strict';
  const direct = (node, name) => Array.from(node?.children ?? []).find(child => child.localName === name);
  const all = (node, name) => Array.from(node?.getElementsByTagNameNS('*', name) ?? []);
  const outerSpacing = new WeakMap();
  const flowingText = new WeakMap();
  const masterImages = new WeakMap();
  const standaloneText = new WeakMap();
  // Old symbol fonts use the private-use area for bullets. On a device without the
  // font, the fallback can show the Latin key (l or u) instead of the intended symbol.
  const symbolBullets = new Map([['\uf06c', '●'], ['\uf075', '◆'], ['\uf0a7', '▪'], ['\uf0b7', '•']]);

  // DrawingML guide formulas provide coordinates for custom paths. The
  // viewer otherwise parses guide names as zero and omits arc commands.
  // https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.drawing.shapeguide.formula
  const angleUnit = Math.PI / 10800000;
  const numeric = /^-?\d{1,13}(?:\.\d{1,5})?$/;
  const customByZip = new WeakMap();
  function guideValues(geometry, width, height) {
    const min = Math.min(width, height), max = Math.max(width, height);
    const values = new Map(Object.entries({ l: 0, t: 0, r: width, b: height, w: width, h: height,
      hc: width / 2, vc: height / 2, ss: min, ls: max,
      cd2: 10800000, cd4: 5400000, cd8: 2700000, '3cd4': 16200000, '3cd8': 8100000, '5cd8': 13500000, '7cd8': 18900000 }));
    for (const [key, size] of [['wd', width], ['hd', height], ['ssd', min]]) {
      for (const divisor of [2, 3, 4, 5, 6, 8, 10, 12, 16, 32]) values.set(key + divisor, size / divisor);
    }
    const value = id => numeric.test(id) ? Number(id) : values.get(id);
    const guides = [...(direct(geometry, 'avLst')?.children ?? []), ...(direct(geometry, 'gdLst')?.children ?? [])];
    if (guides.length > 8192) return;
    const formulas = {
      val: a => a, '+-': (a,b,c) => a + b - c, '*/': (a,b,c) => c ? a * b / c : 0,
      '+/': (a,b,c) => c ? (a+b) / c : 0, '?:': (a,b,c) => a > 0 ? b : c,
      abs: Math.abs, sqrt: Math.sqrt, max: (a,b) => Math.max(a,b), min: (a,b) => Math.min(a,b),
      mod: Math.hypot, pin: (a,b,c) => Math.min(c, Math.max(a,b)),
      at2: (a,b) => Math.atan2(b,a) / angleUnit, sin: (a,b) => a * Math.sin(b * angleUnit),
      cos: (a,b) => a * Math.cos(b * angleUnit), tan: (a,b) => a * Math.tan(b * angleUnit),
      sat2: (a,b,c) => a * Math.sin(Math.atan2(c,b)), cat2: (a,b,c) => a * Math.cos(Math.atan2(c,b))
    };
    for (const guide of guides) {
      const name = guide.getAttribute('name'), formula = guide.getAttribute('fmla');
      if (!name || name.length > 64 || !formula || formula.length > 128) continue;
      const [op, ...args] = formula.trim().split(/\s+/);
      if (args.length > 3 || !Object.hasOwn(formulas, op)) continue;
      const terms = args.map(value);
      if (!terms.every(Number.isFinite)) continue;
      const result = formulas[op](...terms);
      if (Number.isFinite(result)) values.set(name, result);
    }
    return value;
  }

  function resolveGuidePoints(geometry) {
    if (!direct(geometry, 'gdLst')?.childElementCount && !direct(geometry, 'avLst')?.childElementCount) return false;
    const extent = direct(direct(geometry.parentElement, 'xfrm'), 'ext');
    const w = Number(extent?.getAttribute('cx')), h = Number(extent?.getAttribute('cy'));
    const resolve = guideValues(geometry, w, h);
    if (!resolve) return false;
    let updated = false;
    for (const point of all(direct(geometry, 'pathLst'), 'pt')) {
      for (const key of ['x', 'y']) {
        const token = point.getAttribute(key);
        if (!token || numeric.test(token)) continue;
        const distance = resolve(token);
        if (Number.isFinite(distance) && Math.abs(distance) <= 1e9) {
          point.setAttribute(key, String(Math.round(distance)));
          updated = true;
        }
      }
    }
    return updated;
  }

  function customPaths(geometry, width, height, budget) {
    const nodes = direct(geometry, 'pathLst')?.children;
    if (!nodes?.length || nodes.length > 128) return;
    const value = guideValues(geometry, width, height);
    if (!value) return;
    const paths = [];
    for (const item of nodes) {
      const w = Number(item.getAttribute('w') || width), h = Number(item.getAttribute('h') || height);
      if (!(w > 0 && h > 0 && w <= 1e9 && h <= 1e9)) return;
      const shape = new Path2D();
      let current, start;
      const project = (x,y) => [x / w, y / h];
      const valid = (x,y) => project(x,y).every(n => Number.isFinite(n) && Math.abs(n) <= 64);
      for (const command of item.children) {
        if (--budget.left < 0) return;
        const type = command.localName;
        if (type === 'close') {
          if (!start) return;
          shape.closePath();
          current = start;
        } else if (type === 'arcTo') {
          const [rx, ry, st, sw] = ['wR','hR','stAng','swAng'].map(a => value(command.getAttribute(a)));
          if (!current || !(rx > 0 && ry > 0 && valid(rx, ry) && Number.isFinite(st) && Math.abs(sw) <= 21600000)) return;
          const a = st * angleUnit, b = (st + sw) * angleUnit;
          // The authored angles are rays from the ellipse center.
          // Canvas uses parametric ellipse angles, which differ when rx != ry.
          const param = angle => Math.atan2(rx * Math.sin(angle), ry * Math.cos(angle));
          const from = param(a);
          let to = param(b);
          if (Math.abs(sw) === 21600000) to = from + Math.sign(sw) * 2 * Math.PI;
          else if (sw > 0 && to < from) to += 2 * Math.PI;
          else if (sw < 0 && to > from) to -= 2 * Math.PI;
          const center = [current[0] - rx * Math.cos(from), current[1] - ry * Math.sin(from)];
          if (!valid(...center)) return;
          shape.ellipse(...project(...center), rx/w, ry/h, 0, from, to, sw < 0);
          current = [center[0] + rx * Math.cos(to), center[1] + ry * Math.sin(to)];
        } else {
          const count = { moveTo: 1, lnTo: 1, quadBezTo: 2, cubicBezTo: 3 }[type];
          const points = [...command.children].map(p => ['x','y'].map(a => value(p.getAttribute(a))));
          if (!count || points.length !== count || !points.every(pt => valid(...pt)) || (!current && type !== 'moveTo')) return;
          const coords = points.flatMap(pt => project(...pt));
          current = points.at(-1);
          if (type === 'moveTo') { shape.moveTo(...coords); start = current; }
          else if (type === 'lnTo') shape.lineTo(...coords);
          else if (type === 'quadBezTo') shape.quadraticCurveTo(...coords);
          else shape.bezierCurveTo(...coords);
        }
      }
      paths.push({ shape, fill: item.getAttribute('fill') !== 'none', stroke: !/^(?:0|false|off)$/.test(item.getAttribute('stroke')) });
    }
    return paths;
  }

  function collectCustomPaths(doc, zip, part) {
    let packagePaths = customByZip.get(zip);
    if (!packagePaths) customByZip.set(zip, packagePaths = { parts: new Map(), left: 65536 });
    if (packagePaths.left <= 0) return;
    const paths = new Map();
    for (const geometry of all(doc, 'custGeom')) {
      if (!direct(geometry, 'gdLst')?.childElementCount && !all(geometry, 'arcTo').length) continue;
      const props = geometry.parentElement;
      const id = direct(direct(props?.parentElement, 'nvSpPr'), 'cNvPr')?.getAttribute('id');
      const ext = direct(direct(props, 'xfrm'), 'ext');
      const w = Number(ext?.getAttribute('cx')), h = Number(ext?.getAttribute('cy'));
      if (!id || id.length > 32 || !(w > 0 && h > 0 && w <= 1e9 && h <= 1e9)) continue;
      const path = customPaths(geometry, w, h, packagePaths);
      if (path) paths.set(id, path);
    }
    if (paths.size) packagePaths.parts.set(part, paths);
  }

  function drawCustomPaths(drawing, map) {
    const graphics = drawing?.graphics;
    const original = graphics?.drawCustomGeometry;
    if (typeof original !== 'function') return;
    graphics.drawCustomGeometry = function (geometry, x, y, width, height, fill, line, weight) {
      const loaded = map.get(geometry);
      if (!loaded || !(width > 0 && height > 0)) return original.apply(this, arguments);
      const canonical = paint => (!paint || paint === 'none' || paint === 'null') ? null : this.colorToRgb(paint);
      const fillColor = canonical(fill), lineColor = canonical(line);
      const ctx = this.context;
      ctx.save();
      try {
        const stroke = loaded.stroke;
        // Transform the path itself. The authored pen width remains in
        // display pixels even when the custom shape is very asymmetric.
        const transform = new DOMMatrix([width, 0, 0, height, x, y]);
        for (const path of loaded.paths) {
          const scaled = new Path2D();
          scaled.addPath(path.shape, transform);
          if (fillColor && path.fill) {
            ctx.fillStyle = fillColor;
            ctx.fill(scaled);
          }
          if (lineColor && path.stroke) {
            ctx.strokeStyle = lineColor;
            ctx.lineWidth = Math.max(.5, Math.min(256, (weight || .75) * 96 / 25.4));
            drawing.applyStrokeStyle?.(ctx, stroke, ctx.lineWidth);
            ctx.stroke(scaled);
          }
        }
      } finally { ctx.restore(); }
    };
  }

  // The view model uses half of DrawingML's default text margins. Resolve only absent
  // insets after placeholder inheritance so explicit zero and master values still win.
  async function prepare(doc, zip, part, patterns, master) {
    if (master) await collectMaster(zip, part, master);
    collectCustomPaths(doc, zip, part);
    let changed = await tiledFills(doc, zip, part, patterns);
    for (const shape of all(doc, 'sp')) {
      const body = direct(direct(shape, 'txBody'), 'bodyPr');
      if (!body) continue;
      const placeholder = direct(direct(direct(shape, 'nvSpPr'), 'nvPr'), 'ph');
      // Standalone text boxes default to the top. The viewer can copy a
      // centered layout default into them when no anchor is serialized.
      if (!placeholder) {
        const textBody = body.parentElement;
        const meta = { anchor: body.getAttribute('anchor') || 't', paragraphs: [] };
        const id = direct(direct(shape, 'nvSpPr'), 'cNvPr')?.getAttribute('id');
        const paragraphs = [...textBody.children].filter(node => node.localName === 'p');
        for (const paragraph of paragraphs.slice(0, 256)) {
          const props = direct(paragraph, 'pPr');
          const percent = name => {
            const value = Number(direct(direct(props, name), 'spcPct')?.getAttribute('val'));
            return value >= 0 && value <= 400000 ? value / 100000 : undefined;
          };
          const metrics = { before: percent('spcBef'), after: percent('spcAft'), tab: false };
          meta.paragraphs.push(metrics);
          if (!props || props.hasAttribute('indent') || direct(props, 'tabLst') ||
              ['ctr', 'r', 'just', 'dist'].includes(props.getAttribute('algn'))) continue;
          const run = direct(paragraph, 'r');
          const text = direct(run, 't');
          const tabs = /^\t{1,6}(?!\t)/.exec(text?.textContent ?? '')?.[0];
          if (!tabs) continue;
          // Canvas text treats a tab as a space. Map leading default
          // tabs to first-line indentation, keeping later lines at marL.
          const step = Number(props.getAttribute('defTabSz') || 914400);
          const start = Number(props.getAttribute('marL') || 0);
          if (!(step > 0 && step <= 4572000 && start >= 0 && start <= 9144000)) continue;
          props.setAttribute('indent', String(step * (Math.floor(start / step) + tabs.length) - start));
          text.textContent = text.textContent.slice(tabs.length);
          changed = metrics.tab = true;
        }
        if (id && id.length <= 32 && paragraphs.length <= 256) {
          if (!standaloneText.has(zip)) standaloneText.set(zip, new Map());
          const pages = standaloneText.get(zip);
          if (!pages.has(part)) pages.set(part, new Map());
          pages.get(part).set(id, meta);
        }
      }
      const growing = (body.getAttribute('vertOverflow') ?? 'overflow') === 'overflow' &&
        (body.getAttribute('anchor') ?? 't') === 't' && (body.getAttribute('vert') ?? 'horz') === 'horz';
      if (growing) {
        const id = direct(direct(shape, 'nvSpPr'), 'cNvPr')?.getAttribute('id');
        if (id && id.length <= 32) {
          if (!flowingText.has(zip)) flowingText.set(zip, new Map());
          const pages = flowingText.get(zip);
          if (!pages.has(part)) pages.set(part, new Set());
          pages.get(part).add(id);
        }
      }
      if (/^(?:1|true|on)$/i.test(body.getAttribute('spcFirstLastPara'))) {
        const id = direct(direct(shape, 'nvSpPr'), 'cNvPr')?.getAttribute('id');
        if (id && id.length <= 32) {
          if (!outerSpacing.has(zip)) outerSpacing.set(zip, new Map());
          const pages = outerSpacing.get(zip);
          if (!pages.has(part)) pages.set(part, new Set());
          pages.get(part).add(id);
        }
      }
      const props = direct(shape, 'spPr');
      const preset = direct(props, 'prstGeom')?.getAttribute('prst');
      const size = direct(direct(props, 'xfrm'), 'ext');
      const inscribed = preset === 'ellipse' ? (1 - Math.SQRT1_2) / 2 : preset === 'diamond' ? .25 : 0;
      for (const key of ['lIns', 'rIns', 'tIns', 'bIns']) {
        const vertical = key === 'tIns' || key === 'bIns';
        const extent = Number(size?.getAttribute(vertical ? 'cy' : 'cx'));
        const inset = extent > 0 && extent < 1e9 ? Math.round(inscribed * extent) : 0;
        if (inset || !body.hasAttribute(key)) {
          const base = body.hasAttribute(key) ? Number(body.getAttribute(key)) : vertical ? 45720 : 91440;
          if (!Number.isFinite(base)) continue;
          body.setAttribute(key, String(base + inset));
          changed = true;
        }
      }
    }
    return changed;
  }

  const validFamily = name => typeof name === 'string' && /^[\p{L}\p{N} ._-]{1,90}$/u.test(name);

  const substitutes = new Map();
  function geometricSans(family) {
    if (!/^(?:Tw Cen MT|Twentieth Century|Tw Cen MT Condensed)$/i.test(family)) return family;
    if (substitutes.has(family)) return substitutes.get(family);
    // Canvas's system-ui fallback is much wider than these geometric faces. Keep the
    // original on systems that actually have it, then prefer a locally installed face.
    const context = document.createElement('canvas').getContext('2d');
    if (!context) return family;
    const width = (font, fallback) => {
      context.font = '64px "' + font + '", ' + fallback;
      return context.measureText('MmWwi 01234567').width;
    };
    const compact = /Condensed$/i.test(family);
    const candidates = compact ? ['Arial Narrow', 'Roboto Condensed'] : ['Calibri', 'Carlito', 'Roboto'];
    const chosen = [family, ...candidates].find(name => width(name, 'monospace') === width(name, 'serif')) || family;
    substitutes.set(family, chosen);
    return chosen;
  }

  function textMetrics(shape, fonts) {
    const paragraphs = shape.textBody?.paragraphs;
    if (shape.type !== 'sp' || !Array.isArray(paragraphs)) return;
    const type = shape.nvSpPr?.nvPr?.placeholder?.type;
    const themeFamily = type === 'title' || type === 'ctrTitle' ? fonts?.major : fonts?.minor;
    for (const paragraph of paragraphs) {
      const props = paragraph.properties;
      if (!props || !Array.isArray(paragraph.runs)) continue;
      // Inherited body bullets do not apply to a subtitle; keep any explicit numbering.
      if (type === 'subTitle' && !props.bullet) props.bullet = { type: 'none' };
      if (!paragraph.runs.some(r => r.fieldType || r.text?.trim())) props.bullet = { type: 'none' };
      else if (props.bullet?.type === 'character' && symbolBullets.has(props.bullet.char)) {
        props.bullet = { type: 'character', char: symbolBullets.get(props.bullet.char) };
      }
      // The viewer sets the baseline and inter-paragraph step from the paragraph default.
      // Use the actual runs' em box. The glyph sizes, breaks and explicit spacing stay intact.
      let size = 0;
      for (const run of paragraph.runs) {
        const style = run.properties;
        if (style) {
          const family = style.fontFamily;
          const token = /^\+m([jn])-lt$/.exec(family || '');
          const latin = token ? (token[1] === 'j' ? fonts?.major : fonts?.minor) : null;
          // Explicit major/minor references also appear in ordinary shapes
          // and in placeholders whose type is omitted.
          if (validFamily(latin)) style.fontFamily = latin;
          else if (type && validFamily(themeFamily) && (!family || /^\+m[jn]-(?:lt|ea|cs)$/.test(family)))
            style.fontFamily = themeFamily;
          if (style.fontFamily) style.fontFamily = geometricSans(style.fontFamily);
        }
        const pt = run.properties?.fontSize;
        if (Number.isFinite(pt) && pt >= 1 && pt <= 4000) size = Math.max(size, pt);
      }
      if (!size) continue;
      props.fontSize = size * 1.14;
    }
  }

  function connectorPath(shape, w, h) {
    const geometry = shape.properties?.geometry ?? shape.geometry;
    const preset = geometry?.preset;
    if (geometry?.type === 'custom') {
      // Binary PPT commonly carries the exact elbow polyline as a custom shape.
      const paths = geometry.pathList;
      if (paths?.length !== 1 || shape.properties?.fill?.type !== 'none' ||
          shape.textBody?.paragraphs?.some(p => p.runs?.some(r => r.text))) return null;
      const path = paths[0];
      const commands = path.commands;
      if (!(path.w > 0 && path.h > 0) || !commands || commands.length < 2 || commands.length > 32 ||
          commands.some((c, i) => c.type !== (i ? 'lineTo' : 'moveTo'))) return null;
      return commands.map(c => [w * c.x / path.w, h * c.y / path.h]);
    }
    if (!preset && shape.type !== 'cxnSp') return null;
    if (!preset || preset === 'line' || preset === 'straightConnector1') return [[0, 0], [w, h]];
    if (preset === 'lineInv') return [[0, h], [w, 0]];
    const count = /^(?:bent|curved)Connector([2-5])$/.exec(preset)?.[1];
    if (!count) return null;
    const adj = index => {
      const value = geometry.adjustments?.['adj' + index] ?? (index === 1 ? geometry.adjustments?.adj : undefined);
      const fraction = Number(value) / 100000;
      return Number.isFinite(fraction) && Math.abs(fraction) <= 10 ? fraction : .5;
    };
    if (count === '2') return [[0, 0], [w, 0], [w, h]];
    const x = adj(1) * w;
    if (count === '3') return [[0, 0], [x, 0], [x, h], [w, h]];
    const y = adj(2) * h;
    if (count === '4') return [[0, 0], [x, 0], [x, y], [w, y], [w, h]];
    const right = adj(3) * w;
    return [[0, 0], [x, 0], [x, y], [right, y], [right, h], [w, h]];
  }

  function marker(ctx, end, point, previous, stroke) {
    if (!end?.type || end.type === 'none' || !previous) return;
    const factor = value => value === 'sm' ? 2 : value === 'lg' ? 5 : 3;
    const length = stroke * factor(end.len), half = stroke * factor(end.w) / 2;
    ctx.save();
    ctx.translate(point[0], point[1]);
    ctx.rotate(Math.atan2(point[1] - previous[1], point[0] - previous[0]));
    ctx.lineJoin = 'round';
    ctx.lineCap = 'round';
    ctx.setLineDash([]);
    ctx.beginPath();
    if (end.type === 'oval') ctx.ellipse(0, 0, length / 2, half, 0, 0, 2 * Math.PI);
    else if (end.type === 'diamond') {
      ctx.moveTo(-length / 2, 0); ctx.lineTo(0, -half); ctx.lineTo(length / 2, 0); ctx.lineTo(0, half);
    } else {
      ctx.moveTo(-length, -half); ctx.lineTo(0, 0); ctx.lineTo(-length, half);
      if (end.type === 'stealth') ctx.lineTo(-length * .65, 0);
    }
    if (end.type === 'arrow') ctx.stroke();
    else { ctx.closePath(); ctx.fill(); }
    ctx.restore();
  }

  function connector(drawing, shape, box) {
    if (shape.type !== 'sp' && shape.type !== 'cxnSp') return false;
    const stroke = shape.properties?.stroke;
    const context = drawing.graphics?.context;
    if (!context || !box || stroke === null || stroke?.type === 'none') return false;
    const { w, h, x, y } = box;
    if (![w, h, x, y].every(Number.isFinite) || w < 0 || h < 0 || w + h <= 0) return false;
    const path = connectorPath(shape, w, h);
    if (!path || path.some(p => p.some(n => !Number.isFinite(n) || Math.abs(n) > 100000))) return false;
    const points = path.filter((p, i) => i === 0 || p[0] !== path[i - 1][0] || p[1] !== path[i - 1][1]);
    if (points.length < 2) return false;
    const ink = stroke?.color ?? shape.style?.lnRef?.color ?? drawing.getShapeStrokeColor?.(shape);
    if (!ink || typeof drawing.graphics.colorToRgb !== 'function') return false;
    const color = drawing.graphics.colorToRgb(ink);
    const scale = drawing.coordinateSystem?.scale / 9525;
    if (!Number.isFinite(scale) || scale <= 0) return false;
    const width = Math.max(.55, Math.min(256, (stroke?.width || 12700) * scale));
    const transform = shape.properties?.transform ?? {};
    const curved = shape.properties?.geometry?.preset?.startsWith('curved');
    context.save();
    try {
      context.translate(x + w / 2, y + h / 2);
      if (transform.rotation) context.rotate(transform.rotation * Math.PI / 180);
      context.scale(transform.flipH ? -1 : 1, transform.flipV ? -1 : 1);
      context.translate(-w / 2, -h / 2);
      context.strokeStyle = context.fillStyle = color;
      context.lineWidth = width;
      context.lineJoin = 'round';
      drawing.applyStrokeStyle?.(context, stroke, width);
      context.beginPath();
      context.moveTo(...points[0]);
      for (let i = 1; i < points.length; i++) {
        const p = points[i], next = points[i + 1];
        if (curved && next) {
          context.quadraticCurveTo(p[0], p[1], (next[0] + p[0]) / 2, (next[1] + p[1]) / 2);
        } else context.lineTo(...p);
      }
      context.stroke();
      const n = points.length;
      marker(context, stroke?.headEnd, points[0], points[1], width);
      marker(context, stroke?.tailEnd, points[n - 1], points[n - 2], width);
      return true;
    } finally { context.restore(); }
  }

  // Use an instance adapter, including for temporary animation viewers. The original
  // renderer handles unfamiliar paths and remains the fallback if a viewer API changes.
  function intercept(drawing, method, paint) {
    const render = drawing?.[method];
    if (typeof render !== 'function') return;
    drawing[method] = function (shape, box) {
      try {
        if (paint(this, shape, box)) return;
      } catch { /* fall through to the viewer */ }
      return render.apply(this, arguments);
    };
  }

  // Tiny two-colour BMP tiles need neither a browser image decoder nor URL
  // resolution. Keep their decoded pixels with this package, including variants.
  const textures = new WeakMap();
  async function bitmapBytes(entry, limit = 4096) {
    if (!entry || entry._data?.uncompressedSize > limit) return;
    return new Promise((resolve, reject) => {
      const data = new Uint8Array(limit);
      let used = 0;
      const stream = entry.internalStream('uint8array');
      stream.on('data', chunk => {
        if (used + chunk.length > limit) { stream.pause(); resolve(); return; }
        data.set(chunk, used);
        used += chunk.length;
      });
      stream.on('error', reject);
      stream.on('end', () => resolve(data.subarray(0, used)));
      stream.resume();
    });
  }

  // The viewer resolves slide and layout pictures but leaves the master's part-local
  // rIds untouched. Match each one by its package path, never by an rId from another part.
  async function collectMaster(zip, part, master) {
    let state = masterImages.get(zip);
    if (!state) {
      state = { parts: new Map(), pages: new Map(), loaded: new Map(), bytes: 16 * 1024 ** 2, pixels: 20000000 };
      masterImages.set(zip, state);
    }
    if (!state.parts.has(master.part)) {
      const images = new Map();
      state.parts.set(master.part, images);
      const pics = all(master.doc, 'pic');
      if (!pics.length || pics.length > 512) return;
      const links = await officeContent.relations(zip, master.part);
      for (const pic of pics) {
        const blip = direct(direct(pic, 'blipFill'), 'blip');
        const id = blip?.getAttributeNS('http://schemas.openxmlformats.org/officeDocument/2006/relationships', 'embed');
        const image = id && links.get(id);
        if (image?.type?.endsWith('/image') && /^ppt\/media\/[^/]+\.(?:png|jpe?g|gif|webp)$/i.test(image.target) &&
            zip.file(image.target)) images.set(id, image.target);
      }
    }
    state.pages.set(part, state.parts.get(master.part));
  }

  function rasterInfo(data) {
    if (!data || data.length < 24) return;
    const view = new DataView(data.buffer, data.byteOffset, data.byteLength);
    if (view.getUint32(0) === 0x89504e47 && view.getUint32(4) === 0x0d0a1a0a &&
        view.getUint32(12) === 0x49484452) return ['image/png', view.getUint32(16), view.getUint32(20)];
    if (view.getUint16(0) !== 0xffd8) return;
    for (let i = 2, records = 0; i + 9 <= data.length && records++ < 256;) {
      if (data[i] !== 255) return;
      const marker = data[i + 1], length = view.getUint16(i + 2);
      if (length < 2 || i + 2 + length > data.length) return;
      if ([0xc0, 0xc1, 0xc2].includes(marker) && length >= 8) {
        return ['image/jpeg', view.getUint16(i + 7), view.getUint16(i + 5)];
      }
      if (marker === 0xda || marker === 0xd9) return;
      i += length + 2;
    }
  }

  async function loadMasterImage(zip, path, state) {
    const entry = zip.file(path);
    const size = entry?._data?.uncompressedSize;
    if (!Number.isInteger(size) || size <= 0 || size > Math.min(4 * 1024 ** 2, state.bytes)) return;
    state.bytes -= size;
    const bytes = await bitmapBytes(entry, size);
    const info = rasterInfo(bytes);
    if (!info) return;
    const [type, width, height] = info;
    if (!width || !height || width > 8192 || height > 8192 || width * height > Math.min(10000000, state.pixels)) return;
    state.pixels -= width * height;
    const image = new Image();
    const url = URL.createObjectURL(new Blob([bytes], { type }));
    let timeout;
    try {
      image.src = url;
      const done = await Promise.race([
        image.decode().then(() => true),
        new Promise(resolve => { timeout = setTimeout(() => resolve(false), 4000); })
      ]);
      if (!done) { image.removeAttribute('src'); return; }
      if (image.naturalWidth * image.naturalHeight !== width * height) return;
      return { image, path, width: image.naturalWidth, height: image.naturalHeight };
    } finally {
      clearTimeout(timeout);
      URL.revokeObjectURL(url);
    }
  }

  function masterPictures(viewer, drawing, zip, parts) {
    const source = masterImages.get(zip);
    const cache = drawing?.processor?.imageCache;
    const original = drawing?.drawMasterElements;
    if (!source || !(cache instanceof Map) || typeof original !== 'function') return;
    const resolved = new Map();
    for (const [id, image] of cache) if (image?.path && image.image) resolved.set(image.path, id);
    const pending = new WeakMap();
    viewer.presentation?.slides?.forEach((slide, i) => {
      const master = slide.layout?.master;
      const links = source.pages.get(parts[i]);
      if (!master || !links?.size || pending.has(master)) return;
      const requests = new Map();
      pending.set(master, requests);
      for (const shape of master.commonSlideData?.shapeTree ?? []) {
        if (shape.type !== 'pic' || !links.has(shape.imageRelId)) continue;
        const path = links.get(shape.imageRelId);
        const key = resolved.get(path) ?? 'master:' + path;
        shape.imageRelId = key;
        if (!cache.has(key)) requests.set(key, path);
      }
    });
    drawing.drawMasterElements = async function (master) {
      const requests = pending.get(master);
      if (requests?.size) {
        for (const [key, path] of requests) {
          if (!source.loaded.has(path)) {
            if (source.loaded.size >= 128) continue;
            source.loaded.set(path, loadMasterImage(zip, path, source).catch(() => null));
          }
          const image = await source.loaded.get(path);
          if (image) cache.set(key, image);
        }
        requests.clear();
      }
      return original.apply(this, arguments);
    };
  }

  function bitmap(data, colors) {
    if (!data || data.length < 62 || data[0] !== 66 || data[1] !== 77) return;
    const view = new DataView(data.buffer, data.byteOffset, data.byteLength);
    const u32 = offset => view.getUint32(offset, true);
    if (u32(14) !== 40 || u32(26) !== 0x10001 || u32(30) !== 0 || ![0, 2].includes(u32(46))) return;
    const width = u32(18), signed = view.getInt32(22, true), height = Math.abs(signed);
    if (!width || width > 128 || !height || height > 128) return;
    // x2t emits a DIB length and a palette entry count in the BMP file header.
    const offset = u32(10) === 2 && u32(2) === data.length - 14 ? 62 : u32(10);
    const stride = Math.ceil(width / 32) * 4;
    if (offset < 62 || offset + stride * height > data.length) return;
    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;
    const ctx = canvas.getContext('2d');
    const image = ctx.createImageData(width, height);
    const palette = [54, 58].map(i => {
      const rgb = [data[i + 2], data[i + 1], data[i]];
      if (!colors) return [...rgb, 255];
      const lum = rgb[0] * .299 + rgb[1] * .587 + rgb[2] * .114;
      return [...[0, 2, 4].map(start => {
        const [dark, light] = colors.map(hex => parseInt(hex.slice(start, start + 2), 16));
        return dark + (light - dark) * lum / 255;
      }), 255];
    });
    for (let y = 0; y < height; ++y) {
      const row = offset + (signed < 0 ? y : height - y - 1) * stride;
      for (let x = 0; x < width; ++x) {
        const bit = data[row + (x >> 3)] >> (7 - (x & 7)) & 1;
        image.data.set(palette[bit], (y * width + x) * 4);
      }
    }
    ctx.putImageData(image, 0, 0);
    return canvas;
  }

  async function tiledFills(doc, zip, part, patterns) {
    const tiles = all(doc, 'blipFill').filter(fill =>
      fill.parentElement?.localName === 'spPr' && direct(fill, 'tile') && direct(fill, 'blip'));
    if (!tiles.length) return false;
    const links = await officeContent.relations(zip, part);
    let source = textures.get(zip);
    if (!source) textures.set(zip, source = { pages: new Map(), masks: new Map(), left: 1024 });
    const page = new Map();
    let updated = false;
    for (const fill of tiles) {
      if (--source.left < 0) break;
      const properties = fill.parentElement;
      const shape = properties.parentElement;
      const id = direct(direct(shape, 'nvSpPr'), 'cNvPr')?.getAttribute('id');
      const geom = direct(properties, 'prstGeom')?.getAttribute('prst');
      if (!id || !['rect', 'ellipse'].includes(geom)) continue;
      const blip = direct(fill, 'blip');
      const image = links.get(blip.getAttributeNS('http://schemas.openxmlformats.org/officeDocument/2006/relationships', 'embed'));
      if (!image?.type?.endsWith('/image') || !/\.bmp$/i.test(image.target)) continue;
      const tile = direct(fill, 'tile');
      const sx = Number(tile.getAttribute('sx') || 100000) / 100000;
      const sy = Number(tile.getAttribute('sy') || 100000) / 100000;
      const tx = Number(tile.getAttribute('tx')) / 9525;
      const ty = Number(tile.getAttribute('ty')) / 9525;
      if (![sx, sy].every(s => s >= .01 && s <= 100) || ![tx, ty].every(t => Math.abs(t) < 100000)) continue;
      const tone = direct(blip, 'duotone');
      const colors = tone ? Array.from(tone.children, child =>
        child.localName === 'srgbClr' ? child.getAttribute('val') : '') : patterns?.get(Number(id));
      if (colors && (colors.length !== 2 || !colors.every(c => /^[0-9a-f]{6}$/i.test(c)))) continue;
      const key = image.target + ':' + (colors?.join('') ?? '');
      if (!source.masks.has(key)) {
        if (source.masks.size >= 256) continue;
        const data = await bitmapBytes(zip.file(image.target)).catch(() => null);
        source.masks.set(key, bitmap(data, colors));
      }
      const canvas = source.masks.get(key);
      if (!canvas) continue;
      if (!tone && colors) {
        const create = tag => doc.createElementNS(blip.namespaceURI, 'a:' + tag);
        const effect = create('duotone');
        for (const value of colors) {
          const ink = create('srgbClr');
          ink.setAttribute('val', value.toUpperCase());
          effect.appendChild(ink);
        }
        blip.insertBefore(effect, direct(blip, 'extLst') ?? null);
        updated = true;
      }
      page.set(id, { canvas, sx, sy, tx, ty, geom });
    }
    source.pages.set(part, page);
    return updated;
  }

  function paintTile(drawing, shape, box, tile) {
    const ctx = drawing.graphics?.context;
    const scale = drawing.coordinateSystem?.scale;
    if (!ctx || !box || !(scale > 0) || !Number.isFinite(scale)) return;
    const { x, y, w, h } = box;
    if (!(w > 0 && h > 0) || ![x, y, w, h].every(Number.isFinite)) return;
    const pattern = ctx.createPattern(tile.canvas, 'repeat');
    if (!pattern) return;
    const transform = shape.properties?.transform ?? {};
    ctx.save();
    try {
      ctx.translate(x + w / 2, y + h / 2);
      if (transform.rotation) ctx.rotate(transform.rotation * Math.PI / 180);
      ctx.scale(transform.flipH ? -1 : 1, transform.flipV ? -1 : 1);
      ctx.translate(-w / 2, -h / 2);
      ctx.beginPath();
      if (tile.geom === 'ellipse') ctx.ellipse(w / 2, h / 2, w / 2, h / 2, 0, 0, Math.PI * 2);
      else ctx.rect(0, 0, w, h);
      ctx.clip();
      ctx.translate(tile.tx * scale, tile.ty * scale);
      ctx.scale(tile.sx * scale, tile.sy * scale);
      ctx.imageSmoothingEnabled = true;
      ctx.fillStyle = pattern;
      ctx.fillRect(-tile.tx / tile.sx, -tile.ty / tile.sy, w / scale / tile.sx, h / scale / tile.sy);
      shape.fill = { type: 'none' };
    } finally { ctx.restore(); }
    // Leave the outline, text and original drawing order to the viewer.
  }

  const eastAsianLetter = /[\p{Script=Han}\p{Script=Hiragana}\p{Script=Katakana}\p{Script=Hangul}]/u;
  const wordCharacter = /[\p{L}\p{N}]/u;

  function eastAsianLines(paragraph) {
    let split = false;
    const runs = paragraph.runs?.flatMap(run => {
      const text = run.text;
      if (run.fieldType || !text || text.length > 2048 || !eastAsianLetter.test(text)) return [run];
      const characters = [...text];
      const pieces = [];
      let first = 0;
      for (let i = 1; i < characters.length; i++) {
        const left = characters[i - 1], right = characters[i];
        // The viewer treats each entire non-space token as a word. Give
        // wrapped CJK text breaks within that token while keeping marks
        // attached to their neighbours and preserving Latin words.
        if (!wordCharacter.test(left) || !wordCharacter.test(right) ||
            (!eastAsianLetter.test(left) && !eastAsianLetter.test(right))) continue;
        pieces.push({ ...run, text: characters.slice(first, i).join('') });
        first = i;
      }
      if (!pieces.length) return [run];
      split = true;
      pieces.push({ ...run, text: characters.slice(first).join('') });
      return pieces;
    });
    return split ? { ...paragraph, runs } : paragraph;
  }

  function textUnits(drawing, preserve, overflow, standalone) {
    const render = drawing?.renderTextBodyStandard;
    if (typeof render === 'function') {
      drawing.renderTextBodyStandard = function (body, box) {
        // DrawingML defaults vertOverflow to overflow. The viewer otherwise discards the first
        // paragraph below the box and every one after it. Keep the original shape and slide clip.
        const bottom = this.graphics?.context?.canvas?.height;
        const properties = body?.bodyProperties ?? body?.bodyPr;
        // A template can supply a non-top anchor while the slide itself omits it. Never use
        // the slide bottom to position centred or bottom-aligned text in its shape.
        const anchor = properties?.anchor || properties?.verticalAlign || 't';
        if (overflow.has(body) && (anchor === 't' || anchor === 'top') &&
            box && Number.isFinite(bottom) && bottom > box.y + box.h &&
            box.y >= 0 && box.h > 0 && body.paragraphs?.length <= 256) {
          return render.call(this, body, { ...box, h: bottom - box.y });
        }
        return render.apply(this, arguments);
      };
    }
    const paragraph = drawing?.parseParagraphProperties;
    if (typeof paragraph === 'function') {
      drawing.parseParagraphProperties = function (p, shape) {
        const result = paragraph.apply(this, arguments);
        const rows = shape?.textBody?.paragraphs;
        if (!rows || !result) return result;
        const metrics = standalone.get(p);
        if (metrics?.before != null && !result.spaceBefore) result.spaceBeforePct = metrics.before;
        if (metrics?.after != null && !result.spaceAfter) result.spaceAfterPct = metrics.after;
        if (preserve.has(shape)) return result;
        // Unless spcFirstLastPara is enabled, spacing separates paragraphs only.
        if (rows[0] === p) result.spaceBefore = result.spaceBeforePct = 0;
        if (rows[rows.length - 1] === p) result.spaceAfter = result.spaceAfterPct = 0;
        return result;
      };
    }
    const run = drawing?.parseRunProperties;
    if (typeof run === 'function') {
      drawing.parseRunProperties = function () {
        const result = run.apply(this, arguments);
        const points = result?.letterSpacing;
        if (!points || !Number.isFinite(points) || Math.abs(points) > 50) return result;
        const scale = this.getTextScaleFactor?.();
        // The viewer parses spc into points but hands it to canvas as a pixel distance.
        if (scale > 0 && Number.isFinite(scale)) result.letterSpacing = points * scale;
        return result;
      };
    }
    const wrap = drawing?.calculateWrappedLines;
    if (typeof wrap === 'function') {
      drawing.calculateWrappedLines = function (p, props, width, shape) {
        // A no-wrap shape may draw past its authored width. Keep the original
        // box for alignment and allow the viewer to process explicit breaks.
        if (shape?.textBody?.bodyProperties?.wrap === false) {
          return wrap.call(this, p, props, Number.POSITIVE_INFINITY, shape);
        }
        const layout = standalone.get(p);
        p = eastAsianLines(p);
        // The hanging marker is left of the text. Its reserved area cannot be used
        // by the last word of a line or it will run past the right edge.
        const scale = this.coordinateSystem?.scale / 9525;
        const firstLine = props?.indent?.hanging * scale;
        if (layout?.tab && firstLine > 0 && firstLine < width && p.runs.length <= 256 &&
            p.runs.every(r => !r.fieldType && !r.text?.includes('\n'))) {
          const narrow = wrap.call(this, p, props, width - firstLine, shape);
          if (narrow.length < 2) return narrow;
          const first = narrow[0];
          let leftover = first.runs.reduce((sum, r) => sum + r.text.length, 0);
          if (leftover) {
            const tail = [];
            for (const run of p.runs) {
              const length = run.text?.length || 0;
              if (leftover < length) tail.push(leftover ? { ...run, text: run.text.slice(leftover) } : run);
              leftover = Math.max(0, leftover - length);
            }
            if (tail.length) return [first, ...wrap.call(this, { ...p, runs: tail }, props, width, shape)];
          }
        }
        const left = props?.indent?.left * scale;
        if (left > 0 && left < width && props.bullet && props.bullet.type !== 'none' &&
            ['left', 'justify'].includes(props.align)) {
          return wrap.call(this, p, props, width - left, shape);
        }
        return wrap.apply(this, arguments);
      };
    }
  }

  function displayUnits(drawing) {
    const bounds = drawing?.getShapeBounds;
    if (typeof bounds === 'function') {
      drawing.getShapeBounds = function (shape) {
        const box = bounds.apply(this, arguments);
        const transform = shape?.properties?.transform;
        const scale = this.coordinateSystem?.scale / 9525;
        if (!box || !transform || !(scale > 0) || !Number.isFinite(scale) || !this.isLineLikeShape?.(shape)) return box;
        // Groups discard a child if either rounded extent is zero. Retain its true subpixel
        // extent. An exactly horizontal/vertical line still has a stroke along the other axis.
        const { width, height } = transform;
        if (!(Number.isFinite(width) && Number.isFinite(height) && width >= 0 && height >= 0 &&
            width + height > 0 && width + height < 1e9)) return box;
        if (!box.w || width === 0) box.w = Math.max(Number.EPSILON, width * scale);
        if (!box.h || height === 0) box.h = Math.max(Number.EPSILON, height * scale);
        return box;
      };
    }
    const fill = drawing?.getShapeFillColor;
    if (typeof fill === 'function') {
      drawing.getShapeFillColor = function (shape) {
        const value = fill.apply(this, arguments);
        // The model retains DrawingML's 60000ths of a degree. Canvas expects degrees.
        if (value?.type === 'linear' && Number.isFinite(value.angle) &&
            (shape.fill?.gradient || shape.properties?.fill?.gradient)) {
          return { ...value, angle: value.angle / 60000 };
        }
        return value;
      };
    }
    const measured = drawing?.getShapeLineWidth;
    if (typeof measured !== 'function') return;
    // The viewer scales geometry into display pixels and then converts line widths
    // from mm without the display scale. Keep explicit widths proportional on each render.
    drawing.getShapeLineWidth = function (shape) {
      const width = shape.properties?.stroke?.width;
      const zoom = this.coordinateSystem?.scale;
      if (shape.type === 'sp' && width > 0 && width <= 20116800 && Number.isFinite(zoom) && zoom > 0) {
        return Math.max(.5, Math.min(256, width * zoom / 9525)) * 25.4 / 96;
      }
      return measured.apply(this, arguments);
    };
  }

  function applyModel(viewer, zip, parts) {
    const drawing = viewer.processor?.processor?.drawingDocument;
    const preserve = new WeakSet();
    const overflow = new WeakSet();
    const standalone = new WeakMap();
    textUnits(drawing, preserve, overflow, standalone);
    displayUnits(drawing);
    masterPictures(viewer, drawing, zip, parts);
    intercept(drawing, 'drawConnectorShape', connector);
    intercept(drawing, 'drawRegularShape', connector);
    intercept(drawing, 'drawTable', officeTables.adapter(zip, viewer, parts));
    const masks = new WeakMap();
    const custom = new WeakMap();
    const source = textures.get(zip);
    viewer.presentation?.slides?.forEach((slide, index) => {
      const fonts = slide.master?.theme?.fonts || viewer.presentation?.theme?.fonts;
      const page = source?.pages.get(parts[index]);
      const edges = outerSpacing.get(zip)?.get(parts[index]);
      const flowing = flowingText.get(zip)?.get(parts[index]);
      const paths = customByZip.get(zip)?.parts.get(parts[index]);
      const text = standaloneText.get(zip)?.get(parts[index]);
      for (const shape of slide.commonSlideData?.shapeTree ?? []) {
        textMetrics(shape, fonts);
        const id = String(shape.nvSpPr?.cNvPr?.id ?? shape.id);
        const layout = text?.get(id);
        if (layout && shape.textBody?.bodyProperties) {
          shape.textBody.bodyProperties.anchor = layout.anchor;
          shape.textBody.paragraphs?.forEach((paragraph, i) => {
            if (layout.paragraphs[i]) standalone.set(paragraph, layout.paragraphs[i]);
          });
        }
        if (edges?.has(id)) preserve.add(shape);
        if (flowing?.has(id) && shape.textBody) overflow.add(shape.textBody);
        const geometry = paths?.get(id);
        if (geometry && shape.geometry) custom.set(shape.geometry, { paths: geometry, stroke: shape.properties?.stroke });
        const tile = page?.get(id);
        if (tile) masks.set(shape, tile);
      }
    });
    if (customByZip.get(zip)?.parts.size) drawCustomPaths(drawing, custom);
    if (source) intercept(drawing, 'drawRegularShape', (host, shape, box) => {
      const tile = masks.get(shape);
      if (tile) paintTile(host, shape, box, tile);
    });
  }

  window.officeDrawing = { prepare, applyModel, resolveGuidePoints };
})();
