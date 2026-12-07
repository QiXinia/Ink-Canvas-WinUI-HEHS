(() => {
  const UUID = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
  const EMPTY = '00000000-0000-0000-0000-000000000000';
  const MAX_POINTS = 4_000_000;
  const MAX_STROKE = 250_000;
  const MAX_BLOCKS = 500_000;
  const MAX_FILE = 48 * 1024 * 1024;
  const MAX_IMAGE = 8 * 1024 * 1024;
  const IMAGE_TYPES = {
    'image/png': ['png', /^iVBORw0KGgo/],
    'image/jpeg': ['jpg', /^\/9j\//],
    'image/gif': ['gif', /^R0lGOD[lh]/],
    'image/bmp': ['bmp', /^Qk[0-9A-f]/],
    'image/webp': ['webp', /^UklGR/]
  };

  function base64(bytes) {
    let output = '';
    for (let i = 0; i < bytes.length; i += 32768) output += String.fromCharCode(...bytes.subarray(i, i + 32768));
    return btoa(output);
  }

  function color(block) {
    const rgb = Number(block.color?.fallback) & 0xffffff;
    const opacity = Math.round(Math.max(0, Math.min(1, block.opacity ?? 1)) * 255);
    return ((opacity << 24) | rgb) >>> 0;
  }

  function paper(block) {
    const fill = color(block);
    const red = (fill >> 16) & 255, green = (fill >> 8) & 255, blue = fill & 255;
    if (block.pattern === 1 || block.pattern === 2) return 'Grid';
    if (green > 1.3 * red && green > 1.3 * blue) return 'Green';
    return red + green + blue < 384 ? 'Black' : 'White';
  }

  function stroke(block, layer, order) {
    const coordinates = block.type === 3 ? block.points : block.geometry?.points;
    if (!Array.isArray(coordinates) || !coordinates.length || coordinates.length > MAX_STROKE) {
      throw new Error('UInk 笔迹点数无效');
    }
    const style = block.type === 3 ? block : (block.stroke ?? block.fill ?? {});
    const fill = color(style);
    let x = 0, y = 0, width = 0;
    const points = coordinates.map((point, index) => {
      const size = block.type === 3 ? point.width : (style.width ?? 2);
      x = block.type === 3 ? x + point.x : point.x;
      y = block.type === 3 ? y + point.y : point.y;
      if (![x, y, size].every(Number.isFinite) || Math.abs(x) > 1e8 || Math.abs(y) > 1e8 ||
          size <= 0 || size > 100000) throw new Error('UInk 笔迹坐标无效');
      width = Math.max(width, size);
      return [x, y, 0.5, size, index];
    });
    if (block.type === 5 && block.shapeType === 6) points.push([...points[0]]);
    return { InkLayerIndex: layer, Color: fill, Width: width,
      Highlighter: block.inkType === 2 || block.inkType === 3, HighlighterAlpha: fill >>> 24,
      Taper: 0, Nib: 0, NibRotation: 0, LayerOrder: order, ShapeSource: null,
      Shape: block.type === 5, ObjectFrame: null, Points: points };
  }

  async function readImage(block, resources, order) {
    const type = IMAGE_TYPES[block.mimeType?.toLowerCase()];
    const path = block.path;
    if (!type || typeof path !== 'string' || path.length > 512 || /[\\:\x00-\x1f]/.test(path) ||
        path.split('/').some(part => !part || part === '.' || part === '..') ||
        ![block.width, block.height].every(n => Number.isFinite(n) && n > 0 && n <= 1e8)) {
      throw new Error('UInk 图片数据无效');
    }
    const data = await resources.file(path)?.async('uint8array');
    if (!data?.length || data.length > MAX_IMAGE) throw new Error('UInk 图片资源缺失或超出大小限制');
    const encoded = base64(data);
    if (!type[1].test(encoded) || (type[0] === 'webp' && String.fromCharCode(...data.subarray(8, 12)) !== 'WEBP')) {
      throw new Error('UInk 图片格式不匹配');
    }
    const transform = Array.isArray(block.transform) && block.transform.length === 6 &&
      block.transform.every(n => Number.isFinite(n) && Math.abs(n) <= 1e8) ? block.transform : null;
    const image = { Id: crypto.randomUUID(), Name: path.split('/').at(-1), ContentType: block.mimeType,
      Data: encoded, Width: block.width, Height: block.height, Left: 0, Top: 0, Transform: transform,
      Opacity: Number.isFinite(block.opacity) ? Math.min(1, Math.max(0, block.opacity)) : 1, LayerOrder: order };
    if (block.fit || block.crop) await cropImage(image, data, block);
    return image;
  }

  async function cropImage(image, data, block) {
    const bitmap = await createImageBitmap(new Blob([data], { type: image.ContentType }));
    try {
      const width = bitmap.width, height = bitmap.height;
      if (width * height > 32_000_000) throw new Error('UInk 图片分辨率过高');
      let x = 0, y = 0, w = width, h = height;
      const crop = block.crop;
      if ([crop?.x, crop?.y, crop?.width, crop?.height].every(Number.isFinite)) {
        const right = Math.min(width, crop.x + crop.width), bottom = Math.min(height, crop.y + crop.height);
        const left = Math.max(0, crop.x), top = Math.max(0, crop.y);
        if (right > left && bottom > top) [x, y, w, h] = [left, top, right - left, bottom - top];
      }
      if (block.fit === 1) {
        const scale = Math.min(image.Width / w, image.Height / h);
        image.Left = (image.Width - w * scale) / 2;
        image.Top = (image.Height - h * scale) / 2;
        image.Width = w * scale;
        image.Height = h * scale;
      } else if (block.fit === 2) {
        const scale = Math.max(image.Width / w, image.Height / h);
        const visibleWidth = image.Width / scale, visibleHeight = image.Height / scale;
        x += (w - visibleWidth) / 2;
        y += (h - visibleHeight) / 2;
        w = visibleWidth;
        h = visibleHeight;
      } else if (block.fit === 3) {
        w = image.Width = Math.min(w, image.Width);
        h = image.Height = Math.min(h, image.Height);
      }
      if (x === 0 && y === 0 && w === width && h === height) return;
      const canvas = document.createElement('canvas');
      const left = Math.floor(x), top = Math.floor(y);
      canvas.width = Math.max(1, Math.min(width, Math.ceil(x + w)) - left);
      canvas.height = Math.max(1, Math.min(height, Math.ceil(y + h)) - top);
      if (canvas.width * canvas.height > 8_000_000) throw new Error('UInk 图片裁剪区域过大');
      canvas.getContext('2d').drawImage(bitmap, -left, -top);
      image.Data = canvas.toDataURL('image/png').split(',')[1];
      image.ContentType = 'image/png';
    } finally {
      bitmap.close();
    }
  }

  async function read(input, resources) {
    const objects = MessagePack.decodeMulti(input, {
      maxStrLength: 4096, maxBinLength: 8 * 1024 * 1024, maxArrayLength: MAX_STROKE, maxMapLength: 256
    });
    const header = objects.next().value;
    if (!Array.isArray(header) || header.length !== 7 || header[0] !== 0 || header[1] < 10 ||
        header[1] >= 20 || !UUID.test(header[2]) || header[2] === EMPTY) throw new Error('UInk 文件头无效');
    const pages = new Map();
    let current = null, order = 0, pointCount = 0, imageBytes = 0;
    for (const block of objects) {
      if (++order > MAX_BLOCKS) throw new Error('UInk 数据块过多');
      if (block?.type === 2) {
        const layer = block.layerIndex ?? 0;
        current = null;
        if (!UUID.test(block.pageGuid) || !Number.isInteger(layer) || layer < 0 || layer >= 64) continue;
        const key = (block.workspaceGuid ?? EMPTY) + '/' + block.pageGuid;
        let page = pages.get(key);
        if (!page) {
          if (pages.size >= 1000) throw new Error('UInk 页数超出上限');
          page = { index: block.pageIndex ?? 0, visibility: paper(block.background ?? { color: { fallback: 0xffffff } }),
            viewport: block.viewport, layers: new Map() };
          pages.set(key, page);
        }
        current = { layer, strokes: [], images: [] };
        page.layers.set((block.deviceGuid ?? EMPTY) + '/' + layer, current);
        if (layer === 0) {
          page.visibility = paper(block.background ?? { color: { fallback: 0xffffff } });
          page.viewport = block.viewport;
        }
        continue;
      }
      if (!current) continue;
      if (block.type === 4) {
        current.images.push({ block, order });
      }
      if (block.type === 6) {
        current.strokes = [];
        current.images = [];
      }
      if (block.type === 3 || block.type === 5) {
        const ink = stroke(block, current.layer, order);
        pointCount += ink.Points.length;
        if (pointCount > MAX_POINTS) throw new Error('UInk 笔迹过多');
        current.strokes.push(ink);
      }
    }
    if (!pages.size) throw new Error('UInk 文件没有页面');
    return { Format: 'inkcanvas-board', Version: 4, Background: 'White', GridSpacing: 40,
      Pages: await Promise.all([...pages.values()].sort((a, b) => a.index - b.index).map(async page => {
        const view = page.viewport;
        const scale = Number.isFinite(view?.scale) && view.scale > 0 ? view.scale : 1;
        const layers = [...page.layers.values()].sort((a, b) => a.layer - b.layer);
        const images = [];
        for (const { block, order } of layers.flatMap(layer => layer.images)) {
          if (!resources) throw new Error('此 UInk 文稿需要 .extra 图片资源');
          const image = await readImage(block, resources, order);
          if ((imageBytes += image.Data.length) > 36 * 1024 * 1024) throw new Error('UInk 图片资源超出大小限制');
          images.push(image);
        }
        return { Background: page.visibility, InkLayerCount: (layers.at(-1)?.layer ?? 0) + 1,
          ViewTransform: [scale, 0, 0, scale, -(view?.x ?? 0) * scale, -(view?.y ?? 0) * scale],
          Strokes: layers.flatMap(layer => layer.strokes), Images: images, Media: [] };
      })) };
  }

  async function write(pack) {
    if (!pack.Pages?.length || pack.Pages.length > 1000) throw new Error('UInk 页数无效');
    const sections = [];
    let byteCount = 0, pointCount = 0, imageCount = 0, imageBytes = 0;
    const resources = new JSZip();
    const append = object => {
      if (sections.length >= MAX_BLOCKS) throw new Error('UInk 数据块过多');
      const bytes = MessagePack.encode(object, { forceFloat32: true, ignoreUndefined: true });
      if ((byteCount += bytes.length) > MAX_FILE) throw new Error('UInk 文件超过 48 MiB');
      sections.push(bytes);
    };
    append([0, 11, crypto.randomUUID(), 1, 1, pack.Pages.length, Math.trunc(Date.now() / 1000)]);
    const backgroundColors = { Black: 0, Green: 0x173f31, Cream: 0xfaf5e0 };
    for (const [index, page] of pack.Pages.entries()) {
      if (page.Media.length || page.TextObjects?.length || page.FormulaObjects?.length) {
        throw new Error('此页含视频或原生对象，请保存为 Ink Canvas 文稿');
      }
      const pageGuid = crypto.randomUUID();
      const view = page.ViewTransform ?? [1, 0, 0, 1, 0, 0];
      const scale = Math.hypot(view[0], view[1]) || 1;
      const background = page.Background ?? pack.Background;
      const layers = new Map();
      for (const ink of page.Strokes) {
        const layer = ink.InkLayerIndex ?? 0;
        if (!layers.has(layer)) layers.set(layer, []);
        layers.get(layer).push(ink);
      }
      const count = Math.min(64, Math.max(1, page.InkLayerCount ?? 1, ...[...layers.keys()].map(n => n + 1)));
      for (let layer = 0; layer < count; layer++) {
        append({
          type: 2, workspaceGuid: EMPTY, deviceGuid: EMPTY, pageGuid, pageIndex: index, pageNumber: index + 1,
          layerIndex: layer, layerNumber: layer + 1,
          viewport: layer === 0 ? { x: -view[4] / scale, y: -view[5] / scale, scale } : undefined,
          background: layer === 0 ? { color: { fallback: backgroundColors[background] ?? 0xffffff },
            pattern: background === 'Grid' || background === 'Coordinate' ? 2 : 0 } : undefined
        });
        const objects = (layers.get(layer) ?? []).slice();
        if (layer === 0) objects.push(...page.Images);
        objects.sort((a, b) => (a.LayerOrder ?? Number.MAX_SAFE_INTEGER) - (b.LayerOrder ?? Number.MAX_SAFE_INTEGER));
        for (const [id, ink] of objects.entries()) {
          if (!ink.Points) {
            const type = IMAGE_TYPES[ink.ContentType?.toLowerCase()];
            if (!type || !type[1].test(ink.Data) || !Number.isFinite(ink.Width) || !Number.isFinite(ink.Height) ||
                ink.Width <= 0 || ink.Height <= 0) throw new Error('UInk 无法保存此图片格式');
            const bytes = atob(ink.Data);
            if (bytes.length > MAX_IMAGE || ++imageCount > 2048 || (imageBytes += bytes.length) > MAX_FILE) {
              throw new Error('UInk 图片资源超出大小限制');
            }
            const path = 'images/' + crypto.randomUUID() + '.' + type[0];
            resources.file(path, ink.Data, { base64: true, createFolders: false });
            const [a, b, c, d, x, y] = ink.Transform ?? [1, 0, 0, 1, 0, 0];
            const left = ink.Left ?? 0, top = ink.Top ?? 0;
            append({ type: 4, contentId: id, undoId: id, path, mimeType: ink.ContentType,
              width: ink.Width, height: ink.Height, opacity: ink.Opacity ?? 1,
              transform: [a, b, c, d, a * left + c * top + x, b * left + d * top + y] });
            continue;
          }
          pointCount += ink.Points.length;
          if (ink.Points.length > MAX_STROKE || pointCount > MAX_POINTS) throw new Error('UInk 笔迹过多');
          if (!ink.Points.length) continue;
          const opacity = (ink.Highlighter ? ink.HighlighterAlpha : ink.Color >>> 24) / 255;
          const color = { fallback: ink.Color & 0xffffff };
          if (ink.Shape && ink.Points.length >= 2) {
            const coordinates = ink.Points.map(point => ({ x: point[0], y: point[1] }));
            const first = coordinates[0], last = coordinates.at(-1);
            const closed = coordinates.length >= 3 && first.x === last.x && first.y === last.y;
            if (closed) coordinates.pop();
            append({ type: 5, contentId: id, undoId: id, shapeType: closed ? 6 : coordinates.length === 2 ? 0 : 1,
              geometry: { points: coordinates }, stroke: { color, opacity, width: ink.Width } });
            continue;
          }
          let x = 0, y = 0;
          const points = ink.Points.map(point => {
            const delta = { x: point[0] - x, y: point[1] - y, width: Math.max(0.001, point[3]) };
            x = point[0]; y = point[1];
            return delta;
          });
          append({ type: 3, contentId: id, undoId: id, inkType: ink.Highlighter ? 2 : 1, color, opacity, texture: 0, points });
        }
      }
    }
    const output = new Uint8Array(byteCount);
    let position = 0;
    for (const section of sections) {
      output.set(section, position);
      position += section.length;
    }
    return [base64(output), imageCount ? await resources.generateAsync({ type: 'base64' }) : ''];
  }

  window.inkUink = { read, write };
})();
