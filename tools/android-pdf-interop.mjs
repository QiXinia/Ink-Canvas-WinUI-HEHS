// Checks the APK's shared PDF renderer against real exported files. No network or browser required.
import assert from 'node:assert/strict';
import { readFile, writeFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../', import.meta.url));
const loader = createRequire(import.meta.url);
const resources = path.resolve(root, 'harmony/entry/src/main/resources/rawfile/courseware');
globalThis.PDFLib = loader(path.join(resources, 'pdf-lib.min.js'));
loader(path.join(resources, 'pdf-editable-ink.js'));

const { PDFDocument } = globalThis.PDFLib;
const renderer = globalThis.pdfEditableInk;
const layout = document => document.getPages().map(page => [page.getWidth(), page.getHeight()]);
const files = process.argv.slice(2);
if (!files.length) files.push(path.join(root, 'artifacts/android-ui/android.pdf'));

for (const file of files) {
    const bytes = await readFile(file);
    const original = await PDFDocument.load(bytes, { updateMetadata: false });
    const records = await renderer.read(bytes);
    assert.ok(records.length, `No editable Ink Canvas annotations in ${file}`);
    let strokes = 0;
    const layers = new Set();
    for (const row of records) {
        assert.ok(Number.isInteger(row.page) && row.page >= 0 && row.page < original.getPageCount());
        const data = Buffer.from(row.data, 'base64');
        assert.match(data.toString('ascii', 0, 4), /^ICK[1-4]$/);
        const count = data.readInt32LE(4);
        assert.ok(count > 0 && count < data.length / 20, 'Invalid stroke count');
        const values = Buffer.from(row.layers, 'base64');
        if (values.length) assert.equal(values.length, count);
        for (const index of values.length ? values : [0]) layers.add(index);
        strokes += count;
    }
    if (records.length > 1) {
        const firstRemoved = Buffer.from(await renderer.strip([0]), 'base64');
        assert.deepEqual(await renderer.read(firstRemoved), records.slice(1), 'Removing one stamp affected another');
        await renderer.read(bytes);
    }
    const background = Buffer.from(await renderer.strip(records.map((_, i) => i)), 'base64');
    const clean = await PDFDocument.load(background, { updateMetadata: false });
    assert.deepEqual(layout(clean), layout(original), 'Page dimensions changed during stamp removal');
    assert.deepEqual(await renderer.read(background), [], 'Stamps would be rendered twice on import');
    console.log(`PASS ${path.basename(file)} · ${original.getPageCount()} pages, ${records.length} stamps, ${strokes} strokes, layers [${[...layers].sort((a,b) => a-b)}]`);
}

// Exercise the packaged transport as well as the PDF codec. No browser, remote assets or file picker are needed.
globalThis.window = {};
globalThis.document = { getElementById: () => ({}) };
globalThis.officeSlides = { restoreBrowserReader() {} };
loader(path.join(resources, 'renderer.js'));
const api = window.courseware;

async function request(operation, bytes, pages) {
    assert.ok(api.begin(bytes.length));
    for (let offset = 0; offset < bytes.length; offset += 48 * 1024) {
        assert.ok(api.append(Buffer.from(bytes.subarray(offset, offset + 48 * 1024)).toString('base64')));
    }
    const id = api.pdfInk(operation, pages);
    await new Promise(resolve => setImmediate(resolve));
    for (let i = 0; i < 1000 && api.status(id) === ''; i++) await new Promise(resolve => setTimeout(resolve, 4));
    assert.equal(api.status(id), 'ok');
    let result = '';
    for (;;) {
        const part = api.take(id, result.length, 48000);
        result += part;
        if (part.length < 48000) break;
    }
    api.clearResult();
    return JSON.parse(result);
}

async function preserveReaderDocument() {
    const { PDFName, PDFString, PDFNumber, degrees } = globalThis.PDFLib;
    const folder = path.join(root, 'artifacts/android-ui');
    const name = PDFName.of;
    const bytes = await readFile(path.join(folder, 'android.pdf'));
    const sample = await PDFDocument.load(bytes);
    const payload = await readFile(path.join(folder, 'android-reader-stamps.json'));
    const inkRecords = rows => rows.map(({ page, data, layers, contours }) => ({ page, data, layers, contours }));
    const expected = inkRecords(JSON.parse(payload));
    const organized = await readFile(path.join(folder, 'android-organized-stamps.json'));
    const organizedRecords = inkRecords(JSON.parse(organized));
    for (const rotate of [0, 90]) {
        const input = await PDFDocument.create();
        const context = input.context;
        const source = sample.getPages().map((page, index) => {
            const angle = rotate + index * 180;
            const unit = index + 1;
            const w = (rotate ? page.getHeight() : page.getWidth()) / unit;
            const h = (rotate ? page.getWidth() : page.getHeight()) / unit;
            const original = input.addPage([w + 48, h + 64]);
            original.setCropBox(16, 24, w, h);
            original.setRotation(degrees(angle));
            original.node.set(name('UserUnit'), PDFNumber.of(unit));
            original.drawText('Searchable source page ' + (index + 1), { x: 30, y: 54, size: 12 });
            return original;
        });
        source[0].node.addAnnot(context.register(context.obj({
            Type: 'Annot', Subtype: 'Link', Rect: [30, 40, 170, 72], Dest: [source[1].ref, 'Fit']
        })));
        const outline = context.obj({ Type: 'Outlines', Count: 1 });
        const outlineRef = context.register(outline);
        const chapter = context.register(context.obj({
            Title: PDFString.of('Chapter 2'), Parent: outlineRef, Dest: [source[1].ref, 'Fit']
        }));
        outline.set(name('First'), chapter);
        outline.set(name('Last'), chapter);
        input.catalog.set(name('Outlines'), outlineRef);
        const file = await input.save();
        const initial = await PDFDocument.load(file);
        const content = page => {
            const streams = page.node.Contents();
            return Array.from({ length: streams.size() }, (_, i) => Buffer.from(streams.lookup(i).contents));
        };
        const dimensions = await request('prepareStamps', file, [0, 1]);
        assert.deepEqual(dimensions.map(row => [row.width, row.height]), layout(sample));
        const output = Buffer.from(await request('stamp', payload), 'base64');
        const saved = await PDFDocument.load(output);
        const catalog = saved.catalog.lookup(name('Outlines'));
        assert.equal(catalog.lookup(name('First')).lookup(name('Title')).decodeText(), 'Chapter 2');
        assert.equal(saved.getPage(0).node.Annots().lookup(0).lookup(name('Subtype')).decodeText(), 'Link');
        assert.deepEqual(await renderer.read(output), expected, 'Stamp payload changed while preserving source pages');
        const restored = await request('readPages', output);
        for (const [index, page] of saved.getPages().entries()) {
            assert.equal(restored[index].width, sample.getPage(index).getWidth());
            assert.equal(page.getRotation().angle, source[index].getRotation().angle);
            assert.deepEqual(page.getCropBox(), source[index].getCropBox());
            assert.deepEqual(content(page), content(initial.getPage(index)));
        }
        const stripped = Buffer.from(await renderer.strip([0, 1]), 'base64');
        const plain = await PDFDocument.load(stripped);
        assert.equal(plain.getPage(0).node.Annots().size(), 1);
        assert.equal(plain.getPage(1).node.Annots().size(), 0);
        assert.deepEqual(await renderer.read(stripped), []);
        await renderer.prepareStamps(file, [0, 1]);
        await assert.rejects(renderer.stamp(Buffer.from('[]')));
        await assert.rejects(renderer.stamp(payload), 'Failed requests must discard the prepared document');
        await assert.rejects(renderer.prepareStamps(file, [0, 0]));
        if (rotate) await writeFile(path.join(folder, 'android-reader-copy.pdf'), output);

        // The Android organizer stores absolute source IDs, with additional turns applied in display space.
        const geometry = await request('preparePlan', file, [1, 1, 1, 0, 3, 1]);
        assert.deepEqual(geometry, [1, 0].map((from, page) => ({
            page, width: sample.getPage(from).getHeight(), height: sample.getPage(from).getWidth()
        })));
        const reordered = Buffer.from(await request('stamp', organized), 'base64');
        const copy = await PDFDocument.load(reordered);
        const [first, second] = copy.getPages();
        assert.equal(copy.getPageCount(), 2);
        assert.equal(copy.catalog.lookup(name('Outlines')).lookup(name('First'))
            .lookup(name('Dest')).get(0).toString(), first.ref.toString());
        const link = second.node.Annots().lookup(0);
        assert.equal(link.lookup(name('Subtype')).decodeText(), 'Link');
        assert.equal(link.lookup(name('Dest')).get(0).toString(), first.ref.toString());
        for (const [index, page] of [first, second].entries()) {
            const from = 1 - index;
            const original = initial.getPage(from);
            const turns = index ? 3 : 1;
            assert.equal(page.getRotation().angle, (original.getRotation().angle + turns * 90) % 360);
            assert.deepEqual(page.getCropBox(), original.getCropBox());
            assert.equal(page.node.lookup(name('UserUnit')).asNumber(), from + 1);
            assert.deepEqual(content(page), content(original));
        }
        assert.deepEqual(await renderer.read(reordered), organizedRecords, 'Reordered ICK4 packets changed');
        const mapped = await request('readPages', reordered);
        assert.deepEqual(mapped.map(({page, width}) => [page, width]), geometry.map(({page, width}) => [page, width]));
        const clean = Buffer.from(await renderer.strip([0, 1]), 'base64');
        assert.deepEqual(await renderer.read(clean), []);
        assert.equal((await PDFDocument.load(clean)).getPage(1).node.Annots().size(), 1);
        if (rotate) await writeFile(path.join(folder, 'android-reader-organized.pdf'), reordered);

        // An unreferenced page can be omitted. Never leave a dangling bookmark or a partial pending stamp.
        assert.deepEqual(await request('preparePlan', file, [1, 2, 0]), []);
        const removed = Buffer.from(await request('stamp', Buffer.from('[]')), 'base64');
        const one = await PDFDocument.load(removed);
        assert.equal(one.getPageCount(), 1);
        assert.deepEqual(content(one.getPage(0)), content(initial.getPage(1)));
        assert.deepEqual(await renderer.read(removed), []);
        for (const invalid of [[], [0, 2], [1, 1, 1, 1, 3, 1], [1, 4, 1], [1, 3, 2], [0, 0, 1]]) {
            await assert.rejects(renderer.preparePlan(file, invalid));
            await assert.rejects(renderer.stamp(organized));
        }
    }
    console.log('PASS reader copy preserved text streams, bookmark, link, CropBox, UserUnit and all four rotations');
    console.log('PASS organizer moved, rotated and removed pages, preserved editable Kotlin stamps and rejected invalid plans');
}
if (!process.argv.slice(2).length) await preserveReaderDocument();
