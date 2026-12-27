// Test-only implementations of the Kit calls used by the unmodified ArkTS probe.
import { strict as assert } from 'node:assert';
import { createHash } from 'node:crypto';
import { deflateSync } from 'node:zlib';
import { pdfKit } from './images.mjs';
import { ResourceSet, readResource } from '../office-bridge/host.mjs';
import contract from '../../shared/courseware/contract.json' with { type: 'json' };
export { image } from './images.mjs';
export { util, process } from '../../parity/node/arkts-shim.mjs';

export const NAMES = [];
export const common = {}, fileUri = {}, xml = {}, LengthMetricsUnit = {};
export const calls = {};
let relay, nextDescriptor = 1, failed = false;
const cache = new Map(), handles = new Map(), short = new Set();
const read = path => {
  assert.ok(cache.has(path), 'Unknown memory file');
  return cache.get(path);
};

export function context(host, { rows, files }) {
  relay = host;
  NAMES.push(...rows.map(row => row.name));
  return {
    cacheDir: '/cache',
    resourceManager: {
      async getRawFileContent(asset) {
        const prefix = 'office-device/';
        const name = asset.slice(prefix.length);
        assert.ok(asset.startsWith(prefix) && Object.hasOwn(files, name), 'Unknown test resource');
        return Buffer.from(files[name], 'base64');
      }
    }
  };
}

export function ensureClosed() {
  assert.equal(handles.size, 0, 'Unclosed file');
  assert.equal(cache.size, 0, 'Unremoved memory file');
  assert.ok(!failed, 'Unsupported call or native fallback');
}

export function stageInput(index, bytes, shortRead = false) {
  const path = '/cache/probe-2-' + index + '.bin';
  cache.set(path, Buffer.from(bytes));
  if (shortRead) short.add(path);
  return path;
}

export const webview = {
  WebviewController: class {
    async runJavaScript(source) {
      try {
        const response = await relay.invoke(source);
        const name = /^courseware\.([a-zA-Z]+)/.exec(source)?.[1] ?? 'ready';
        calls[name] = (calls[name] ?? 0) + 1;
        return JSON.stringify(response);
      } catch (error) {
        failed = true;
        throw error;
      }
    }
  }
};

export async function readOfficePackage() {
  failed = true;
  throw new Error('Native presentation fallback must not satisfy the browser probe');
}

export const fileIo = {
  OpenMode: { READ_ONLY: 0, WRITE_ONLY: 1, CREATE: 2, TRUNC: 4 },
  openSync(path, mode) {
    assert.ok(/^\/cache\/probe-\d+-\d+\.(bin|pdf)$/.test(path));
    const fd = nextDescriptor++;
    if (mode === 7) handles.set(fd, { path, chunks: [] });
    else {
      assert.equal(mode, 0);
      handles.set(fd, { path, bytes: read(path), offset: 0 });
    }
    return { fd };
  },
  async open(path, mode) { return fileIo.openSync(path, mode); },
  statSync(path) { return { size: read(path).length }; },
  async stat(fd) {
    const file = handles.get(fd);
    return { size: file.bytes.length + Number(short.has(file.path)) };
  },
  async read(fd, buffer, { length }) {
    const file = handles.get(fd);
    const part = file.bytes.subarray(file.offset, file.offset + length);
    new Uint8Array(buffer).set(part);
    file.offset += part.length;
    return part.length;
  },
  writeSync(fd, buffer) {
    handles.get(fd).chunks.push(Buffer.from(new Uint8Array(buffer)));
    return buffer.byteLength;
  },
  closeSync({ fd }) {
    const file = handles.get(fd);
    if (file.chunks) cache.set(file.path, Buffer.concat(file.chunks));
    handles.delete(fd);
  },
  async close(file) { fileIo.closeSync(file); },
  accessSync(path) { return cache.has(path); },
  unlinkSync(path) { short.delete(path); assert.ok(cache.delete(path)); }
};

export const pdfService = pdfKit(read);
export const zlib = {
  ReturnStatus: { OK: 0 },
  async createZip() {
    return {
      compressBound: size => 1024 + size * 2,
      compress(dest, source) {
        const bytes = deflateSync(new Uint8Array(source));
        new Uint8Array(dest).set(bytes);
        return { status: 0, destLen: bytes.length };
      }
    };
  }
};
export const cryptoFramework = {
  createMd(algorithm) {
    assert.equal(algorithm, 'SHA256');
    const hash = createHash('sha256');
    return { update: ({ data }) => hash.update(data), digest: () => ({ data: hash.digest() }) };
  }
};

export function intercept(officeRendererResource, rendererUrl) {
  assert.equal(rendererUrl, contract.origin + contract.entry);
  globalThis.canIUse = name => name === 'SystemCapability.OfficeService.PDFService.Core';
  globalThis.$rawfile = name => name;
  globalThis.WebResourceResponse = class {
    setResponseData(data) { this.data = data; }
    setResponseMimeType(mime) { this.mime = mime; }
    setResponseEncoding(encoding) { this.encoding = encoding; }
    setResponseCode(code) { this.code = code; }
    setReasonMessage(reason) { this.reason = reason; }
    setResponseIsReady(ready) { this.ready = ready; }
  };
  const resources = new ResourceSet();
  for (const name of Object.values(contract.resources).flat()) {
    const result = officeRendererResource(contract.origin + name);
    assert.ok(result.ready && result.code === 200 && result.data === 'courseware/' + name);
    if (result.mime !== 'application/gzip') assert.equal(result.encoding, 'utf-8');
    resources.add(name, result.mime, readResource(name));
  }
  for (const url of ['file:///renderer.js', 'https://other.invalid/renderer.html',
    contract.origin + '../renderer.html', rendererUrl + '?x=1', contract.origin + 'relay.js']) {
    const result = officeRendererResource(url);
    assert.ok(result.ready && result.code === 404 && result.data === '');
  }
  return resources;
}
