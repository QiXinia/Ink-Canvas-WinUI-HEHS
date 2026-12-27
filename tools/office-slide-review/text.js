// In-memory DOM and drawing-model checks, independent of any publisher's documents.
window.checkSlideText = async checks => {
  const shape = (id, content) => '<p:sp><p:nvSpPr><p:cNvPr id="' + id + '"/><p:cNvSpPr/>' +
    '<p:nvPr><p:ph type="body" idx="' + id + '"/></p:nvPr></p:nvSpPr><p:spPr/>' +
    '<p:txBody>' + content + '</p:txBody></p:sp>';
  const namespace = 'http://schemas.openxmlformats.org/';
  const doc = (kind, content) => '<p:' + kind + ' xmlns:p="' + namespace +
    'presentationml/2006/main" xmlns:a="' + namespace + 'drawingml/2006/main">' +
    '<p:cSld><p:spTree>' + content + '</p:spTree></p:cSld></p:' + kind + '>';
  const style = '<a:bodyPr/><a:lstStyle><a:lvl1pPr marL="317500" indent="-317500">' +
    '<a:lnSpc><a:spcPct val="95000"/></a:lnSpc>' +
    '<a:spcBef><a:spcPts val="1100"/></a:spcBef>' +
    '<a:spcAft><a:spcPts val="400"/></a:spcAft>' +
    '<a:defRPr sz="3000" spc="-75"><a:latin typeface="Georgia"/></a:defRPr></a:lvl1pPr></a:lstStyle>';
  const text = '<a:p><a:r><a:t>Map</a:t></a:r></a:p>' +
    '<a:p><a:pPr><a:lnSpc><a:spcPts val="2200"/></a:lnSpc><a:spcBef><a:spcPts val="700"/></a:spcBef>' +
    '</a:pPr><a:r><a:rPr sz="2000" spc="0"><a:latin typeface="Arial"/></a:rPr><a:t>Scale</a:t></a:r></a:p>';
  const zip = new JSZip();
  const part = 'ppt/slides/slide1.xml';
  zip.file('ppt/slides/_rels/slide1.xml.rels', '<Relationships xmlns="' + namespace +
    'package/2006/relationships"><Relationship Id="rId1" Type="' + namespace +
    'officeDocument/2006/relationships/slideLayout" Target="../slideLayouts/slideLayout1.xml"/></Relationships>');
  zip.file('ppt/slideLayouts/slideLayout1.xml', doc('sldLayout', [2, 3, 4].map(n => shape(n, style)).join('')));
  zip.file(part, doc('sld',
    shape(2, '<a:bodyPr><a:normAutofit fontScale="80%" lnSpcReduction="15000"/></a:bodyPr>' + text) +
    shape(3, '<a:bodyPr spcFirstLastPara="1"><a:normAutofit fontScale="80000" lnSpcReduction="15%"/></a:bodyPr>' + text) +
    shape(4, '<a:bodyPr><a:noAutofit/></a:bodyPr>' + text)));
  await officeSlides.prepare(zip, [part], null);
  const all = (node, key) => Array.from(node.getElementsByTagNameNS('*', key));
  const xml = await officeContent.read(zip, part);
  const [one, two, normal] = all(xml, 'sp');
  const [first, second] = all(one, 'rPr');
  const [a, b] = all(one, 'pPr');
  const amount = (prop, key) => all(prop, key)[0].firstElementChild.getAttribute('val');
  checks['default font'] = all(first, 'latin')[0].getAttribute('typeface') === 'Georgia';
  checks['explicit font'] = all(second, 'latin')[0].getAttribute('typeface') === 'Arial';
  checks['run tracking'] = first.getAttribute('spc') === '-75' && second.getAttribute('spc') === '0';
  checks['fit percentages'] = [one, two].every(shape =>
    all(shape, 'rPr').map(r => r.getAttribute('sz')).join(',') === '2400,1600');
  checks['no auto fit'] = all(normal, 'rPr')[0].getAttribute('sz') === '3000';
  checks['line reduction'] = amount(a, 'lnSpc') === '80000' &&
    amount(all(two, 'pPr')[0], 'lnSpc') === '80000';
  checks['point line height'] = amount(b, 'lnSpc') === '2200';
  checks['paragraph gaps'] = amount(a, 'spcBef') === '1100' && amount(b, 'spcBef') === '700' &&
    amount(b, 'spcAft') === '400';
  checks['hanging indent'] = a.getAttribute('marL') === '317500' && a.getAttribute('indent') === '-317500';
  await officeSlides.prepare(zip, [part], null);
  const repeated = await officeContent.read(zip, part);
  checks['no double scale'] = all(repeated, 'rPr')[0].getAttribute('sz') === '2400';

  // Exercise the same instance adapters as the bundled viewer, including a scaled display.
  const drawing = {
    coordinateSystem: { scale: 2 },
    getTextScaleFactor() { return 2.5; },
    parseRunProperties() { return { letterSpacing: -.75 }; },
    parseParagraphProperties() { return { spaceBefore: 10, spaceBeforePct: .3, spaceAfter: 20 }; },
    calculateWrappedLines(_p, _props, width) { return width; }
  };
  function model(id) {
    const paragraphs = ['\uf06c', '\uf075', 'u', 'x'].map((char, i) => ({
      properties: { bullet: { type: 'character', char } },
      runs: i === 3 ? [] : [{ text: 'sample', properties: { fontSize: 20 } }]
    }));
    return { id, type: 'sp', textBody: { paragraphs } };
  }
  const main = model(2), retained = model(3);
  officeDrawing.applyModel({
    processor: { processor: { drawingDocument: drawing } },
    presentation: { slides: [{ commonSlideData: { shapeTree: [main, retained] } }] }
  }, zip, [part]);
  const [p1, p2, p3, end] = main.textBody.paragraphs;
  checks['font-independent bullets'] = p1.properties.bullet.char === '●' && p2.properties.bullet.char === '◆';
  checks['ordinary bullet unchanged'] = p3.properties.bullet.char === 'u';
  checks['empty bullet'] = end.properties.bullet.type === 'none';
  const edge = drawing.parseParagraphProperties(p1, main);
  checks['space at edges'] = edge.spaceBefore === 0 && edge.spaceBeforePct === 0 &&
    drawing.parseParagraphProperties(end, main).spaceAfter === 0;
  checks['preserve explicit edge'] = drawing.parseParagraphProperties(retained.textBody.paragraphs[0], retained)
    .spaceBefore === 10;
  checks['middle gap'] = drawing.parseParagraphProperties(p2, main).spaceBefore === 10;
  checks['display tracking'] = drawing.parseRunProperties().letterSpacing === -1.875;
  const props = { align: 'left', bullet: { type: 'character' }, indent: { left: 95250 } };
  checks['width before wrapping'] = drawing.calculateWrappedLines(p1, props, 200, main) === 180;
  props.bullet.type = 'none';
  checks['unmarked width'] = drawing.calculateWrappedLines(p1, props, 200, main) === 200;
};
