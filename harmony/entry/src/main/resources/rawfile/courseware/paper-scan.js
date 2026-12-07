(() => {
  let source = null;
  const clamp = (value, low, high) => Math.max(low, Math.min(high, value));
  const fullPage = [0, 0, 1, 0, 1, 1, 0, 1];

  function detect(canvas) {
    const scale = Math.min(1, 240 / Math.max(canvas.width, canvas.height));
    const small = document.createElement('canvas');
    const width = small.width = Math.max(2, Math.round(canvas.width * scale));
    const height = small.height = Math.max(2, Math.round(canvas.height * scale));
    const context = small.getContext('2d', { willReadFrequently: true });
    context.drawImage(canvas, 0, 0, width, height);
    const pixels = context.getImageData(0, 0, width, height).data;
    const mask = new Uint8Array(width * height);
    const histogram = new Uint32Array(256);
    let total = 0;
    for (let i = 0; i < mask.length; i++) {
      const light = (77 * pixels[4 * i] + 150 * pixels[4 * i + 1] + 29 * pixels[4 * i + 2]) >> 8;
      mask[i] = light;
      histogram[light]++;
      total += light;
    }
    let count = 0, sum = 0, best = -1, threshold = 150;
    for (let i = 0; i < histogram.length - 1; i++) {
      count += histogram[i];
      sum += i * histogram[i];
      if (!count || count === mask.length) continue;
      const distance = sum / count - (total - sum) / (mask.length - count);
      const score = count * (mask.length - count) * distance * distance;
      if (score > best) { best = score; threshold = i; }
    }
    threshold = clamp(threshold + 8, 60, 218);
    const queue = new Uint32Array(mask.length);
    let largest = 0, corners = fullPage;
    for (let start = 0; start < mask.length; start++) {
      if (mask[start] < threshold) continue;
      let tail = 0;
      const enqueue = index => {
        if (mask[index] >= threshold) { mask[index] = 0; queue[tail++] = index; }
      };
      enqueue(start);
      const extrema = [-Infinity, -Infinity, -Infinity, -Infinity];
      const found = [];
      for (let read = 0; read < tail; read++) {
        const index = queue[read], x = index % width, y = Math.floor(index / width);
        if (x > 0) enqueue(index - 1);
        if (x + 1 < width) enqueue(index + 1);
        if (y > 0) enqueue(index - width);
        if (y + 1 < height) enqueue(index + width);
        const scores = [-x - y, x - y, x + y, y - x];
        scores.forEach((score, corner) => {
          if (score <= extrema[corner]) return;
          extrema[corner] = score;
          found[2 * corner] = x / (width - 1);
          found[2 * corner + 1] = y / (height - 1);
        });
      }
      if (tail > largest && tail >= mask.length * 0.12 && valid(found)) {
        largest = tail;
        corners = found;
      }
    }
    return corners;
  }

  function valid(points) {
    if (points.length !== 8 || points.some(point => !Number.isFinite(point) || point < 0 || point > 1)) return false;
    for (let i = 0; i < 4; i++) {
      const a = 2 * i, b = 2 * ((i + 1) % 4), c = 2 * ((i + 2) % 4);
      if ((points[b] - points[a]) * (points[c + 1] - points[b + 1]) -
          (points[b + 1] - points[a + 1]) * (points[c] - points[b]) < 0.002) return false;
    }
    return true;
  }

  async function open(bytes) {
    const bitmap = await createImageBitmap(new Blob([bytes]));
    try {
      const canvas = document.createElement('canvas');
      const scale = Math.min(1, 1920 / Math.max(bitmap.width, bitmap.height));
      canvas.width = Math.max(2, Math.round(bitmap.width * scale));
      canvas.height = Math.max(2, Math.round(bitmap.height * scale));
      const context = canvas.getContext('2d', { willReadFrequently: true });
      context.fillStyle = '#ffffff';
      context.fillRect(0, 0, canvas.width, canvas.height);
      context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
      source = canvas;
      return [canvas.toDataURL('image/jpeg', 0.83).split(',')[1], canvas.width, canvas.height, detect(canvas)];
    } finally {
      bitmap.close();
    }
  }

  function render(points, filter) {
    if (!source || !valid(points)) throw new Error('请按左上、右上、右下、左下顺序标出纸面四角');
    const inputWidth = source.width, inputHeight = source.height;
    const p = points.map((point, i) => point * ((i % 2 ? inputHeight : inputWidth) - 1));
    const distance = (a, b) => Math.hypot(p[a] - p[b], p[a + 1] - p[b + 1]);
    const canvas = document.createElement('canvas');
    const width = canvas.width = clamp(Math.round(Math.max(distance(0, 2), distance(4, 6))), 2, 1920);
    const height = canvas.height = clamp(Math.round(Math.max(distance(0, 6), distance(2, 4))), 2, 1920);
    const abx = p[2] - p[4], aby = p[3] - p[5], cbx = p[6] - p[4], cby = p[7] - p[5];
    const bendX = p[0] - p[2] + p[4] - p[6], bendY = p[1] - p[3] + p[5] - p[7];
    const determinant = abx * cby - aby * cbx;
    const gx = (bendX * cby - bendY * cbx) / determinant;
    const gy = (abx * bendY - aby * bendX) / determinant;
    const ux = p[2] * (1 + gx) - p[0], vx = p[6] * (1 + gy) - p[0];
    const uy = p[3] * (1 + gx) - p[1], vy = p[7] * (1 + gy) - p[1];
    const original = source.getContext('2d').getImageData(0, 0, inputWidth, inputHeight).data;
    const context = canvas.getContext('2d');
    const output = context.createImageData(width, height);
    for (let y = 0; y < height; y++) {
      const v = y / (height - 1);
      for (let x = 0; x < width; x++) {
        const u = x / (width - 1), weight = 1 + gx * u + gy * v;
        const px = clamp((p[0] + u * ux + v * vx) / weight, 0, inputWidth - 1);
        const py = clamp((p[1] + u * uy + v * vy) / weight, 0, inputHeight - 1);
        const left = Math.floor(px), top = Math.floor(py);
        const right = Math.min(left + 1, inputWidth - 1), bottom = Math.min(top + 1, inputHeight - 1);
        const fx = px - left, fy = py - top;
        const offset = (y * width + x) * 4;
        for (let channel = 0; channel < 3; channel++) {
          const upper = original[(top * inputWidth + left) * 4 + channel] * (1 - fx) +
            original[(top * inputWidth + right) * 4 + channel] * fx;
          const lower = original[(bottom * inputWidth + left) * 4 + channel] * (1 - fx) +
            original[(bottom * inputWidth + right) * 4 + channel] * fx;
          output.data[offset + channel] = upper * (1 - fy) + lower * fy;
        }
        output.data[offset + 3] = 255;
        if (filter) {
          const light = (output.data[offset] * 77 + output.data[offset + 1] * 150 + output.data[offset + 2] * 29) / 256;
          const adjusted = clamp((light - 30) * 1.27 + 15, 0, 255);
          for (let channel = 0; channel < 3; channel++) {
            output.data[offset + channel] = filter === 2 ? adjusted : output.data[offset + channel] + adjusted - light;
          }
        }
      }
    }
    context.putImageData(output, 0, 0);
    return [canvas.toDataURL('image/jpeg', 0.92).split(',')[1], width, height, points];
  }

  window.paperScan = { open, render, close: () => { source = null; } };
})();
