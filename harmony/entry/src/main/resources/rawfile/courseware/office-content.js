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
    const doc = xml.parseFromString(await part.async('string'), 'application/xml');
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
      if (node.getAttribute('TargetMode') === 'External') continue;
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
    return elements(doc, 'sldId').map(slide => links.get(relationId(slide))?.target ?? '');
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

  async function slideText(zip, part) {
    const doc = await read(zip, part);
    if (!doc) throw new Error('找不到当前幻灯片');
    let total = 0;
    return elements(doc, 'sp').map(shape => elements(shape, 'p')
      .map(paragraph => elements(paragraph, 't').map(node => node.textContent).join(''))
      .filter(text => text.length > 0).join('\n')).filter(text => {
        total += text.length;
        return text.length > 0 && total <= 4 * 1024 * 1024;
      }).slice(0, 2000);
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
    const original = await zip.file(part).async('string');
    zip.file(part, serialize.serializeToString(doc));
    try { return await zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE' }); }
    finally { zip.file(part, original); }
  }

  function editableParagraphs(doc) {
    return elements(doc, 'p').filter(p => p.namespaceURI === wordNamespace).filter(paragraph =>
      !['instrText', 'fldChar', 'fldSimple', 'del', 'ins', 'drawing', 'object', 'tab', 'br'].some(tag => elements(paragraph, tag).length)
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

  window.officeContent = { read, slides, slideData, slideText, hideEntranceObjects, editableParagraphs, editParagraph,
    serialize: document => serialize.serializeToString(document) };
})();
