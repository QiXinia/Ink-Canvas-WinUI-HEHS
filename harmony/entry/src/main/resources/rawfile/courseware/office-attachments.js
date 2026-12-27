// Read visible document content for an explicitly selected attachment. Do not activate the
// document, execute spreadsheet formulas or include tracked deletions and speaker notes.
(() => {
  const MAX_TEXT = 100000;
  const children = (node, name) => Array.from(node?.children || []).filter(child => child.localName === name);
  const child = (node, name) => children(node, name)[0];
  const attr = (node, name) => node.getAttribute(name) ?? node.getAttribute('w:' + name);
  const enabled = value => /^(?:1|true|on)$/i.test(value || '');
  const fail = () => { throw new Error('Invalid attachment'); };
  const long = () => { throw new Error('Attachment text limit'); };

  function word(doc, add) {
    const body = child(doc?.documentElement, 'body') || fail();
    const stack = [body];
    while (stack.length) {
      const node = stack.pop();
      switch (node.localName) {
        case 'del': case 'moveFrom': case 'instrText': case 'delText':
        case 'pPr': case 'rPr': case 'sdtPr': case 'rt': continue;
        case 'r': {
          const props = child(node, 'rPr');
          const flag = child(props, 'vanish') || child(props, 'webHidden');
          if (flag && !/^(?:0|off|false)$/i.test(attr(flag, 'val') || '')) continue;
          break;
        }
        case 'AlternateContent': {
          const choice = child(node, 'Choice') || child(node, 'Fallback');
          if (choice) stack.push(choice);
          continue;
        }
        case 't': add(node.textContent); continue;
        case 'tab': add('\t'); continue;
        case 'br': case 'cr': case 'p': add('\n'); break;
      }
      for (let i = node.children.length - 1; i >= 0; i--) stack.push(node.children[i]);
    }
  }

  function richText(node) {
    const fields = [];
    for (const item of node?.children || []) {
      if (item.localName === 'r') fields.push(child(item, 't')?.textContent || '');
      if (item.localName === 't') fields.push(item.textContent);
    }
    return fields.join('');
  }

  async function spreadsheet(zip, add, current) {
    const part = 'xl/workbook.xml';
    const book = await officeContent.read(zip, part);
    const links = await officeContent.relations(zip, part);
    const sharedLink = Array.from(links.values()).find(entry => entry.type?.endsWith('/sharedStrings'));
    const shared = await officeContent.read(zip, sharedLink?.target || 'xl/sharedStrings.xml');
    const strings = children(shared?.documentElement, 'si').map(richText);
    const sheets = children(child(book?.documentElement, 'sheets'), 'sheet');
    if (!sheets.length || sheets.length > 500) fail();
    const seen = new Set();
    for (const sheet of sheets) {
      if (!current()) fail();
      if (/^(?:hidden|veryHidden)$/i.test(sheet.getAttribute('state') || '')) continue;
      const rid = sheet.getAttribute('r:id') ||
        Array.from(sheet.attributes).find(a => a.localName === 'id')?.value;
      const link = links.get(rid);
      if (!link || !link.type?.endsWith('/worksheet')) continue;
      if (seen.has(link.target)) fail();
      seen.add(link.target);
      const page = await officeContent.read(zip, link.target);
      const data = child(page?.documentElement, 'sheetData') || fail();
      const hidden = new Uint8Array(16385);
      for (const col of children(child(page.documentElement, 'cols'), 'col')) {
        const low = Number(col.getAttribute('min'));
        const high = Number(col.getAttribute('max'));
        if (Number.isInteger(low) && Number.isInteger(high) && low >= 1 && high <= 16384 && high >= low)
          hidden.fill(enabled(col.getAttribute('hidden')) ? 1 : 0, low, high + 1);
      }
      add('\n' + (sheet.getAttribute('name') || '') + '\n');
      for (const row of children(data, 'row')) {
        if (enabled(row.getAttribute('hidden'))) continue;
        let prev = 0;
        for (const cell of children(row, 'c')) {
          const ref = cell.getAttribute('r');
          let index = prev + 1;
          if (ref) {
            const letters = /^([a-z]{1,3})[1-9]\d*$/i.exec(ref)?.[1]?.toUpperCase() || fail();
            index = 0;
            for (const letter of letters) index = index * 26 + letter.charCodeAt(0) - 64;
          }
          if (index <= prev || index > 16384) fail();
          add('\t'.repeat(index - Math.max(1, prev)));
          prev = index;
          if (hidden[index]) continue;
          const type = cell.getAttribute('t');
          const value = child(cell, 'v')?.textContent || '';
          if (type === 'inlineStr') add(richText(child(cell, 'is')));
          else if (type === 's') {
            if (!/^\d+$/.test(value) || strings[Number(value)] === undefined) fail();
            add(strings[Number(value)]);
          } else if (type === 'b') add(value === '1' ? 'TRUE' : 'FALSE');
          else add(value);
        }
        add('\n');
      }
    }
  }

  window.officeAttachmentText = async function(zip, kind, current) {
    let length = 0;
    const out = [];
    function add(text) {
      if (!text) return;
      length += text.length;
      if (length > MAX_TEXT) long();
      out.push(text);
    }
    if (kind === 'docx') word(await officeContent.read(zip, 'word/document.xml'), add);
    else if (kind === 'xlsx') await spreadsheet(zip, add, current);
    else if (kind === 'pptx' || kind === 'ppsx') {
      const slides = await officeContent.slides(zip);
      if (!slides.length || slides.length > 1000) fail();
      for (let i = 0; i < slides.length; i++) {
        if (!current()) fail();
        const blocks = await officeContent.slideText(zip, slides[i]);
        if (blocks.some(text => text.trim())) {
          add('\n[' + (i + 1) + ']\n');
          for (const block of blocks) add(block + '\n');
        }
      }
    } else fail();
    const result = out.join('').trim();
    if (!result || !current()) fail();
    return result;
  };
})();
