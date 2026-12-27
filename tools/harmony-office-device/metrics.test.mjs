import assert from 'node:assert/strict';
import { EDGE, frame, textRecall, layoutF1, measure, passed } from './probe/ProbeMetrics.ts';

function solid(box, color, order = 'RGBA', stride = EDGE * 4) {
  const raw = new Uint8Array(stride * EDGE).fill(255);
  for (let y = 0; y < 16; y++) {
    for (let x = 0; x < 16; x++) raw.set(color, y * stride + (x + box) * 4);
  }
  return frame(100, 50, raw, stride, order, false, false);
}

const red = solid(0, [255, 0, 0, 255]);
const blue = solid(0, [255, 0, 0, 255], 'BGRA');
assert.equal(red.printed, 4);
assert.deepEqual(blue.colors, [0, 0, 256]);
assert.deepEqual(red.colors, [256, 0, 0]);
assert.deepEqual(red, solid(0, [255, 255, 0, 0], 'ARGB', EDGE * 4 + 12));
const blank = solid(0, [0, 0, 0, 0]);
assert.equal(blank.printed, 0);
assert.equal(layoutF1(blank, blank), 0);
assert.equal(layoutF1(red, solid(8, [255, 0, 0, 255])), 1);
assert.equal(layoutF1(red, solid(40, [255, 0, 0, 255])), 0);
assert.equal(textRecall('Ａb 课堂，２５！', 'ab课堂25'), 1);
assert.equal(textRecall('AAAA', 'AAA'), 2 / 3);
assert.equal(textRecall('𠀀 Ⅷ', '𠀀VIII'), 1);
assert.equal(textRecall('汉', ''), 0);
const good = measure(red, red, 'ABC', 'abc', 2);
assert(!passed(good));
good.pdfLayout = 1;
assert(passed(good));
assert(!passed({ ...good, layout: 0.649 }));
assert(!passed({ ...good, textRecall: 0.899 }));
assert(!passed({ ...good, aspectError: 0.051 }));
assert(!passed({ ...good, pdfLayout: 0.599 }));
assert(!passed({ ...good, colorOverlap: 0.199 }));
assert.equal(measure(red, blue, '', '', 2).colorOverlap, 0);
assert(!passed({ ...measure(red, blank, '', '', 2), pdfLayout: 1 }));
assert.throws(() => frame(100, 50, new Uint8Array(1), EDGE * 4, 'RGBA', false, false));
console.log('PASS Harmony Office metric unit tests. No device involved.');
