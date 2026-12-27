import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { calls, fileIo, stageInput } from './kits.mjs';
import { checkClean, takeExport } from './images.mjs';

const digest = bytes => createHash('sha256').update(bytes).digest('base64url');

export async function stripInk(source, row) {
  const pdf = takeExport();
  if (!row.passed) return;
  const path = stageInput(0, pdf.bytes);
  try {
    row.stage = 'strip-ink';
    const records = await source.readPdfInk(path);
    assert.equal(records.length, row.inkPages);
    const bytes = await source.stripPdfInk(records.map(item => item.page));
    await checkClean(bytes, pdf.pages);
    pdf.pages.forEach(({ jpegSha256 }, index) => { row.pages[index].jpegSha256 = jpegSha256; });
    row.cleaned = true;
    row.stage = 'complete';
  } catch {
    row.error = 'strip-check';
    row.passed = false;
  } finally {
    fileIo.unlinkSync(path);
    await source.close();
  }
}

async function refused(open) {
  try {
    const candidate = await open();
    await candidate.page.bitmap.release();
  } catch (error) {
    assert.ok(error instanceof Error);
    return;
  }
  assert.fail('Unexpected document acceptance');
}

async function checkActive(source, item, baseline) {
  const count = item.pages.length;
  const page = await source.render(0);
  try {
    if (item.name.startsWith('word-')) assert.equal(page.layoutDigest, baseline);
    assert.ok((await source.findText(item.token, 0, count)).some(row => row.page === 0));
    assert.ok((await source.presentationText(count - 1)).length > 0);
    await assert.rejects(source.presentationText(count), /Invalid page/);
    assert.equal(digest((await source.jpeg(0)).data), baseline);
  } finally { await page.bitmap.release(); }
}

export async function recovery(ctx, source, item, row) {
  if (!/^(?:word-mixed|slides-multipage)\./.test(item.name)) return;
  const kind = item.name.split('.').at(-1);
  const word = kind.startsWith('doc');
  const input = async name => ctx.resourceManager.getRawFileContent('office-device/' + name);
  const files = [];
  function stage(data, short) {
    const path = stageInput(files.length, data, short);
    files.push(path);
    return path;
  }
  try {
    row.stage = 'reopen';
    const path = stage(await input(item.name));
    const first = await source.open(path, kind, item.pages.length - 1);
    await first.page.bitmap.release();
    assert.equal(first.index, item.pages.length - 1);
    assert.equal(first.count, item.pages.length);
    await source.commit();
    const baseline = digest((await source.jpeg(0)).data);
    row.stage = 'short-read';
    const previous = calls.open;
    await refused(() => source.open(stage([80, 75], true), kind, 0));
    assert.equal(calls.open, previous);
    await source.discard();
    await assert.rejects(source.commit());
    await checkActive(source, item, baseline);

    row.stage = 'corrupt-switch';
    await refused(() => source.open(stage([80, 75, 3, 4]), word ? 'docx' : 'pptx', 0));
    assert.equal(calls.open, previous + 1);
    await source.discard();
    await assert.rejects(source.commit());
    await checkActive(source, item, baseline);

    row.stage = 'cancel-switch';
    const other = word ? 'slides-multipage.pptx' : 'word-mixed.docx';
    const pending = await source.open(stage(await input(other)), other.split('.').at(-1), 0);
    await pending.page.bitmap.release();
    await source.discard();
    await assert.rejects(source.commit());
    await checkActive(source, item, baseline);
    row.recovered = true;

    row.stage = 'attachment';
    assert.ok((await source.attachmentText(path, kind)).includes(item.token));
    row.attachment = true;
    if (word) {
      row.stage = 'edit';
      const before = await source.paragraphs(0);
      assert.ok(before.count > 0 && before.paragraphs.length > 0);
      const text = '课堂🌱 & <test> "Doc" / 42';
      const edited = await source.editParagraph(0, text, 0);
      await edited.page.bitmap.release();
      assert.ok(edited.page.layoutDigest && edited.page.layoutDigest !== baseline);
      const bytes = await source.wordFile();
      await source.close();
      row.stage = 'edited-reopen';
      const reopened = await source.open(stage(bytes), 'docx', 0);
      await reopened.page.bitmap.release();
      await source.commit();
      assert.ok((await source.paragraphs(0)).paragraphs[0] === text);
      assert.ok((await source.findText('课堂', 0, reopened.count)).some(row => row.page === 0));
      row.edited = true;
    } else {
      row.stage = 'fingerprints';
      const frames = await source.fingerprints(first.count);
      assert.ok(frames.length === first.count && frames.every(bytes => bytes.length === 32 * 24));
      row.fingerprints = true;
    }
    row.stage = 'complete';
  } catch {
    row.error = 'recovery-check';
    row.passed = false;
  } finally {
    await source.close();
    for (const path of files) fileIo.unlinkSync(path);
  }
}
