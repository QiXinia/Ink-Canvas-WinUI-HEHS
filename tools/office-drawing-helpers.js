(() => {
  'use strict';
  const report = { browser: navigator.userAgent, passed: [] };
  const api = window.courseware;
  const assert = (ok, message) => { if (!ok) throw new Error(message); };
  async function check(name, callback) {
    try { await callback(); report.passed.push(name); }
    catch (error) { report.error = (report.error || '') + '\n' + name + '\n' + (error.stack ?? error); }
    finally { api.close(); }
  }
  async function receive(id) {
    for (let i = 0; i < 3000; i++) {
      const status = api.status(id);
      if (status === 'ok') {
        let value = '';
        for (;;) {
          const chunk = api.take(id, value.length, 131072);
          value += chunk;
          if (chunk.length < 131072) break;
        }
        api.clearResult();
        return JSON.parse(value);
      }
      if (status) throw new Error(status);
      await new Promise(resolve => setTimeout(resolve, 10));
    }
    throw new Error('Timeout waiting for page');
  }
  async function open(name, mutate) {
    const response = await fetch('office/slides-' + name);
    assert(response.ok, 'Missing fixture ' + name);
    let bytes = new Uint8Array(await response.arrayBuffer());
    if (mutate) {
      const zip = await JSZip.loadAsync(bytes);
      const path = 'ppt/slides/slide1.xml';
      const doc = await officeContent.read(zip, path);
      await mutate(doc, zip);
      zip.file(path, officeContent.serialize(doc));
      bytes = await zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE' });
    }
    assert(api.begin(bytes.length), 'Cannot stage presentation');
    for (let i = 0; i < bytes.length; i += 16384) {
      assert(api.append(btoa(String.fromCharCode(...bytes.subarray(i, i + 16384)))), 'Transfer');
    }
    const [, , frame] = await receive(api.open(name.split('.').pop(), 0));
    api.commit();
    return await pixels(frame);
  }
  async function pixels(frame) {
    const bytes = Uint8Array.from(atob(frame[0]), c => c.charCodeAt(0));
    const bitmap = await createImageBitmap(new Blob([bytes], { type: 'image/jpeg' }));
    const canvas = document.createElement('canvas');
    canvas.width = bitmap.width;
    canvas.height = bitmap.height;
    const ctx = canvas.getContext('2d');
    ctx.drawImage(bitmap, 0, 0);
    bitmap.close();
    const { width, height } = canvas;
    const data = ctx.getImageData(0, 0, width, height).data;
    canvas.width = canvas.height = 0;
    const rgb = (x, y) => {
      const i = (Math.round(y * height / 1350) * width + Math.round(x * width / 1800)) * 4;
      return [data[i], data[i + 1], data[i + 2]];
    };
    return { rgb, width, dark: (x, y) => Math.max(...rgb(x, y)) < 157,
      blue: (x, y) => { const [r, g, b] = rgb(x, y); return b - r > 65 && r < 170; } };
  }
  const all = (node, name) => [...node.getElementsByTagNameNS('*', name)];
  const between = (a, b, predicate) => {
    let count = 0;
    for (let i = a; i <= b; i++) if (predicate(i)) count++;
    return count;
  };
  window.drawingChecks = { api, report, assert, check, receive, open, pixels, all, between };
})();
