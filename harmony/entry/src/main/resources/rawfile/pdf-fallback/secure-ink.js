import { AnnotationEditorType, AnnotationMode, AnnotationType, PermissionFlag } from './pdfjs/pdf.min.mjs';
import { MAX_PDF_DOCUMENT, MAX_PDF_REVISION } from './limits.js';

const editorKey = 'pdfjs_internal_editor_inkcanvas_';
const author = 'Ink Canvas editable PDF ink v1';
const coordinateWidth = 1000;
const maxStrokes = 12000;
const maxPoints = 500000;

export async function pdfProtection(pdf) {
  const [metadata, flags] = await Promise.all([pdf.getMetadata(), pdf.getPermissions()]);
  const filter = metadata.info?.EncryptFilterName;
  if (filter !== null && (typeof filter !== 'string' || !filter)) {
    throw new Error('Unknown document protection');
  }
  return { filter, flags: [...(flags ?? [])].sort((a, b) => a - b) };
}

export function permitsInk(protection) {
  return protection?.filter === null || protection?.flags.includes(PermissionFlag.MODIFY_ANNOTATIONS);
}

export function permitsCopy(protection) {
  return protection?.filter === null || protection?.flags.includes(PermissionFlag.COPY);
}

function idsOnPage(session, index) {
  return session.owned.get(index) ?? [];
}

function stageDeletes(storage, pageIndex, ids) {
  return ids.map(id => {
    const key = editorKey + 'remove_' + id;
    storage.setValue(key, { annotationType: AnnotationEditorType.INK, pageIndex, id, deleted: true });
    return key;
  });
}

export async function renderWithInkLayer(session, page, index, canvas, viewport) {
  const storage = session.pdf.annotationStorage;
  const staged = stageDeletes(storage, index, idsOnPage(session, index));
  try {
    await page.render({ canvas, viewport, background: '#ffffff',
      annotationMode: staged.length ? AnnotationMode.ENABLE_STORAGE : AnnotationMode.ENABLE }).promise;
  } finally {
    for (const key of staged) storage.remove(key);
  }
}

function colorFromInk(annotation) {
  const [red, green, blue] = annotation.color ?? [0, 0, 0];
  const alpha = Math.round(Math.max(0, Math.min(1, annotation.opacity ?? 1)) * 255);
  return ((alpha << 24) | (red << 16) | (green << 8) | blue) >>> 0;
}

export async function readPdfInk(session) {
  if (!permitsInk(session.protection)) return [];
  const ink = [];
  const owned = new Map();
  let total = 0;
  for (let start = 0; start < session.pdf.numPages; start += 16) {
    const end = Math.min(start + 16, session.pdf.numPages);
    const batch = await Promise.all(Array.from({ length: end - start },
      (_, i) => session.pdf.getPage(start + i + 1)));
    for (const page of batch) {
      const index = page.pageNumber - 1;
      const viewport = page.getViewport({ scale: 1 });
      const factor = coordinateWidth / viewport.width;
      for (const annotation of await page.getAnnotations({ intent: 'display' })) {
        if (annotation.annotationType !== AnnotationType.INK ||
          annotation.titleObj?.str !== author || !/^\d+R\d*$/.test(annotation.id) || !annotation.inkLists?.length) continue;
        const records = [];
        for (const list of annotation.inkLists) {
          if (list.length < 2 || list.length % 2 || !list.every(Number.isFinite)) continue;
          const points = [];
          for (let pos = 0; pos < list.length; pos += 2) {
            const [x, y] = viewport.convertToViewportPoint(list[pos], list[pos + 1]);
            points.push(x * factor, y * factor);
          }
          const width = (annotation.borderStyle?.width || 1) * page.userUnit * factor;
          records.push({ page: index, color: colorFromInk(annotation), width, points });
        }
        // Keep original annotations visible when any path cannot be restored losslessly.
        if (records.length !== annotation.inkLists.length) continue;
        for (const record of records) {
          total += record.points.length / 2;
          if (total > maxPoints || ink.length >= maxStrokes) throw new Error('PDF ink limit');
          ink.push(record);
        }
        const existing = owned.get(index) ?? [];
        existing.push(annotation.id);
        owned.set(index, existing);
      }
    }
  }
  if (JSON.stringify(ink).length > 8 * 1024 * 1024) throw new Error('PDF ink transport limit');
  session.owned = owned;
  return ink;
}

function checkStrokes(strokes, count) {
  if (!Array.isArray(strokes) || strokes.length > maxStrokes) throw new Error('Invalid PDF ink');
  let total = 0;
  for (const stroke of strokes) {
    if (!Number.isInteger(stroke.page) || stroke.page < 0 || stroke.page >= count ||
      !Number.isInteger(stroke.color) || stroke.color < 0x01000000 || stroke.color > 0xffffffff ||
      !Number.isFinite(stroke.width) || stroke.width <= 0 || stroke.width > 256 ||
      !Array.isArray(stroke.points) || stroke.points.length < 2 || stroke.points.length % 2 ||
      !stroke.points.every(value => Number.isFinite(value) && Math.abs(value) <= 100000)) {
      throw new Error('Invalid PDF stroke');
    }
    total += stroke.points.length / 2;
    if (total > maxPoints) throw new Error('PDF ink point limit');
  }
}

async function storageStroke(page, stroke) {
  const viewport = page.getViewport({ scale: 1 });
  const factor = viewport.width / coordinateWidth;
  const width = stroke.width * factor / page.userUnit;
  const points = [];
  const line = [];
  let left = Infinity, right = -Infinity, bottom = Infinity, top = -Infinity;
  for (let i = 0; i < stroke.points.length; i += 2) {
    const [x, y] = viewport.convertToPdfPoint(stroke.points[i] * factor, stroke.points[i + 1] * factor);
    points.push(x, y);
    // Each six-value segment ends at a sample. NaN control points encode a straight segment.
    line.push(NaN, NaN, NaN, NaN, x, y);
    left = Math.min(left, x);
    right = Math.max(right, x);
    bottom = Math.min(bottom, y);
    top = Math.max(top, y);
  }
  const margin = width / 2 + 1;
  return {
    annotationType: AnnotationEditorType.INK, pageIndex: stroke.page, user: author,
    rect: [left - margin, bottom - margin, right + margin, top + margin], rotation: 0,
    color: [stroke.color >>> 16 & 255, stroke.color >>> 8 & 255, stroke.color & 255],
    opacity: (stroke.color >>> 24) / 255, thickness: width, paths: { points: [points], lines: [line] },
  };
}

export async function savePdfInk(session, strokes, load) {
  const { pdf, protection, password } = session;
  if (!session.canAnnotate || !permitsInk(protection)) throw new Error('PDF annotation permission is required');
  if ((await pdf.getSignatures())?.length) throw new Error('Signed PDF cannot be rewritten');
  checkStrokes(strokes, pdf.numPages);
  const storage = pdf.annotationStorage;
  const keys = [];
  const pages = new Map();
  const expected = new Map();
  try {
    for (const [index, ids] of session.owned) {
      keys.push(...stageDeletes(storage, index, ids));
      expected.set(index, 0);
    }
    for (const [i, stroke] of strokes.entries()) {
      let page = pages.get(stroke.page);
      if (!page) {
        page = await pdf.getPage(stroke.page + 1);
        pages.set(stroke.page, page);
      }
      const key = editorKey + 'add_' + i;
      storage.setValue(key, await storageStroke(page, stroke));
      keys.push(key);
      expected.set(stroke.page, (expected.get(stroke.page) ?? 0) + 1);
    }
    let bytes;
    if (session.source) {
      const inkSource = { length: session.source.length, lastByte: await session.lastByte() };
      // The pinned worker uses the same serializer as saveDocument and returns its appended bytes.
      bytes = keys.length ? await pdf._transport.messageHandler.sendWithPromise('SaveDocument', {
        numPages: pdf.numPages, annotationStorage: storage.serializable.map, inkSource,
      }) : new Uint8Array(0);
      if ((keys.length && !bytes.length) || bytes.length > MAX_PDF_REVISION ||
        inkSource.length + bytes.length > MAX_PDF_DOCUMENT) throw new Error('Annotated PDF exceeds output limit');
    } else {
      bytes = keys.length ? await pdf.saveDocument() : await pdf.getData();
      if (bytes.length > MAX_PDF_DOCUMENT) throw new Error('Annotated PDF exceeds output limit');
    }

    // PDF.js writes an incremental update. Authenticate the actual output and recheck the
    // encryption filter, permission flags and saved Ink annotations before returning it.
    const task = load(bytes, password);
    try {
      const output = await task.promise;
      const security = await pdfProtection(output);
      if (security.filter !== protection.filter || output.numPages !== pdf.numPages ||
        security.flags.join(',') !== protection.flags.join(',')) {
        throw new Error('PDF protection changed');
      }
      for (const [page, count] of expected) {
        const annotations = await (await output.getPage(page + 1)).getAnnotations({ intent: 'display' });
        const saved = annotations.filter(item => item.annotationType === AnnotationType.INK &&
          item.titleObj?.str === author && item.inkLists?.length > 0).length;
        if (saved !== count) throw new Error('PDF ink did not round-trip');
      }
      return session.source ? bytes : await output.getData();
    } finally {
      await task.destroy().catch(() => {});
    }
  } finally {
    for (const key of keys) storage.remove(key);
  }
}
