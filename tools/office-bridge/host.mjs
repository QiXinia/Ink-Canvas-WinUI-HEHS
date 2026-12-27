#!/usr/bin/env node
// One process, one isolated renderer, one pending request. No browser debugging socket.
import { spawn } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, realpathSync, rmSync } from 'node:fs';
import { createServer } from 'node:http';
import { dirname, join, resolve } from 'node:path';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';
import { setTimeout as delay } from 'node:timers/promises';
import contract from '../../shared/courseware/contract.json' with { type: 'json' };
import { rendererDigest } from '../check-mobile-office-results.mjs';
import { parseCall } from './protocol.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const root = realpathSync(resolve(here, '../..'));
const raw = join(root, 'harmony/entry/src/main/resources/rawfile/courseware');
const assets = new Map(Object.entries(contract.resources).flatMap(([mime, names]) => names.map(name => [name, mime])));
const fail = message => { throw new Error(message); };

export function readResource(name) {
  if (!assets.has(name) || !/^[\w.-]+$/.test(name)) fail('Unknown renderer resource');
  const file = join(raw, name);
  if (realpathSync(file) !== file) fail('Redirected renderer resource');
  return readFileSync(file);
}

export class ResourceSet {
  #files = new Map();
  add(name, mime, bytes) {
    if (!assets.has(name) || assets.get(name) !== mime || this.#files.has(name))
      fail('Invalid or duplicate renderer resource');
    if (!Buffer.isBuffer(bytes) || !bytes.equals(readResource(name))) fail('Resource bytes differ');
    this.#files.set(name, { mime, bytes: Buffer.from(bytes) });
  }
  static verified(resources) {
    if (resources.#files.size !== assets.size) fail('Incomplete renderer resources');
    const result = new Map();
    for (const [name, { mime, bytes }] of resources.#files) {
      if (!bytes.equals(readResource(name))) fail('Resource changed before launch');
      result.set(name, { mime, bytes: Buffer.from(bytes) });
    }
    const entry = result.get(contract.entry);
    const html = entry.bytes.toString('utf8').replace('</body>', '<script src="relay.js"></script></body>');
    result.set(contract.entry, { mime: entry.mime, bytes: Buffer.from(html) });
    result.set('relay.js', { mime: 'text/javascript', bytes: readFileSync(join(here, 'relay.js')) });
    return result;
  }
}

export async function launch(resources) {
  const files = ResourceSet.verified(resources);
  const digest = rendererDigest();
  const edge = ['C:/Program Files (x86)', 'C:/Program Files'].map(dir =>
    join(dir, 'Microsoft/Edge/Application/msedge.exe')).find(path => existsSync(path));
  if (!edge) fail('Microsoft Edge required');
  const profiles = join(root, 'artifacts/current-office-bridge');
  mkdirSync(profiles, { recursive: true });
  if (realpathSync(profiles) !== profiles) fail('Unexpected profile directory');
  const profile = mkdtempSync(join(profiles, 'profile-'));
  const prefix = '/' + randomUUID() + '/';
  let browser, origin, current, failure;
  let expected = 0, waiting = true, turn = Promise.withResolvers();
  const stop = reason => {
    failure ??= new Error(reason);
    turn.resolve(null);
  };
  const server = createServer(async (req, res) => {
    res.setHeader('Cache-Control', 'no-store');
    res.setHeader('X-Content-Type-Options', 'nosniff');
    res.setHeader('Referrer-Policy', 'no-referrer');
    if ('http://' + req.headers.host !== origin || !req.url.startsWith(prefix)) return res.writeHead(404).end();
    const path = req.url.slice(prefix.length);
    if (req.method === 'GET' && files.has(path)) {
      const { mime, bytes } = files.get(path);
      return res.writeHead(200, { 'Content-Type': mime }).end(bytes);
    }
    if (req.method !== 'POST' || req.headers.origin !== origin) return res.writeHead(403).end();
    try {
      if (path !== 'step' || req.headers['content-type'] !== 'application/json' || !waiting ||
          !(Number(req.headers['content-length']) <= 1500000)) fail('Invalid relay step');
      waiting = false;
      const parts = [];
      for await (const chunk of req) parts.push(chunk);
      const [id, result] = JSON.parse(Buffer.concat(parts).toString('utf8'));
      if (id !== expected || !['number', 'boolean', 'string'].includes(typeof result) && result !== null)
        fail('Invalid relay reply');
      turn.resolve({ res, result });
    } catch {
      res.writeHead(400).end();
      stop('Renderer error or blocked request');
    }
  });
  async function receive() {
    const timer = setTimeout(() => stop('Renderer timeout'), 45000);
    try {
      current = await turn.promise;
      if (failure) throw failure;
      return current.result;
    } finally { clearTimeout(timer); }
  }
  let closing;
  function close() { return closing ??= cleanup(); }
  const interrupted = () => {
    stop('Renderer interrupted');
    close().catch(() => {}).finally(() => process.exit(130));
  };
  async function cleanup() {
    current?.res.writeHead(204).end();
    server.close();
    server.closeAllConnections();
    if (browser?.pid && browser.exitCode === null && browser.signalCode === null) {
      const exited = new Promise(resolve => browser.once('exit', resolve));
      browser.kill();
      await Promise.race([exited, delay(5000, null, { ref: false })]);
    }
    if (dirname(profile) !== profiles || realpathSync(profile) !== profile) fail('Unexpected browser profile');
    rmSync(profile, { recursive: true, force: true, maxRetries: 10, retryDelay: 150 });
    process.off('SIGINT', interrupted);
    process.off('SIGTERM', interrupted);
    if (rendererDigest() !== digest) fail('Renderer changed during run');
    if (failure) throw failure;
  }
  process.once('SIGINT', interrupted);
  process.once('SIGTERM', interrupted);
  try {
    await new Promise((resolve, reject) => {
      server.once('error', reject);
      server.listen(0, '127.0.0.1', resolve);
    });
    origin = 'http://127.0.0.1:' + server.address().port;
    browser = spawn(edge, ['--headless=new', '--user-data-dir=' + profile, '--disable-background-networking',
      '--no-proxy-server', '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1',
      '--no-default-browser-check', '--no-first-run', '--disable-sync', origin + prefix + contract.entry],
    { windowsHide: true, stdio: 'ignore' });
    browser.once('error', () => stop('Edge launch failed'));
    browser.once('exit', () => { if (server.listening) stop('Edge exited unexpectedly'); });
    const userAgent = await receive();
    if (typeof userAgent !== 'string' || !userAgent.includes('Edg/')) fail('Unexpected browser');
    return {
      ready: true, browser: userAgent, digest, close,
      async invoke(source) {
        if (failure) throw failure;
        if (!current) fail('Concurrent Office calls');
        const packet = JSON.stringify(parseCall(source));
        const { res } = current;
        current = undefined;
        turn = Promise.withResolvers();
        expected++;
        waiting = true;
        res.writeHead(200, { 'Content-Type': 'application/json' }).end(packet);
        return receive();
      }
    };
  } catch (error) {
    await close();
    throw error;
  }
}

async function stdio() {
  const resources = new ResourceSet();
  const lines = createInterface({ input: process.stdin, crlfDelay: Infinity });
  let host;
  try {
    for await (const line of lines) {
      if (line.length > (host ? 500000 : 20000000)) fail('Excessive input');
      let input;
      try { input = JSON.parse(line); } catch { fail('Invalid protocol JSON'); }
      if (!host) {
        if (input?.start === true && Object.keys(input).length === 1) {
          host = await launch(resources);
          process.stdout.write(JSON.stringify(host) + '\n');
        } else if (typeof input?.data === 'string' && Object.keys(input).length === 3) {
          const bytes = Buffer.from(input.data, 'base64');
          if (bytes.toString('base64') !== input.data) fail('Expected canonical resource data');
          resources.add(input.name, input.mime, bytes);
        } else fail('Expected renderer resource');
      } else process.stdout.write(JSON.stringify(await host.invoke(input)) + '\n');
    }
  } finally {
    lines.close();
    await host?.close();
  }
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  stdio().catch(error => {
    console.error('Office relay failed:', error.message);
    process.exitCode = 1;
  });
}
