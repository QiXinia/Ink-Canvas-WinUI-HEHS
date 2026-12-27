(() => {
  const xml = new DOMParser();
  const serialize = new XMLSerializer();
  const relNamespace = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships';
  const wordNamespace = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main';
  const elements = (node, name) => [...node.getElementsByTagNameNS('*', name)];
  const child = (node, name) => [...(node?.children ?? [])].find(item => item.localName === name);
  function relationId(element) {
    return element?.getAttributeNS(relNamespace, 'id') || element?.getAttribute('r:id');
  }
  async function read(zip, path) {
    const part = zip.file(path);
    if (!part) return null;
    return parseXml(await part.async('string'));
  }
  function parseXml(text) {
    if (/<!\s*(?:DOCTYPE|ENTITY)\b/i.test(text)) throw new Error('Office XML 中不支持文档类型或实体声明');
    const doc = xml.parseFromString(text, 'application/xml');
    if (elements(doc, 'parsererror').length) throw new Error('Office XML 损坏');
    return doc;
  }
  function targetPath(part, target) {
    if (!target || /[:?#\\]/.test(target)) return '';
    const base = new URL(part, 'https://parts.invalid/');
    const result = new URL(target, base);
    return result.origin === base.origin ? result.pathname.slice(1) : '';
  }
  async function relations(zip, part) {
    const split = part.lastIndexOf('/');
    const doc = await read(zip, part.slice(0, split + 1) + '_rels/' + part.slice(split + 1) + '.rels');
    const table = new Map();
    for (const node of doc ? elements(doc, 'Relationship') : []) {
      if (/^external$/i.test(node.getAttribute('TargetMode')?.trim())) continue;
      const target = targetPath(part, node.getAttribute('Target'));
      if (target) table.set(node.getAttribute('Id'), { target, type: node.getAttribute('Type') });
    }
    return table;
  }

  async function slides(zip) {
    const part = 'ppt/presentation.xml';
    const doc = await read(zip, part);
    if (!doc) throw new Error('找不到演示文稿');
    const links = await relations(zip, part);
    // p14:sectionLst also has sldIdLst/sldId children. They reference numeric IDs, not
    // additional pages or relationships. Only the direct main list defines presentation order.
    const root = doc.documentElement;
    const list = [...root.children].find(node => node.localName === 'sldIdLst' && node.namespaceURI === root.namespaceURI);
    const pages = [...(list?.children ?? [])].filter(node =>
      node.localName === 'sldId' && node.namespaceURI === root.namespaceURI);
    return pages.map(slide => {
      const entry = links.get(relationId(slide));
      if (!entry?.target || !entry.type?.endsWith('/slide')) throw new Error('幻灯片关系不完整');
      return entry.target;
    });
  }

  async function slideData(zip, part) {
    const doc = await read(zip, part);
    if (!doc) return { notes: '', transition: '', direction: '', duration: 0, steps: [], media: [] };
    const links = await relations(zip, part);
    let notes = '';
    const note = [...links.values()].find(link => link.type?.endsWith('/notesSlide'));
    if (note) {
      const noteDoc = await read(zip, note.target);
      if (noteDoc) notes = elements(noteDoc, 'sp')
        .filter(shape => elements(shape, 'ph').some(ph => ph.getAttribute('type') === 'body'))
        .flatMap(shape => elements(shape, 'p').map(paragraph => elements(paragraph, 't').map(t => t.textContent).join('')))
        .join('\n').trim().slice(0, 24000);
    }
    const transition = child(doc.documentElement, 'transition');
    const effect = [...(transition?.children ?? [])].find(node => node.localName !== 'sndAc' && node.localName !== 'extLst');
    const durationAttribute = [...(transition?.attributes ?? [])].find(attr => attr.localName === 'dur');
    const duration = Math.max(100, Math.min(3000, Number(durationAttribute?.value) ||
      ({ fast: 250, med: 450, slow: 800 }[transition?.getAttribute('spd')] ?? 450)));
    const steps = [];
    const timing = child(doc.documentElement, 'timing');
    if (timing) {
      const consumed = new Set();
      const triggered = elements(timing, 'cTn').filter(t => t.getAttribute('nodeType') === 'clickEffect');
      for (const effectNode of triggered) {
        const ids = elements(effectNode, 'spTgt').map(node => node.getAttribute('spid'))
          .filter(id => id && !consumed.has(id));
        const groups = ids.filter(id => elements(effectNode, 'cTn').some(node => node.getAttribute('presetClass') === 'entr') ||
          effectNode.getAttribute('presetClass') === 'entr');
        for (const id of groups) consumed.add(id);
        if (groups.length) steps.push([...new Set(groups)]);
      }
    }
    const media = [];
    for (const node of [...elements(doc, 'videoFile'), ...elements(doc, 'audioFile'), ...elements(doc, 'media')]) {
      const key = node.getAttributeNS(relNamespace, 'link') || node.getAttribute('r:link') ||
        node.getAttributeNS(relNamespace, 'embed') || node.getAttribute('r:embed');
      const link = links.get(key);
      if (!link || !zip.file(link.target) || media.some(item => item.path === link.target)) continue;
      const ext = link.target.split('.').pop().toLowerCase();
      if (!/^(mp4|m4v|mov|webm|mp3|m4a|wav|aac)$/.test(ext)) continue;
      media.push({ path: link.target, ext, label: link.target.split('/').pop(), audio: /^(mp3|m4a|wav|aac)$/.test(ext) });
    }
    return { notes, transition: effect?.localName ?? '', direction: effect?.getAttribute('dir') ?? '', duration, steps, media };
  }

  // JSZip entries are immutable when read. Copy their directory and replace only edited parts;
  // the active document remains usable until a complete candidate has been rendered.
  function fork(zip) {
    const copy = new JSZip();
    Object.assign(copy.files, zip.files);
    copy.comment = zip.comment;
    return copy;
  }

  // Word can wrap whole rows or cells in a structured document tag.
  // The preview table parser only visits direct tr/tc children. Expose
  // the cached values in the preview copy and leave controls and bindings
  // intact in the document used for edits. Never resolve a data binding.
  function exposeTableControls(text) {
    if (!text.includes('sdtContent')) return;
    const doc = parseXml(text);
    let changed = false;
    for (const tag of elements(doc, 'sdt').reverse()) {
      const parent = tag.parentElement?.localName;
      const type = parent === 'tbl' ? 'tr' : parent === 'tr' ? 'tc' : '';
      if (!type || ![wordNamespace, 'http://purl.oclc.org/ooxml/wordprocessingml/main'].includes(tag.namespaceURI)) continue;
      const cached = child(tag, 'sdtContent');
      if (!cached) continue;
      const nodes = [...cached.children].filter(node => node.localName === type && node.namespaceURI === tag.namespaceURI);
      if (!nodes.length) continue;
      const fragment = doc.createDocumentFragment();
      for (const item of nodes) fragment.append(item);
      tag.replaceWith(fragment);
      changed = true;
    }
    if (changed) return serialize.serializeToString(doc);
  }

  // Only local package relationships are visible to third-party renderers. Keep the original
  // Word package separately so a saved paragraph edit does not erase links from the source.
  async function localView(zip, current = () => true) {
    const types = await read(zip, '[Content_Types].xml');
    if (types?.documentElement.localName !== 'Types') throw new Error('Office 内容类型无效');
    let view = zip;
    const vectors = officeVector.preview(zip, types, current);
    for (const [path, entry] of Object.entries(zip.files)) {
      if (entry.dir) continue;
      if (/^word\/(?:document|(?:header|footer)\d*|(?:foot|end)notes)\.xml$/.test(path)) {
        if (!current()) throw new Error('请求已取消');
        const preview = exposeTableControls(await entry.async('string'));
        if (preview) {
          if (view === zip) view = fork(zip);
          view.file(path, preview);
        }
        continue;
      }
      if (!path.endsWith('.rels')) continue;
      if (!current()) throw new Error('请求已取消');
      const doc = await read(zip, path);
      if (doc?.documentElement.localName !== 'Relationships') throw new Error('Office 部件关系无效');
      let changed = false;
      const part = path.replace(/(^|\/)_rels\/([^/]+)\.rels$/, '$1$2');
      for (const node of elements(doc, 'Relationship')) {
        const mode = node.getAttribute('TargetMode')?.trim();
        const target = node.getAttribute('Target')?.trim();
        if ((!mode || /^internal$/i.test(mode)) && target && !/[:?#\\\x00-\x1f]|^\/\//.test(target)) {
          if (node.getAttribute('Type')?.endsWith('/image')) {
            const source = targetPath(part, target);
            if (!vectors.supports(source)) continue;
            const name = await vectors.png(source);
            if (!current()) throw new Error('请求已取消');
            if (name) {
              node.setAttribute('Target', target.slice(0, target.lastIndexOf('/') + 1) + name);
              changed = true;
            }
          }
          continue;
        }
        node.remove();
        changed = true;
      }
      if (changed) {
        if (view === zip) view = fork(zip);
        view.file(path, serialize.serializeToString(doc));
      }
    }
    if (view !== zip) vectors.write(view);
    return view;
  }

  async function hideEntranceObjects(zip, part, groups, stage) {
    if (stage >= groups.length) return null;
    const doc = await read(zip, part);
    const hidden = new Set(groups.slice(stage).flat());
    const tree = child(child(doc.documentElement, 'cSld'), 'spTree');
    if (!tree) return null;
    for (const shape of [...tree.children]) {
      const properties = [...shape.children].find(node => /^nv.+Pr$/.test(node.localName));
      if (hidden.has(child(properties, 'cNvPr')?.getAttribute('id'))) shape.remove();
    }
    const variant = fork(zip);
    variant.file(part, serialize.serializeToString(doc));
    return await variant.generateAsync({ type: 'uint8array', compression: 'DEFLATE' });
  }

  function numeral(number, format = 'decimal') {
    if (!Number.isInteger(number) || number < 0 || number > 1e7) return '';
    if (format === 'decimal') return String(number);
    if (format === 'decimalZero') return String(number).padStart(2, '0');
    if (format === 'decimalEnclosedCircle') {
      if (number === 0) return '\u24ea';
      if (number <= 20) return String.fromCharCode(0x245f + number);
      if (number <= 35) return String.fromCharCode(0x3251 + number - 21);
      if (number <= 50) return String.fromCharCode(0x32b1 + number - 36);
      return String(number);
    }
    if (!number) return '';
    if (format === 'upperLetter' || format === 'lowerLetter') {
      let result = '';
      for (let n = number; n > 0; n = Math.floor((n - 1) / 26)) {
        result = String.fromCharCode(65 + (n - 1) % 26) + result;
      }
      return format === 'upperLetter' ? result : result.toLowerCase();
    }
    if (number >= 4000 || !['upperRoman', 'lowerRoman'].includes(format)) return '';
    let result = '';
    for (const [size, symbol] of [[1000, 'M'], [900, 'CM'], [500, 'D'], [400, 'CD'], [100, 'C'],
      [90, 'XC'], [50, 'L'], [40, 'XL'], [10, 'X'], [9, 'IX'], [5, 'V'], [4, 'IV'], [1, 'I']]) {
      while (number >= size) { result += symbol; number -= size; }
    }
    return format === 'upperRoman' ? result : result.toLowerCase();
  }

  function editableParagraphs(doc) {
    return elements(doc, 'p').filter(p => p.namespaceURI === wordNamespace).filter(paragraph =>
      !['instrText', 'fldChar', 'fldSimple', 'del', 'ins', 'drawing', 'object', 'tab', 'br', 'ruby', 'oMath', 'oMathPara'].some(tag => elements(paragraph, tag).length)
      && elements(paragraph, 't').some(node => node.namespaceURI === wordNamespace));
  }

  function editParagraph(paragraph, value) {
    const runs = elements(paragraph, 't').filter(node => node.namespaceURI === wordNamespace);
    const old = Array.from(runs.map(node => node.textContent).join(''));
    const next = Array.from(value);
    let start = 0;
    let end = 0;
    while (start < old.length && start < next.length && old[start] === next[start]) start++;
    while (end < old.length - start && end < next.length - start && old[old.length - end - 1] === next[next.length - end - 1]) end++;
    const boundary = old.length - end;
    const replacement = next.slice(start, next.length - end).join('');
    let position = 0;
    let inserted = false;
    for (const node of runs) {
      const original = Array.from(node.textContent);
      const first = Math.min(original.length, Math.max(0, start - position));
      const last = Math.min(original.length, Math.max(0, boundary - position));
      if (position + original.length >= start && position <= boundary) {
        let text = original.slice(0, first).join('');
        if (!inserted) {
          text += replacement;
          inserted = true;
        }
        text += original.slice(last).join('');
        node.textContent = text;
        if (/^\s|\s$/.test(text)) node.setAttributeNS('http://www.w3.org/XML/1998/namespace', 'xml:space', 'preserve');
      }
      position += original.length;
    }
  }

  window.officeContent = { read, fork, localView, numeral, slides, relations, slideData, slideText: officeSlides.textPage, hideEntranceObjects, editableParagraphs, editParagraph,
    serialize: document => serialize.serializeToString(document) };
})();
