// Bounded, local Canvas 2D playback for embedded Windows and Enhanced Metafiles.
// Record layouts: Microsoft [MS-EMF] 2.1.1, 2.3 and [MS-WMF] 2.1.1, 2.3.
// https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-emf/1eec80ba-799b-4784-a9ac-91597d590ae1
// https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-wmf/77db8158-96df-4656-a36c-3066de3d5f59
// Only drawing records are interpreted. Escapes, comments, linked files, PostScript and
// nested metafiles are never executed or handed to a system graphics or document loader.
(() => {
  'use strict';
  const MiB = 1024 * 1024;
  const identity = [1, 0, 0, 1, 0, 0];
  const black = '#000000', white = '#ffffff';
  const plainFont = { family: 'Arial', height: 16, charset: 0 };
  const stockColors = [white, '#c0c0c0', '#808080', '#404040', black, null];
  const defaultPen = { color: black, width: 1, style: 0 };
  const limited = (n, range = 1e7) => Number.isFinite(n) && Math.abs(n) <= range;
  const check = valid => { if (!valid) throw new Error('Invalid or oversized metafile'); };
  function charge(budget, key, amount) {
    check(Number.isSafeInteger(amount) && amount >= 0 && amount <= budget[key]);
    budget[key] -= amount;
  }

  // A reader is always scoped to one record, including variable-length fields and offsets.
  class Record {
    constructor(bytes, start = 0, length = bytes.length - start) {
      this.bytes = bytes.subarray(start, start + length);
      check(this.bytes.length === length);
      this.size = length;
      this.view = new DataView(bytes.buffer, bytes.byteOffset + start, length);
    }
    u16(at) { return this.view.getUint16(at, true); }
    i16(at) { return this.view.getInt16(at, true); }
    u32(at) { return this.view.getUint32(at, true); }
    i32(at) { return this.view.getInt32(at, true); }
    float(at) { return this.view.getFloat32(at, true); }
    color(at) {
      const value = this.u32(at);
      return 'rgb(' + (value & 255) + ',' + ((value >> 8) & 255) + ',' + ((value >> 16) & 255) + ')';
    }
    point(at, compact = false) {
      return compact ? [this.i16(at), this.i16(at + 2)] : [this.i32(at), this.i32(at + 4)];
    }
    // Most WMF records store parameters in reverse order (y, x), except point arrays.
    pair(at) { return [this.i16(at + 2), this.i16(at)]; }
    rect(at) { return [...this.point(at), ...this.point(at + 8)]; }
    box(at) { return [...this.pair(at + 4), ...this.pair(at)]; }
  }

  function parse(bytes, budget) {
    const header = new Record(bytes);
    const enhanced = header.u32(0) === 1 && header.size >= 88 && header.u32(40) === 0x464d4520;
    const placeable = !enhanced && header.u32(0) === 0x9ac6cdd7;
    let start = placeable ? 22 : 0;
    let end, bounds, expected;
    if (enhanced) {
      end = header.u32(48);
      expected = header.u32(52);
      const [left, top, right, bottom] = header.rect(8);
      bounds = [left, top, right + 1, bottom + 1];
      check(header.u32(4) >= 88 && expected > 1 && expected <= 24000 && header.u16(56) <= 4096);
    } else {
      check([1, 2].includes(header.u16(start)) && header.u16(start + 2) === 9 &&
        [0x100, 0x300].includes(header.u16(start + 4)) && header.u16(start + 10) <= 4096);
      if (placeable) {
        check(header.u16(14) > 0);
        bounds = [...header.point(6, true), ...header.point(10, true)];
      }
      end = start + 2 * header.u32(start + 6);
      start += 18;
    }
    check(end <= bytes.length && end > start);
    const records = [];
    let complete = false;
    for (let offset = start; offset < end;) {
      charge(budget, 'records', 1);
      const size = enhanced ? header.u32(offset + 4) : header.u32(offset) * 2;
      check(size >= (enhanced ? 8 : 6) && !(enhanced && size % 4) && offset + size <= end && records.length < 24000);
      const id = enhanced ? header.u32(offset) : header.u16(offset + 4);
      const record = new Record(bytes, offset, size);
      records.push([id, record]);
      if (!enhanced && !bounds && id === 0x20c) {
        const [w, h] = record.pair(6);
        if (w && h) bounds = [0, 0, Math.abs(w), Math.abs(h)];
      }
      offset += size;
      if (id === (enhanced ? 14 : 0)) {
        check(offset === end);
        complete = true;
        break;
      }
    }
    check(complete && (!enhanced || expected === records.length));
    if (!enhanced && !bounds) bounds = wmfBounds(records, budget);
    check(bounds && bounds.every(n => limited(n)));
    const [x, y, right, bottom] = bounds;
    const w = right - x, h = bottom - y;
    check(w > 0 && h > 0 && w / h <= 256 && h / w <= 256);
    const defaultDpi = placeable ? header.u16(14) : 96;
    const pixelsPerMM = [0, 1].map(axis => {
      const unit = enhanced && header.i32(72 + axis * 4) / header.i32(80 + axis * 4);
      return unit > 0 && unit < 10000 ? unit : defaultDpi / 25.4;
    });
    return { enhanced, records, x, y, w, h, pixelsPerMM };
  }

  // Some non-placeable WMFs omit window extents. Infer a viewport from their geometry.
  function wmfBounds(records, budget) {
    let l = Infinity, t = Infinity, r = -Infinity, b = -Infinity;
    function include(x, y) {
      l = Math.min(x, l); t = Math.min(y, t);
      r = Math.max(x, r); b = Math.max(y, b);
    }
    for (const [id, row] of records) {
      if (id === 0x213 || id === 0x214) include(...row.pair(6));
      else if ([0x418, 0x41b, 0x61c, 0x817, 0x81a, 0x830].includes(id)) {
        const [x, y, endX, endY] = row.box(row.size - 8);
        include(x, y); include(endX, endY);
      } else if (id === 0x324 || id === 0x325) {
        const n = row.u16(6);
        charge(budget, 'points', n);
        for (let i = 0; i < n; i++) include(...row.point(8 + i * 4, true));
      }
    }
    if (l === r) { l -= 1; r += 1; }
    if (t === b) { t -= 1; b += 1; }
    return [l, t, r, b];
  }

  function multiply([a, b, c, d, x, y], [e, f, g, h, u, v]) {
    return [a * e + c * f, b * e + d * f, a * g + c * h, b * g + d * h,
      a * u + c * v + x, b * u + d * v + y];
  }

  function stock(id) {
    if (id >= 0 && id <= 5) return { brush: stockColors[id] };
    if ([6, 7, 8].includes(id)) return { pen: { width: 1, style: 0, color: [white, black, null][id - 6] } };
    if ([10, 11, 12, 13, 14, 16, 17].includes(id)) return { font: plainFont };
    return null;
  }

  class Painter {
    constructor(canvas, frame, budget) {
      this.ctx = canvas.getContext('2d');
      this.ctx.lineJoin = 'round';
      this.ctx.miterLimit = 4;
      this.frame = frame;
      this.budget = budget;
      this.objects = new Map();
      this.freeHandle = 0;
      this.saved = [];
      this.painted = 0;
      this.bracket = false;
      this.pathLength = 0;
      this.clipCount = 0;
      this.s = {
        pen: defaultPen, brush: white, font: plainFont, foreground: black, background: white, opaque: true,
        align: 0, rule: 'evenodd', counterclockwise: true, world: identity, position: [0, 0],
        mode: 8, window: frame.enhanced ? [0, 0] : [frame.x, frame.y],
        extent: frame.enhanced ? null : [frame.w, frame.h],
        viewport: [0, 0], viewportSize: frame.enhanced ? null : [frame.w, frame.h]
      };
      this.transform();
    }

    transform() {
      const { window: origin, extent, viewport, viewportSize, world } = this.s;
      const { x, y, w, h, enhanced } = this.frame;
      const sx = this.ctx.canvas.width / w, sy = this.ctx.canvas.height / h;
      const mode = this.s.mode;
      const mm = [0, 0, 0.1, 0.01, 0.254, 0.0254, 25.4 / 1440][mode];
      let mx = mode >= 7 && extent && viewportSize ? viewportSize[0] / extent[0] : 1;
      let my = mode >= 7 && extent && viewportSize ? viewportSize[1] / extent[1] : 1;
      if (mm) {
        mx = mm * this.frame.pixelsPerMM[0];
        my = -mm * this.frame.pixelsPerMM[1];
      } else if (mode === 7) {
        const common = Math.min(Math.abs(mx), Math.abs(my));
        mx = Math.sign(mx) * common;
        my = Math.sign(my) * common;
      }
      const matrix = multiply([sx * mx, 0, 0, sy * my,
        sx * (viewport[0] - origin[0] * mx - (enhanced ? x : 0)),
        sy * (viewport[1] - origin[1] * my - (enhanced ? y : 0))], world);
      check(matrix.every(v => limited(v)) && matrix.slice(0, 4).every(v => limited(v, 16384)));
      this.matrix = matrix;
      this.ctx.setTransform(...matrix);
      const scale = Math.max(Math.hypot(matrix[0], matrix[1]), Math.hypot(matrix[2], matrix[3]));
      this.scale = Math.max(0.00001, scale);
    }

    setTransform(key, value) {
      if (key === 'extent' || key === 'viewportSize') check(value[0] && value[1]);
      this.s[key] = value;
      this.transform();
    }

    save() {
      check(this.saved.length < 32);
      this.saved.push({ ...this.s });
      this.ctx.save();
    }

    restore(index) {
      const target = index < 0 ? this.saved.length + index : index - 1;
      if (target < 0 || target >= this.saved.length) return;
      while (this.saved.length > target) {
        this.s = this.saved.pop();
        this.ctx.restore();
      }
      this.transform();
    }

    create(object, id = this.freeHandle) {
      check(id >= 0 && id < 4096);
      this.objects.set(id, object);
      if (!this.frame.enhanced) {
        while (this.objects.has(this.freeHandle)) this.freeHandle++;
      }
    }

    select(id) {
      const mask = this.frame.enhanced ? 0x80000000 : 0x8000;
      const item = id & mask ? stock(id & 0x7fff) : this.objects.get(id);
      if (item) Object.assign(this.s, item);
    }

    remove(id) {
      if (this.objects.delete(id)) this.freeHandle = Math.min(id, this.freeHandle);
    }

    // Bound the actual coordinates submitted to Canvas, not just the byte length. Small files
    // can otherwise specify extremely long dashed paths or repeatedly repaint the whole page.
    include(x, y) {
      const [a, b, c, d, e, f] = this.matrix;
      const u = x * a + y * c + e, v = x * b + y * d + f;
      check(limited(u, 65536) && limited(v, 65536));
      const box = this.box;
      box[0] = Math.min(box[0], u); box[1] = Math.min(box[1], v);
      box[2] = Math.max(box[2], u); box[3] = Math.max(box[3], v);
      if (this.lastPoint) {
        charge(this.budget, 'length', Math.ceil(Math.abs(u - this.lastPoint[0]) + Math.abs(v - this.lastPoint[1])));
      }
      this.lastPoint = [u, v];
    }

    resetPath() {
      this.ctx.beginPath();
      this.pathLength = 0;
      this.lastPoint = null;
      this.hasCurrent = false;
      this.box = [Infinity, Infinity, -Infinity, -Infinity];
    }

    begin(count = 1) {
      charge(this.budget, 'points', count);
      if (!this.bracket) this.resetPath();
      this.pathLength += count;
      check(this.pathLength <= 16384);
    }

    paint(fill, stroke = true, force = false) {
      if (this.bracket && !force) return;
      const ctx = this.ctx, { pen, brush, rule } = this.s;
      if (this.box && this.pathLength) {
        const [l, t, r, b] = this.box;
        const pixels = Math.min(ctx.canvas.width, r - l + 1) * Math.min(ctx.canvas.height, b - t + 1);
        if (pixels > 0) charge(this.budget, 'paint', Math.ceil(pixels));
      }
      if (fill && brush) {
        ctx.fillStyle = brush;
        ctx.fill(rule);
        this.painted++;
      }
      if (stroke && pen.color) {
        const width = Math.min(256 / this.scale, pen.width || 1 / this.scale);
        ctx.lineWidth = width;
        ctx.strokeStyle = pen.color;
        ctx.lineCap = (pen.style & 0xf00) === 0x200 ? 'butt' : 'round';
        const dash = [[], [4, 2], [1, 2], [4, 2, 1, 2], [4, 2, 1, 2, 1, 2]][pen.style & 15] || [];
        ctx.setLineDash(dash.map(n => n * Math.max(width, 1 / this.scale)));
        ctx.stroke();
        this.painted++;
      }
      check(this.painted <= 5000);
      if (force) this.bracket = false;
    }

    move(p) {
      this.s.position = p;
      if (this.bracket) { this.include(...p); this.ctx.moveTo(...p); this.hasCurrent = true; }
    }

    line(p) {
      this.begin();
      this.include(...this.s.position);
      this.include(...p);
      if (!this.hasCurrent) this.ctx.moveTo(...this.s.position);
      this.ctx.lineTo(...p);
      this.hasCurrent = true;
      this.s.position = p;
      this.paint(false);
    }

    shape(kind, [x, y, right, bottom], extra) {
      const ctx = this.ctx;
      const w = right - x, h = bottom - y;
      if (!w || !h) return;
      this.begin(8);
      this.include(x, y);
      this.include(right, y);
      this.include(right, bottom);
      this.include(x, bottom);
      if (kind === 'rect') ctx.rect(x, y, w, h);
      else if (kind === 'rounded') {
        const rx = Math.min(Math.abs(extra[0] / 2), Math.abs(w / 2)) * Math.sign(w);
        const ry = Math.min(Math.abs(extra[1] / 2), Math.abs(h / 2)) * Math.sign(h);
        ctx.moveTo(x + rx, y);
        ctx.lineTo(right - rx, y);
        ctx.quadraticCurveTo(right, y, right, y + ry);
        ctx.lineTo(right, bottom - ry);
        ctx.quadraticCurveTo(right, bottom, right - rx, bottom);
        ctx.lineTo(x + rx, bottom);
        ctx.quadraticCurveTo(x, bottom, x, bottom - ry);
        ctx.lineTo(x, y + ry);
        ctx.quadraticCurveTo(x, y, x + rx, y);
        ctx.closePath();
      } else {
        const cx = x + w / 2, cy = y + h / 2;
        const rx = Math.abs(w / 2), ry = Math.abs(h / 2);
        const angle = ([u, v]) => Math.atan2((v - cy) / ry, (u - cx) / rx);
        const a = extra ? angle(extra[0]) : 0;
        const b = extra ? angle(extra[1]) : Math.PI * 2;
        const start = [cx + rx * Math.cos(a), cy + ry * Math.sin(a)];
        if (kind === 'pie') { ctx.moveTo(cx, cy); ctx.lineTo(...start); }
        else if (kind === 'arcTo') { ctx.moveTo(...this.s.position); ctx.lineTo(...start); }
        else ctx.moveTo(...start);
        ctx.ellipse(cx, cy, rx, ry, 0, a, b, !!extra && this.s.counterclockwise);
        if (kind === 'arcTo') this.s.position = [cx + rx * Math.cos(b), cy + ry * Math.sin(b)];
        if (kind !== 'arc' && kind !== 'arcTo') ctx.closePath();
      }
      this.paint(kind !== 'arc' && kind !== 'arcTo');
    }

    points(row, at, count, compact, kind, groups) {
      const step = compact ? 4 : 8;
      check(count > 0 && at + count * step <= row.size);
      this.begin(count);
      const point = () => { const p = row.point(at, compact); this.include(...p); at += step; return p; };
      let total = 0;
      for (const size of groups || [count]) {
        total += size;
        check(size > 0 && total <= count);
        const fromCurrent = kind === 5 || kind === 6;
        let end = fromCurrent ? this.s.position : point();
        if (fromCurrent) this.include(...end);
        if (!fromCurrent || !this.hasCurrent) this.ctx.moveTo(...end);
        this.hasCurrent = true;
        let left = size - (fromCurrent ? 0 : 1);
        if (kind === 2 || kind === 5) {
          check(left % 3 === 0);
          for (; left > 0; left -= 3) {
            const a = point(), b = point();
            end = point();
            this.ctx.bezierCurveTo(...a, ...b, ...end);
          }
        } else {
          for (; left > 0; left--) { end = point(); this.ctx.lineTo(...end); }
        }
        if (kind === 3 || kind === 8) this.ctx.closePath();
        if (fromCurrent) this.s.position = end;
      }
      check(total === count);
      this.paint(kind === 3 || kind === 8);
    }

    clip(rect, exclude) {
      check(++this.clipCount <= 128);
      const [x, y, r, b] = rect;
      const path = new Path2D();
      if (exclude) path.rect(-1e7, -1e7, 2e7, 2e7);
      path.rect(x, y, r - x, b - y);
      this.ctx.clip(path, 'evenodd');
    }
  }

  function readText(row, offset, length, wide, charset = 0) {
    const bytes = length * (wide ? 2 : 1);
    check(length <= 8192 && offset + bytes <= row.size);
    const encodings = { 128: 'shift_jis', 129: 'euc-kr', 134: 'gbk', 136: 'big5', 161: 'windows-1253',
      162: 'windows-1254', 177: 'windows-1255', 178: 'windows-1256', 186: 'windows-1257',
      204: 'windows-1251', 222: 'windows-874', 238: 'windows-1250' };
    const encoding = wide ? 'utf-16le' : encodings[charset] || 'windows-1252';
    const text = new TextDecoder(encoding).decode(row.bytes.subarray(offset, offset + bytes));
    return text.split('\u0000', 1)[0].replace(/[\u0001-\u001f]/g, ' ');
  }

  function readFont(row, at, wide) {
    const size = wide ? 4 : 2;
    const field = i => wide ? row.i32(at + i * size) : row.i16(at + i * size);
    const flags = at + 5 * size;
    const charset = row.bytes[flags + 3];
    const count = Math.min(32, Math.floor((row.size - flags - 8) / (wide ? 2 : 1)));
    check(count >= 0);
    const face = readText(row, flags + 8, count, wide, charset).replace(/^@/, '');
    return {
      family: /^[\w .\-\u3000-\u9fff]{1,32}$/.test(face) ? face : plainFont.family,
      height: Math.abs(field(0)) || 16, angle: -field(2) * Math.PI / 1800, bold: field(4) >= 600,
      italic: row.bytes[flags] !== 0, underline: row.bytes[flags + 1] !== 0, strike: row.bytes[flags + 2] !== 0, charset
    };
  }

  function paintText(painter, row, wide, point, count, offset, dx, flags, rect) {
    if (!count || (flags & 16)) return; // Device glyph IDs do not carry portable Unicode text.
    charge(painter.budget, 'text', count);
    const ctx = painter.ctx, state = painter.s, font = state.font;
    const text = readText(row, offset, count, wide, font.charset);
    const size = Math.min(font.height, 512 / painter.scale, 1024);
    const align = state.align & 6;
    const baseline = state.align & 24;
    const [x, y] = state.align & 1 ? state.position : point;
    if (!text || size <= 0) return;
    ctx.save();
    try {
      if (rect && (flags & 6)) {
        const [l, t, r, b] = rect;
        if (flags & 4) painter.clip(rect, false);
        if (flags & 2) {
          ctx.fillStyle = state.background;
          ctx.fillRect(l, t, r - l, b - t);
        }
      }
      ctx.font = (font.italic ? 'italic ' : '') + (font.bold ? 'bold ' : '') + size + 'px "' +
        font.family + '", Roboto, "HarmonyOS Sans", "Noto Sans CJK SC", sans-serif';
      ctx.textAlign = 'left';
      ctx.textBaseline = 'alphabetic';
      const width = ctx.measureText(text).width;
      if (!(width > 0)) return;
      let advance = 0;
      const step = (painter.frame.enhanced ? 4 : 2) * ((flags & 0x2000) ? 2 : 1);
      if (dx && dx + count * step <= row.size) {
        for (let n = 0; n < count; n++) {
          const at = dx + n * step;
          advance += painter.frame.enhanced ? row.i32(at) : row.i16(at);
        }
      }
      // Apply the aggregate advance, retaining browser shaping for complex scripts and ligatures.
      if (advance < width / 2 || advance > width * 2) advance = width;
      if (advance * painter.scale > 65536) return;
      charge(painter.budget, 'paint', Math.ceil(Math.min(ctx.canvas.width, advance * painter.scale) *
        Math.min(ctx.canvas.height, size * painter.scale)));
      const origin = align === 6 ? -width / 2 : align === 2 ? -width : 0;
      const line = baseline === 24 ? 0 : baseline === 8 ? -size * 0.2 : size * 0.8;
      ctx.translate(x, y);
      if (font.angle) ctx.rotate(font.angle);
      ctx.scale(advance / width, 1);
      if (state.opaque && !(flags & 2)) {
        ctx.fillStyle = state.background;
        ctx.fillRect(origin, line - size * 0.8, width, size);
      }
      ctx.fillStyle = state.foreground;
      ctx.fillText(text, origin, line);
      if (font.underline) ctx.fillRect(origin, line + size * 0.07, width, size / 18);
      if (font.strike) ctx.fillRect(origin, line - size / 3, width, size / 18);
      if (state.align & 1) state.position = [x + advance, y];
      painter.painted++;
    } finally {
      ctx.restore();
    }
  }

  function emfText(painter, row, wide, at = 36) {
    const count = row.u32(at + 8), offset = row.u32(at + 12);
    const flags = row.u32(at + 16);
    const hasRectangle = !(flags & 0x100) && row.size >= at + 40;
    const dx = row.u32(at + (hasRectangle ? 36 : 20));
    check(!count || offset >= 8);
    paintText(painter, row, wide, row.point(at), count, offset, dx, flags, hasRectangle ? row.rect(at + 20) : null);
  }

  function wmfText(painter, row, extended) {
    const count = row.u16(extended ? 10 : 6);
    const flags = extended ? row.u16(12) : 0;
    const rect = flags & 6 ? [...row.point(14, true), ...row.point(18, true)] : null;
    const offset = extended ? (rect ? 22 : 14) : 8;
    const end = offset + count + count % 2;
    const point = row.pair(extended ? 6 : end);
    paintText(painter, row, false, point, count, offset, extended ? end : 0, flags, rect);
  }

  function pen(style, width, color) {
    return { pen: { style, width: Math.abs(width), color: (style & 15) === 5 ? null : color } };
  }

  // Decode bounded uncompressed DIBs directly. Compression formats and palettes that need a
  // system device context cannot be interpreted safely as raw bitmap rows.
  function bitmap(p, row, info, bits, size, src, dst, alpha = false, opacity = 1) {
    if (!info || info + 40 > row.size) return;
    const header = row.u32(info), w = row.i32(info + 4), signedH = row.i32(info + 8);
    const h = Math.abs(signedH), depth = row.u16(info + 14);
    if (![40, 52, 56, 108, 124].includes(header) || row.u16(info + 12) !== 1 || row.u32(info + 16) !== 0 ||
        ![1, 4, 8, 16, 24, 32].includes(depth)) return;
    check(w > 0 && h > 0 && w <= 4096 && h <= 4096 && w * h <= 2 * MiB);
    const stride = Math.ceil(w * depth / 32) * 4;
    const entries = row.u32(info + 32) || (depth < 16 ? 1 << depth : 0);
    check(entries <= 256);
    const palette = info + header;
    const minimum = palette + entries * 4;
    if (bits === null) bits = minimum;
    check(bits >= minimum && bits + stride * h <= row.size && size >= stride * h);
    charge(p.budget, 'pixels', w * h);
    const temp = document.createElement('canvas');
    temp.width = w;
    temp.height = h;
    try {
      const ctx = temp.getContext('2d'), image = ctx.createImageData(w, h);
      const pixels = image.data, bytes = row.bytes;
      for (let y = 0, out = 0; y < h; y++) {
        const at = bits + (signedH > 0 ? h - y - 1 : y) * stride;
        for (let x = 0; x < w; x++, out += 4) {
          let offset = at + Math.floor(x * depth / 8);
          if (depth <= 8) {
            const index = (bytes[offset] >> (8 - depth - x * depth % 8)) & ((1 << depth) - 1);
            check(index < entries);
            offset = palette + index * 4;
          } else if (depth === 16) {
            const sample = row.u16(offset);
            pixels[out] = (sample >> 10 & 31) * 255 / 31;
            pixels[out + 1] = (sample >> 5 & 31) * 255 / 31;
            pixels[out + 2] = (sample & 31) * 255 / 31;
            pixels[out + 3] = 255;
            continue;
          }
          const a = alpha && depth === 32 ? bytes[offset + 3] : 255;
          const factor = a ? 255 / a : 0;
          pixels[out] = bytes[offset + 2] * factor;
          pixels[out + 1] = bytes[offset + 1] * factor;
          pixels[out + 2] = bytes[offset] * factor;
          pixels[out + 3] = a;
        }
      }
      ctx.putImageData(image, 0, 0);
      if (src[2] && src[3] && dst[2] && dst[3]) {
        check(dst.every(value => limited(value)));
        charge(p.budget, 'paint', Math.ceil(Math.min(p.ctx.canvas.width, Math.abs(dst[2]) * p.scale) *
          Math.min(p.ctx.canvas.height, Math.abs(dst[3]) * p.scale)));
        p.ctx.save();
        p.ctx.globalAlpha = opacity;
        p.ctx.drawImage(temp, ...src, ...dst);
        p.ctx.restore();
        p.painted++;
      }
    } finally { temp.width = temp.height = 0; }
  }

  function emfBitmap(p, row, id) {
    if (id === 80 || id === 81) {
      if (row.u32(64) !== 0 || (id === 81 && row.u32(68) !== 0x00cc0020)) return;
      const src = [...row.point(32), ...row.point(40)];
      const dst = [...row.point(24), ...row.point(id === 81 ? 72 : 40)];
      bitmap(p, row, row.u32(48), row.u32(56), row.u32(60), src, dst);
    } else {
      if (row.u32(80) !== 0 || (id !== 114 && row.u32(40) !== 0x00cc0020)) return;
      const src = [...row.point(44), ...row.point(id === 76 ? 32 : 100)];
      const dst = [...row.point(24), ...row.point(32)];
      bitmap(p, row, row.u32(84), row.u32(92), row.u32(96), src, dst,
        id === 114 && row.bytes[43] === 1, id === 114 ? row.bytes[42] / 255 : 1);
    }
  }

  function wmfBitmap(p, row, id) {
    if (row.u32(6) !== 0x00cc0020 || (id === 0xf43 && row.u16(10) !== 0)) return;
    const at = id === 0xf43 ? 12 : 10;
    const size = id === 0x940 ? at : at + 4;
    const src = [...row.pair(size), ...row.pair(id === 0x940 ? size + 4 : at)];
    const dst = [...row.pair(size + 8), ...row.pair(size + 4)];
    bitmap(p, row, size + 12, null, row.size - size - 12, src, dst);
  }

  function scaleExtent(painter, key, x, y) {
    const old = painter.s[key] || [painter.frame.w, painter.frame.h];
    painter.setTransform(key, [old[0] * x, old[1] * y]);
  }

  function emf(p, id, row) {
    const s = p.s;
    if ((id >= 2 && id <= 8) || (id >= 85 && id <= 91)) {
      const small = id >= 85, kind = small ? id - 83 : id;
      if (kind < 7) p.points(row, 28, row.u32(24), small, kind);
      else {
        const count = row.u32(24);
        check(count <= 4096);
        const groups = Array.from({ length: count }, (_, i) => row.u32(32 + i * 4));
        p.points(row, 32 + count * 4, row.u32(28), small, kind, groups);
      }
      return;
    }
    switch (id) {
      case 9: p.setTransform('extent', row.point(8)); break;
      case 10: p.setTransform('window', row.point(8)); break;
      case 11: p.setTransform('viewportSize', row.point(8)); break;
      case 12: p.setTransform('viewport', row.point(8)); break;
      case 15:
        p.ctx.fillStyle = row.color(16);
        p.ctx.fillRect(...row.point(8), 1, 1);
        p.painted++;
        break;
      case 17: p.setTransform('mode', row.u32(8)); break;
      case 18: s.opaque = row.u32(8) === 2; break;
      case 19: s.rule = row.u32(8) === 2 ? 'nonzero' : 'evenodd'; break;
      case 22: s.align = row.u32(8); break;
      case 24: s.foreground = row.color(8); break;
      case 25: s.background = row.color(8); break;
      case 27: p.move(row.point(8)); break;
      case 29: case 30: p.clip(row.rect(8), id === 29); break;
      case 31: case 32:
        scaleExtent(p, id === 31 ? 'viewportSize' : 'extent',
          row.i32(8) / row.i32(12), row.i32(16) / row.i32(20));
        break;
      case 33: p.save(); break;
      case 34: p.restore(row.i32(8)); break;
      case 35: case 36: {
        const matrix = Array.from({ length: 6 }, (_, n) => row.float(8 + n * 4));
        const mode = id === 35 ? 4 : row.u32(32);
        if (mode === 1) p.setTransform('world', identity);
        else if (mode === 2) p.setTransform('world', multiply(matrix, s.world));
        else if (mode === 3) p.setTransform('world', multiply(s.world, matrix));
        else if (mode === 4) p.setTransform('world', matrix);
        break;
      }
      case 37: p.select(row.u32(8)); break;
      case 38: p.create(pen(row.u32(12), row.i32(16), row.color(24)), row.u32(8)); break;
      case 39: p.create({ brush: row.u32(12) === 1 ? null : row.color(16) }, row.u32(8)); break;
      case 40: p.remove(row.u32(8)); break;
      case 42: p.shape('ellipse', row.rect(8)); break;
      case 43: p.shape('rect', row.rect(8)); break;
      case 44: p.shape('rounded', row.rect(8), row.point(24)); break;
      case 45: case 46: case 47: case 55:
        p.shape(({ 45: 'arc', 46: 'chord', 47: 'pie', 55: 'arcTo' })[id], row.rect(8), [row.point(24), row.point(32)]);
        break;
      case 54: p.line(row.point(8)); break;
      case 57: s.counterclockwise = row.u32(8) !== 2; break;
      case 59:
        p.resetPath();
        p.bracket = true;
        break;
      case 60: p.bracket = false; break;
      case 61: p.ctx.closePath(); break;
      case 62: case 63: case 64:
        p.paint(id !== 64, id !== 62, true);
        p.ctx.beginPath();
        break;
      case 67:
        if (row.u32(8) === 1 || row.u32(8) === 5) {
          check(++p.clipCount <= 128);
          p.ctx.clip(s.rule);
        }
        p.ctx.beginPath();
        break;
      case 68: p.bracket = false; p.ctx.beginPath(); break;
      case 76: case 77: case 80: case 81: case 114: emfBitmap(p, row, id); break;
      case 82: p.create({ font: readFont(row, 12, true) }, row.u32(8)); break;
      case 83: case 84: emfText(p, row, id === 84); break;
      case 95: p.create(pen(row.u32(28), row.u32(32), row.color(40)), row.u32(8)); break;
      case 96: case 97: {
        const count = row.u32(36);
        check(count <= 256 && 40 + count * 40 <= row.size);
        for (let i = 0; i < count; i++) emfText(p, row, id === 97, 40 + i * 40);
        break;
      }
    }
  }

  function wmf(p, id, row) {
    const s = p.s;
    switch (id) {
      case 0x01e: p.save(); break;
      case 0x127: p.restore(row.i16(6)); break;
      case 0x102: s.opaque = row.u16(6) === 2; break;
      case 0x103: p.setTransform('mode', row.u16(6)); break;
      case 0x106: s.rule = row.u16(6) === 2 ? 'nonzero' : 'evenodd'; break;
      case 0x12d: p.select(row.u16(6)); break;
      case 0x12e: s.align = row.u16(6); break;
      case 0x1f0: p.remove(row.u16(6)); break;
      case 0x201: s.background = row.color(6); break;
      case 0x209: s.foreground = row.color(6); break;
      case 0x20b: p.setTransform('window', row.pair(6)); break;
      case 0x20c: p.setTransform('extent', row.pair(6)); break;
      case 0x20d: p.setTransform('viewport', row.pair(6)); break;
      case 0x20e: p.setTransform('viewportSize', row.pair(6)); break;
      case 0x20f: case 0x211: {
        const key = id === 0x20f ? 'window' : 'viewport';
        p.setTransform(key, row.pair(6).map((n, i) => n + s[key][i]));
        break;
      }
      case 0x213: p.line(row.pair(6)); break;
      case 0x214: p.move(row.pair(6)); break;
      case 0x2fa: p.create(pen(row.u16(6), row.i16(8), row.color(12))); break;
      case 0x2fb: p.create({ font: readFont(row, 6, false) }); break;
      case 0x2fc: p.create({ brush: row.u16(6) === 1 ? null : row.color(8) }); break;
      // These objects still occupy a slot even if the brush pattern/region cannot be rendered.
      case 0x0f7: case 0x142: case 0x1f9: case 0x6ff: p.create({}); break;
      case 0x324: case 0x325: p.points(row, 8, row.u16(6), true, id === 0x324 ? 3 : 4); break;
      case 0x410: case 0x412:
        scaleExtent(p, id === 0x410 ? 'extent' : 'viewportSize', row.i16(12) / row.i16(10), row.i16(8) / row.i16(6));
        break;
      case 0x415: case 0x416: p.clip(row.box(6), id === 0x415); break;
      case 0x418: p.shape('ellipse', row.box(6)); break;
      case 0x41b: p.shape('rect', row.box(6)); break;
      case 0x41f:
        p.ctx.fillStyle = row.color(6);
        p.ctx.fillRect(...row.pair(10), 1, 1);
        p.painted++;
        break;
      case 0x521: case 0xa32: wmfText(p, row, id === 0xa32); break;
      case 0x538: {
        const count = row.u16(6);
        check(count <= 4096);
        const groups = Array.from({ length: count }, (_, i) => row.u16(8 + i * 2));
        p.points(row, 8 + count * 2, groups.reduce((n, k) => n + k, 0), true, 8, groups);
        break;
      }
      case 0x61c: p.shape('rounded', row.box(10), row.pair(6)); break;
      case 0x817: case 0x81a: case 0x830:
        p.shape(({ 0x817: 'arc', 0x81a: 'pie', 0x830: 'chord' })[id], row.box(14), [row.pair(10), row.pair(6)]);
        break;
      case 0x940: case 0xb41: case 0xf43: wmfBitmap(p, row, id); break;
    }
  }

  // Check declared and actual size before allocating a large decoded entry. This also bounds
  // entries with missing or inaccurate ZIP metadata. Abort the JSZip stream on overflow.
  function unpack(entry, budget, current) {
    const maximum = Math.min(6 * MiB, budget.bytes);
    check(maximum > 0 && !(entry._data?.uncompressedSize > maximum));
    return new Promise((resolve, reject) => {
      const stream = entry.internalStream('uint8array');
      const chunks = [];
      let size = 0;
      stream.on('data', data => {
        if (!current() || size + data.length > maximum) {
          stream.pause();
          reject(new Error('Metafile input limit'));
          return;
        }
        size += data.length;
        budget.bytes -= data.length;
        chunks.push(data);
      });
      stream.on('error', reject);
      stream.on('end', () => {
        const result = new Uint8Array(size);
        let at = 0;
        for (const chunk of chunks) { result.set(chunk, at); at += chunk.length; }
        resolve(result);
      });
      stream.resume();
    });
  }

  async function pngBytes(canvas, budget, current) {
    const blob = await new Promise(resolve => canvas.toBlob(resolve, 'image/png'));
    check(blob && blob.size <= 4 * MiB && current());
    charge(budget, 'output', blob.size);
    return new Uint8Array(await blob.arrayBuffer());
  }

  async function render(entry, budget, current, tiff) {
    charge(budget, 'images', 1);
    const bytes = await unpack(entry, budget, current);
    if (tiff) {
      const canvas = await officeTiff.render(bytes, current, pixels => charge(budget, 'pixels', pixels));
      try { return await pngBytes(canvas, budget, current); }
      finally { canvas.width = canvas.height = 0; }
    }
    const frame = parse(bytes, budget);
    const edge = Math.max(frame.w, frame.h);
    const scale = Math.min(1600 / edge, Math.max(640 / edge, 2));
    const width = Math.max(1, Math.round(frame.w * scale));
    const height = Math.max(1, Math.round(frame.h * scale));
    charge(budget, 'pixels', width * height);
    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;
    try {
      const painter = new Painter(canvas, frame, budget);
      let started = performance.now(), count = 0;
      for (const [id, row] of frame.records) {
        if (++count % 256 === 0 && performance.now() - started > 12) {
          await new Promise(resolve => setTimeout(resolve, 0));
          if (!current()) return;
          started = performance.now();
        }
        if (frame.enhanced) emf(painter, id, row);
        else wmf(painter, id, row);
      }
      if (!painter.painted || !current()) return;
      return await pngBytes(canvas, budget, current);
    } finally { canvas.width = canvas.height = 0; }
  }

  // The caller owns a copy-on-write package. Reuse a single PNG per source part, preserving
  // the relationship id and original drawing dimensions in the document and slide XML.
  function preview(zip, types, current) {
    const cache = new Map(), images = new Map();
    const budget = { bytes: 24 * MiB, images: 96, pixels: 32 * MiB, records: 120000,
      points: 300000, text: 256 * 1024, length: 16 * MiB, paint: 192 * MiB, output: 12 * MiB };
    let serial = 0;
    const extra = new Set(), named = new Set(), tiffNames = new Set(), tiffExtensions = new Set(['tif', 'tiff']);
    for (const node of types.documentElement.children) {
      if (/^image\/(?:x-)?tiff?$/i.test(node.getAttribute('ContentType'))) {
        if (node.localName === 'Default') tiffExtensions.add(node.getAttribute('Extension')?.toLowerCase());
        if (node.localName === 'Override') tiffNames.add(node.getAttribute('PartName')?.replace(/^\//, ''));
        continue;
      }
      if (!/^(?:image\/(?:x-)?(?:emf|wmf)|application\/x-msmetafile)$/i.test(node.getAttribute('ContentType'))) continue;
      if (node.localName === 'Default') extra.add(node.getAttribute('Extension')?.toLowerCase());
      if (node.localName === 'Override') named.add(node.getAttribute('PartName')?.replace(/^\//, ''));
    }
    const extension = path => path.slice(path.lastIndexOf('.') + 1).toLowerCase();
    const tiff = path => tiffNames.has(path) || tiffExtensions.has(extension(path));
    function supports(path) {
      return tiff(path) || /\.(?:emf|wmf)$/i.test(path) || named.has(path) || extra.has(extension(path));
    }
    async function png(path) {
      if (!supports(path)) return;
      if (!zip.file(path) && path.includes('%')) {
        try {
          const decoded = decodeURI(path);
          if (/[:?#\\\x00-\x1f]|(?:^|\/)\.{1,2}(?:\/|$)/.test(decoded)) return;
          path = decoded;
        } catch { return; }
      }
      if (cache.has(path)) return cache.get(path);
      const original = zip.file(path);
      if (!original || budget.images <= 0 || budget.bytes <= 0 || budget.output <= 0) return;
      cache.set(path, null);
      try {
        const bytes = await render(original, budget, current, tiff(path));
        if (!bytes || !current()) return;
        const directory = path.slice(0, path.lastIndexOf('/') + 1);
        let name;
        do { name = 'icVector' + (++serial) + '.png'; } while (zip.file(directory + name));
        images.set(directory + name, bytes);
        cache.set(path, name);
        return name;
      } catch {
        // Unsupported or malformed records affect only this image, not the rest of the page.
        return;
      }
    }
    function write(view) {
      if (!images.size) return;
      for (const [path, bytes] of images) view.file(path, bytes, { compression: 'STORE' });
      const defaults = Array.from(types.getElementsByTagNameNS('*', 'Default'));
      if (defaults.some(type => type.getAttribute('Extension')?.toLowerCase() === 'png')) return;
      const entry = types.createElementNS(types.documentElement.namespaceURI, 'Default');
      entry.setAttribute('Extension', 'png');
      entry.setAttribute('ContentType', 'image/png');
      types.documentElement.append(entry);
      view.file('[Content_Types].xml', officeContent.serialize(types));
    }
    return { supports, png, write };
  }

  window.officeVector = { preview };
})();
