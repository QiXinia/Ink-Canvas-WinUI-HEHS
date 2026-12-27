import assert from 'node:assert/strict';
import { readFileSync, writeFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { resolve } from 'node:path';
import { InkColor, matrixFromArray } from '@inkcanvas/core';
import { captureInkAction, parseInkAction, encodeInkAction, placeInkAction }
  from '../harmony/entry/src/main/ets/pages/InkCastAction.ts';

const [directory, dll, java, classpath] = process.argv.slice(2);
const sample = resolve('samples/InkCast/lesson.inkaction.json');
const probe = 'hehs.inkcanvas.qiqi.plugins.InkCastInteropProbeKt';

function run(program, args) {
  const result = spawnSync(program, args, { stdio: 'inherit', windowsHide: true, timeout: 20000 });
  if (result.error) throw result.error;
  assert.equal(result.status, 0);
}
function harmony(input, output) {
  const incoming = parseInkAction(readFileSync(input, 'utf8'));
  const strokes = placeInkAction(incoming, 1200, 600, matrixFromArray([1, 0, 0, 1, 300, 150]));
  strokes[2].Attributes.Color = InkColor.fromPackedArgb(0xfffacc15);
  strokes[2].ShapeSource = { GroupId: 'private', Provider: 'test', Definition: 'never-export-me' };
  writeFileSync(output, encodeInkAction(captureInkAction(strokes)));
}
const edit = {
  windows: (input, output) => run('dotnet', [dll, 'edit', input, output]),
  android: (input, output) => run(java, ['-cp', classpath, probe, 'edit', input, output]),
  harmony
};

function check(file, visited) {
  const text = readFileSync(file, 'utf8');
  assert.doesNotMatch(text, /never-export-me|FileId|ShapeSource|ObjectFrame|LayerOrder|InkLayerIndex|"Id"/);
  const strokes = parseInkAction(text).Strokes;
  const expected = parseInkAction(readFileSync(sample, 'utf8')).Strokes;
  if (visited.includes('windows')) expected[0].Color = 0xffc2410c;
  if (visited.includes('android')) expected[1].Color = 0xffa21caf;
  if (visited.includes('harmony')) expected[2].Color = 0xfffacc15;
  assert.equal(strokes.length, expected.length);
  for (const [i, stroke] of strokes.entries()) {
    const source = expected[i];
    assert.equal(stroke.Color, source.Color);
    assert.equal(stroke.Width, source.Width);
    assert.equal(stroke.Points.length, source.Points.length);
    assert.equal(!!stroke.Shape, !!source.Shape);
    assert.equal(!!stroke.Highlighter, !!source.Highlighter);
    assert.equal(stroke.Taper ?? 0, source.Taper ?? 0);
    assert.equal(stroke.Nib ?? 0, source.Nib ?? 0);
    assert.ok(Math.abs((stroke.NibRotation ?? 0) - (source.NibRotation ?? 0)) < 1e-5);
    for (const [row, actual] of stroke.Points.entries()) {
      assert.equal(actual.length, source.Points[row].length);
      for (const [n, value] of actual.entries()) assert.ok(Math.abs(value - source.Points[row][n]) < 1e-4);
    }
  }
  assert.equal(strokes[2].HighlighterAlpha, 96);
  assert.equal(strokes[4].InkWashSeed, 1949);
  assert.ok(Math.abs(strokes[4].InkWash.Angle - 44) < 1e-4);
}

for (const order of [['windows', 'android', 'harmony', 'windows'], ['windows', 'harmony', 'android', 'windows']]) {
  let input = sample;
  const visited = [];
  for (const platform of order) {
    const output = resolve(directory, platform + '.inkaction.json');
    edit[platform](input, output);
    visited.push(platform);
    check(output, visited);
    input = output;
  }
  console.log('PASS ' + order.join(' -> ') + ' · editable strokes, pen data and metadata filtering');
}

if (process.argv[6] === 'loopback') {
  const { loopback, pageLoopback } = await import('./inkcast-network.mjs');
  for (const platform of ['harmony', 'android', 'scan']) {
    await pageLoopback(platform, dll, java, classpath, probe);
    console.log('PASS TLS · ' + platform + ' page control · approval, both limits, status and close');
  }
  for (const platform of ['harmony', 'android', 'scan', 'small']) {
    for (const mode of ['push', 'pull']) {
      const output = resolve(directory, platform + '-' + mode + '.inkaction.json');
      await loopback(platform, mode, dll, java, classpath, probe, sample, output);
      check(output, []);
      console.log('PASS TLS · ' + platform + ' ' + mode + ' · confirmed, private loopback only');
    }
  }
}
