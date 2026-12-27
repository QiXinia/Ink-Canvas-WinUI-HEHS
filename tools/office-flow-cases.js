// Browser-only DOCX stress cases. No user files are read or packaged by the clients.
(async () => {
  'use strict';
  const { api, assert, check, receive, report } = drawingChecks;
  const labels = (start, count) => Array.from({ length: count }, (_, i) => 'Unit' + String(i + start).padStart(3, '0'));
  const p = (text, props = '') => '<w:p><w:pPr><w:spacing w:before="0" w:after="0" w:line="240" w:lineRule="exact"/>' +
    '<w:snapToGrid w:val="0"/><w:widowControl w:val="0"/>' + props +
    '</w:pPr><w:r><w:rPr><w:sz w:val="18"/></w:rPr><w:t>' + text + '</w:t></w:r></w:p>';
  const many = (start, count) => labels(start, count).map(value => p(value)).join('');
  const cell = (xml, properties = '') => '<w:tc><w:tcPr>' + properties + '</w:tcPr>' + xml + '</w:tc>';
  const row = (cells, properties = '') => '<w:tr><w:trPr>' + properties + '</w:trPr>' + cells + '</w:tr>';
  const table = (widths, rows) => '<w:tbl><w:tblPr><w:tblW w:type="auto" w:w="0"/><w:tblLayout w:type="fixed"/>' +
    '<w:tblBorders>' + ['top', 'right', 'bottom', 'left', 'insideV', 'insideH'].map(key =>
      '<w:' + key + ' w:val="single" w:color="2266BB" w:sz="8"/>').join('') +
    '</w:tblBorders></w:tblPr><w:tblGrid>' + widths.map(width => '<w:gridCol w:w="' + width + '"/>').join('') +
    '</w:tblGrid>' + rows + '</w:tbl>';
  const repeat = '<w:tblHeader/>';
  const noSplit = '<w:cantSplit/>';
  const merge = open => '<w:vMerge w:val="' + (open ? 'restart' : 'continue') + '"/>';
  const span = '<w:gridSpan w:val="2"/>';

  async function load(content, footnotes = [], { styles = '', grid = '', footer = '', compat = '', list = false } = {}) {
    const fixture = await fetch(footnotes.length ? 'office/word-footnote.docx' : list ? 'office/word-list.docx' : 'office/word-basic.docx');
    assert(fixture.ok, 'Generate the Word fixtures first');
    const zip = await JSZip.loadAsync(await fixture.arrayBuffer());
    const rel = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships';
    if (footer) {
      const path = 'word/_rels/document.xml.rels';
      const relations = await zip.file(path).async('string');
      zip.file(path, relations.replace('</Relationships>', '<Relationship Id="rFooter" Type="' +
        rel + '/footer" Target="footer1.xml"/></Relationships>'));
      const types = await zip.file('[Content_Types].xml').async('string');
      zip.file('[Content_Types].xml', types.replace('</Types>', '<Override PartName="/word/footer1.xml" ' +
        'ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.footer+xml"/></Types>'));
      zip.file('word/footer1.xml', '<w:ftr xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">' +
        footer + '</w:ftr>');
    }
    zip.file('word/document.xml', '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>' +
      '<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>' + content +
      '<w:sectPr>' + (footer ? '<w:footerReference xmlns:r="' + rel + '" w:type="default" r:id="rFooter"/>' : '') +
      '<w:pgSz w:w="6000" w:h="4650"/><w:pgMar w:top="360" w:left="360" w:right="360" w:bottom="360"' +
      (footer ? ' w:footer="360"' : '') + '/>' +
      grid + '</w:sectPr></w:body></w:document>');
    if (compat) zip.file('word/settings.xml', '<w:settings xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">' +
      '<w:compat>' + compat + '</w:compat></w:settings>');
    if (styles) zip.file('word/styles.xml', '<w:styles xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">' +
      styles + '</w:styles>');
    if (footnotes.length) {
      zip.file('word/footnotes.xml', '<?xml version="1.0" encoding="UTF-8"?>' +
        '<w:footnotes xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">' +
        footnotes.map(id => '<w:footnote w:id="' + id + '"><w:p><w:r><w:footnoteRef/></w:r><w:r><w:t> Source' +
          id + '</w:t></w:r></w:p></w:footnote>').join('') + '</w:footnotes>');
    }
    const data = await zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE' });
    assert(api.begin(data.length), 'Stage DOCX');
    for (let i = 0; i < data.length; i += 16384)
      assert(api.append(btoa(String.fromCharCode(...data.subarray(i, i + 16384)))), 'Transfer DOCX');
    const [count] = await receive(api.open('docx', 0));
    api.commit();
    const pages = [...document.querySelectorAll('#word section.docx')];
    assert(count > 0 && count === pages.length && count <= 20, 'Incorrect page count ' + count);
    const text = [];
    for (const [i, page] of pages.entries()) {
      const box = page.getBoundingClientRect();
      const max = parseFloat(getComputedStyle(page).minHeight);
      assert(box.height <= max + 3, 'Page ' + (i + 1) + ' overflows by ' + (box.height - max));
      for (const t of page.querySelectorAll('article table')) {
        const bounds = t.getBoundingClientRect();
        assert(bounds.left >= box.left && bounds.right <= box.right + 1, 'Horizontal overflow');
      }
      text.push((await receive(api.textPage(i))).join(' '));
    }
    return { count, pages, text };
  }
  function exact(result, size) {
    const actual = result.text.join(' ').match(/Unit\d{3}/g) ?? [];
    assert(actual.join(',') === labels(0, size).join(','), 'Lost, reordered or duplicated data ' + actual);
    const blank = result.text.findIndex(s => !s.trim());
    assert(blank === -1, 'Blank continuation at page ' + (blank + 1));
  }

  await check('Word paginates inside a tall row with a fixed-width nested table', async () => {
    const nested = table([900, 1050, 900, 1300],
      row(cell(p('Repeated heading'), span) + cell(p('Value'), span), repeat) +
      labels(4, 47).map((token, i) => row(cell(p(token), span) + cell(p('Value ' + i), span))).join(''));
    const result = await load(table([4700], row(cell(many(0, 4) + nested + many(51, 7)))));
    assert(result.count >= 4, 'Nested table was clipped');
    exact(result, 58);
    const widths = [];
    for (const [i, page] of result.pages.entries()) {
      const grid = page.querySelector('td table');
      if (!grid) continue;
      assert(result.text[i].includes('Repeated heading'), 'Missing repeated nested heading');
      assert(grid.rows.length > 1, 'Stranded heading');
      const width = grid.rows[1].cells[0].getBoundingClientRect().width;
      assert(Math.abs(width - 130) < 3, 'Lost grid widths ' + width);
      widths.push(width);
    }
    assert(widths.length >= 3, 'Expected at least three nested fragments');
    const hits = await receive(api.findText('Unit048', 0, result.count));
    assert(hits.length === 1 && result.text[hits[0][0]].includes('Unit048'), 'Search result on wrong page');
  });

  await check('Word respects cantSplit and its explicit off value', async () => {
    for (const allow of [false, true]) {
      const result = await load(many(0, 10) + table([4700], row(cell(many(10, 10)),
        allow ? '<w:cantSplit w:val="off"/>' : noSplit)));
      assert(result.count === 2, 'Expected two pages');
      exact(result, 20);
      assert(result.text[0].includes('Unit010') === allow, 'Incorrect first line of row on first page');
    }
  });

  await check('An indivisible row taller than a full page makes forward progress', async () => {
    const result = await load(table([4850], row(cell(many(0, 63)), noSplit)));
    assert(result.count > 3, 'Tall row was clipped');
    exact(result, 63);
  });

  await check('A long paragraph preserves its runs across repeated row splits', async () => {
    const result = await load(table([4820], row(cell(p(labels(0, 320).join(' '))))));
    assert(result.count >= 3, 'Paragraph was clipped');
    exact(result, 320);
  });

  await check('Vertical merge and colspan resume on every page with the original label only once', async () => {
    const rows = labels(0, 52).map((s, i) => row(
      cell(p('A')) + cell(p(i ? '' : 'GroupLabel'), span + merge(i === 0) + '<w:vAlign w:val="center"/>') +
      cell(p(s)), noSplit)).join('');
    const result = await load(table([650, 800, 850, 2380], row(cell(p('Left')) + cell(p('Group'), span) +
      cell(p('Heading')), repeat) + rows));
    exact(result, 52);
    assert(result.text.join(' ').split('GroupLabel').length === 2, 'Merge label was lost or repeated');
    for (const page of result.pages) {
      const { rows } = page.querySelector('table');
      assert(rows.length > 1 && rows[0].innerText.includes('Heading'), 'Missing header or body');
      const cell = rows[1].cells[1];
      assert(cell.colSpan === 2 && cell.rowSpan === rows.length - 1 &&
        getComputedStyle(cell).display !== 'none', 'Missing visual continuation of vertical merge');
      const edge = rows[0].cells[2].getBoundingClientRect().left;
      for (const r of [...rows].slice(1)) {
        assert(Math.abs(r.cells[2].getBoundingClientRect().left - edge) < 1, 'Continuation column moved');
      }
    }
  });

  await check('A vertical merge crossing a split row stays aligned', async () => {
    const merged = row(cell(p('Label'), merge(true)) + cell(many(0, 5))) +
      row(cell(p(''), merge(false)) + cell(many(5, 39))) +
      row(cell(p(''), merge(false)) + cell(many(44, 2)));
    const result = await load(table([1300, 3500], merged));
    exact(result, 46);
    for (const page of result.pages) {
      const rows = page.querySelector('table').rows;
      const cell = rows[0].cells[0];
      assert(cell.rowSpan === rows.length && cell.offsetWidth > 80, 'Lost merge at row-level cut');
    }
  });

  await check('A row observes its authored minimum and exact height before starting', async () => {
    for (const [rule, height, move] of [['atLeast', 1950, true], ['atLeast', 720, false], ['exact', 720, true]]) {
      const result = await load(many(0, 10) + table([4600], row(cell(many(10, 12)),
        '<w:trHeight w:val="' + height + '" w:hRule="' + rule + '"/>')));
      exact(result, 22);
      assert(result.text[0].includes('Unit010') !== move, 'Row height ignored for ' + rule + ' ' + height);
    }
  });

  await check('An upright merged label and its rows stay together when they fit a fresh page', async () => {
    for (const mode of ['tbRlV', 'tbLrV']) {
      const group = row(cell(p('竖排合并标题栏'), '<w:textDirection w:val="' + mode + '"/>' + merge(true)) +
        cell(many(11, 4))) + row(cell(p(''), merge(false)) + cell(many(15, 3)));
      const result = await load(table([900, 3900], row(cell(many(0, 11), span)) + group));
      exact(result, 18);
      assert(result.count === 2 && !result.text[0].includes('Unit011'), 'Label isolated from group');
      const label = result.pages[1].querySelector('td');
      assert(label.rowSpan === 2 && getComputedStyle(label).writingMode ===
        (mode === 'tbRlV' ? 'vertical-rl' : 'vertical-lr'), 'Missing vertical merge');
      const bounds = label.querySelector('span').getBoundingClientRect();
      assert(bounds.height > bounds.width * 3, 'Label lost vertical layout');
    }
  });

  await check('A multi-row heading repeats as a complete group without stranded header pages', async () => {
    const heading = row(cell(p('Section heading')), repeat) + row(cell(p('Column heading')), repeat);
    const result = await load(many(0, 15) + table([4400], heading +
      labels(15, 38).map(s => row(cell(p(s)), noSplit)).join('')));
    exact(result, 53);
    assert(result.count >= 4, 'Expected a multi-page table');
    for (const page of result.pages) {
      const t = page.querySelector('table');
      if (!t) continue;
      assert(t.rows.length > 2 && t.rows[0].innerText.includes('Section heading') &&
        t.rows[1].innerText.includes('Column heading'), 'Missing or stranded repeat group');
    }
  });

  await check('An upright label exceeding a full sheet still paginates completely', async () => {
    const chars = '竖向的超长说明文字跨越页边界仍然需要连续排版'.repeat(3);
    const result = await load(table([900, 3900], row(
      cell(p(chars), '<w:textDirection w:val="tbRlV"/>') + cell(p('Identifier')))));
    assert(result.count >= 3, 'Long vertical text was clipped');
    const actual = result.pages.map(page => page.querySelector('td').textContent).join('');
    assert(actual === chars, 'Vertical text was lost or duplicated');
  });

  await check('A merged cell with more than a page of paragraphs splits even when its neighbors are short', async () => {
    const content = row(cell(many(0, 56), merge(true)) + cell(p('start'))) +
      row(cell(p(''), merge(false)) + cell(p('end')));
    const result = await load(table([3500, 1300], content));
    exact(result, 56);
    assert(result.count >= 4, 'Long merged content was clipped');
    assert(result.text.join(' ').split('start').length === 2 &&
      result.text.join(' ').split('end').length === 2, 'Neighboring cell was dropped or repeated');
  });

  await check('A nested fixed-width grid cannot expand beyond its outer cell', async () => {
    const nested = table([3800, 3800], row(cell(p('Left')) + cell(p('Right'))));
    const result = await load(table([2650, 2200], row(cell(nested + p('')) + cell(p('Value')))));
    const outer = result.pages[0].querySelector('td');
    const box = outer.getBoundingClientRect();
    const grid = outer.querySelector('table').getBoundingClientRect();
    assert(grid.left >= box.left && grid.right <= box.right + 1, 'Nested grid crossed an outer border');
  });

  await check('Trailing blank lines after a table collapse only when they have no visible decoration', async () => {
    const full = table([4700], row(cell(many(0, 16))));
    const empty = await load(full + p(''));
    assert(empty.count === 1, 'Unpainted paragraph left a blank sheet');
    for (const style of ['<w:pBdr><w:top w:val="single" w:sz="12" w:color="FF2200"/></w:pBdr>',
      '<w:shd w:val="clear" w:fill="FF2200"/>']) {
      const result = await load(full + p('', style));
      const box = result.pages.at(-1).querySelector('article > p:last-child');
      assert(box?.offsetHeight > 0, 'Hidden border or shading');
    }
  });

  await check('Footnotes inside a split table follow their markers and reserve paragraph margins', async () => {
    for (const refs of [[35], [5, 7, 33, 54]]) {
      const tokens = labels(0, 63);
      const content = tokens.map((token, i) => refs.includes(i) ?
        p(token).replace('</w:p>', '<w:r><w:footnoteReference w:id="' + i + '"/></w:r></w:p>') : p(token));
      const result = await load(table([4700], row(cell(content.join('')))), refs);
      exact(result, tokens.length);
      for (const [i, page] of result.pages.entries()) {
        const expected = refs.filter(n => result.text[i].includes(tokens[n]));
        const items = page.querySelectorAll(':scope > ol > li');
        assert(items.length === expected.length, 'Footnote count on page ' + (i + 1));
        expected.forEach((id, j) => assert(items[j].textContent.includes('Source' + id),
          'Footnote ' + id + ' was separated from its marker'));
      }
    }
  });

  await check('Cancellation of a staged table leaves the previous document in place', async () => {
    const result = await load(table([4700], row(cell(many(0, 25)))));
    exact(result, 25);
    const data = await receive(api.wordFile());
    const raw = atob(data);
    assert(api.begin(raw.length), 'Stage a second document');
    assert(api.append(data), 'Append DOCX');
    await receive(api.open('docx', 0));
    api.discard();
    for (const [i, text] of result.text.entries())
      assert((await receive(api.textPage(i))).join(' ') === text, 'Canceled table changed the active document');
  });

  // Use XML style definitions here so that direct run formatting cannot mask inheritance bugs.
  const base = '<w:style w:type="paragraph" w:styleId="Base" w:default="1">' +
    '<w:rPr><w:rFonts w:ascii="Arial" w:hAnsi="Arial"/><w:sz w:val="24"/></w:rPr></w:style>';
  const paragraph = (id, text, direct = '') => '<w:p><w:pPr>' +
    (id ? '<w:pStyle w:val="' + id + '"/>' : '') + direct + '</w:pPr><w:r><w:t>' + text + '</w:t></w:r></w:p>';
  const close = (actual, expected, message) =>
    assert(Math.abs(parseFloat(actual) - expected) < 0.1, message + ' expected ' + expected + ', got ' + actual);

  await check('A same-type style link cannot replace a heading with the default paragraph', async () => {
    const styles = base + '<w:style w:type="paragraph" w:styleId="Title">' +
      '<w:basedOn w:val="Base"/><w:link w:val="Base"/><w:pPr><w:spacing w:before="180" w:after="120"/></w:pPr>' +
      '<w:rPr><w:b/><w:sz w:val="36"/></w:rPr></w:style>';
    const result = await load(paragraph('Title', 'Heading') + paragraph('', 'Body'), [], { styles });
    const [heading, body] = result.pages[0].querySelectorAll('article > p');
    close(getComputedStyle(heading.querySelector('span')).fontSize, 24, 'Heading size');
    close(getComputedStyle(heading).marginBottom, 8, 'Heading spacing');
    close(getComputedStyle(body.querySelector('span')).fontSize, 16, 'Body size');
  });

  await check('Table paragraphs keep inherited fonts and their own spacing precedence', async () => {
    const styles = base + '<w:style w:type="paragraph" w:styleId="Compact"><w:basedOn w:val="Base"/>' +
      '<w:pPr><w:spacing w:before="30" w:after="45"/></w:pPr></w:style>' +
      '<w:style w:type="table" w:styleId="Roomy"><w:pPr><w:spacing w:before="150" w:after="150"/></w:pPr></w:style>';
    const body = table([4700], row(cell(paragraph('', 'Default') + paragraph('Compact', 'Short') +
      paragraph('Compact', 'Custom', '<w:spacing w:before="120" w:after="150"/>'))))
      .replace('<w:tblPr>', '<w:tblPr><w:tblStyle w:val="Roomy"/>');
    const result = await load(body, [], { styles });
    const [normal, compact, direct] = result.pages[0].querySelectorAll('td > p');
    assert(getComputedStyle(normal.querySelector('span')).fontFamily.includes('Arial'), 'Anonymous cell lost its font');
    close(getComputedStyle(normal).lineHeight, 18.4, 'Single Latin line');
    close(getComputedStyle(normal).marginTop, 10, 'Table spacing');
    close(getComputedStyle(compact).marginTop, 2, 'Named spacing before');
    close(getComputedStyle(compact).marginBottom, 3, 'Named spacing after');
    close(getComputedStyle(direct).marginTop, 8, 'Direct spacing');
  });

  await check('Trailing soft breaks leave a final logical line without adding searchable characters', async () => {
    const result = await load(p('Alpha</w:t><w:br/><w:br/><w:t>') + p('Beta</w:t><w:br/><w:t>Gamma'));
    const [trailing, middle] = result.pages[0].querySelectorAll('article > p');
    close(trailing.getBoundingClientRect().height, 48, 'Two trailing breaks');
    close(middle.getBoundingClientRect().height, 32, 'A break inside a paragraph');
    assert(trailing.textContent === 'Alpha', 'Paragraph mark leaked into search');
  });

  await check('Overriding just the East Asian face preserves Latin defaults and explicit fonts', async () => {
    const styles = '<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii="Times New Roman" w:hAnsi="Times New Roman"/>' +
      '</w:rPr></w:rPrDefault></w:docDefaults>' + base.replace('w:ascii="Arial" w:hAnsi="Arial"', 'w:eastAsia="Malgun Gothic"');
    const result = await load(paragraph('', 'Résumé') +
      '<w:p><w:r><w:rPr><w:rFonts w:ascii="Arial"/></w:rPr><w:t>Direct</w:t></w:r></w:p>', [], { styles });
    const [latin, direct] = result.pages[0].querySelectorAll('article > p > span');
    assert(getComputedStyle(latin).fontFamily.startsWith('"Times New Roman"'), 'Latin text used the CJK font');
    assert(getComputedStyle(direct).fontFamily.includes('Arial'), 'Lost explicit run font');
  });

  await check('Changing only paragraph gaps retains default and named line spacing', async () => {
    const styles = '<w:docDefaults><w:pPrDefault><w:pPr><w:spacing w:line="345" w:lineRule="atLeast"/>' +
      '</w:pPr></w:pPrDefault></w:docDefaults>' + base +
      '<w:style w:type="paragraph" w:styleId="Fixed"><w:basedOn w:val="Base"/><w:pPr>' +
      '<w:spacing w:line="315" w:lineRule="exact"/></w:pPr></w:style>';
    const result = await load(paragraph('', 'Default', '<w:spacing w:after="90"/>') +
      paragraph('Fixed', 'Named', '<w:spacing w:before="75"/>') +
      paragraph('Fixed', 'Direct', '<w:spacing w:line="405" w:lineRule="exact"/>'), [], { styles });
    const [normal, named, direct] = result.pages[0].querySelectorAll('article > p');
    close(getComputedStyle(normal).lineHeight, 23, 'Default minimum at a smaller font');
    close(getComputedStyle(normal).marginBottom, 6, 'Direct paragraph gap');
    close(getComputedStyle(named).lineHeight, 21, 'Inherited exact line height');
    close(getComputedStyle(direct).lineHeight, 27, 'Direct exact line height');
  });

  await check('Contextual spacing applies only on matching sides of adjacent paragraphs', async () => {
    const styles = base + '<w:style w:type="paragraph" w:styleId="Item"><w:basedOn w:val="Base"/>' +
      '<w:pPr><w:spacing w:before="120" w:after="90"/><w:contextualSpacing/></w:pPr></w:style>';
    const result = await load(paragraph('Item', 'First') + paragraph('Item', 'Second') +
      paragraph('Item', 'Override', '<w:contextualSpacing w:val="0"/>') + paragraph('Base', 'End'), [], { styles });
    const [first, second, override] = result.pages[0].querySelectorAll('article > p');
    close(getComputedStyle(first).marginTop, 8, 'Leading space');
    close(getComputedStyle(first).marginBottom, 0, 'First trailing space');
    close(getComputedStyle(second).marginTop, 0, 'Second leading space');
    close(getComputedStyle(override).marginTop, 8, 'Opt-out before');
    close(getComputedStyle(override).marginBottom, 6, 'Opt-out after');
  });

  await check('Legacy text-aligned auto grids retain cell padding and prefixed border colors', async () => {
    const border = '<w:tcBorders><w:left w:val="single" w:color="#2266BB" w:sz="6"/></w:tcBorders>';
    const grid = width => table([width, width], row(cell(p('Start'), border) + cell(p('End'))))
      .replace('<w:tblLayout w:type="fixed"/>', '<w:tblInd w:type="dxa" w:w="0"/><w:tblLayout w:type="auto"/>' +
        '<w:tblCellMar><w:left w:type="dxa" w:w="108"/><w:right w:type="dxa" w:w="108"/></w:tblCellMar>');
    const result = await load(grid(2748) + p('Break') + grid(2400));
    const article = result.pages[0].querySelector('article');
    const [wide, narrow] = article.querySelectorAll('table');
    const left = article.getBoundingClientRect().left;
    const cellStyle = getComputedStyle(wide.rows[0].cells[0]);
    assert(cellStyle.borderLeftColor === 'rgb(34, 102, 187)' && parseFloat(cellStyle.borderLeftWidth) > 0,
      'Prefixed color removed the border');
    assert(Math.abs(wide.querySelector('p').getBoundingClientRect().left - left) <= 1, 'Text edge shifted');
    assert(Math.abs(narrow.getBoundingClientRect().left - left) <= 1, 'Narrow auto grid shifted');
  });

  await check('Inline page breaks retain paragraph spacing only before the first fragment', async () => {
    const result = await load(paragraph('Base', 'Before</w:t><w:br w:type="page"/><w:t>After',
      '<w:spacing w:before="150"/>'), [], { styles: base });
    assert(result.count === 2 && result.text[0].includes('Before') && result.text[1].includes('After'), 'Page break');
    close(getComputedStyle(result.pages[0].querySelector('article > p')).marginTop, 10, 'First fragment spacing');
    close(getComputedStyle(result.pages[1].querySelector('article > p')).marginTop, 0, 'Second fragment spacing');
  });

  await check('Nested fixed rows keep the authored height and retain their labels for text search', async () => {
    const narrow = cell(p('図書館敷地') + p('') + p(''), '<w:noWrap/><w:hideMark/>');
    const measure = cell(p('One Two Three Four Five'));
    const entries = row(narrow + measure, '<w:trHeight w:hRule="exact" w:val="330"/>');
    const result = await load(table([4600], row(cell(table([930, 1000], entries.repeat(8)) + p('End')))));
    assert(result.count === 1, 'Hidden paragraph marks expanded the table');
    const rows = result.pages[0].querySelector('table table').rows;
    assert(rows.length === 8 && [...rows].every(r => Math.abs(r.getBoundingClientRect().height - 22) < 1),
      'Exact height for a nested row');
    assert(result.text.join('').split('図書館敷地').length === 9 && result.text[0].includes('End'), 'Lost row labels');
  });

  await check('A tab contributes width without inheriting the normal font minimum height', async () => {
    const result = await load(paragraph('Base', 'One</w:t><w:tab/><w:t>Two') + paragraph('Base', 'Next'), [],
      { styles: base });
    const [a, b] = result.pages[0].querySelectorAll('article > p');
    const tab = a.querySelector('[data-office-tab]').getBoundingClientRect();
    assert(tab.width > 1 && tab.height < 1, 'Tab added a font-sized box');
    assert(Math.abs(a.offsetHeight - b.offsetHeight) <= 1, 'Tab increased line height');
  });

  await check('A blank paragraph uses its declared typeface and point size between text rows', async () => {
    const result = await load(paragraph('Base', 'A') + paragraph('Base', '') + paragraph('Base', 'B'), [],
      { styles: base });
    const [a, empty] = result.pages[0].querySelectorAll('article > p');
    assert(Math.abs(a.offsetHeight - empty.offsetHeight) <= 1, 'Blank line used browser minimum');
  });

  await check('Legacy forms can disable the tab stop supplied by their hanging indent', async () => {
    for (const disabled of [false, true]) {
      const result = await load(paragraph('Base', 'A</w:t><w:tab/><w:t>Row',
        '<w:ind w:left="2160" w:hanging="2160"/>'), [],
        { styles: base, compat: '<w:noTabHangInd w:val="' + Number(disabled) + '"/>' });
      const page = result.pages[0], tab = page.querySelector('[data-office-tab]');
      const end = tab.getBoundingClientRect().right - page.getBoundingClientRect().left - 24;
      assert(Math.abs(end - (disabled ? 48 : 144)) < 1, 'Hanging indent tab stop at ' + end);
    }
  });

  await check('Only uniform raised runs drop the redundant browser descender', async () => {
    const raised = '<w:r><w:rPr><w:position w:val="8"/></w:rPr><w:t>Shift</w:t></w:r>';
    const mixed = '<w:r><w:t>Baseline</w:t></w:r>';
    const result = await load('<w:p>' + raised + raised + '</w:p><w:p>' + mixed + raised + '</w:p>', [],
      { styles: base });
    const [a, b] = result.pages[0].querySelectorAll('article > p');
    assert(a.offsetHeight > 16 && b.offsetHeight > a.offsetHeight, 'Redundant strut or lost mixed baseline');
    assert(parseFloat(getComputedStyle(a.firstElementChild).fontSize) >= 15.9, 'Shifted run font size changed');
    assert(a.getBoundingClientRect().bottom <= b.getBoundingClientRect().top + .1, 'Overlapping lines');
  });

  await check('Fixed-pitch CJK grid spacing respects the normal cell size and proportional opt-out', async () => {
    const run = font => '<w:p><w:r><w:rPr><w:rFonts w:ascii="' + font + '" w:eastAsia="' + font +
      '"/><w:sz w:val="22"/></w:rPr><w:t>書式欄</w:t></w:r></w:p>';
    const result = await load(run('ＭＳ 明朝') + run('ＭＳ Ｐ明朝'), [], { styles: base,
      compat: '<w:balanceSingleByteDoubleByteWidth/>',
      grid: '<w:docGrid w:type="linesAndChars" w:linePitch="360" w:charSpace="3072"/>' });
    const [fixed, proportional] = result.pages[0].querySelectorAll('article > p span');
    close(getComputedStyle(fixed).letterSpacing, 1 + 4 / 3, 'Monospace tracking');
    close(getComputedStyle(proportional).letterSpacing, 1, 'Proportional tracking');
  });

  await check('Word 97 proportional grid fallback respects direct grid alignment and large runs', async () => {
    const block = (size, grid = '') => '<w:p><w:pPr><w:pStyle w:val="Base"/>' + grid +
      '</w:pPr><w:r><w:rPr><w:rFonts w:ascii="MS PGothic" w:eastAsia="MS PGothic"/>' +
      '<w:sz w:val="' + size + '"/></w:rPr><w:t>名前</w:t></w:r></w:p>';
    const xml = block(18) + block(18, '<w:snapToGrid/>') + block(36);
    for (const old of [true, false]) {
      const result = await load(xml, [], { styles: base,
        grid: '<w:docGrid w:type="linesAndChars" w:linePitch="330" w:charSpace="1536"/>',
        compat: '<w:balanceSingleByteDoubleByteWidth/><w:useWord97LineBreakRules w:val="' + Number(old) + '"/>' });
      const [small, forced, tall] = result.pages[0].querySelectorAll('article > p');
      close(small.getBoundingClientRect().height, old ? 15.6 : 22, 'Small proportional line');
      close(forced.getBoundingClientRect().height, 22, 'Explicit grid opt-in');
      close(tall.getBoundingClientRect().height, 44, 'Large type');
    }
  });

  await check('Dense East Asian grids use the declared native run face and retain oversized lines', async () => {
    for (const face of ['ＭＳ 明朝', 'MS PGothic', '宋体']) {
      const styles = base.replace('w:hAnsi="Arial"', 'w:hAnsi="Arial" w:eastAsia="' + face + '"');
      const run = '<w:p><w:r><w:rPr><w:rFonts w:ascii="Arial" w:eastAsia="' + face + '"/>' +
        '<w:sz w:val="36"/></w:rPr><w:t>記入欄</w:t></w:r></w:p>';
      const result = await load(paragraph('Base', '漢字とかな') + run, [],
        { styles, grid: '<w:docGrid w:type="linesAndChars" w:linePitch="330"/>' });
      const [normal, large] = result.pages[0].querySelectorAll('article > p');
      close(normal.getBoundingClientRect().height, 22, 'Single grid step');
      close(large.getBoundingClientRect().height, 44, 'Large grid step');
    }
  });

  await check('Top spacing uses only the first line gap and cannot clip the final glyphs', async () => {
    const text = labels(0, 8).map(value => paragraph('Base', value,
      '<w:spacing w:before="0" w:after="0" w:line="510" w:lineRule="exact"/>')).join('');
    for (const enabled of [false, true]) {
      const result = await load(text, [], { styles: base,
        compat: '<w:suppressTopSpacing w:val="' + (enabled ? '1' : '0') + '"/>' });
      exact(result, 8);
      assert(result.count === (enabled ? 1 : 2), 'Wrong line spacing at page boundary ' + enabled);
      const page = result.pages[0], bounds = page.getBoundingClientRect();
      const rows = page.querySelectorAll('article > p');
      const range = document.createRange();
      range.selectNodeContents(rows[0]);
      const top = range.getBoundingClientRect().top - bounds.top;
      assert(top > 22 && top < (enabled ? 26 : 35), 'First line outside margin ' + top);
      range.selectNodeContents(rows[rows.length - 1]);
      assert(range.getBoundingClientRect().bottom <= bounds.bottom - 23, 'Last line clipped');
      close(getComputedStyle(rows[1]).marginTop, 0, 'Following line margin');
    }
  });

  await check('Numbered paragraphs keep one label and first-line indent across cached and authored breaks', async () => {
    const list = '<w:numPr><w:ilvl w:val="0"/><w:numId w:val="1"/></w:numPr><w:ind w:firstLine="360"/>';
    for (const br of ['<w:lastRenderedPageBreak/>', '<w:br w:type="page"/>']) {
      const result = await load(paragraph('', 'North</w:t>' + br + '<w:t>South', list) +
        paragraph('', 'West', list), [], { styles: base, list: true });
      assert(result.count === 2, 'Lost break');
      const [a, b, c] = result.pages.flatMap(page => [...page.querySelectorAll('article > p')]);
      assert(a.textContent.trim().startsWith('1.') && b.textContent.trim() === 'South' &&
        c.textContent.trim().startsWith('2.'), 'Repeated list label ' + result.text);
      close(getComputedStyle(b).textIndent, 0, 'Continuation first-line indent');
    }
  });

  await check('An empty grid paragraph occupies one full grid pitch unless explicitly disabled', async () => {
    const result = await load(paragraph('Base', '') + paragraph('Base', '', '<w:snapToGrid w:val="0"/>') +
      paragraph('Base', 'End'), [], { styles: base, grid: '<w:docGrid w:type="lines" w:linePitch="420"/>' });
    const [on, off] = result.pages[0].querySelectorAll('article > p');
    close(on.getBoundingClientRect().height, 28, 'Empty grid line');
    assert(off.getBoundingClientRect().height < 28, 'Explicit snapToGrid opt-out ignored');
  });

  await check('Trailing spacing respects the footer and can collapse on a footerless page', async () => {
    for (const footer of ['', p('Footer')]) {
      const before = footer ? 14 : 15;
      const [target, next] = labels(before, 2);
      const spaced = p(target).replace('w:after="0"', 'w:after="180"');
      const result = await load(many(0, before) + spaced + p(next), [], { footer });
      exact(result, before + 2);
      assert(result.count === 2 && result.text[footer ? 1 : 0].includes(target), 'Wrong paragraph at page edge');
      if (footer) assert(result.pages[0].querySelector('footer')?.textContent === 'Footer', 'Missing footer');
    }
  });

  await check('A repeated table heading keeps the final record with its row label when it fits', async () => {
    const cases = [
      { first: true, together: true },
      { first: true, permission: '<w:cantSplit w:val="0"/>' },
      { first: false },
      { first: true, label: '' },
      { first: true, count: 24 }
    ];
    for (const { first, permission = '', label = 'Record', count = 12, together = false } of cases) {
      const content = table([1200, 3500], row(cell(p('Key')) + cell(p('Body')), repeat) +
        row(cell(p('Previous')) + cell(many(0, 6))) + row(cell(p(label)) + cell(many(6, count)), permission))
        .replace('<w:tblPr>', '<w:tblPr><w:tblLook w:firstColumn="' + Number(first) + '"/>');
      const result = await load(content);
      exact(result, count + 6);
      assert(result.text[0].includes('Unit006') !== together, 'Wrong boundary for final row');
      if (together) assert(result.text[1].includes(label), 'The final record lost its label');
    }
  });

  await fetch('report', { method: 'POST', body: JSON.stringify(report) });
})();
