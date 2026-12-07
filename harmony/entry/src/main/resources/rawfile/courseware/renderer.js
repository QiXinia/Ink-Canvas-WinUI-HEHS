(() => {
  const word = document.getElementById('word');
  let input = null;
  let offset = 0;
  let active = null;
  let pending = null;
  let result = '';
  let request = 0;
  let uinkResources = null;

  function validateArchive(bytes, entryLimit = 15000, fileLimit = 64 * 1024 * 1024, totalLimit = 192 * 1024 * 1024) {
    const data = new DataView(bytes.buffer);
    for (let end = bytes.length - 22; end >= Math.max(0, bytes.length - 65557); end--) {
      if (data.getUint32(end, true) !== 0x06054b50 || end + 22 + data.getUint16(end + 20, true) !== bytes.length) continue;
      const count = data.getUint16(end + 10, true);
      let cursor = data.getUint32(end + 16, true);
      if (data.getUint32(end + 4, true) !== 0 || data.getUint16(end + 8, true) !== count || count > entryLimit ||
          cursor + data.getUint32(end + 12, true) !== end) break;
      let expanded = 0;
      for (let i = 0; i < count; i++) {
        if (cursor + 46 > end || data.getUint32(cursor, true) !== 0x02014b50) throw new Error('ZIP directory');
        const size = data.getUint32(cursor + 24, true);
        expanded += size;
        if (size > fileLimit || expanded > totalLimit) throw new Error('ZIP size');
        cursor += 46 + data.getUint16(cursor + 28, true) + data.getUint16(cursor + 30, true) + data.getUint16(cursor + 32, true);
      }
      if (cursor === end) return;
      break;
    }
    throw new Error('Invalid Office archive');
  }

  function newViewer(canvas) {
    return new PptxViewJS.PPTXViewer({
      canvas, enableThumbnails: false, autoExposeGlobals: false, autoChartRerenderDelayMs: 0
    });
  }

  async function render(documentSource, index, stage = 0) {
    if (!documentSource || index < 0 || index >= documentSource.count) throw new Error('Invalid page');
    if (documentSource.viewer) {
      const { canvas, zip, slides, viewer } = documentSource;
      const data = await metadata(documentSource, index);
      const variant = data.steps.length ? await officeContent.hideEntranceObjects(zip, slides[index], data.steps, stage) : null;
      const current = variant ? newViewer(canvas) : viewer;
      try {
        if (variant) await current.loadFile(variant);
        await current.renderSlide(index, canvas, { quality: 'medium' });
        return canvas.toDataURL('image/jpeg', 0.88).split(',')[1];
      } finally {
        if (variant) current.destroy();
      }
    }
    word.replaceChildren(documentSource.root);
    await document.fonts.ready;
    const page = documentSource.pages[index];
    const scale = Math.min(1.5, 1800 / Math.max(page.scrollWidth, page.scrollHeight));
    const bitmap = await html2canvas(page, { scale, backgroundColor: '#fff', logging: false, allowTaint: false });
    return bitmap.toDataURL('image/jpeg', 0.88).split(',')[1];
  }

  async function metadata(source, index) {
    if (!source.slides) return { notes: '', transition: '', direction: '', duration: 0, steps: [], media: [] };
    if (!source.slideData.has(index)) source.slideData.set(index, await officeContent.slideData(source.zip, source.slides[index]));
    return source.slideData.get(index);
  }

  async function describePage(source, index, stage = 0) {
    const data = await metadata(source, index);
    return [await render(source, index, stage), data.notes, data.transition, data.direction, data.duration,
      data.steps.length, data.media.map(item => [item.label, item.ext, item.audio])];
  }

  async function loadWord(bytes) {
    const root = document.createElement('div');
    await docx.renderAsync(bytes, root, root, { breakPages: true, useBase64URL: true, renderAltChunks: false });
    const pages = [...root.querySelectorAll('section.docx')];
    if (pages.length === 0 || pages.length > 1000) throw new Error('No Word pages');
    return { root, pages, count: pages.length };
  }

  async function openDocument(bytes, kind, firstPage, id) {
    if (kind === 'doc' || kind === 'ppt' || kind === 'pps') {
      const converted = await convertLegacyOffice(bytes, kind);
      bytes = converted.bytes;
      kind = converted.kind;
    }
    validateArchive(bytes);
    const zip = await JSZip.loadAsync(bytes);
    let candidate;
    if (kind === 'docx') {
      candidate = { ...await loadWord(bytes), zip, word: true };
    } else {
      const canvas = document.createElement('canvas');
      const viewer = newViewer(canvas);
      try {
        await viewer.loadFile(bytes);
        const count = viewer.getSlideCount();
        if (count === 0 || count > 1000) throw new Error('No slides');
        const size = viewer.presentation?.slideSize;
        const ratio = size?.cx > 0 && size?.cy > 0 ? size.cx / size.cy : 4 / 3;
        canvas.width = Math.max(1, Math.round(1800 * Math.min(1, ratio)));
        canvas.height = Math.max(1, Math.round(1800 * Math.min(1, 1 / ratio)));
        const density = window.devicePixelRatio || 1;
        canvas.style.width = canvas.width / density + 'px';
        canvas.style.height = canvas.height / density + 'px';
        candidate = { viewer, canvas, count, zip, slides: await officeContent.slides(zip), slideData: new Map() };
      } catch (error) {
        viewer.destroy();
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
      candidate.viewer?.destroy();
      if (word.firstChild === candidate.root) word.replaceChildren();
      throw error;
    }
  }

  function start(work) {
    result = '';
    const id = ++request;
    Promise.resolve().then(() => work(id)).then(value => {
      if (id === request) result = 'ok:' + JSON.stringify(value);
    }, error => {
      if (id === request) result = 'error:' + String(error?.message ?? error).slice(0, 160);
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
      const bytes = input;
      const length = offset;
      input = null;
      return start(id => {
        if (!bytes || length !== bytes.length) throw new Error('Incomplete file');
        return openDocument(bytes, kind, firstPage, id);
      });
    },
    page(index, stage) { return start(() => describePage(active, index, stage)); },
    textPage(index) { return start(() => {
      if (!active?.slides || !Number.isInteger(index) || index < 0 || index >= active.slides.length)
        throw new Error('找不到当前幻灯片');
      return officeContent.slideText(active.zip, active.slides[index]);
    }); },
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
    replaceParagraph(index, value, pageIndex) { return start(async () => {
      if (!active?.word || typeof value !== 'string' || value.length > 24000 || /[\u0000-\u001f]/.test(value))
        throw new Error('正文必须为 24,000 字以内的单段文字');
      const part = 'word/document.xml';
      const original = await active.zip.file(part).async('string');
      const doc = await officeContent.read(active.zip, part);
      const paragraph = officeContent.editableParagraphs(doc)[index];
      if (!paragraph) throw new Error('找不到段落');
      officeContent.editParagraph(paragraph, value);
      active.zip.file(part, officeContent.serialize(doc));
      try {
        const bytes = await active.zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE' });
        const candidate = { ...await loadWord(bytes), zip: active.zip, word: true };
        const next = Math.min(pageIndex, candidate.count - 1);
        const page = await describePage(candidate, next);
        active = candidate;
        return [candidate.count, next, page];
      } catch (error) {
        active.zip.file(part, original);
        throw error;
      }
    }); },
    wordFile() { return start(async () => {
      if (!active?.word) throw new Error('请先打开 Word 文档');
      return await active.zip.generateAsync({ type: 'base64', compression: 'DEFLATE' });
    }); },
    createSlides(text) { return start(() => createSlides(text)); },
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
    renderScan(corners, filter) { return start(() => paperScan.render(corners, filter)); },
    closeScan() { paperScan.close(); },
    pdfInk(operation) {
      const bytes = input;
      const length = offset;
      input = null;
      return start(() => {
        if (!bytes || length !== bytes.length) throw new Error('PDF 数据传输不完整');
        if (operation === 'read') return pdfEditableInk.read(bytes);
        if (operation === 'write') return pdfEditableInk.write(bytes);
        pdfEditableInk.stage(bytes);
        return true;
      });
    },
    stripPdfInk(indices) { return start(() => pdfEditableInk.strip(indices)); },
    status(id) { return id === request ? (result.startsWith('ok:') ? 'ok' : result) : 'error'; },
    take(id, first, length) { return id === request ? result.slice(3 + first, 3 + first + length) : ''; },
    clearResult() { result = ''; },
    commit() {
      active?.viewer?.destroy();
      active = pending;
      pending = null;
      if (active?.viewer) word.replaceChildren();
    },
    discard() {
      input = null;
      result = '';
      request++;
      pending?.viewer?.destroy();
      if (word.firstChild === pending?.root) word.replaceChildren();
      pending = null;
    },
    close() {
      this.discard();
      active?.viewer?.destroy();
      active = null;
      word.replaceChildren();
    }
  };
})();
