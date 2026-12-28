(() => {
  'use strict';
  const { PDFDocument, PDFName, PDFDict, PDFNumber, PDFRawStream, PDFString, PDFHexString } = PDFLib;
  const name = key => PDFName.of(key);
  const maxBytes = 48 * 1024 * 1024;
  const prefix = 'Ink Canvas ink ';
  let pending = null;
  let metadata = null;
  let stampSource = null;

  function toBase64(bytes) {
    let text = '';
    for (let offset = 0; offset < bytes.length; offset += 16384) {
      text += String.fromCharCode(...bytes.subarray(offset, offset + 16384));
    }
    return btoa(text);
  }

  function fromBase64(text) {
    return Uint8Array.from(atob(text), char => char.charCodeAt(0));
  }

  async function readStream(annotation, key, limit) {
    const stream = annotation.lookup(name(key));
    if (!(stream instanceof PDFRawStream)) return new Uint8Array();
    const filter = stream.dict.lookup(name('Filter'));
    if (!filter) {
      if (stream.contents.length > limit) throw new Error('PDF 墨迹数据过大');
      return stream.contents;
    }
    if (filter !== name('FlateDecode')) throw new Error('PDF 墨迹压缩格式无效');
    const reader = new Blob([stream.contents]).stream().pipeThrough(new DecompressionStream('deflate')).getReader();
    const chunks = [];
    let size = 0;
    try {
      for (;;) {
        const { done, value } = await reader.read();
        if (done) break;
        size += value.length;
        if (size > limit) throw new Error('PDF 墨迹数据过大');
        chunks.push(value);
      }
    } finally {
      await reader.cancel();
    }
    const bytes = new Uint8Array(size);
    let offset = 0;
    for (const chunk of chunks) {
      bytes.set(chunk, offset);
      offset += chunk.length;
    }
    return bytes;
  }

  async function read(bytes, withGeometry = false) {
    pending = metadata = stampSource = null;
    const document = await PDFDocument.load(bytes, { updateMetadata: false });
    const annotations = [];
    const records = [];
    let remaining = maxBytes;
    for (const [pageIndex, page] of document.getPages().entries()) {
      const list = page.node.Annots();
      if (!list) continue;
      for (let index = list.size() - 1; index >= 0; index--) {
        const annotation = list.lookup(index);
        if (!(annotation instanceof PDFDict)) continue;
        const version = annotation.lookup(name('InkCanvasVersion'));
        if (!(version instanceof PDFNumber) || version.asNumber() !== 1) continue;
        try {
          const data = await readStream(annotation, 'InkCanvasData', remaining);
          const layers = await readStream(annotation, 'InkCanvasLayers', 100000);
          const contours = await readStream(annotation, 'InkCanvasContours', remaining - data.length);
          if (!data.length) continue;
          remaining -= data.length + layers.length + contours.length;
          if (remaining < 0) throw new Error('PDF 墨迹数据过大');
          const item = { page: pageIndex, data: toBase64(data), layers: toBase64(layers), contours: toBase64(contours) };
          if (withGeometry) item.width = pageGeometry(page).width;
          annotations.push({ list, index });
          records.push(item);
        } catch {
          // Keep the original visible annotation if its editable stream is invalid.
        }
      }
    }
    if (records.length) pending = { document, annotations };
    return records;
  }

  async function strip(indices) {
    const prepared = pending;
    pending = null;
    if (!prepared) throw new Error('没有可编辑 PDF 墨迹');
    for (const index of indices) {
      const entry = prepared.annotations[index];
      entry.list.remove(entry.index);
    }
    return toBase64(await prepared.document.save({ updateFieldAppearances: false, useObjectStreams: false }));
  }

  function stage(bytes) {
    pending = stampSource = metadata = null;
    metadata = JSON.parse(new TextDecoder('utf-8', { fatal: true }).decode(bytes));
  }

  async function write(bytes) {
    const records = new Map((metadata ?? []).map(record => [record.key, record]));
    metadata = null;
    const document = await PDFDocument.load(bytes, { updateMetadata: false });
    const { context } = document;
    for (const page of document.getPages()) {
      const list = page.node.Annots();
      if (!list) continue;
      for (let index = 0; index < list.size(); index++) {
        const annotation = list.lookup(index);
        if (!(annotation instanceof PDFDict)) continue;
        const contents = annotation.lookup(name('Contents'));
        if (!(contents instanceof PDFString || contents instanceof PDFHexString)) continue;
        const label = contents.decodeText();
        if (!label.startsWith(prefix)) continue;
        const key = label.slice(prefix.length);
        const record = records.get(key);
        if (!record) continue;
        records.delete(key);
        annotation.set(name('Contents'), PDFHexString.fromText('Ink Canvas 可编辑墨迹'));
        annotation.set(name('InkCanvasVersion'), PDFNumber.of(1));
        annotation.set(name('InkCanvasData'), context.register(context.flateStream(fromBase64(record.data))));
        if (record.layer) {
          annotation.set(name('InkCanvasLayers'), context.register(context.stream(new Uint8Array([record.layer]))));
        }
        if (record.contours?.length) {
          const values = record.contours;
          if (values.length > 10000 || values.some(value => !Number.isInteger(value) || value < 3 || value > 2000000)) {
            throw new Error('PDF 轮廓数据无效');
          }
          const data = new Uint8Array((values.length + 3) * 4);
          const view = new DataView(data.buffer);
          view.setInt32(0, 0, true);
          view.setInt32(4, values.length, true);
          for (let index = 0; index < values.length; index++) view.setInt32(8 + index * 4, values[index], true);
          view.setInt32(data.length - 4, -1, true);
          annotation.set(name('InkCanvasContours'), context.register(context.flateStream(data)));
        }
      }
    }
    if (records.size) throw new Error('PDF 外观与墨迹数据不一致');
    return toBase64(await document.save({ updateFieldAppearances: false, useObjectStreams: false }));
  }

  function pageGeometry(page) {
    const box = page.getCropBox();
    const rotation = ((page.getRotation().angle % 360) + 360) % 360;
    const value = page.node.lookup(name('UserUnit'));
    const unit = value instanceof PDFNumber && value.asNumber() > 0 ? value.asNumber() : 1;
    const rotated = rotation === 90 || rotation === 270;
    const width = (rotated ? box.height : box.width) * unit;
    const height = (rotated ? box.width : box.height) * unit;
    if (rotation % 90 || ![box.x, box.y, width, height].every(Number.isFinite) ||
        width <= 0 || height <= 0 || width > 1000000 || height > 1000000) {
      throw new Error('PDF 页面尺寸或旋转角度无效');
    }
    // Map a displayed, bottom-left appearance back to the unrotated CropBox when viewed by PDF readers.
    const matrix = rotation === 90 ? [0, 1, -1, 0, height, 0]
      : rotation === 180 ? [-1, 0, 0, -1, width, height]
        : rotation === 270 ? [0, -1, 1, 0, 0, width] : [1, 0, 0, 1, 0, 0];
    return { width, height, matrix, rect: [box.x, box.y, box.x + box.width, box.y + box.height] };
  }

  const { PDFArray, PDFRef, PDFStream, PDFPageTree, PDFPageLeaf, PDFInvalidObject } = PDFLib;
  const planError = () => new Error('无法安全整理此 PDF');
  const maxPlanPages = 2000;

  // Validate every parent before walking inherited attributes. A flat result must keep
  // the same leaf references so internal links, widgets and bookmarks still identify them.
  function sourcePages(document) {
    const rootRef = document.catalog.get(name('Pages'));
    const stack = [{ ref: rootRef, parent: undefined, depth: 0 }];
    const visited = new Set(), refs = [];
    while (stack.length) {
      const { ref, parent, depth } = stack.pop();
      if (!(ref instanceof PDFRef) || visited.has(ref) || depth > 64 || visited.size >= 8192) throw planError();
      visited.add(ref);
      const node = document.context.lookup(ref);
      if (!(node instanceof PDFDict) || node.get(name('Parent')) !== parent) throw planError();
      if (node instanceof PDFPageLeaf) {
        if (!parent || refs.length >= maxPlanPages) throw planError();
        refs.push(ref);
        continue;
      }
      if (!(node instanceof PDFPageTree)) throw planError();
      const kids = node.Kids();
      if (!kids.size() || kids.size() + stack.length > 8192) throw planError();
      for (let i = kids.size() - 1; i >= 0; i--) {
        stack.push({ ref: kids.get(i), parent: ref, depth: depth + 1 });
      }
    }
    const pages = document.getPages();
    if (!pages.length || refs.length !== pages.length || refs.some((ref, i) => pages[i].ref !== ref)) throw planError();
    return pages;
  }

  // PDF labels are keyed by page *indices*, unlike destinations. Resolve a number tree
  // into explicit labels, preserving the original numbering and any localized prefixes.
  function reorderLabels(document, order, size) {
    const labels = document.catalog.lookup(name('PageLabels'));
    if (!labels) return;
    const ranges = new Map(), stack = [labels], visited = new Set();
    while (stack.length) {
      const node = stack.pop();
      if (!(node instanceof PDFDict) || visited.has(node) || visited.size >= 4096) throw planError();
      visited.add(node);
      const kids = node.lookup(name('Kids'));
      const nums = node.lookup(name('Nums'));
      if (kids instanceof PDFArray && !nums && kids.size() + stack.length <= 4096) {
        for (let i = 0; i < kids.size(); i++) stack.push(kids.lookup(i));
      } else if (nums instanceof PDFArray && !kids && nums.size() % 2 === 0 && nums.size() <= 2 * size) {
        for (let i = 0; i < nums.size(); i += 2) {
          const index = nums.lookup(i, PDFNumber).asNumber();
          if (!Number.isInteger(index) || index < 0 || index >= size || ranges.has(index)) throw planError();
          ranges.set(index, nums.lookup(i + 1, PDFDict));
        }
      } else throw planError();
    }
    if (!ranges.has(0)) throw planError();
    let first = 0;
    const lookup = Array.from({ length: size }, (_, index) => {
      if (ranges.has(index)) first = index;
      const label = ranges.get(first).clone(document.context);
      if (label.has(name('S'))) {
        const start = label.lookup(name('St'));
        const value = (start ? start.asNumber() : 1) + index - first;
        if (!Number.isSafeInteger(value) || value < 1) throw planError();
        label.set(name('St'), PDFNumber.of(value));
      }
      return label;
    });
    const nums = document.context.obj([]);
    order.forEach((source, index) => { nums.push(PDFNumber.of(index)); nums.push(lookup[source]); });
    document.catalog.set(name('PageLabels'), document.context.obj({ Nums: nums }));
  }

  function unsafeDestination(value) {
    return value instanceof PDFArray && value.size() > 0 && value.lookup(0) instanceof PDFNumber;
  }

  // Walk live objects after relinking. Reject references to discarded pages rather than
  // silently producing dangling links. pdf-lib writes every registered object, so remove
  // unreachable objects from the copy, including old page streams and object streams.
  function checkAndPrune(document, pages, changed) {
    const { context, catalog } = document;
    const keep = new Set(pages.map(page => page.node));
    const root = catalog.Pages();
    const live = new Set(), seen = new Set();
    const todo = Object.values(context.trailerInfo).filter(Boolean);
    let budget = 2000000;
    while (todo.length) {
      if (--budget < 0) throw planError();
      const value = todo.pop();
      if (value instanceof PDFRef) {
        if (live.has(value)) continue;
        const target = context.lookup(value);
        if (!target) throw planError();
        live.add(value);
        todo.push(target);
      } else if (value instanceof PDFInvalidObject) {
        throw planError();
      } else if (value instanceof PDFStream) {
        todo.push(value.dict);
      } else if (value instanceof PDFArray) {
        if (seen.has(value)) continue;
        seen.add(value);
        if (value.size() > budget - todo.length) throw planError();
        for (let i = 0; i < value.size(); i++) todo.push(value.get(i));
      } else if (value instanceof PDFDict) {
        if (seen.has(value)) continue;
        seen.add(value);
        if (value instanceof PDFPageLeaf && !keep.has(value)) throw planError();
        if (value instanceof PDFPageTree && value !== root) throw planError();
        if (value.lookup(name('Type')) === name('Sig') ||
            (value.lookup(name('FT')) === name('Sig') && value.has(name('V')))) throw planError();
        if (changed && unsafeDestination(value.lookup(name('Dest')))) throw planError();
        if (changed && value.lookup(name('S')) === name('GoTo') && unsafeDestination(value.lookup(name('D')))) throw planError();
        const children = value.values();
        if (children.length > budget - todo.length) throw planError();
        for (const child of children) todo.push(child);
      }
    }
    for (const [ref] of context.enumerateIndirectObjects()) if (!live.has(ref)) context.delete(ref);
  }

  async function loadForStamp(bytes) {
    const document = await PDFDocument.load(bytes, { updateMetadata: false });
    const form = document.catalog.lookup(name('AcroForm'));
    const flags = form instanceof PDFDict && form.lookup(name('SigFlags'));
    if ((flags instanceof PDFNumber && flags.asNumber() > 0) || document.catalog.has(name('Perms'))) {
      throw new Error('无法重写已签名的 PDF');
    }
    return document;
  }

  // Flat triples are [zero-based input page, clockwise quarter turns, stamp expected].
  // Return geometry in output order. The native host remaps ink into each rotated page.
  async function preparePlan(bytes, indices, includeMargins = false) {
    pending = metadata = stampSource = null;
    if (bytes.length > maxBytes || !Array.isArray(indices) || !indices.length ||
        indices.length > maxPlanPages * 3 || indices.length % 3 !== 0) throw planError();
    const document = await loadForStamp(bytes);
    const source = sourcePages(document);
    const { catalog, context } = document;
    const rootRef = catalog.get(name('Pages'));
    const selected = new Map(), seen = new Set();
    const pages = [], sizes = [], order = [];
    for (let i = 0; i < indices.length; i += 3) {
      const from = indices[i], turns = indices[i + 1], ink = indices[i + 2];
      if (!Number.isInteger(from) || from < 0 || from >= source.length || seen.has(from) ||
          !Number.isInteger(turns) || turns < 0 || turns > 3 || (ink !== 0 && ink !== 1)) throw planError();
      const page = source[from], index = pages.length;
      seen.add(from);
      order.push(from);
      pages.push(page);
      for (const key of PDFPageLeaf.InheritableEntries) {
        const value = page.node.getInheritableAttribute(name(key));
        if (value) page.node.set(name(key), value);
      }
      page.node.setParent(rootRef);
      if (turns) page.setRotation(PDFLib.degrees((page.getRotation().angle + 90 * turns) % 360));
      const geometry = pageGeometry(page);
      if (ink) {
        selected.set(index, geometry);
        const size = { page: index, width: geometry.width, height: geometry.height };
        if (includeMargins) size.canExpand = canExpand(page);
        sizes.push(size);
      }
    }
    const changed = source.length !== pages.length || order.some((value, i) => value !== i);
    if (changed) {
      const preferences = catalog.lookup(name('ViewerPreferences'));
      if ((preferences instanceof PDFDict && preferences.has(name('PrintPageRange'))) ||
          unsafeDestination(catalog.lookup(name('OpenAction')))) throw planError();
      reorderLabels(document, order, source.length);
    }
    const root = catalog.Pages();
    root.set(name('Kids'), context.obj(pages.map(page => page.ref)));
    root.set(name('Count'), PDFNumber.of(pages.length));
    checkAndPrune(document, pages, changed);
    // getPages() caches the input order. Keep the explicit mapping for stamp().
    stampSource = { document, selected, pages, includeMargins };
    return sizes;
  }

  // The Android reader renders a clean local copy and edits strokes in normalized page space.
  // Keep its original page objects so text, links, forms and the outline remain selectable.
  async function prepareStamps(bytes, indices) {
    pending = metadata = stampSource = null;
    if (bytes.length > maxBytes || !Array.isArray(indices) || indices.length > 32000) {
      throw new Error('PDF 页码或文件过大');
    }
    const document = await loadForStamp(bytes);
    const pages = document.getPages();
    const selected = new Map();
    const sizes = [];
    for (const index of indices) {
      if (!Number.isInteger(index) || index < 0 || index >= pages.length || selected.has(index)) {
        throw new Error('PDF 批注页码无效');
      }
      const geometry = pageGeometry(pages[index]);
      selected.set(index, geometry);
      sizes.push({ page: index, width: geometry.width, height: geometry.height });
    }
    stampSource = { document, selected };
    return sizes;
  }

  // Do not reveal areas hidden by a pre-existing crop. Margins are in displayed points,
  // starting at the top left, even when the page inherits rotation from the page tree.
  function canExpand(page) {
    const crop = page.getCropBox(), media = page.getMediaBox();
    return ['x', 'y', 'width', 'height'].every(key => Math.abs(crop[key] - media[key]) < 0.001);
  }

  function expandPage(page, geometry, margins) {
    if (!Array.isArray(margins) || margins.length !== 4 ||
        !margins.every(value => Number.isFinite(value) && value >= 0 && value <= 1000000) ||
        !canExpand(page)) throw planError();
    const [left, top, right, bottom] = margins;
    const angle = ((page.getRotation().angle % 360) + 360) % 360;
    // Map displayed margins to the unrotated PDF's left, bottom, right and top edges.
    const [x0, y0, x1, y1] = angle === 90 ? [top, left, bottom, right]
      : angle === 180 ? [right, top, left, bottom]
        : angle === 270 ? [bottom, right, top, left] : [left, bottom, right, top];
    const box = page.getCropBox();
    const unit = geometry.width / (angle % 180 ? box.height : box.width);
    const x = box.x - x0 / unit, y = box.y - y0 / unit;
    const width = box.width + (x0 + x1) / unit, height = box.height + (y0 + y1) / unit;
    page.setMediaBox(x, y, width, height);
    page.setCropBox(x, y, width, height);
    return pageGeometry(page);
  }

  async function stamp(bytes) {
    const prepared = stampSource;
    stampSource = null;
    if (!prepared || bytes.length > maxBytes) throw new Error('没有可写入的 PDF');
    const records = JSON.parse(new TextDecoder('utf-8', { fatal: true }).decode(bytes));
    const { document, selected } = prepared;
    if (!Array.isArray(records) || records.length !== selected.size) throw new Error('PDF 批注数量无效');
    const { context } = document;
    const pages = prepared.pages ?? document.getPages();
    let total = 0;
    for (const row of records) {
      let geometry = selected.get(row.page);
      if (!geometry || !Array.isArray(row.alphas) || row.alphas.length > 256 ||
          row.alphas.some(alpha => !Number.isInteger(alpha) || alpha < 0 || alpha > 255) ||
          ![row.data, row.layers, row.contours, row.appearance].every(value => typeof value === 'string')) {
        throw new Error('PDF 批注无效');
      }
      selected.delete(row.page);
      if (row.margins !== undefined) {
        if (!prepared.includeMargins) throw planError();
        geometry = expandPage(pages[row.page], geometry, row.margins);
      }
      const data = fromBase64(row.data);
      const layers = fromBase64(row.layers);
      const contours = fromBase64(row.contours);
      const appearance = fromBase64(row.appearance);
      if (data.length < 8 || !appearance.length || data[0] !== 73 || data[1] !== 67 || data[2] !== 75 || data[3] !== 52) {
        throw new Error('PDF 墨迹格式无效');
      }
      const count = new DataView(data.buffer, data.byteOffset, data.byteLength).getUint32(4, true);
      total += count;
      if (!count || total > 32000 || (layers.length && layers.length !== count) || layers.some(layer => layer >= 64)) {
        throw new Error('PDF 墨迹图层无效');
      }
      const states = {};
      for (const alpha of row.alphas) states['GS' + alpha] = { Type: 'ExtGState', ca: alpha / 255, CA: alpha / 255 };
      const appearanceRef = context.register(context.stream(appearance, {
        Type: 'XObject', Subtype: 'Form', FormType: 1, Filter: 'FlateDecode',
        BBox: [0, 0, geometry.width, geometry.height], Matrix: geometry.matrix,
        Resources: { ExtGState: states }
      }));
      const annotation = context.obj({
        Type: 'Annot', Subtype: 'Stamp', F: 4, Rect: geometry.rect, AP: { N: appearanceRef },
        Contents: PDFHexString.fromText('Ink Canvas 可编辑墨迹'), InkCanvasVersion: 1,
        InkCanvasData: context.register(context.flateStream(data))
      });
      // The Windows reader expects raw layer bytes. Other streams may be deflated.
      if (layers.length) annotation.set(name('InkCanvasLayers'), context.register(context.stream(layers)));
      if (contours.length) annotation.set(name('InkCanvasContours'), context.register(context.flateStream(contours)));
      const page = pages[row.page].node;
      const current = page.Annots();
      // addAnnot() normalizes page resources and wraps the original text stream in new q/Q streams.
      // Build a fresh array so shared annotation arrays and the original Contents stay untouched.
      const list = current ? current.clone(context) : context.obj([]);
      list.push(context.register(annotation));
      page.set(name('Annots'), list);
    }
    const result = await document.save({ updateFieldAppearances: false, useObjectStreams: false });
    if (result.length > maxBytes) throw new Error('批注 PDF 超出限制');
    return toBase64(result);
  }

  function reset() { pending = metadata = stampSource = null; }

  globalThis.pdfEditableInk = { read, strip, stage, write, prepareStamps, preparePlan, stamp, reset };
})();
