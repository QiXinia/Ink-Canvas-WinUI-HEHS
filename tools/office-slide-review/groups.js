// Test real PPT conversion with a generated hierarchy, in the isolated synthetic probe only.
(async () => {
  const api = window.courseware;
  const checks = {};
  const NativeWorker = window.Worker;
  window.Worker = class extends NativeWorker {
    constructor(...args) {
      super(...args);
      this.addEventListener('message', ({ data }) => {
        if (!data?.bytes) return;
        const maps = data.colorMaps;
        checks['worker returns roles'] = maps?.get(1026)?.join() === 'dk1,lt1,dk2,lt2';
        checks['master references kept'] = maps?.size === 7 && maps.get(1026) === maps.get(1027);
      });
    }
  };
  async function run(id) {
    for (let i = 0; i < 3000; i++) {
      const state = api.status(id);
      if (state === 'ok') {
        let json = '';
        for (;;) {
          const chunk = api.take(id, json.length, 32768);
          json += chunk;
          if (chunk.length < 32768) break;
        }
        api.clearResult();
        return JSON.parse(json);
      }
      if (state) throw new Error(state);
      await new Promise(resolve => setTimeout(resolve, 10));
    }
    throw Error('timeout');
  }
  async function inspect(frame) {
    const bytes = Uint8Array.from(atob(frame[0]), c => c.charCodeAt(0));
    const image = await createImageBitmap(new Blob([bytes], { type: 'image/jpeg' }));
    const canvas = document.createElement('canvas');
    canvas.width = image.width;
    canvas.height = image.height;
    const ctx = canvas.getContext('2d', { willReadFrequently: true });
    ctx.drawImage(image, 0, 0);
    image.close();
    const pixel = (x, y) => ctx.getImageData(Math.round(x * canvas.width / 720),
      Math.round(y * canvas.height / 540), 1, 1).data;
    if (canvas.width > 600) await fetch('office/groups.ppt-0.jpg', { method: 'POST', body: bytes });
    const green = pixel(290, 260);
    const background = pixel(155, 120);
    const outside = pixel(66, 120);
    const width = canvas.width;
    checks['green ellipse ' + width] = green[1] > 185 && green[0] < 95 && green[2] < 95;
    checks['outer fill ' + width] = background[0] < 240 && background[2] > background[0] + 12;
    checks['outside ' + width] = outside[0] > 240 && outside[1] > 240 && outside[2] > 240;
    checks['nested bars ' + width] = Array.from({ length: 5 }, (_, i) => {
      const rgb = pixel(395 + i * 28, 300);
      return rgb[2] > 170 && rgb[0] < 90 && rgb[1] < 90;
    }).every(Boolean);
  }
  try {
    const bytes = new Uint8Array(await (await fetch('office/groups.ppt')).arrayBuffer());
    if (!api.begin(bytes.length)) throw Error('input');
    for (let i = 0; i < bytes.length; i += 16384) {
      if (!api.append(btoa(String.fromCharCode(...bytes.subarray(i, i + 16384))))) throw Error('chunk');
    }
    const [count, index, first] = await run(api.open('ppt', 0));
    api.commit();
    checks.page = count === 1 && index === 0;
    await inspect(first);
    await inspect(await run(api.page(0, 0, 360)));
    checks.text = (await run(api.textPage(0))).join(' ').includes('Nested');
    await window.checkSlideText(checks);
    await window.checkSlideTemplates(checks);
    await fetch('report', { method: 'POST', body: JSON.stringify({ checks }) });
  } catch (error) {
    await fetch('report', { method: 'POST', body: JSON.stringify({ error: String(error) }) });
  } finally {
    window.Worker = NativeWorker;
    api.close();
  }
})();
