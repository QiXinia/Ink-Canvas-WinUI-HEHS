// Original in-memory PresentationML. No publisher input or application reference image is used.
window.checkSlideTemplates = async checks => {
  const ns = 'http://schemas.openxmlformats.org/';
  const relation = ns + 'officeDocument/2006/relationships';
  const drawing = ns + 'drawingml/2006/main';
  const packageNs = ns + 'package/2006/relationships';
  const content = (kind, inside, attrs = '') => '<p:' + kind + ' xmlns:p="' + ns +
    'presentationml/2006/main" xmlns:r="' + relation + '" xmlns:a="' + drawing +
    '" xmlns:mc="' + ns + 'markup-compatibility/2006" ' + attrs + '>' + inside + '</p:' + kind + '>';
  const page = (shapes, bg = '') => '<p:cSld>' + bg + '<p:spTree>' + shapes + '</p:spTree></p:cSld>';
  const rels = rows => '<Relationships xmlns="' + packageNs + '">' +
    rows.map(([id, type, path, mode]) => '<Relationship Id="' + id + '" Type="' + relation + '/' + type +
      '" Target="' + path + '"' + (mode ? ' TargetMode="External"' : '') + '/>').join('') + '</Relationships>';
  const bounds = (x = 0, y = 0) => '<a:xfrm><a:off x="' + x + '" y="' + y +
    '"/><a:ext cx="300000" cy="140000"/></a:xfrm>';
  const field = (id, type, value) => '<p:sp><p:nvSpPr><p:cNvPr id="' + id + '"/><p:cNvSpPr/><p:nvPr>' +
    '<p:ph type="' + type + '" idx="' + id + '"/></p:nvPr></p:nvSpPr><p:spPr>' + bounds() +
    '</p:spPr><p:txBody><a:bodyPr/><a:p>' + (type === 'sldNum' ? '<a:fld type="slidenum"><a:t>' +
      value + '</a:t></a:fld>' : '<a:r><a:t>' + value + '</a:t></a:r>') + '</a:p></p:txBody></p:sp>';
  const label = (id, value, x, y, style = '', options = '') => '<p:sp><p:nvSpPr><p:cNvPr id="' + id +
    '"/><p:cNvSpPr txBox="1"/><p:nvPr/></p:nvSpPr><p:spPr>' + bounds(x, y) +
    '<a:prstGeom prst="rect"/>' + style + '</p:spPr><p:txBody><a:bodyPr ' + options + '/><a:p>' +
    '<a:r><a:t>' + value + '</a:t></a:r></a:p></p:txBody></p:sp>';
  const picture = (id, embed) => '<p:pic><p:nvPicPr><p:cNvPr id="' + id + '"/><p:nvPr/></p:nvPicPr>' +
    '<p:blipFill><a:blip r:embed="' + embed + '"/></p:blipFill><p:spPr>' + bounds() + '</p:spPr></p:pic>';
  const ink = (id, embed) => '<mc:AlternateContent><mc:Choice Requires="p"><p:contentPart r:id="trace">' +
    '<p:nvContentPartPr><p:cNvPr id="' + id + '"/></p:nvContentPartPr></p:contentPart></mc:Choice>' +
    '<mc:Fallback>' + picture(id + 100, embed) + '</mc:Fallback></mc:AlternateContent>';
  const raw = new JSZip();
  const parts = ['ppt/slides/slide1.xml', 'ppt/slides/slide2.xml'];
  const canvas = document.createElement('canvas');
  canvas.width = 80; canvas.height = 40;
  const context = canvas.getContext('2d', { willReadFrequently: true });
  context.fillStyle = '#227744'; context.fillRect(0, 0, 80, 40);
  raw.file('ppt/media/master.png', canvas.toDataURL().split(',')[1], { base64: true });
  raw.file('ppt/presentation.xml', content('presentation', '', 'firstSlideNum="4"'));
  raw.file('ppt/ink/trace.xml', '<ink/>');
  raw.file('ppt/theme/theme.xml', '<a:theme xmlns:a="' + drawing + '"><a:themeElements>' +
    '<a:clrScheme><a:dk1><a:srgbClr val="000000"/></a:dk1><a:lt1><a:srgbClr val="FFFFFF"/></a:lt1>' +
    '<a:dk2><a:srgbClr val="654321"/></a:dk2><a:lt2><a:srgbClr val="FEF9F8"/></a:lt2></a:clrScheme>' +
    '<a:fmtScheme><a:bgFillStyleLst><a:solidFill><a:schemeClr val="phClr"/></a:solidFill>' +
    '</a:bgFillStyleLst></a:fmtScheme></a:themeElements></a:theme>');
  raw.file('ppt/slideMasters/master.xml', content('sldMaster', page(
    picture(40, 'photo') + field(31, 'dt', '*') + field(32, 'ftr', '*') + field(33, 'sldNum', '*')) +
    '<p:hf dt="1" ftr="1" sldNum="1"/><p:txStyles><p:bodyStyle><a:lvl1pPr>' +
    '<a:defRPr sz="1900"><a:solidFill><a:schemeClr val="tx2"/></a:solidFill></a:defRPr>' +
    '</a:lvl1pPr></p:bodyStyle></p:txStyles>'));
  raw.file('ppt/slideMasters/_rels/master.xml.rels', rels([
    ['t', 'theme', '../theme/theme.xml'], ['photo', 'image', '../media/master.png']
  ]));
  for (const i of [1, 2]) {
    raw.file('ppt/slides/_rels/slide' + i + '.xml.rels', rels([
      ['layout', 'slideLayout', '../slideLayouts/layout' + i + '.xml'],
      ['trace', 'customXml', '../ink/trace.xml'], ['preview', 'image', '../media/master.png'],
      ['external', 'image', 'https://invalid.example/not-requested.png', true]
    ]));
    raw.file('ppt/slideLayouts/_rels/layout' + i + '.xml.rels', rels([
      ['m', 'slideMaster', '../slideMasters/master.xml']
    ]));
    raw.file('ppt/slideLayouts/layout' + i + '.xml', content('sldLayout',
      page(field(31, 'dt', i === 1 ? '*' : '2020-10-07') + field(32, 'ftr', 'Lab') + field(33, 'sldNum', '#'),
        '<p:bg><p:bgRef idx="1001"><a:schemeClr val="bg2"/></p:bgRef></p:bg>') +
      '<p:clrMapOvr><a:overrideClrMapping bg2="dk2" tx2="lt2"/></p:clrMapOvr>' +
      '<p:hf ftr="' + (i === 1 ? '0' : '1') + '"/>', 'showMasterSp="' + (i === 1 ? 'false' : '1') + '"'));
  }
  raw.file(parts[0], content('sld', page(
    field(1, 'body', 'Headline').replace('</a:p>', '<a:br/></a:p>') +
    label(2, 'Flow', 0, 100) + label(3, 'Clip', 0, 200, '<a:solidFill><a:srgbClr val="AA0044"/></a:solidFill>',
      'vertOverflow="clip"') + ink(4, 'preview') + ink(5, 'external'))));
  const stacked = ['A1', 'B1', 'A2', 'B2'].map((s, i) => label(i + 7, s, 500000 * (i % 2), 5000)).join('');
  raw.file(parts[1], content('sld', page(stacked + label(12, 'First', 500000, 6000) + label(13, 'Next', 0, 6000))));
  const zip = await JSZip.loadAsync(await raw.generateAsync({ type: 'uint8array' }));
  await officeSlides.prepare(zip, parts, null);
  const all = (node, name) => Array.from(node.getElementsByTagNameNS('*', name));
  const first = await officeContent.read(zip, parts[0]);
  const page1 = await officeSlides.textPage(zip, parts[0]);
  const page2 = await officeSlides.textPage(zip, parts[1]);
  checks['title layout hides master'] = first.documentElement.getAttribute('showMasterSp') === '0';
  checks['background colour mapping'] = all(all(first, 'bg')[0], 'srgbClr')[0]?.getAttribute('val') === '654321';
  const shapes = all(first, 'sp');
  checks['inherited ink'] = all(shapes[0], 'srgbClr')[0]?.getAttribute('val') === 'FEF9F8';
  checks['trailing line visually reserved'] = all(shapes[0], 't').at(-1).textContent === '\n\u200b';
  checks['trailing line searchable'] = page1[0] === 'Headline\n';
  checks['transparent textbox'] = all(shapes[1], 'noFill').length === 1;
  checks['existing fill retained'] = !all(shapes[2], 'noFill').length &&
    all(shapes[2], 'srgbClr')[0].getAttribute('val') === 'AA0044';
  checks['embedded ink fallback'] = all(first, 'pic').some(pic => pic.parentNode.localName === 'spTree' &&
    all(pic, 'cNvPr')[0].getAttribute('id') === '4');
  checks['external image not promoted'] = all(first, 'AlternateContent').length === 1 &&
    all(first, 'AlternateContent')[0].querySelector('*').localName === 'Choice';
  checks['shared date and hidden footer'] = page1.includes('2020-10-07') && !page1.includes('Lab');
  checks['number starts at configured value'] = page1.includes('4') && page2.includes('5');
  checks['visible footer'] = page2.includes('Lab');
  checks['stacked values keep column history'] = page2.slice(0, 4).join() === 'A1,A2,B1,B2';
  checks['ordinary text keeps document order'] = page2.slice(4, 6).join() === 'First,Next';
  await officeSlides.prepare(zip, parts, null);
  checks['no duplicate footers'] = (await officeSlides.textPage(zip, parts[1])).join() === page2.join();

  const flow = { id: 2, type: 'sp', textBody: { paragraphs: [] } };
  const clip = { id: 3, type: 'sp', textBody: { paragraphs: [] } };
  const logo = { type: 'pic', imageRelId: 'photo' };
  const master = { commonSlideData: { shapeTree: [logo] } };
  const collision = { path: 'ppt/media/different.png', image: {} };
  const cache = new Map([['slide:wrong:photo', collision]]);
  const host = {
    graphics: { context }, coordinateSystem: { scale: 1 }, processor: { imageCache: cache },
    renderTextBodyStandard(_body, box) { return box.h; },
    drawMasterElements() { return true; },
    getShapeBounds() { return { x: 0, y: 0, w: 0, h: 20 }; },
    isLineLikeShape(shape) { return shape.type === 'cxnSp'; }
  };
  const viewer = { processor: { processor: { drawingDocument: host } }, presentation: { slides: [
    { commonSlideData: { shapeTree: [flow, clip] } },
    { layout: { master }, commonSlideData: { shapeTree: [] } }
  ] } };
  officeDrawing.applyModel(viewer, zip, parts);
  const dim = { x: 1, y: 4, w: 1, h: 6 };
  checks['top overflow'] = host.renderTextBodyStandard(flow.textBody, dim) === 36;
  checks['explicit clip'] = host.renderTextBodyStandard(clip.textBody, dim) === 6;
  flow.textBody.bodyProperties = { verticalAlign: 'ctr' };
  checks['inherited centre stays in shape'] = host.renderTextBodyStandard(flow.textBody, dim) === 6;
  const transform = { width: 950, height: 190500 };
  checks['thin connector'] = host.getShapeBounds({ type: 'cxnSp', properties: { transform } }).w > 0;
  checks['ordinary zero extent'] = host.getShapeBounds({ type: 'sp', properties: { transform } }).w === 0;
  await host.drawMasterElements(master);
  const image = cache.get(logo.imageRelId);
  checks['master picture'] = image?.path === 'ppt/media/master.png' && image.width === 80 && image.height === 40;
  await host.drawMasterElements(master);
  checks['shared local picture'] = cache.get(logo.imageRelId) === image && cache.size === 2;
  checks['slide relation collision'] = cache.get('slide:wrong:photo') === collision;

  const cell = alpha => '<a:tc><a:tcPr><a:solidFill><a:srgbClr val="FF0000">' +
    '<a:alpha val="' + alpha + '"/></a:srgbClr></a:solidFill></a:tcPr></a:tc>';
  const tableXml = '<a:tbl xmlns:a="' + drawing + '"><a:tblPr/><a:tblGrid>' +
    '<a:gridCol w="190500"/>'.repeat(3) + '</a:tblGrid><a:tr h="190500">' +
    cell(0) + cell('50%') + cell(100000) + '</a:tr></a:tbl>';
  const painter = officeTables.adapter(zip, viewer, parts);
  context.clearRect(0, 0, 80, 40);
  checks['table drawn'] = painter(host, { graphicData: { tableXml } }, { x: 0, y: 0, w: 60, h: 20 }) === true;
  const alpha = x => context.getImageData(x, 10, 1, 1).data[3];
  checks['transparent table cell'] = alpha(10) === 0;
  checks['percentage alpha'] = Math.abs(alpha(30) - 128) <= 1;
  checks['opaque table cell'] = alpha(50) === 255;

  // Model a converted secondary master becoming a layout. The document theme uses physical
  // dk2 and lt2 values, and the original binary master assigns them to the opposite roles.
  const masterPart = 'ppt/slideMasters/master.xml';
  const layoutPart = 'ppt/slideLayouts/layout1.xml';
  const template = await raw.file(masterPart).async('string');
  raw.file(masterPart, template.replace('<p:txStyles>',
    '<p:clrMap bg1="lt1" tx1="dk1" bg2="lt2" tx2="dk2"/><p:txStyles>').replace('val="tx2"', 'val="dk2"'));
  const fill = key => '<p:bg><p:bgPr><a:solidFill><a:schemeClr val="' + key +
    '"/></a:solidFill></p:bgPr></p:bg>';
  const layoutShape = field(10, 'body', 'Default') + field(11, 'ftr', 'Lab');
  raw.file(layoutPart, content('sldLayout', page(layoutShape, fill('lt2'))));
  const roles = ['dk1', 'lt1', 'dk2', 'lt2'];
  const maps = new Map([[10, roles], [11, roles]]);
  async function withMap(colorMaps, own = '', override = '') {
    raw.file(parts[0], content('sld', page(field(1, 'body', 'Example'), own) + override));
    const view = await JSZip.loadAsync(await raw.generateAsync({ type: 'uint8array' }));
    await officeSlides.prepare(view, [parts[0]], null, undefined, undefined, colorMaps);
    const node = await officeContent.read(view, parts[0]);
    const bg = all(node, 'bg')[0];
    return {
      text: all(all(node, 'sp')[0], 'srgbClr')[0]?.getAttribute('val'),
      background: bg && all(bg, 'srgbClr')[0]?.getAttribute('val'),
      scheme: bg && all(bg, 'schemeClr')[0]?.getAttribute('val')
    };
  }
  const reversed = await withMap(maps);
  checks['reversed secondary title'] = reversed.text === 'FEF9F8';
  checks['reversed secondary background'] = reversed.background === '654321';
  checks['one matching shape is insufficient'] = (await withMap(new Map([[11, roles]]))).text === '654321';
  checks['ambiguous masters ignored'] = (await withMap(new Map([[11, roles], [10, null]]))).text === '654321';
  checks['preserve explicit slide colour'] = (await withMap(maps, fill('lt2'))).scheme === 'lt2';
  checks['explicit override wins'] = (await withMap(maps, '',
    '<p:clrMapOvr><a:overrideClrMapping bg2="lt2" tx2="dk2"/></p:clrMapOvr>')).text === '654321';
};
