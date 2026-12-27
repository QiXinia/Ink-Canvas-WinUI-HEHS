// Local, first-image TIFF preview. No native file handlers, plug-ins or document-supplied code.
// TIFF Revision 6.0 sections 2–10, 13–14 and 21. https://printtechnologies.org/standards/files/tiff-v6.pdf
(() => {
  'use strict';
  const check = ok => { if (!ok) throw new Error('Unsupported or invalid TIFF'); };
  const tags = new Set([256, 257, 258, 259, 262, 266, 273, 274, 277, 278, 279, 284, 317, 320, 338, 339]);

  function header(bytes, charge) {
    const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.length);
    const order = view.getUint16(0);
    const little = order === 0x4949;
    const u16 = offset => view.getUint16(offset, little);
    const u32 = offset => view.getUint32(offset, little);
    check((little || order === 0x4d4d) && u16(2) === 42);
    const start = u32(4), count = u16(start);
    check(start >= 8 && count <= 256 && start + 6 + count * 12 <= bytes.length);
    const fields = new Map();
    for (let i = 0, at = start + 2; i < count; i++, at += 12) {
      const key = u16(at);
      if (!tags.has(key)) continue;
      const type = u16(at + 2), length = u32(at + 4);
      check(!fields.has(key) && (type === 3 || type === 4) && length > 0 && length <= 4096);
      const stride = type === 3 ? 2 : 4;
      const base = length * stride > 4 ? u32(at + 8) : at + 8;
      check(base + length * stride <= bytes.length);
      const read = stride === 2 ? u16 : u32;
      fields.set(key, Array.from({ length }, (_, n) => read(base + stride * n)));
    }
    const scalar = (key, fallback) => {
      if (!fields.has(key)) return fallback;
      const values = fields.get(key);
      check(values.length === 1);
      return values[0];
    };
    const w = scalar(256), h = scalar(257);
    check(w > 0 && h > 0 && w <= 4096 && h <= 4096 && w * h <= 4 * 1024 * 1024);
    const compression = scalar(259, 1), mode = scalar(262), orientation = scalar(274, 1);
    const samples = scalar(277, 1), predictor = scalar(317, 1), bits = fields.get(258) ?? [1];
    const depth = bits[0], alpha = scalar(338, 0), palette = fields.get(320);
    check([1, 5, 32773].includes(compression) && [0, 1, 2, 3].includes(mode));
    check(orientation >= 1 && orientation <= 8 && scalar(284, 1) === 1 && scalar(266, 1) === 1);
    check(bits.length === samples && bits.every(n => n === depth) && [1, 2, 4, 8].includes(depth));
    check((fields.get(339) ?? [1]).every(n => n === 1));
    check(predictor === 1 || (predictor === 2 && depth === 8));
    const baseSamples = mode === 2 ? 3 : 1;
    check((samples === baseSamples && !alpha) || (samples === baseSamples + 1 && alpha <= 2));
    check(samples === 1 || depth === 8);
    if (mode === 3) check(samples === 1 && palette?.length === 3 * (1 << depth));
    const rows = Math.min(h, scalar(278, h)), offsets = fields.get(273), sizes = fields.get(279);
    const strips = Math.ceil(h / rows);
    check(rows > 0 && offsets?.length === strips && sizes?.length === strips);
    const stride = Math.ceil(w * samples * depth / 8);
    for (let i = 0; i < strips; i++) {
      check(offsets[i] >= 8 && sizes[i] > 0 && offsets[i] + sizes[i] <= bytes.length);
    }
    // Disallow aliasing a large compressed strip thousands of times.
    const ordered = offsets.map((offset, i) => [offset, offset + sizes[i]]).sort((a, b) => a[0] - b[0]);
    for (let i = 1; i < strips; i++) check(ordered[i - 1][1] <= ordered[i][0]);
    charge(w * h);
    return { w, h, compression, mode, orientation, samples, predictor, depth, alpha, palette, rows,
      offsets, sizes, stride, strips };
  }

  // TIFF LZW uses MSB-first codes in both byte orders and early width changes after entries
  // 510, 1022 and 2046. The dictionary resets for every strip. Never allocate expanded strings.
  async function lzw(input, output, checkpoint, dict) {
    const { prefix, suffix, stack } = dict;
    let width = 9, next = 258, prior = -1, first = 0, at = 0, written = 0;
    let buffer = 0, bits = 0, started = false, steps = 0;
    while (true) {
      if ((++steps & 16383) === 0) await checkpoint();
      while (bits < width) {
        check(at < input.length);
        buffer = (buffer << 8) | input[at++];
        bits += 8;
      }
      bits -= width;
      const code = (buffer >>> bits) & ((1 << width) - 1);
      if (code === 256) {
        started = true;
        width = 9;
        next = 258;
        prior = -1;
        continue;
      }
      check(started);
      if (code === 257) {
        check(written === output.length);
        return;
      }
      check(code < next || (code === next && prior !== -1));
      let n = 0, current = code;
      if (code === next) {
        stack[n++] = first;
        current = prior;
      }
      while (current >= 256) {
        check(current >= 258 && current < next && prefix[current] < current && n < 4096);
        stack[n++] = suffix[current];
        current = prefix[current];
      }
      first = current;
      check(written + n < output.length);
      output[written++] = first;
      while (n) output[written++] = stack[--n];
      if (prior !== -1 && next < 4096) {
        prefix[next] = prior;
        suffix[next++] = first;
        if (width < 12 && next === (1 << width) - 1) width++;
      }
      prior = code;
    }
  }

  async function packbits(input, output, checkpoint) {
    let at = 0, written = 0, steps = 0;
    while (at < input.length) {
      if ((++steps & 16383) === 0) await checkpoint();
      const code = input[at++];
      if (code === 128) continue;
      const size = code < 128 ? code + 1 : 257 - code;
      check(written + size <= output.length);
      if (code < 128) {
        check(at + size <= input.length);
        output.set(input.subarray(at, at + size), written);
        at += size;
      } else {
        check(at < input.length);
        output.fill(input[at++], written, written + size);
      }
      written += size;
    }
    check(written === output.length);
  }

  function rowPixels(row, y, pixels, image) {
    const { w, h, orientation, samples, predictor, depth, mode, palette, alpha } = image;
    const range = 1 << depth;
    if (predictor === 2) {
      for (let n = samples; n < row.length; n++) row[n] += row[n - samples];
    }
    const flipX = [2, 3, 7, 8].includes(orientation);
    const dy = [3, 4, 6, 7].includes(orientation) ? h - 1 - y : y;
    for (let x = 0; x < w; x++) {
      const dx = flipX ? w - 1 - x : x;
      const at = 4 * (orientation <= 4 ? dy * w + dx : dx * h + dy);
      const pos = x * samples;
      const value = depth === 8 ? row[pos] : (row[(x * depth) >> 3] >> (8 - depth - (x * depth & 7))) & (range - 1);
      const opacity = alpha ? row[pos + samples - 1] : 255;
      const scale = alpha === 1 && opacity ? 255 / opacity : 1;
      if (mode === 2) {
        pixels[at] = value * scale;
        pixels[at + 1] = row[pos + 1] * scale;
        pixels[at + 2] = row[pos + 2] * scale;
      } else if (mode === 3) {
        pixels[at] = palette[value] >>> 8;
        pixels[at + 1] = palette[value + range] >>> 8;
        pixels[at + 2] = palette[value + range * 2] >>> 8;
      } else {
        const gray = (mode ? value : range - 1 - value) * 255 * scale / (range - 1);
        pixels[at] = pixels[at + 1] = pixels[at + 2] = gray;
      }
      pixels[at + 3] = opacity;
    }
  }

  async function render(bytes, current, charge) {
    const meta = header(bytes, charge);
    const { w, h, orientation, compression, strips, rows, offsets, sizes, stride } = meta;
    const width = orientation <= 4 ? w : h;
    const height = orientation <= 4 ? h : w;
    const pixels = new ImageData(width, height);
    const dict = compression === 5 ? { prefix: new Uint16Array(4096), suffix: new Uint8Array(4096),
      stack: new Uint8Array(4096) } : null;
    const started = performance.now();
    let last = started;
    const checkpoint = async () => {
      if (performance.now() - last > 12) {
        await new Promise(resolve => setTimeout(resolve, 0));
        last = performance.now();
      }
      check(current() && performance.now() - started <= 3000);
    };
    for (let i = 0; i < strips; i++) {
      await checkpoint();
      const input = bytes.subarray(offsets[i], offsets[i] + sizes[i]);
      const count = Math.min(rows, h - i * rows);
      const length = count * stride;
      if (compression === 1) check(input.length === length);
      const output = compression === 1 ? (meta.predictor === 1 ? input : input.slice()) : new Uint8Array(length);
      if (compression === 5) await lzw(input, output, checkpoint, dict);
      if (compression === 32773) await packbits(input, output, checkpoint);
      for (let y = 0; y < count; y++) {
        if ((y & 31) === 31) await checkpoint();
        rowPixels(output.subarray(y * stride, (y + 1) * stride), i * rows + y, pixels.data, meta);
      }
    }
    check(current());
    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;
    canvas.getContext('2d').putImageData(pixels, 0, 0);
    return canvas;
  }

  window.officeTiff = { render };
})();
