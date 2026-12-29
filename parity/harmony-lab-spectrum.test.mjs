import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { LabSpectrumEncoding as Encoding, LabSpectrumFormat as Format, labSpectrumEvent, labSpectrumRegion,
  measureLabSpectrumInterleaved420, measureLabSpectrumRgb, measureLabSpectrumYuv } from
  '../harmony/entry/src/main/ets/pages/LabSpectrumSample.ts';
import { readLabRequest } from '../harmony/entry/src/main/ets/pages/LabBridgeProtocol.ts';

const plane = (bytes, rowStride, pixelStride = 1) => ({ bytes, rowStride, pixelStride });
const srgb = value => value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
const video = value => value < 0.081 ? value / 4.5 : ((value + 0.099) / 1.099) ** (1 / 0.45);
const close = (actual, expected) => assert.ok(Math.abs(actual - expected) <= 1e-9, `${actual} differs from ${expected}`);
function methods(name, ...names) {
  const source = readFileSync(new URL(`../harmony/entry/src/main/ets/pages/${name}.ets`, import.meta.url), 'utf8');
  return names.map(item => {
    const method = source.match(new RegExp(`^  private (?:async )?${item}\\([^]*?^  }`, 'm'))?.[0];
    assert.ok(method, item);
    return method;
  }).join('\n');
}

test('BGRA and RGBA use documented channel order, linearize before averaging, and crop only the full-frame central columns', () => {
  const width = 101, height = 81, stride = 428;
  const roi = labSpectrumRegion(width, height);
  assert.deepEqual(roi, { x: 41, y: 33, width: 20, height: 16 });
  for (const format of [Format.Bgra8888, Format.Rgba8888]) {
    const data = new Uint8Array(stride * height).fill(255);
    for (let y = roi.y; y < roi.y + roi.height; y++) {
      for (let x = roi.x; x < roi.x + roi.width; x++) {
        const red = y % 2 ? 255 : 0;
        const blue = 32 + (x - roi.x);
        const rgba = format === Format.Bgra8888 ? [blue, 128, red, 255] : [red, 128, blue, 255];
        data.set(rgba, y * stride + x * 4);
      }
    }
    const result = measureLabSpectrumRgb(width, height, plane(data, stride, 4), format, Encoding.SrgbFull);
    assert.deepEqual(result.positions, Array.from({ length: 20 }, (_, i) => 41 + i));
    assert.ok(result.redLinear.every(value => value === 0.5));
    result.greenLinear.forEach(value => close(value, srgb(128 / 255)));
    result.blueLinear.forEach((value, index) => close(value, srgb((32 + index) / 255)));
    assert.equal(measureLabSpectrumRgb(width, height, plane(data, width * 4 - 1, 4), format, Encoding.SrgbFull), null);
  }
});

test('large spectra are capped at 256 bins and use a real, increasing center column for each averaged bin', () => {
  const width = 1601, height = 500, stride = width * 4;
  const region = labSpectrumRegion(width, height);
  const data = new Uint8Array(stride * height);
  for (let y = region.y; y < region.y + region.height; y++) {
    for (let x = region.x; x < region.x + region.width; x++) {
      data.set([0, 0, x % 2 ? 255 : 0, 255], y * stride + x * 4);
    }
  }
  const result = measureLabSpectrumRgb(width, height, plane(data, stride, 4), Format.Bgra8888, Encoding.SrgbFull);
  assert.equal(result.positions.length, 256);
  for (let i = 0; i < 256; i++) {
    const a = region.x + Math.floor(i * region.width / 256);
    const b = region.x + Math.floor((i + 1) * region.width / 256);
    assert.equal(result.positions[i], a + Math.floor((b - a - 1) / 2));
    if (i) assert.ok(result.positions[i] > result.positions[i - 1]);
    assert.equal(result.redLinear[i], b - a === 2 ? 0.5 : a % 2);
  }
  assert.equal(labSpectrumRegion(3, 20), null);
  assert.equal(labSpectrumRegion(80, 10), null);
  assert.equal(labSpectrumRegion(1920, 1080), null);
  assert.equal(labSpectrumRegion(8192, 100), null);
});

test('a column needs four opaque samples and may not be rescued by a nearby column or an extra byte', () => {
  const w = 16, h = 20, stride = 64;
  const region = labSpectrumRegion(w, h);
  const data = new Uint8Array(stride * h).fill(255);
  const sample = bytes => measureLabSpectrumRgb(w, h, plane(bytes, stride, 4), Format.Bgra8888, Encoding.SrgbFull);
  assert.equal(sample(data).positions.length, region.width);
  data[region.y * stride + region.x * 4 + 3] = 0;
  assert.equal(sample(data), null);
  assert.equal(sample(data.subarray(0, -1)), null);
});

test('limited and full YUV respect the defined matrix and transfer, and NV12 and NV21 never swap channels', () => {
  const w = 37, h = 31, yStride = 40, uvStride = 42, uvRows = Math.ceil(h / 2);
  const light = new Uint8Array(yStride * h).fill(120);
  const cb = new Uint8Array(uvStride * uvRows).fill(95);
  const cr = new Uint8Array(uvStride * uvRows).fill(177);
  const y = plane(light, yStride), u = plane(cb, uvStride, 2), v = plane(cr, uvStride, 2);
  const bt709 = measureLabSpectrumYuv(w, h, y, u, v, Encoding.Bt709Limited);
  const Y = (120 - 16) / 219, Cb = (95 - 128) / 224, Cr = (177 - 128) / 224;
  close(bt709.redLinear[0], video(Y + 1.5748 * Cr));
  close(bt709.blueLinear[0], video(Y + 1.8556 * Cb));
  assert.ok(bt709.greenLinear[0] > 0 && bt709.greenLinear[0] < bt709.redLinear[0]);
  const full = measureLabSpectrumYuv(w, h, y, u, v, Encoding.SrgbFull);
  close(full.redLinear[0], srgb((120 + 1.402 * (177 - 128)) / 255));
  close(full.blueLinear[0], srgb((120 + 1.772 * (95 - 128)) / 255));
  for (const format of [Format.Nv12, Format.Nv21]) {
    const packed = new Uint8Array(light.length + uvStride * uvRows);
    packed.set(light);
    for (let at = light.length; at < packed.length; at += 2) {
      packed.set(format === Format.Nv12 ? [95, 177] : [177, 95], at);
    }
    assert.deepEqual(measureLabSpectrumInterleaved420(w, h, packed, yStride, uvStride, format, Encoding.Bt709Limited), bt709);
    assert.equal(measureLabSpectrumInterleaved420(w, h, packed.subarray(1), yStride, uvStride, format, Encoding.Bt709Limited), null);
  }
});

test('the native reader requires a source-frame color space and never substitutes a display surface or HDR guess', async () => {
  const source = readFileSync(new URL('../harmony/entry/src/main/ets/pages/LabCameraPreview.ets', import.meta.url), 'utf8');
  const encoding = source.match(/^function spectrumEncoding\([^]*?^}/m)?.[0];
  const body = methods('LabCameraPreview', 'spectrumFromFrame');
  const colorSpaceManager = { ColorSpace: { SRGB: 4, SRGB_LIMIT: 15, BT601_EBU: 7, BT601_SMPTE_C: 8,
    BT601_EBU_LIMIT: 17, BT601_SMPTE_C_LIMIT: 18, BT709: 6, BT709_LIMIT: 16 } };
  const names = ['colorSpaceManager', 'LabSpectrumEncoding', 'LabSpectrumFormat', 'labSpectrumRegion',
    'measureLabSpectrumRgb', 'measureLabSpectrumInterleaved420', 'measureLabSpectrumYuv'];
  const Camera = new Function(...names, `${stripTypeScriptTypes(encoding)}\nreturn ${stripTypeScriptTypes(`class Camera {${body}}`)}`)(
    colorSpaceManager, Encoding, Format, labSpectrumRegion, measureLabSpectrumRgb, measureLabSpectrumInterleaved420, measureLabSpectrumYuv);
  const w = 31, h = 22, raw = new Uint8Array(w * h * 4).fill(255);
  let reads = 0;
  const image = { size: { width: w, height: h }, colorSpace: 0, format: Format.Bgra8888,
    getBufferData() { reads++; return { byteBuffer: raw.buffer, rowStride: [w * 4], pixelStride: [4] }; } };
  const camera = new Camera();
  assert.equal(await camera.spectrumFromFrame({ labColorSpace: 0 }, image), null);
  assert.equal(await camera.spectrumFromFrame({ labColorSpace: 4 }, { ...image, colorSpace: 9 }), null);
  assert.equal(await camera.spectrumFromFrame({ labColorSpace: 4 }, { ...image, format: 2000 }), null);
  assert.equal(reads, 0);
  const reading = await camera.spectrumFromFrame({ labColorSpace: 4 }, image);
  assert.ok(reading.positions.every(x => x >= labSpectrumRegion(w, h).x));
  assert.ok(reading.redLinear.every(value => value === 1));
  assert.equal(reads, 1);
});

test('the native preview limits spectroscopy reads to 5 Hz and keeps only one read in flight', () => {
  const body = methods('LabCameraPreview', 'beginRead');
  const Camera = new Function('LAB_SPECTRUM_RATE_LIMIT', 'LAB_CAMERA_RATE_LIMIT', 'LabCameraPath',
    `return ${stripTypeScriptTypes(`class Camera {${body}}`)}`)(5, 10, { Unset: 0 });
  const controller = {};
  const preview = Object.assign(new Camera(), { nextRead: 0, path: 0, rate: 15, spectroscopy: true,
    accepts: value => value === controller });
  assert.equal(preview.beginRead(controller, 1, 1000), true);
  assert.equal(preview.beginRead(controller, 1, 1200), false);
  preview.reading = false;
  assert.equal(preview.beginRead(controller, 1, 1199), false);
  assert.equal(preview.beginRead(controller, 1, 1200), true);
  preview.reading = false;
  assert.equal(preview.beginRead({}, 1, 1400), false);
});

test('an exclusive optical run exports only monotonic scalar spectra and omits missing exposure', () => {
  const request = (sources, rate) => readLabRequest(JSON.stringify({ type: 'start', run: 9, sources, rate }));
  assert.ok(request(['spectroscopy'], 5));
  assert.ok(request(['spectroscopy'], 1));
  assert.equal(request(['spectroscopy'], 6), null);
  assert.equal(request(['spectroscopy'], 0), null);
  assert.equal(request(['spectroscopy', 'camera'], 3), null);
  assert.equal(request(['audio', 'spectroscopy'], 3), null);
  assert.equal(readLabRequest(JSON.stringify({type:'cameraControl',torch:true,exposure:1})), null);

  const body = methods('PhysicsLabPanel', 'opticalTime', 'sendSpectrum', 'stopRun');
  const Host = new Function('labSpectrumEvent', `return ${stripTypeScriptTypes(`class Host { ${body} }`)}`)(labSpectrumEvent);
  const sent = [];
  const me = Object.assign(new Host(), { visible: true, cameraOpen: true, cameraSource: 'spectroscopy',
    cameraStarted: 500, cameraLast: -1, run: 9, motion: { stop() {} }, location: { stop() {} },
    audio: { stopCapture() {}, stopTone() {} }, send: json => sent.push(JSON.parse(json)) });
  const numeric = { positions: [8, 9], redLinear: [0, .25], greenLinear: [0, 1], blueLinear: [0, 0],
    pixels: new Uint8Array([12, 24, 48]) };
  me.sendSpectrum(numeric, { iso: 100, aperture: NaN, shutterSpeed: 1 / 250 }, 700);
  me.sendSpectrum(numeric, {}, 600);
  me.stopRun();
  me.sendSpectrum(numeric, {}, 950);
  assert.deepEqual(sent, [{ type: 'spectrum', run: 9, t: 0.2, positions: [8, 9], redLinear: [0, .25], greenLinear: [0, 1],
    blueLinear: [0, 0], iso: 100, shutterSpeed: 1 / 250 }, { type: 'stopped', run: 9, source: 'spectroscopy' }]);
});
