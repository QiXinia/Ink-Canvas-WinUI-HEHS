// Only loaded by the isolated slide probe. Capture geometry and counts without the document's text.
(() => {
  addEventListener('securitypolicyviolation', event => {
    if (/^(?:https?:|file:|ftp:|wss?:|mailto:)/i.test(event.blockedURI)) fetch('blocked-link', { method: 'POST' });
  });
  if (!reviewPages.length) return;
  let count = 0;
  function compact(doc) {
    doc = doc.cloneNode(true);
    for (const e of doc.getElementsByTagName('*')) {
      if (e.localName === 't') {
        if (e.textContent === '*') e.setAttribute('fieldMarker', '1');
        const privateUse = [...e.textContent].filter(c => /[\uE000-\uF8FF]/.test(c)).slice(0, 20);
        if (privateUse.length) e.setAttribute('privateUse', privateUse.map(c => c.charCodeAt(0).toString(16)).join(','));
        e.textContent = String(e.textContent.length);
      }
      if (e.localName === 'cNvPr') {
        e.removeAttribute('descr');
        e.removeAttribute('title');
        e.removeAttribute('name');
      }
    }
    return new XMLSerializer().serializeToString(doc).slice(0, 240000);
  }
  const model = officeDrawing.applyModel;
  function summarize(page) {
    const list = page?.commonSlideData?.shapeTree ?? [];
    return list.slice(0, 80).map(shape => [
      shape.type, shape.id, shape.nvSpPr?.cNvPr?.id, shape.imageRelId,
      shape.nvSpPr?.nvPr?.placeholder?.type, shape.textBody?.paragraphs?.length,
      shape.textBody?.bodyProperties?.anchor ?? shape.textBody?.bodyProperties?.verticalAlign,
      shape.textBody?.bodyProperties?.wrap,
      shape.properties?.transform, shape.textBody?.bodyProperties,
      shape.textBody?.paragraphs?.slice(0, 14).map(p => [p.properties,
        p.runs?.slice(0, 8).map(r => [r.text?.length, r.text?.startsWith('\t'), r.properties?.fontFamily, r.properties?.fontSize, r.properties?.bold])])
    ]);
  }
  const prepared = new WeakMap();
  officeDrawing.applyModel = function (viewer, zip, parts) {
    const r = model.apply(this, arguments);
    const index = prepared.get(zip);
    if (index === undefined || parts.length !== reviewCounts[index]) return r;
    prepared.delete(zip);
    const data = reviewPages.map(i => {
      const s = viewer.presentation?.slides?.[i-1];
      return { i, slide: summarize(s), layout: summarize(s?.layout), master: summarize(s?.layout?.master),
        masterShown: s?.showMasterShapes, cache: [...(viewer.processor?.processor?.imageCache?.keys() ?? [])].slice(0, 64) };
    });
    const drawing = viewer.processor?.processor?.drawingDocument;
    const render = drawing?.renderTextBodyStandard;
    if (typeof render === 'function') {
      let n = 0;
      drawing.renderTextBodyStandard = function(body, box) {
        const title = this.getCurrentShape?.()?.nvSpPr?.cNvPr?.id;
        const hit = data.find(row => row.slide.some(shape => shape[2] === title));
        if (hit && n++ < 60) {
          (hit.textBoxes ??= []).push([title, box, body.bodyProperties, body.paragraphs.length]);
        }
        return render.apply(this, arguments);
      };
    }
    let capture;
    const draw = viewer.renderSlide;
    viewer.renderSlide = async function() {
      const value = await draw.apply(this, arguments);
      if (!capture && arguments[0] === reviewPages.at(-1) - 1) {
        capture = fetch('model-' + index + '.json', { method: 'POST', body: JSON.stringify(data) });
        await capture;
      }
      return value;
    };
    return r;
  };
  async function inspect(zip, parts) {
    const slides = [];
    const templates = new Map();
    async function template(part, kind) {
      const links = [...(await officeContent.relations(zip, part)).values()];
      const ref = links.find(link => link.type?.endsWith('/' + kind));
      if (!ref || templates.has(ref.target) || templates.size >= 6) return;
      const doc = await officeContent.read(zip, ref.target);
      if (!doc) return;
      const images = [];
      for (const [id, rel] of await officeContent.relations(zip, ref.target)) {
        if (!rel.type?.endsWith('/image')) continue;
        images.push([id, rel.target, zip.file(rel.target)?._data?.uncompressedSize ?? null]);
      }
      templates.set(ref.target, { images, xml: compact(doc).slice(0, 80000) });
      if (kind === 'slideLayout') await template(ref.target, 'slideMaster');
    }
    for (const number of reviewPages) {
      if (number > parts.length) continue;
      const part = parts[number - 1];
      await template(part, 'slideLayout');
      const files = [];
      for (const [id, rel] of await officeContent.relations(zip, part)) {
        if (!rel.type?.endsWith('/image')) continue;
        const file = zip.file(rel.target);
        files.push([id, rel.target, file?._data?.uncompressedSize ?? null]);
      }
      slides.push({ number, part, files, xml: compact(await officeContent.read(zip, part)) });
    }
    return { slides, templates: Object.fromEntries(templates) };
  }
  const original = officeSlides.prepare;
  officeSlides.prepare = async function (zip, parts, ...rest) {
    if (parts.length !== reviewCounts[count]) return original.call(this, zip, parts, ...rest);
    prepared.set(zip, count);
    const name = 'capture-' + count++ + '.json';
    const before = await inspect(zip, parts);
    const result = await original.call(this, zip, parts, ...rest);
    const after = await inspect(zip, parts);
    const response = await fetch(name, { method: 'POST', body: JSON.stringify({ before, after }) });
    if (!response.ok) throw Error('Diagnostic capture failed');
    return result;
  };
})();
