import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { trackPaper, previewCorners } from '../harmony/entry/src/main/ets/pages/PaperTracker.ts';

const cases = JSON.parse(readFileSync(new URL('../shared/mobile/paper-tracking.json', import.meta.url), 'utf8'));
for (const c of cases) {
  test('LiveScan shared frame · ' + c.name, () => {
    const bytes = new Uint8Array(c.stride * c.h).fill(c.bg);
    const [l, t, r, b] = c.rect;
    for (let y = t; y <= b; y++) {
      for (let x = l; x <= r; x++) bytes[y * c.stride + x * c.step] = c.fg;
    }
    const raw = trackPaper(bytes, c.w, c.h, c.stride, c.step);
    const actual = previewCorners(raw, [], c.rotation, c.front);
    assert.equal(actual.length, c.expected.length);
    actual.forEach((n, i) => assert.ok(Math.abs(n - c.expected[i]) < 1e-8));
  });
}
