import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { existsSync, lstatSync, mkdirSync, readFileSync, realpathSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { candidates } from './sources.mjs';

export const digest = bytes => createHash('sha256').update(bytes).digest('hex');
export const plan = digest(JSON.stringify(candidates));
export const directory = fileURLToPath(new URL('../../artifacts/current-office-paired', import.meta.url));
export const lock = new URL('files.json', import.meta.url);
export const json = path => JSON.parse(readFileSync(path, 'utf8'));
export function local(name) {
  assert(/^[a-z0-9-]+(?:\.[a-z0-9-]+)*$/i.test(name));
  mkdirSync(directory, { recursive: true });
  assert.equal(realpathSync(directory), directory);
  const path = join(directory, name);
  const stat = lstatSync(path, { throwIfNoEntry: false });
  if (stat) assert(!stat.isSymbolicLink() && stat.nlink === 1 && stat.isFile() && realpathSync(path) === path);
  return path;
}

export function pins() {
  assert(existsSync(lock), 'No reviewed paired file list');
  const { source, files } = json(lock);
  assert.equal(source, plan);
  assert.deepEqual(files.map(f => f.name), candidates.map(c => c.name));
  const admitted = files.filter(f => f.status === 'selected');
  assert(admitted.length && new Set(admitted.map(f => f.office.sha256)).size === admitted.length);
  return admitted;
}
