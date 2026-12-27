// Create all packages in memory so the regression suite needs no Office files.
window.runFontCases = async function runFontCases(select) {
  'use strict';
  const w = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main';
  const rel = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships';
  const pkg = 'http://schemas.openxmlformats.org/package/2006';
  const tests = [];
  const check = (name, passed, details) => tests.push({ name, passed: !!passed, details });
  const letters = 'abcdefghijklmnopqrstuvwxyz';
  const thai = 'ทดสอบแบบอักษรภาษาไทย';
  const paragraph = (face, value, { size = 24, line = 240, rule = 'auto', run = '', style = '' } = {}) =>
    '<w:p><w:pPr>' + style + '<w:spacing w:before="0" w:after="0" w:lineRule="' + rule + '" w:line="' + line + '"/>' +
    '</w:pPr><w:r><w:rPr>' + (face ? '<w:rFonts w:ascii="' + face + '" w:hAnsi="' + face + '" w:eastAsia="' + face + '"/>' : '') +
    '<w:sz w:val="' + size + '"/>' + run + '</w:rPr><w:t>' + value + '</w:t></w:r></w:p>';
  const table = (content, width = 10200) =>
    '<w:tbl><w:tblPr><w:tblW w:type="dxa" w:w="' + width + '"/><w:tblLayout w:type="fixed"/></w:tblPr>' +
    '<w:tblGrid><w:gridCol w:w="' + width + '"/></w:tblGrid><w:tr><w:tc><w:tcPr/>' +
    content + '</w:tc></w:tr></w:tbl>';
  async function render(body, control = 'compressPunctuation') {
    const archive = new JSZip();
    const link = (name, path) => '<Relationship Id="r' + name + '" Type="' + rel + '/' + name + '" Target="' + path + '"/>';
    const relations = items => '<Relationships xmlns="' + pkg + '/relationships">' + items + '</Relationships>';
    const part = (name, type) => '<Override PartName="/word/' + name + '.xml" ContentType="' +
      'application/vnd.openxmlformats-officedocument.wordprocessingml.' + type + '+xml"/>';
    archive.file('[Content_Types].xml', '<Types xmlns="' + pkg + '/content-types">' +
      '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>' +
      '<Default Extension="xml" ContentType="application/xml"/>' + part('document', 'document.main') +
      part('styles', 'styles') + part('settings', 'settings') + '</Types>');
    archive.file('_rels/.rels', relations(link('officeDocument', 'word/document.xml')));
    archive.file('word/_rels/document.xml.rels', relations(link('settings', 'settings.xml') + link('styles', 'styles.xml')));
    archive.file('word/settings.xml', '<w:settings xmlns:w="' + w + '"><w:characterSpacingControl w:val="' +
      control + '"/></w:settings>');
    archive.file('word/styles.xml', '<w:styles xmlns:w="' + w + '"><w:style w:type="paragraph" w:styleId="Inherited">' +
      '<w:name w:val="Inherited"/><w:rPr><w:rFonts w:ascii="Arial" w:hAnsi="Arial"/></w:rPr></w:style></w:styles>');
    archive.file('word/document.xml', '<w:document xmlns:w="' + w + '"><w:body>' + body +
      '<w:sectPr><w:pgSz w:w="11700" w:h="25200"/><w:pgMar w:top="480" w:bottom="480" w:left="480" w:right="480"/>' +
      '</w:sectPr></w:body></w:document>');
    const bytes = await archive.generateAsync({ type: 'uint8array' });
    const doc = await officeWord.load(bytes, await JSZip.loadAsync(bytes), true);
    document.getElementById('word').replaceChildren(doc.root);
    return doc.root;
  }

  select('android-sans');
  const roman = 'Times New Roman';
  const small = value => paragraph('Century', value, { size: 12 });
  const pair = '字）、字';
  const words = letters.match(/.{1,4}/g).join(' ');
  const inherited = document.head.appendChild(document.createElement('style'));
  // Supply an unrelated theme default beside an inherited, already resolved CSS stack.
  inherited.textContent = 'section.docx article td p:nth-of-type(6) {' +
    '--docx-minorHAnsi-font:"Times New Roman";font-family:Arial,sans-serif}section.docx article td p:nth-of-type(6)>span{font-family:inherit}';
  const runs = [
    paragraph(roman, letters), paragraph('Leelawadee', thai), paragraph(roman, '学校中文'),
    paragraph(roman, letters, { line: 330, rule: 'exact' }),
    paragraph(roman, letters, { run: '<w:spacing w:val="15"/>' }),
    paragraph('', letters, { style: '<w:pStyle w:val="Inherited"/>' }), small(pair),
    paragraph(roman, words), paragraph(roman, words, { run: '<w:spacing w:val="0"/>' })
  ];
  const root = await render(paragraph(roman, letters) + table(runs.join('')));
  const spans = [...root.querySelectorAll('article td p > span')];
  if (spans.length !== runs.length) throw Error('Missing generated table runs');
  const line = i => parseFloat(getComputedStyle(spans[i].closest('p')).lineHeight);
  const spacing = i => parseFloat(getComputedStyle(spans[i]).letterSpacing) || 0;
  const close = (n, target) => Math.abs(n - target) < .05;
  check('Android fixture uses SDK typefaces', getComputedStyle(spans[0]).fontFamily.includes('TestAndroidSans'));
  check('Latin table advances approach the original face', spacing(0) < 0 && spacing(0) >= -1.05 &&
    close(line(0), 18.4), [spacing(0), line(0)]);
  check('Thai table advances stay legible', spacing(1) < 0 && spacing(1) >= -1.05 &&
    line(1) >= 18.4 && line(1) < 20, [spacing(1), line(1)]);
  check('No Latin tracking on Han text', spacing(2) === 0, spacing(2));
  check('Exact line interval is preserved', close(line(3), 22), line(3));
  check('Author tracking opts out of fallback tracking', spacing(4) >= 0, spacing(4));
  check('Unrelated theme does not override inherited font', !spans[5].style.fontFamily &&
    getComputedStyle(spans[5]).getPropertyValue('--docx-minorHAnsi-font').includes(roman) &&
    spacing(5) === 0, [spans[5].style.fontFamily, spacing(5)]);
  inherited.remove();
  check('Outside text keeps original tracking', !root.querySelector('article > p > span').style.letterSpacing);
  const compressed = spans[6].querySelector('span');
  check('Small unkerned CJK pair closes only the empty gap', spans[6].textContent === pair &&
    parseFloat(compressed?.style.letterSpacing) < 0 && parseFloat(compressed.style.letterSpacing) >= -.5,
    compressed?.style.letterSpacing);

  // Size the second cell between the original and adjusted line widths.
  const width = i => spans[i].getBoundingClientRect().width;
  const inset = spans[7].closest('td').getBoundingClientRect().width - spans[7].closest('p').getBoundingClientRect().width;
  const narrow = await render(table(runs.slice(-2).join(''), Math.round(15 * (inset + (width(7) + width(8)) / 2))));
  const lines = [...narrow.querySelectorAll('article td p > span')].map(s =>
    new Set([...s.getClientRects()].filter(r => r.width).map(r => r.top)).size);
  check('Avoid an extra line while retaining explicit author spacing', lines[0] === 1 && lines[1] === 2, lines);
  const normal = await render(table(small(pair)), 'doNotCompress');
  check('Document can disable mark compression', !normal.querySelector('article td p > span > span'));
  const stress = '字）、'.repeat(4097);
  const limited = await render(table(small(stress)));
  const count = limited.querySelectorAll('article td p > span > span').length;
  check('Keep the first 4096 changes and preserve source text', count === 4096 &&
    [...limited.querySelectorAll('article td p')].map(p => p.textContent).join('') === stress, count);
  limited.remove();
  return tests;
};
