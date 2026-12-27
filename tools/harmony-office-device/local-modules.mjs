// Link only the four generated, local HAR source modules. This build never runs ohpm install.
import assert from 'node:assert/strict';
import { readFileSync, realpathSync, mkdirSync, symlinkSync } from 'node:fs';
import { basename, dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = realpathSync(process.cwd());
const parent = fileURLToPath(new URL('../../artifacts/current-harmony-office-device', import.meta.url));
assert.equal(dirname(root), parent);
assert.match(basename(root), /^work-[a-zA-Z0-9_-]+$/);
const modules = ['core', 'ink', 'platform', 'features'];
for (const owner of ['entry', ...modules]) {
  const pkg = JSON.parse(readFileSync(join(root, owner, 'oh-package.json5'), 'utf8'));
  for (const [name, target] of Object.entries(pkg.dependencies)) {
    const id = name.split('/')[1];
    assert(modules.includes(id) && name === '@inkcanvas/' + id && target === 'file:../' + id);
    const path = join(root, id);
    assert.equal(realpathSync(path), path);
    const dir = join(root, owner, 'oh_modules', '@inkcanvas');
    mkdirSync(dir, { recursive: true });
    assert.equal(realpathSync(dir), dir);
    symlinkSync(path, join(dir, id), process.platform === 'win32' ? 'junction' : 'dir');
  }
}
