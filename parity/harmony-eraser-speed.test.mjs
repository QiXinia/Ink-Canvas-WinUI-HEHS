import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { matrixFromArray } from '@inkcanvas/core';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';

const fixture = JSON.parse(readFileSync(new URL('../shared/mobile/eraser-speed.json', import.meta.url), 'utf8'));
assert.equal(fixture.version, 1);
assert.ok(fixture.cases.length);
for (const { name, samples, scale, baseRadius } of fixture.cases) {
  test('area eraser follows shared speed curve: ' + name, () => {
    const ink = new InkController();
    ink.Tool = InkTool.Eraser;
    ink.ViewTransform = matrixFromArray([scale, 0, 0, scale, 0, 0]);
    ink.EraserRadius = baseRadius / scale;
    ink.SpeedEraserEnabled = true;
    const pointer = ([time, x, y]) => new PointerSample(1, x, y, 0.5, 0, 0, PointerKind.Mouse, time);
    for (const [i, sample] of samples.entries()) {
      if (i === 0) ink.onPointerDown(pointer(sample));
      else ink.onPointerMove(pointer(sample));
      const radius = ink.effectiveEraserRadius * scale;
      assert.ok(Math.abs(radius - sample[3]) < 0.001, 'sample ' + i + ': ' + radius + ' vs ' + sample[3]);
    }
    ink.onPointerUp(pointer(samples.at(-1)));
    assert.equal(ink.effectiveEraserRadius, ink.EraserRadius);
  });
}
