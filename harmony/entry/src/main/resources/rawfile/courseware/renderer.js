(() => {
  officeSlides.restoreBrowserReader();
  const word = document.getElementById('word');
  let input = null;
  let offset = 0;
  let active = null;
  let pending = null;
  let result = '';
  let request = 0;
  let uinkResources = null;

  function checkOfficeEntry(data, cursor, directory, seen) {
    const local = data.getUint32(cursor + 42, true);
    const method = data.getUint16(cursor + 10, true);
    const flags = data.getUint16(cursor + 8, true);
    const compressed = data.getUint32(cursor + 20, true);
    const size = data.getUint32(cursor + 24, true);
    const length = data.getUint16(cursor + 28, true);
    if (local + 30 > directory || data.getUint32(local, true) !== 0x04034b50 ||
      cursor + 46 + length > data.byteLength || !length || length > 4096 ||
      data.getUint16(local + 26, true) !== length || data.getUint16(local + 8, true) !== method ||
      (method !== 0 && method !== 8) || (flags & 1) || (data.getUint16(local + 6, true) & 1) ||
      (method === 0 && size !== compressed) ||
      local + 30 + length + data.getUint16(local + 28, true) + compressed > directory) {
      throw new Error('ZIP entry');
    }
    // Bit 3 permits the local sizes to follow the compressed data in a data descriptor.
    if (!(flags & 8) && (data.getUint32(local + 18, true) !== compressed || data.getUint32(local + 22, true) !== size)) {
      throw new Error('ZIP entry size mismatch');
    }
    let path = '';
    for (let i = 0; i < length; i++) {
      const code = data.getUint8(cursor + 46 + i);
      if (code !== data.getUint8(local + 30 + i)) throw new Error('ZIP part name mismatch');
      path += String.fromCharCode(code);
    }
    if (seen.has(path) || /(?:^|\/)\.{1,2}(?:\/|$)|^\/|[\\:\x00-\x1f]/.test(path)) throw new Error('ZIP part name');
    seen.add(path);
  }

  function validateArchive(bytes, entryLimit = 15000, fileLimit = 64 * 1024 * 1024,
    totalLimit = 192 * 1024 * 1024, checkEntry = null) {
    const data = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    for (let end = bytes.length - 22; end >= Math.max(0, bytes.length - 65557); end--) {
      if (data.getUint32(end, true) !== 0x06054b50 || end + 22 + data.getUint16(end + 20, true) !== bytes.length) continue;
      const count = data.getUint16(end + 10, true);
      let cursor = data.getUint32(end + 16, true);
      if (data.getUint32(end + 4, true) !== 0 || data.getUint16(end + 8, true) !== count || count > entryLimit ||
          cursor + data.getUint32(end + 12, true) !== end) break;
      const directory = cursor;
      const seen = new Set();
      let expanded = 0;
      for (let i = 0; i < count; i++) {
        if (cursor + 46 > end || data.getUint32(cursor, true) !== 0x02014b50) throw new Error('ZIP directory');
        const size = data.getUint32(cursor + 24, true);
        expanded += size;
        if (size > fileLimit || expanded > totalLimit) throw new Error('ZIP size');
        if (checkEntry) checkEntry(data, cursor, directory, seen);
        cursor += 46 + data.getUint16(cursor + 28, true) + data.getUint16(cursor + 30, true) + data.getUint16(cursor + 32, true);
      }
      if (cursor === end) return;
      break;
    }
    throw new Error('Invalid Office archive');
  }

  function validateOffice(bytes) {
    validateArchive(bytes, 15000, 64 * 1024 * 1024, 192 * 1024 * 1024, checkOfficeEntry);
  }

  // Only a viewer initialization/draw failure may enable the static native fallback.
  // Archive validation, limits and canceled requests must never take that path.
  class ViewerFailure extends Error {}

  function releaseDocument(source) {
    if (!source) return;
    source.viewer?.destroy();
    source.root?.remove();
    source.slideData?.clear();
    for (const canvas of [source.canvas, source.thumb]) if (canvas) canvas.width = canvas.height = 0;
  }

  function pageCanvas(ratio, size, canvas = document.createElement('canvas')) {
    canvas.width = Math.max(1, Math.round(size * Math.min(1, ratio)));
    canvas.height = Math.max(1, Math.round(size * Math.min(1, 1 / ratio)));
    const density = window.devicePixelRatio || 1;
    canvas.style.width = canvas.width / density + 'px';
    canvas.style.height = canvas.height / density + 'px';
    return canvas;
  }

  function newViewer(canvas) {
    return new PptxViewJS.PPTXViewer({
      canvas, enableThumbnails: false, autoExposeGlobals: false, autoRenderFirstSlide: false, autoChartRerenderDelayMs: 0
    });
  }

  async function render(documentSource, index, stage = 0, maxEdge = 1800) {
    if (!documentSource || !Number.isInteger(index) || index < 0 || index >= documentSource.count) throw new Error('Invalid page');
    const size = Number.isFinite(maxEdge) ? Math.max(64, Math.min(1800, Math.round(maxEdge))) : 1800;
    if (documentSource.viewer) {
      const { zip, slides, viewer, ratio } = documentSource;
      if (size < 1800 && documentSource.thumbSize !== size) {
        if (documentSource.thumb) documentSource.thumb.width = documentSource.thumb.height = 0;
        documentSource.thumb = pageCanvas(ratio, size);
        documentSource.thumbSize = size;
      }
      const canvas = size === 1800 ? documentSource.canvas : documentSource.thumb;
      const data = await metadata(documentSource, index);
      const variant = data.steps.length ? await officeContent.hideEntranceObjects(zip, slides[index], data.steps, stage) : null;
      const current = variant ? newViewer(canvas) : viewer;
      try {
        if (variant) {
          await current.loadFile(variant);
          officeDrawing.applyModel(current, zip, slides);
        }
        await current.renderSlide(index, canvas, { quality: 'medium' });
        return canvas.toDataURL('image/jpeg', 0.88).split(',')[1];
      } catch (error) {
        throw new ViewerFailure(error?.message ?? 'Slide draw failed');
      } finally {
        if (variant) current.destroy();
      }
    }
    word.replaceChildren(documentSource.root);
    try {
      await document.fonts.ready;
      const page = documentSource.pages[index];
      const scale = Math.min(1.5, size / Math.max(page.scrollWidth, page.scrollHeight));
      const bitmap = await html2canvas(page, { scale, backgroundColor: '#fff', logging: false, allowTaint: false,
        ignoreElements: element => element !== page && element.matches('section.docx') });
      try { return bitmap.toDataURL('image/jpeg', 0.88).split(',')[1]; }
      finally { bitmap.width = bitmap.height = 0; }
    } finally {
      // The host may reject the candidate after its first bitmap has been decoded.
      if (word.firstChild === documentSource.root && active !== documentSource) showActiveWord();
    }
  }

  function showActiveWord() {
    if (active?.word) word.replaceChildren(active.root);
    else word.replaceChildren();
  }

  async function metadata(source, index) {
    if (!source.slides) return { notes: '', transition: '', direction: '', duration: 0, steps: [], media: [] };
    if (!source.slideData.has(index)) source.slideData.set(index, await officeContent.slideData(source.zip, source.slides[index]));
    return source.slideData.get(index);
  }

  async function describePage(source, index, stage = 0, maxEdge = 1800) {
    if (!source || !Number.isInteger(index) || index < 0 || index >= source.count) throw new Error('Invalid page');
    const data = await metadata(source, index);
    return [await render(source, index, stage, maxEdge), data.notes, data.transition, data.direction, data.duration,
      data.steps.length, data.media.map(item => [item.label, item.ext, item.audio])];
  }

  async function pageText(source, index) {
    if (!source || !Number.isInteger(index) || index < 0 || index >= source.count) throw new Error('Invalid page');
    if (source.word) return source.pages[index].innerText.slice(0, 4 * 1024 * 1024).split(/\n+/).filter(text => text.trim());
    return officeContent.slideText(source.zip, source.slides[index]);
  }

  // Keep bridge messages small. Native callers can stop between batches and navigate by real page number.
  async function findText(query, first, count, id) {
    const source = active;
    if (typeof query !== 'string' || query.length > 512 || !query.trim() || !source ||
        !Number.isInteger(first) || !Number.isInteger(count) || count < 1 || count > 16 ||
        first < 0 || first + count > source.count) throw new Error('Invalid search');
    const normalize = value => value.normalize('NFKC').replace(/\s+/g, ' ').trim();
    const needle = normalize(query).toLowerCase();
    const matches = [];
    for (let page = first; page < first + count; page++) {
      let content = normalize((await pageText(source, page)).join(' '));
      if (id !== request || source !== active) throw new Error('Search cancelled');
      let position = content.toLowerCase().indexOf(needle);
      // Retain searchable phonetic guides, but also match a phrase crossing one
      // or more guides. Read visible text synchronously and restore before a paint.
      if (position < 0 && source.word && source.pages[page].querySelector('ruby rt')) {
        const readings = [...source.pages[page].querySelectorAll('ruby rt:not([hidden])')];
        try {
          for (const rt of readings) rt.hidden = true;
          content = normalize(source.pages[page].innerText.slice(0, 4 * 1024 * 1024));
          position = content.toLowerCase().indexOf(needle);
        } finally {
          for (const rt of readings) rt.hidden = false;
        }
      }
      if (position === -1) continue;
      const start = Math.max(0, position - 28);
      const end = Math.min(content.length, position + Math.min(needle.length, 128) + 48);
      matches.push([page, (start > 0 ? '…' : '') + content.slice(start, end) + (end < content.length ? '…' : '')]);
    }
    return matches;
  }

  async function openDocument(bytes, kind, firstPage, id) {
    if (!['doc', 'docx', 'ppt', 'pptx', 'pps', 'ppsx'].includes(kind)) throw new Error('Invalid Office format');
    let patterns, colorMaps;
    if (kind === 'doc' || kind === 'ppt' || kind === 'pps') {
      const converted = await convertLegacyOffice(bytes, kind, () => id === request);
      patterns = converted.patterns;
      colorMaps = converted.colorMaps;
      bytes = converted.bytes;
      kind = converted.kind;
    }
    validateOffice(bytes);
    const archive = await JSZip.loadAsync(bytes);
    if (id !== request) throw new Error('请求已取消');
    let candidate;
    if (kind === 'docx') {
      candidate = { ...await officeWord.load(bytes, archive, true, () => id === request), zip: archive, word: true };
    } else {
      const canvas = document.createElement('canvas');
      const zip = await officeContent.localView(archive, () => id === request);
      const slides = await officeContent.slides(zip);
      const prepared = await officeSlides.prepare(zip, slides, zip === archive ? bytes : null, () => id === request,
        patterns, colorMaps);
      if (id !== request) throw new Error('请求已取消');
      let viewer;
      try {
        try {
          viewer = newViewer(canvas);
          await viewer.loadFile(prepared);
          officeDrawing.applyModel(viewer, zip, slides);
        } catch (error) {
          throw new ViewerFailure(error?.message ?? 'Slide viewer unavailable');
        }
        const count = viewer.getSlideCount();
        if (count === 0 || count > 1000) throw new Error('No slides');
        const size = viewer.presentation?.slideSize;
        const ratio = size?.cx > 0 && size?.cy > 0 ? size.cx / size.cy : 4 / 3;
        pageCanvas(ratio, 1800, canvas);
        if (slides.length !== count) throw new Error('幻灯片目录与页面数量不一致');
        candidate = { viewer, canvas, count, zip, slides, ratio, slideData: new Map() };
      } catch (error) {
        releaseDocument({ viewer, canvas });
        throw error;
      }
    }
    try {
      if (id !== request) throw new Error('请求已取消');
      const index = Math.min(candidate.count - 1, Math.max(0, firstPage));
      const page = await describePage(candidate, index);
      if (id !== request) throw new Error('请求已取消');
      pending = candidate;
      return [candidate.count, index, page];
    } catch (error) {
      releaseDocument(candidate);
      if (!word.firstChild) showActiveWord();
      throw error;
    }
  }

  function scanPages(render) {
    const bytes = input;
    const length = offset;
    input = null;
    return start(() => {
      if (!bytes || length !== bytes.length) throw new Error('扫描页传输不完整');
      return render(JSON.parse(new TextDecoder('utf-8').decode(bytes)));
    });
  }

  function start(work) {
    result = '';
    const id = ++request;
    Promise.resolve().then(() => work(id)).then(value => {
      if (id === request) result = 'ok:' + JSON.stringify(value);
    }, error => {
      if (id === request) result = 'error:' + (error instanceof ViewerFailure ? 'viewer:' : '') +
        String(error?.message ?? error).slice(0, 160);
    });
    return id;
  }

  async function createSlides(text) {
    const lines = text.replace(/\r/g, '').split('\n').map(line => line.trim()).filter(Boolean);
    if (!lines.length || text.length > 24000) throw new Error('助教内容为空或超过演示文稿导出上限');
    const deck = new PptxGenJS();
    deck.layout = 'LAYOUT_WIDE';
    deck.title = 'Ink Canvas 课堂讲义';
    let title = '课堂讲义';
    let rows = [];
    let slideCount = 0;
    const flush = () => {
      if (!rows.length) return;
      const slide = deck.addSlide();
      slideCount++;
      slide.background = { color: 'F6F8FC' };
      slide.addText(title.slice(0, 80), {
        x: 0.8, y: 0.65, w: 11.6, h: 1.1, fontSize: 32, bold: true, color: '152F49', margin: 0
      });
      for (const [index, row] of rows.entries()) slide.addText(row, {
        x: 0.85, y: 2.0 + index * 0.9, w: 11.55, h: 0.78, fontSize: 20, color: '263E58', margin: 0,
        valign: 'mid'
      });
      rows = [];
    };
    for (const line of lines) {
      if (/^#{1,6}\s/.test(line)) {
        flush();
        title = line.replace(/^#{1,6}\s+/, '');
        continue;
      }
      const readable = line.replace(/^[-*]\s+/, '• ');
      for (let at = 0; at < readable.length; at += 110) {
        rows.push(readable.slice(at, at + 110));
        if (rows.length >= 5) flush();
      }
    }
    if (!rows.length && !slideCount) rows.push(title);
    flush();
    return await deck.write({ outputType: 'base64', compression: true });
  }

  window.courseware = {
    begin(size) {
      if (!Number.isInteger(size) || size <= 0 || size > 48 * 1024 * 1024) return false;
      input = new Uint8Array(size);
      offset = 0;
      return true;
    },
    append(encoded) {
      const chunk = atob(encoded);
      if (!input || offset + chunk.length > input.length) return false;
      for (let i = 0; i < chunk.length; i++) input[offset++] = chunk.charCodeAt(i);
      return true;
    },
    open(kind, firstPage) {
      releaseDocument(pending);
      pending = null;
      const bytes = input;
      const length = offset;
      input = null;
      return start(id => {
        if (!bytes || length !== bytes.length) throw new Error('Incomplete file');
        return openDocument(bytes, kind, firstPage, id);
      });
    },
    page(index, stage, maxEdge) { return start(() => describePage(active, index, stage, maxEdge)); },
    textPage(index) { return start(() => pageText(active, index)); },
    findText(query, first, count) { return start(id => findText(query, first, count, id)); },
    media(index, choice) { return start(async () => {
      const item = (await metadata(active, index)).media[choice];
      if (!item) throw new Error('没有所选媒体');
      const part = active.zip.file(item.path);
      if (!part || part._data.uncompressedSize > 32 * 1024 * 1024) throw new Error('内嵌媒体超过 32 MB 上限');
      return await part.async('base64');
    }); },
    fingerprints(first, count) { return start(async () => {
      if (!active?.viewer) throw new Error('请先打开演示文稿');
      const thumb = document.createElement('canvas');
      thumb.width = 32;
      thumb.height = 24;
      const context = thumb.getContext('2d', { willReadFrequently: true });
      const rows = [];
      for (let index = first; index < Math.min(first + count, active.count); index++) {
        await active.viewer.renderSlide(index, active.canvas, { quality: 'medium' });
        context.drawImage(active.canvas, 0, 0, 32, 24);
        const rgba = context.getImageData(0, 0, 32, 24).data;
        let gray = '';
        for (let i = 0; i < rgba.length; i += 4) {
          gray += String.fromCharCode((rgba[i] * 77 + rgba[i + 1] * 150 + rgba[i + 2] * 29) >> 8);
        }
        rows.push(btoa(gray));
      }
      return rows;
    }); },
    paragraphs(offset) { return start(async () => {
      if (!active?.word) throw new Error('请先打开 Word 文档');
      const doc = await officeContent.read(active.zip, 'word/document.xml');
      const paragraphs = officeContent.editableParagraphs(doc);
      const rows = paragraphs.slice(offset, offset + 24).map(p => [...p.getElementsByTagNameNS('*', 't')]
        .map(node => node.textContent).join(''));
      return [paragraphs.length, rows];
    }); },
    wordXml() { return start(async () => {
      const body = active?.word ? active.zip.file('word/document.xml') : null;
      if (!body) throw new Error('请先打开 Word 文档');
      return await body.async('string');
    }); },
    replaceParagraph(index, value, pageIndex) { return start(async id => {
      if (!active?.word || typeof value !== 'string' || value.length > 24000 || /[\u0000-\u001f]/.test(value))
        throw new Error('正文必须为 24,000 字以内的单段文字');
      const part = 'word/document.xml';
      const source = active;
      const zip = officeContent.fork(source.zip);
      const doc = await officeContent.read(zip, part);
      const paragraph = officeContent.editableParagraphs(doc)[index];
      if (!paragraph) throw new Error('找不到段落');
      officeContent.editParagraph(paragraph, value);
      zip.file(part, officeContent.serialize(doc));
      let candidate;
      const check = () => {
        if (request !== id || active !== source) throw new Error('请求已取消');
      };
      try {
        check();
        const bytes = await zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE' });
        check();
        if (bytes.length > 48 * 1024 * 1024) throw new Error('编辑后的文档超过文件上限');
        validateOffice(bytes);
        candidate = { ...await officeWord.load(bytes, zip, false, () => id === request && active === source), zip, word: true };
        check();
        const next = Math.min(pageIndex, candidate.count - 1);
        const page = await describePage(candidate, next);
        check();
        releaseDocument(active);
        active = candidate;
        showActiveWord();
        return [candidate.count, next, page];
      } catch (error) {
        releaseDocument(candidate);
        throw error;
      }
    }); },
    wordFile() { return start(async () => {
      if (!active?.word) throw new Error('请先打开 Word 文档');
      return await active.zip.generateAsync({ type: 'base64', compression: 'DEFLATE' });
    }); },
    createSlides(text) { return start(() => createSlides(text)); },
    attachmentText(kind) {
      const bytes = input;
      const length = offset;
      input = null;
      return start(async id => {
        if (!bytes || length !== bytes.length || length > 20 * 1024 * 1024) throw new Error('Attachment size');
        const current = () => id === request;
        let archive = bytes;
        if (kind === 'doc' || kind === 'ppt' || kind === 'pps') {
          const converted = await convertLegacyOffice(bytes, kind, current);
          archive = converted.bytes;
          kind = converted.kind;
        }
        validateOffice(archive);
        return officeAttachmentText(await JSZip.loadAsync(archive), kind, current);
      });
    },
    writeGgb(model) { return start(() => ggbImport.write(model)); },
    readGgb() {
      const bytes = input;
      const length = offset;
      input = null;
      return start(() => {
        if (!bytes || length !== bytes.length) throw new Error('GGB 文件传输不完整');
        validateArchive(bytes);
        return ggbImport.read(bytes);
      });
    },
    stageUinkResources() {
      const bytes = input;
      const length = offset;
      input = null;
      uinkResources = null;
      return start(async () => {
        if (!bytes || length !== bytes.length) throw new Error('UInk 图片资源传输不完整');
        validateArchive(bytes, 2048, 8 * 1024 * 1024, 48 * 1024 * 1024);
        uinkResources = await JSZip.loadAsync(bytes);
        return true;
      });
    },
    readUink(withResources) {
      const bytes = input;
      const length = offset;
      const resources = withResources ? uinkResources : null;
      uinkResources = null;
      input = null;
      return start(() => {
        if (!bytes || length !== bytes.length) throw new Error('UInk 文件传输不完整');
        return inkUink.read(bytes, resources);
      });
    },
    writeUink() {
      const bytes = input;
      const length = offset;
      input = null;
      return start(() => {
        if (!bytes || length !== bytes.length) throw new Error('画板数据传输不完整');
        return inkUink.write(JSON.parse(new TextDecoder('utf-8').decode(bytes)));
      });
    },
    openScan() {
      const bytes = input;
      const length = offset;
      input = null;
      return start(() => {
        if (!bytes || length !== bytes.length) throw new Error('扫描图像传输不完整');
        return paperScan.open(bytes);
      });
    },
    renderScan(corners, filter, turns, mirror) { return start(() => paperScan.render(corners, filter, turns, mirror)); },
    scanPdf() { return scanPages(paperScan.pdf); },
    scanImage(png) { return scanPages(pages => paperScan.image(pages, png)); },
    closeScan() { paperScan.close(); },
    pdfInk(operation, indices) {
      const bytes = input;
      const length = offset;
      input = null;
      return start(() => {
        if (!bytes || length !== bytes.length) throw new Error('PDF 数据传输不完整');
        if (operation === 'read') return pdfEditableInk.read(bytes);
        if (operation === 'readPages') return pdfEditableInk.read(bytes, true);
        if (operation === 'prepareBoardPages') return pdfEditableInk.prepareBoardPages(bytes, indices);
        if (operation === 'validateBoardPage') return pdfEditableInk.validateBoardPage(bytes);
        if (operation === 'prepareStamps') return pdfEditableInk.prepareStamps(bytes, indices);
        if (operation === 'preparePlan') return pdfEditableInk.preparePlan(bytes, indices);
        if (operation === 'preparePlanMargins') return pdfEditableInk.preparePlan(bytes, indices, true);
        if (operation === 'stamp') return pdfEditableInk.stamp(bytes);
        if (operation === 'write') return pdfEditableInk.write(bytes);
        pdfEditableInk.stage(bytes);
        return true;
      });
    },
    stripPdfInk(indices) { return start(() => pdfEditableInk.strip(indices)); },
    takeBoardPdfPage(index, maxBytes, turns = 0) {
      return start(() => pdfEditableInk.takeBoardPage(index, maxBytes, turns));
    },
    status(id) { return id === request ? (result.startsWith('ok:') ? 'ok' : result) : 'error'; },
    take(id, first, length) { return id === request ? result.slice(3 + first, 3 + first + length) : ''; },
    clearResult() { result = ''; },
    commit() {
      if (!pending) return;
      releaseDocument(active);
      active = pending;
      pending = null;
      showActiveWord();
    },
    discard() {
      globalThis.pdfEditableInk?.reset();
      input = null;
      result = '';
      request++;
      releaseDocument(pending);
      if (!word.firstChild) showActiveWord();
      pending = null;
    },
    close() {
      this.discard();
      releaseDocument(active);
      active = null;
      word.replaceChildren();
    }
  };
})();
