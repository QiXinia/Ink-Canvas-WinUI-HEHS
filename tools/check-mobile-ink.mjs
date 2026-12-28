import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { isDeepStrictEqual } from 'node:util';

const mode = process.argv[2] ?? '--check';
if (process.argv.length > 3 || !['--check', '--update'].includes(mode)) {
  throw new Error('Usage: node tools/check-mobile-ink.mjs [--check | --update]');
}
if (process.platform !== 'win32') {
  throw new Error('Regenerate these fixtures with the Windows SDK. The checked-in JSON is portable.');
}

const root = fileURLToPath(new URL('../', import.meta.url));
const fixtureFiles = ['ink-reference.json', 'ink-reference-enb.json'];
const prefix = 'MOBILE_INK_REFERENCE ';
const windows = spawnSync('dotnet', ['run', '--file', 'tools/MobileInkReference.cs', '-p:Platform=x64', '--verbosity', 'quiet'],
  { cwd: root, encoding: 'utf8', maxBuffer: 4 * 1024 * 1024 });
if (windows.error) throw windows.error;
if (windows.status !== 0) {
  throw new Error(`Windows ink reference failed (${windows.status ?? windows.signal})\n${windows.stderr}\n${windows.stdout}`);
}

const generated = new Map();
for (const line of windows.stdout.split(/\r?\n/)) {
  if (!line.startsWith(prefix)) continue;
  const split = line.indexOf(' ', prefix.length);
  const name = line.slice(prefix.length, split);
  assert.ok(fixtureFiles.includes(name) && !generated.has(name), 'Unexpected Windows fixture: ' + name);
  generated.set(name, JSON.parse(line.slice(split + 1)));
}
assert.equal(generated.size, fixtureFiles.length, 'The Windows reference must emit both fixture files');

for (const name of fixtureFiles) {
  const fixture = generated.get(name);
  const path = new URL(`../shared/mobile/${name}`, import.meta.url);
  if (mode === '--update') {
    const source = format(fixture) + '\n';
    assert.ok(Buffer.byteLength(source) < 256 * 1024, 'Oversized source fixture: ' + name);
    writeFileSync(path, source, 'utf8');
    continue;
  }
  const checkedIn = JSON.parse(readFileSync(path, 'utf8'));
  if (!isDeepStrictEqual(fixture, checkedIn)) {
    const differences = Object.keys({ ...checkedIn, ...fixture })
      .filter(key => !isDeepStrictEqual(checkedIn[key], fixture[key]));
    throw new Error(`${name} differs in ${differences.join(', ')}. Review the Windows behavior before regenerating with --update.`);
  }
}

const ink = generated.get(fixtureFiles[0]);
const enb = generated.get(fixtureFiles[1]);
console.log(`${mode === '--update' ? 'Generated' : 'Verified'} ${ink.pressure.cases.length} pressure curves, `
  + `${ink.pressure.calibrationCases.length} calibration cases, ${ink.strokes.length} stroke cases, `
  + `${ink.smartScript.geometry.length + ink.smartScript.cases.length} SmartScript cases, `
  + `and ${enb.expected.length} ENB pages using the current Windows implementation.`);

// Keep numerical sample rows and archive entry contents on one line for straightforward reviews.
function format(value, indent = 0) {
  const inline = Array.isArray(value) && value.every(item => item === null || typeof item !== 'object');
  if (value === null || typeof value !== 'object' || inline) return JSON.stringify(value);
  const isArray = Array.isArray(value);
  const elements = isArray ? value.map(item => format(item, indent + 2))
    : Object.entries(value).map(([key, item]) => `${JSON.stringify(key)}: ${format(item, indent + 2)}`);
  if (!elements.length) return isArray ? '[]' : '{}';
  const padding = ' '.repeat(indent + 2);
  return `${isArray ? '[' : '{'}\n${padding}${elements.join(`,\n${padding}`)}\n${' '.repeat(indent)}${isArray ? ']' : '}'}`;
}
