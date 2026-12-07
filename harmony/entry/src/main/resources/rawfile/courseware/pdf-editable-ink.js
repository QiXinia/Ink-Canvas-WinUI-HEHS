(() => {
  'use strict';
  const { PDFDocument, PDFName, PDFDict, PDFNumber, PDFRawStream, PDFString, PDFHexString } = PDFLib;
  const name = key => PDFName.of(key);
  const maxBytes = 48 * 1024 * 1024;
  const prefix = 'Ink Canvas ink ';
  let pending = null;
  let metadata = null;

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

  async function read(bytes) {
    pending = null;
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
          annotations.push({ list, index });
          records.push({ page: pageIndex, data: toBase64(data), layers: toBase64(layers), contours: toBase64(contours) });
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

  globalThis.pdfEditableInk = { read, strip, stage, write };
})();
