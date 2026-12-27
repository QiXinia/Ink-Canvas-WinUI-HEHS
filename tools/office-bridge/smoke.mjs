// Exercise the Android line protocol without a JVM or device.
import { strict as assert } from 'node:assert';
import { spawn } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { createInterface } from 'node:readline';
import { once } from 'node:events';
import contract from '../../shared/courseware/contract.json' with { type: 'json' };
import { rendererDigest } from '../check-mobile-office-results.mjs';

const child = spawn(process.execPath, [fileURLToPath(new URL('host.mjs', import.meta.url))],
  { windowsHide: true, stdio: ['pipe', 'pipe', 'inherit'] });
const exited = once(child, 'exit');
const lines = createInterface({ input: child.stdout, crlfDelay: Infinity })[Symbol.asyncIterator]();
const send = value => child.stdin.write(JSON.stringify(value) + '\n');
async function receive() {
  const { value, done } = await lines.next();
  assert.ok(!done, 'Relay closed prematurely');
  return JSON.parse(value);
}
try {
  for (const [mime, names] of Object.entries(contract.resources)) {
    for (const name of names) {
      const path = new URL('../../harmony/entry/src/main/resources/rawfile/courseware/' + name, import.meta.url);
      send({ name, mime, data: readFileSync(path).toString('base64') });
    }
  }
  send({ start: true });
  const ready = await receive();
  assert.equal(ready.ready, true);
  assert.equal(ready.digest, rendererDigest());
  for (const call of ["!!window.courseware && typeof window.courseware.open === 'function'", '!!window.courseware']) {
    send(call);
    assert.equal(await receive(), true);
  }
  send('window.courseware.close()');
  await receive();
  console.log(ready);
} finally {
  child.stdin.end();
  assert.equal((await exited)[0], 0);
}
