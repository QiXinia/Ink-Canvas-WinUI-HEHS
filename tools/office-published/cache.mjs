// This module verifies real inputs and independent references without importing any viewer code.
import assert from 'node:assert/strict';
import { readFileSync, statSync } from 'node:fs';
import { digest } from './paths.mjs';

export function checkedInputs({ suite, local, lock, occupied, pins }) {
  const files = pins();
  const lockDigest = digest(readFileSync(lock));
  let inputSize = 0;
  assert(occupied() <= 960 * 1024 * 1024, suite + ' cache budget reached');
  const inputs = new Map(), outputs = new Set(['assistant.pptx']);
  const read = (name, limit, sha256) => {
    const path = local(name);
    assert(statSync(path).size <= limit, name);
    const data = readFileSync(path);
    assert((inputSize += data.length) <= 256 * 1024 * 1024);
    if (sha256) assert.equal(digest(data), sha256, name);
    return data;
  };
  const manifest = read('manifest.json', 4_000_000);
  const items = JSON.parse(manifest);
  assert.deepEqual(items.map(i => i.name), files.map(f => f.name));
  inputs.set('manifest.json', manifest);
  for (const [i, pin] of files.entries()) {
    const { name, office, pdf, count } = pin;
    const item = items[i];
    assert(/^[a-z0-9-]+\.(?:docx?|pptx?)$/.test(name) && count > 0 && count <= 40);
    assert(item.pages.length === count && !item.public && item.token?.length >= 2);
    assert.equal(digest(item.pages.map(p => p.text).join('\n')), pin.text, name);
    // Real bytes only, including the passive-URL group. POI's stripped projection never reaches Edge.
    const actual = read(name, office.size, office.sha256);
    assert.equal(actual.length, office.size);
    inputs.set(name, actual);
    // Reference PDFs never go to the browser. They are only used by the offline reference step.
    read(name + '.pdf', pdf.size, pdf.sha256);
    const pieces = [item.token];
    for (const [p, page] of item.pages.entries()) {
      assert.equal(page.image, name + '-' + p + '.png');
      assert(Number.isFinite(page.aspect) && page.aspect > 0);
      if (pin.sheets) {
        assert(pin.frameCount === count && pin.maxPerSheet > 0 && pin.maxPerSheet <= 6);
        assert.equal(page.sheet, 1 + Math.floor(p / pin.maxPerSheet));
        assert(page.sheet <= pin.sheets && page.box?.length === 4 && page.box.every(Number.isFinite));
      } else {
        assert(page.box === null && page.sheet === p + 1);
      }
      inputs.set(page.image, read(page.image, 1_000_000, page.sha256));
      outputs.add(name + '-' + p + '.jpg');
      pieces.push(page.aspect.toFixed(6) + ':' + page.sha256 + ':' + digest(page.text));
    }
    assert.equal(digest(pieces.join('\n')), pin.reference, name);
  }
  return { files, lockDigest, manifest, inputs, outputs, inputSize };
}
