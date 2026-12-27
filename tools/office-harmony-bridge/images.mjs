import { strict as assert } from 'node:assert';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';
import { inflateSync } from 'node:zlib';
import { EDGE } from '../harmony-office-device/probe/ProbeMetrics.ts';

let decode, exported;
const handles = new Set();

export async function startImages(suite) {
  assert.ok(['smoke', 'full'].includes(suite));
  const script = fileURLToPath(new URL('images.py', import.meta.url));
  const child = spawn('python.exe', ['-I', '-B', '-u', script, suite],
    { windowsHide: true, stdio: ['pipe', 'pipe', 'inherit'] });
  const exit = once(child, 'exit');
  const lines = createInterface({ input: child.stdout, crlfDelay: Infinity })[Symbol.asyncIterator]();
  async function receive() {
    const { value, done } = await lines.next();
    assert.ok(!done, 'Image helper exited');
    const result = JSON.parse(value);
    assert.ok(!result.failed, 'Image/PDF verification failed');
    return result;
  }
  decode = (kind, bytes) => {
    child.stdin.write(JSON.stringify({ kind, edge: EDGE, data: Buffer.from(bytes).toString('base64') }) + '\n');
    return receive();
  };
  async function close() {
    child.stdin.end();
    assert.equal((await exit)[0], 0);
    assert.equal(handles.size, 0, 'Unreleased image or PDF');
  }
  try {
    const { rows, files, ...info } = await receive();
    return { rows, files, info, close };
  } catch (error) {
    await close();
    throw error;
  }
}

class Handle {
  constructor() { handles.add(this); }
  release() { assert.ok(handles.delete(this), 'Duplicate release'); }
  check() { assert.ok(handles.has(this), 'Released handle'); }
}

class PixelMap extends Handle {
  constructor(sample, scaled = false) {
    super();
    this.sample = sample;
    this.scaled = scaled;
  }
  async getImageInfo() {
    this.check();
    const { width, height } = await this.sample;
    return { size: this.scaled ? { width: EDGE, height: EDGE } : { width, height },
      pixelFormat: 'RGBA', alphaType: 'UNPREMUL' };
  }
  async createScaledPixelMap(x, y, quality) {
    const { size } = await this.getImageInfo();
    assert.equal(Math.floor(size.width * x), EDGE);
    assert.equal(Math.floor(size.height * y), EDGE);
    assert.equal(quality, 'LOW');
    return new PixelMap(this.sample, true);
  }
  getPixelBytesNumber() {
    this.check();
    assert.ok(this.scaled);
    return EDGE * EDGE * 4;
  }
  async readPixelsToBuffer(buffer) {
    const length = this.getPixelBytesNumber();
    const pixels = inflateSync(Buffer.from((await this.sample).rgba, 'base64'), { maxOutputLength: length });
    assert.equal(pixels.length, length);
    new Uint8Array(buffer).set(pixels);
  }
}

export const image = {
  AntiAliasingLevel: { LOW: 'LOW' }, PixelMapFormat: { RGBA_8888: 'RGBA' },
  AlphaType: { OPAQUE: 'OPAQUE', PREMUL: 'PREMUL' },
  createImageSource(buffer) {
    const handle = new Handle();
    handle.createPixelMap = async () => {
      handle.check();
      return new PixelMap(await decode('image', buffer));
    };
    return handle;
  }
};

export function pdfKit(read) {
  return {
    ParseResult: { PARSE_SUCCESS: 0, PARSE_ERROR_PASSWORD: 1 },
    BoxType: { BOX_CROP: 'crop', BOX_MEDIA: 'media' },
    PdfDocument: class extends Handle {
      loadDocument(path, password) {
        assert.equal(password, '');
        this.bytes = read(path);
        // Only the writer's own in-memory PDFs enter here. PDFKit.open needs its count
        // synchronously. Reconcile the declared count with MuPDF's independent parser.
        this.count = Number(/\/Type \/Pages \/Kids \[.+?\] \/Count (\d+)/.exec(this.bytes.subarray(0, 512).toString('latin1'))?.[1]);
        assert.ok(this.count >= 1 && this.count <= 4);
        return 0;
      }
      getPageCount() { this.check(); return this.count; }
      async sample(index) {
        this.pages ??= await decode('pdf', this.bytes);
        assert.equal(this.pages.length, this.count);
        exported = { bytes: this.bytes, pages: this.pages };
        return this.pages[index];
      }
      getPage(index) {
        this.check();
        assert.ok(index >= 0 && index < this.count);
        const handle = new Handle();
        handle.getRotation = () => 0;
        handle.getBox = () => {
          handle.check();
          const [left, bottom, right, top] = this.pages[index].box;
          return { left, bottom, right, top };
        };
        handle.getPagePixelMap = () => new PixelMap(this.sample(index));
        return handle;
      }
      releaseDocument() { this.release(); }
    }
  };
}

// The probe releases its PDF after validating ink attributes. Keep just that one output
// in memory until the application bridge removes the editable stamps from a copy.
export function takeExport() {
  const result = exported;
  exported = undefined;
  return result;
}

export async function checkClean(bytes, original) {
  const clean = await decode('clean', bytes);
  assert.deepEqual(clean, original.map(({ box, background }) => ({ box, background })));
}
