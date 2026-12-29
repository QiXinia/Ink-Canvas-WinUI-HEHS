import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { inflateRawSync } from 'node:zlib';
import { BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { transformedBounds } from '../harmony/features/src/main/ets/board/BoardElementMath.ts';
import { boardViewport, fitBoardViewport } from '../harmony/controls/src/main/ets/MobileLayout.ts';
import { writingViewport } from '../harmony/controls/src/main/ets/TabletLayout.ts';
import { readBoardZip, writeBoardZip } from '../harmony/core/src/main/ets/persistence/BoardZip.ts';
import { ENB_EXPANDED_BYTES, ENB_MAX_ENTRIES, enbHasUnsupportedContent, readEnb, writeEnb } from
  '../harmony/entry/src/main/ets/pages/EnbModel.ts';

const fixture = JSON.parse(readFileSync(new URL('../shared/mobile/ink-reference-enb.json', import.meta.url), 'utf8'));
const fixtureEntries = new Map(fixture.packageEntries.map(({ path, data, encoding }) => [path, Buffer.from(data, encoding)]));

function parseFixtureXml(bytes) {
  const roots = [];
  const stack = [];
  const decode = value => value.replace(/&(?:amp|lt|gt|quot|apos);/g, entity => ({
    '&amp;': '&', '&lt;': '<', '&gt;': '>', '&quot;': '"', '&apos;': "'"
  })[entity]);
  for (const token of bytes.toString().match(/<[^>]+>|[^<]+/g) ?? []) {
    if (token.startsWith('<?')) continue;
    if (token.startsWith('</')) {
      assert.equal(stack.pop()?.name, token.slice(2, -1));
    } else if (token.startsWith('<')) {
      const name = /^<([\w:]+)/.exec(token)?.[1];
      assert.ok(name, token);
      const attrs = new Map(Array.from(token.matchAll(/([\w:]+)="([^"]*)"/g), match => [match[1], decode(match[2])]));
      const item = { name, text: '', children: [], child(key) { return this.children.find(node => node.name === key); },
        attribute: key => attrs.get(key) ?? '' };
      (stack.at(-1)?.children ?? roots).push(item);
      if (!token.endsWith('/>')) stack.push(item);
    } else if (stack.length) {
      stack.at(-1).text += decode(token);
    }
  }
  assert.equal(stack.length, 0);
  assert.equal(roots.length, 1);
  return roots[0];
}

function testIo() {
  let generated = 0;
  return {
    parse: bytes => parseFixtureXml(Buffer.from(bytes)), utf8: text => Buffer.from(text),
    encode: bytes => Buffer.from(bytes).toString('base64'), decode: text => Buffer.from(text, 'base64'),
    uuid: () => `00000000-0000-4000-8000-${String(++generated).padStart(12, '0')}`
  };
}

function semantic(pack, compareResourceNames = true) {
  return pack.Pages.map(page => ({
    id: page.Id, background: page.Background, layerCount: page.InkLayerCount ?? 1,
    view: page.ViewTransform ?? [1, 0, 0, 1, 0, 0],
    strokes: page.Strokes.map(stroke => ({
      color: stroke.Color >>> 0, baseWidth: stroke.Width, isHighlighter: stroke.Highlighter,
      highlighterAlpha: stroke.HighlighterAlpha, layer: stroke.InkLayerIndex ?? 0, layerOrder: stroke.LayerOrder,
      recognized: stroke.Shape, points: stroke.Points.map(([x, y, pressure, width, time, tiltX, tiltY, hardware]) =>
        [x, y, pressure, width, time, hardware === 1, tiltX, tiltY])
    })),
    images: page.Images.map(image => ({
      name: compareResourceNames ? image.Name : '', contentType: image.ContentType,
      box: [image.Left, image.Top, image.Width, image.Height], transform: image.Transform,
      layerOrder: image.LayerOrder, data: image.Data
    }))
  }));
}

function entry(type, fields) {
  const data = Object.entries(fields).map(([key, value]) => `<${key}>${value}</${key}>`).join('');
  return `<Package Type="${type}"><Data>${data}</Data></Package>`;
}

function slide(children, fields = '') {
  return Buffer.from(`<Package Type="Slide"><Data>${fields}</Data><Packages>${children}</Packages></Package>`);
}

test('Harmony opens the Windows ENB fixture and retains its semantics through native whiteboard storage', () => {
  const pack = readEnb(fixtureEntries, testIo());
  assert.deepEqual(semantic(pack), fixture.expected);
  const document = new BoardDocument();
  document.loadPack(pack);
  const reopened = new BoardDocument();
  reopened.loadJson(document.saveBoardJson());
  const stored = reopened.toPack([0, 1]);
  assert.deepEqual(semantic(stored), fixture.expected);
  assert.notEqual(stored.Pages[0].Images[0].Id, stored.Pages[0].Images[1].Id);
  assert.equal(reopened.duplicateCurrentPage('duplicate'), true);
  assert.equal(reopened.Current.Id, undefined);
});

test('Harmony ENB ZIP output deduplicates images and reopens with the same strokes, order and transforms', async () => {
  const initial = readEnb(fixtureEntries, testIo());
  assert.equal(enbHasUnsupportedContent(initial), false);
  const parts = writeEnb(initial, testIo());
  assert.equal([...parts.keys()].filter(name => name.startsWith('Resources/')).length, 1);
  const zip = writeBoardZip(parts);
  const decoded = await readBoardZip(zip, data => inflateRawSync(data), '', ENB_EXPANDED_BYTES, ENB_MAX_ENTRIES);
  assert.deepEqual(semantic(readEnb(decoded, testIo()), false), semantic(initial, false));
  await assert.rejects(readBoardZip(zip, data => inflateRawSync(data), '', ENB_EXPANDED_BYTES, 1), /目录/);
  initial.Pages[0].Images[0].Metadata = 'physics';
  assert.equal(enbHasUnsupportedContent(initial), true);
});

test('Harmony applies ENB picture placement and distinguishes declared whiteboard papers', () => {
  const model = readEnb(fixtureEntries, testIo());
  const rotated = model.Pages[0].Images[0];
  rotated.Left = 20;
  rotated.Top = 30;
  model.Pages[1].Background = 'White';
  assert.deepEqual(readEnb(writeEnb(model, testIo()), testIo()).Pages[0].Images[0].Transform, [0, 1, -1, 0, -20, 70]);
  const input = new Map(fixtureEntries);
  input.set('Slides/Slide_1.xml', slide('', '<BackgroundType>ImageBrush</BackgroundType>' +
    '<Res_BackgroundImage>Image_1245e48e240300ab.png</Res_BackgroundImage><Width>500</Width><Height>250</Height>'));
  const page = readEnb(input, testIo()).Pages[1];
  assert.equal(page.Background, 'White');
  assert.deepEqual([page.Images[0].Width, page.Images[0].Height, page.Images[0].LayerOrder], [500, 250, 0]);
});

test('Harmony frames negative ENB coordinates within the visible phone and tablet canvas without enlarging the document', () => {
  const pack = readEnb(fixtureEntries, testIo());
  const model = new BoardDocument();
  model.loadPack(pack);
  const incoming = model.Current;
  const boxes = incoming.Images.map(image => transformedBounds(image.Left, image.Top, image.Width, image.Height, image.Transform));
  for (const stroke of incoming.Document.Strokes) {
    const box = stroke.bounds();
    boxes.push([box.Left, box.Top, box.Right, box.Bottom]);
  }
  const bounds = [Math.min(...boxes.map(box => box[0])), Math.min(...boxes.map(box => box[1])),
    Math.max(...boxes.map(box => box[2])), Math.max(...boxes.map(box => box[3]))];
  assert.equal(bounds[0], -70);
  for (const area of [boardViewport(360, 682, false, 1), boardViewport(684, 352, false, 1),
    writingViewport(1110, 735, true, false, false, true)]) {
    const [scale, , , , x, y] = fitBoardViewport(bounds, area);
    assert.ok(scale <= 1 && scale > 0);
    const left = area.centerX - area.width / 2;
    assert.ok(bounds[0] * scale + x > left);
    assert.ok(bounds[2] * scale + x < left + area.width);
    assert.ok(bounds[1] * scale + y > area.top);
    assert.ok(bounds[3] * scale + y < area.top + area.height);
  }
  assert.equal(fitBoardViewport([Infinity, Infinity, -Infinity, -Infinity], boardViewport(360, 682, false, 1)), undefined);
  assert.deepEqual(semantic(pack), fixture.expected);
});

test('Harmony saves pending ENB fit for unvisited pages and preserves any explicit view when reopened', () => {
  const model = new BoardDocument();
  model.loadPack(readEnb(fixtureEntries, testIo()));
  assert.equal(model.Current.FitContentOnOpen, true);
  model.Current.FitContentOnOpen = false;
  model.Current.ViewTransform = [0.85, 0, 0, 0.85, 180, 120];
  const restored = new BoardDocument();
  restored.loadJson(model.saveBoardJson());
  assert.deepEqual(restored.Current.ViewTransform, model.Current.ViewTransform);
  assert.equal(restored.Current.FitContentOnOpen, false);
  assert.equal(restored.Pages[1].FitContentOnOpen, true);
  const enb = readEnb(writeEnb(restored.toPack([0, 1]), testIo()), testIo());
  assert.deepEqual(semantic(enb, false), fixture.expected.map(p => ({ ...p, images: p.images.map(i => ({ ...i, name: '' })) })));
});

test('Harmony opens ENB native vector shapes and retains stroke fallback for malformed samples', () => {
  const shapes = entry('Arrow', { Points: '0,0;90,0;', Thickness: 2 }) +
    entry('DottedLine', { Points: '0,20;25,20;', Thickness: 2 }) +
    entry('WavyLine', { Points: '0,40;25,40;', Thickness: 2 }) +
    entry('RightTriangle', { Points: '0,60;20,60;20,80;', Thickness: 2 }) +
    entry('Ellipse', { StartPoint: '0,0', EndPoint: '20,10', Transform: '1,0,0,1,30,40' }) +
    entry('Ink', { Points: 'bad;2,3,1.5;bad;8,9,-2;10,11,no;', InkType: 'MarkPenStroke', ForegroundColor: '#AABB00' });
  const page = readEnb(new Map([['Slides/Slide_17.xml', slide(shapes)]]), testIo()).Pages[0];
  const byOrder = order => page.Strokes.filter(stroke => stroke.LayerOrder === order);
  assert.equal(byOrder(1).length, 2);
  assert.equal(byOrder(1)[0].ShapeSource.GroupId, byOrder(1)[1].ShapeSource.GroupId);
  assert.deepEqual(byOrder(2).map(stroke => stroke.Points[0][0]), [0, 8, 16, 24]);
  assert.ok(byOrder(3)[0].Points.some(point => point[1] > 40));
  assert.ok(byOrder(3)[0].Points.some(point => point[1] < 40));
  assert.deepEqual(byOrder(4)[0].Points.at(-1).slice(0, 2), [0, 60]);
  assert.deepEqual(byOrder(5)[0].Points[0].slice(0, 2), [50, 45]);
  assert.equal(byOrder(6)[0].HighlighterAlpha, 128);
  assert.deepEqual(byOrder(6)[0].Points.map(point => point.slice(0, 3)), [[2, 3, 1], [2, 3, 1], [8, 9, 0], [10, 11, 0.5]]);
});

test('Harmony rejects duplicate or unsafe ENB entries and validates slide, point and image bounds', () => {
  const alias = new Map(fixtureEntries);
  alias.set('slides\\SLIDE_0.XML', slide(''));
  assert.throws(() => readEnb(alias, testIo()), /path/);
  const traversal = new Map(fixtureEntries);
  traversal.set('Slides/../Other.xml', slide(''));
  assert.throws(() => readEnb(traversal, testIo()), /path/);
  const repeatedIndex = new Map(fixtureEntries);
  repeatedIndex.set('Slides/Slide_00.xml', slide(''));
  assert.throws(() => readEnb(repeatedIndex, testIo()), /Duplicate/);
  assert.throws(() => readEnb(new Map([['Other.xml', slide('')]]), testIo()), /slide count/);
  for (const xml of ['<Package Type="Picture"><Data/></Package>', '<Package Type="Slide"/>',
    '<Package Type="Slide"><Data/><Data/></Package>']) {
    assert.throws(() => readEnb(new Map([['Slides/Slide_0.xml', Buffer.from(xml)]]), testIo()), /Invalid ENB package/);
  }
  assert.equal(readEnb(new Map([['Slides/Slide_0.xml', Buffer.from('<Package><Data/></Package>')]]), testIo()).Pages.length, 1);
  const many = new Map(Array.from({ length: 100 }, (_, i) => [`Slides/Slide_${i}.xml`, slide('')]));
  assert.throws(() => readEnb(many, testIo()), /slide count/);
  const tooManyPoints = entry('Ink', { Points: '1,2;'.repeat(250001) });
  assert.throws(() => readEnb(new Map([['Slides/Slide_0.xml', slide(tooManyPoints)]]), testIo()), /point limit/);
  const corrupt = new Map(fixtureEntries);
  const picture = [...corrupt.keys()].find(path => path.startsWith('Resources/'));
  corrupt.set(picture, Buffer.from('invalid image bytes'));
  assert.equal(readEnb(corrupt, testIo()).Pages[0].Images.length, 0);
});
