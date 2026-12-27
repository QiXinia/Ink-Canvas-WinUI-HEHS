// Word margin templates and printed page numbers. Operates only on the in-memory
// preview model. No instruction is executed or copied into the document as code.
(() => {
  'use strict';
  const attr = (node, name) => node?.getAttribute('w:' + name) ?? node?.getAttribute(name);
  const child = (node, name) => Array.from(node?.children ?? []).find(c => c.localName === name);
  const off = value => /^(?:0|false|off|f)$/i.test(value);
  const field = /^\s*(PAGE|NUMPAGES|SECTIONPAGES)\s*(?:\\\*\s*(Arabic|Roman|Alphabetic)\s*)?(?:\\\*\s*(?:MergeFormat|CharFormat)\s*)?$/i;

  // Use the existing result run, preserving its style. Leave nested, locked,
  // multi-run and unsupported fields exactly as the author saved them.
  function bindFields(root, xml) {
    const paragraphs = [];
    const walk = node => {
      if (node.type === 'paragraph') paragraphs.push(node);
      else for (const element of node.children || []) walk(element);
    };
    walk(root);
    const sources = [...xml.getElementsByTagNameNS('*', 'p')].filter(p => !p.closest('txbxContent,del,moveFrom'));
    if (sources.length !== paragraphs.length) return;
    paragraphs.forEach((p, i) => {
      const originals = Array.from(sources[i].children).filter(c => c.localName === 'r');
      const runs = p.children.filter(c => c.type === 'run');
      if (originals.length !== runs.length) return;
      let depth = 0, instruction = '', result, valid, separated;
      runs.forEach((run, index) => {
        const source = originals[index];
        const marker = child(source, 'fldChar');
        const type = attr(marker, 'fldCharType');
        if (type === 'begin') {
          const lock = attr(marker, 'fldLock') || attr(marker, 'lock');
          valid = ++depth === 1 && (!lock || off(lock));
          instruction = '';
          separated = false;
          result = null;
        } else if (depth && type === 'end') {
          --depth;
          if (depth || !valid || !result) return;
          const parsed = field.exec(instruction);
          if (!parsed) return;
          const css = result.cssStyle ??= {};
          css['$data-office-folio'] = parsed[1].toUpperCase();
          if (parsed[2]) css['$data-office-format'] = parsed[2];
        } else if (depth === 1 && valid) {
          if (type === 'separate') separated = true;
          else if (!separated) {
            instruction += child(source, 'instrText')?.textContent ?? '';
            if (instruction.length > 128) valid = false;
          } else if (result || run.children.length !== 1 || !child(source, 't')) valid = false;
          else result = run;
        }
      });
    });
  }

  function number(value, format) {
    if (format === 'lowerRoman' || format === 'upperRoman' || /^roman$/i.test(format)) {
      if (value < 1 || value > 3999) return String(value);
      let label = '';
      for (const [n, symbol] of [[1000,'M'],[900,'CM'],[500,'D'],[400,'CD'],[100,'C'],[90,'XC'],
        [50,'L'],[40,'XL'],[10,'X'],[9,'IX'],[5,'V'],[4,'IV'],[1,'I']]) {
        while (value >= n) { label += symbol; value -= n; }
      }
      return format === 'lowerRoman' || format === 'roman' ? label.toLowerCase() : label;
    }
    if (format === 'lowerLetter' || format === 'upperLetter' || /^alphabetic$/i.test(format)) {
      if (value < 1 || value > 18278) return String(value);
      let label = '';
      while (value) {
        --value;
        label = String.fromCharCode(65 + value % 26) + label;
        value = Math.floor(value / 26);
      }
      return format === 'lowerLetter' || format === 'alphabetic' ? label.toLowerCase() : label;
    }
    if (!format || /^(?:arabic|decimal)$/i.test(format)) return String(value);
    return null; // Preserve unsupported regional numbering formats.
  }

  const sectionOf = page => Number(page.querySelector(':scope > article')?.dataset.officeSection || 0);
  function fillNumbers(pages, sections) {
    const counts = new Map();
    for (const page of pages) {
      const section = sectionOf(page);
      counts.set(section, (counts.get(section) || 0) + 1);
    }
    let previous, current = 0;
    for (const page of pages) {
      const section = sectionOf(page);
      const settings = sections[section]?.pageNumber;
      const start = settings?.start;
      current = previous !== section && Number.isInteger(start) && start >= 0 && start <= 999999 ?
        start : current + 1;
      previous = section;
      for (const item of page.querySelectorAll('[data-office-folio]')) {
        const name = item.dataset.officeFolio;
        const value = name === 'PAGE' ? current : name === 'NUMPAGES' ? pages.length : counts.get(section);
        const result = number(value, item.dataset.officeFormat || (name === 'PAGE' ? settings?.format : 'decimal'));
        if (result != null) item.textContent = result;
      }
    }
  }

  // Render missing odd, even and first-page variants once using the same
  // docx-preview instance. Its own relationship resolver must stay active so
  // an image rId is looked up relative to the header or footer it belongs to.
  function prepare(body, settings) {
    const flag = settings?.getElementsByTagNameNS('*', 'evenAndOddHeaders')[0];
    const alternate = flag && !off(attr(flag, 'val'));
    const sections = body.children.map(p => p.sectionProps).filter(Boolean);
    sections.push(body.props || {});
    let previous = {};
    for (const section of sections) {
      // A binary section can omit default header/footer distances. x2t
      // then leaves the attributes absent in pgMar. Treating an unset value
      // as the full body margin pushes the body down by the header height.
      // Keep all explicit values, including a zero-distance header.
      if (section.pageMargins) {
        section.pageMargins.header ??= '36pt';
        section.pageMargins.footer ??= '36pt';
      }
      for (const name of ['headerRefs', 'footerRefs']) {
        const refs = new Map((previous[name] || []).map(r => [r.type, r]));
        for (const ref of section[name] || []) refs.set(ref.type, ref);
        if (!alternate) refs.delete('even');
        if (refs.size || section[name]) section[name] = Array.from(refs.values());
      }
      previous = section;
    }
    const slots = new Map(), extra = [], plans = [];
    const put = (section, type) => {
      const header = section.headerRefs?.find(r => r.type === type);
      const footer = section.footerRefs?.find(r => r.type === type);
      if (!header && !footer) return null;
      const key = JSON.stringify([header?.id, footer?.id, section.pageMargins]);
      if (slots.has(key)) return slots.get(key);
      const index = extra.length;
      slots.set(key, index);
      extra.push({
        type: 'paragraph', children: [], cssStyle: { '$data-office-template': String(index) },
        sectionProps: { ...section, titlePage: false,
          headerRefs: header ? [{ ...header, type: 'default' }] : [],
          footerRefs: footer ? [{ ...footer, type: 'default' }] : [] }
      });
      return index;
    };
    for (const section of sections) {
      if (alternate || section.titlePage) {
        plans.push({ first: section.titlePage ? put(section, 'first') : undefined,
          even: alternate ? put(section, 'even') : undefined, odd: put(section, 'default') });
      } else plans.push(undefined);
    }
    // Bound the amount of extra DOM for documents with many unrelated sections.
    if (extra.length > 96) { extra.length = 0; plans.length = 0; }
    body.children.unshift(...extra);
    const templates = [];
    return {
      collect(root) {
        body.children.splice(0, extra.length);
        for (const item of root.querySelectorAll('[data-office-template]')) {
          const page = item.closest('section.docx');
          if (!page || page.querySelectorAll(':scope > article').length !== 1) continue;
          templates[Number(item.dataset.officeTemplate)] = page;
          page.remove();
        }
        if (templates.filter(Boolean).length !== extra.length) plans.length = 0;
        return templates.filter(Boolean);
      },
      place(pages, index) {
        const page = pages[index];
        const id = sectionOf(page);
        const plan = plans[id];
        if (!plan) return;
        const first = index === 0 || sectionOf(pages[index - 1]) !== id;
        const slot = first && plan.first !== undefined ? plan.first :
          index % 2 === 1 && plan.even !== undefined ? plan.even : plan.odd;
        const source = templates[slot];
        for (const tag of ['header', 'footer']) {
          page.querySelector(':scope > ' + tag)?.remove();
          const band = source?.querySelector(':scope > ' + tag);
          if (band) page[tag === 'header' ? 'prepend' : 'append'](band.cloneNode(true));
        }
      },
      number: pages => fillNumbers(pages, sections)
    };
  }

  window.officeWordMargins = { bindFields, prepare };
})();
