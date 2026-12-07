(() => {
  'use strict';
  const commands = new Map([
    ['Midpoint', 'midpoint'], ['Segment', 'segment'], ['Line', 'line'], ['Ray', 'ray'],
    ['Circle', 'circle'], ['Polygon', 'polygon'], ['Polyline', 'polyline'], ['Vector', 'segment'],
    ['OrthogonalLine', 'perpendicular'], ['PerpendicularLine', 'perpendicular'], ['ParallelLine', 'parallel']
  ]);
  const limit = 1024 * 1024;

  async function read(bytes) {
    const zip = await JSZip.loadAsync(bytes);
    const entry = zip.file('geogebra.xml') ?? zip.file('construction.xml');
    if (!entry) throw new Error('GGB 文件缺少构造文档');
    const xml = await new Promise((resolve, reject) => {
      let size = 0;
      let text = '';
      const stream = entry.internalStream('uint8array');
      const decoder = new TextDecoder('utf-8', { fatal: true });
      stream.on('data', chunk => {
        if ((size += chunk.length) > limit) {
          stream.pause();
          reject(new Error('GGB 构造文档超过 1 MiB'));
          return;
        }
        try { text += decoder.decode(chunk, { stream: true }); } catch (error) { stream.pause(); reject(error); }
      });
      stream.on('error', reject);
      stream.on('end', () => {
        try { resolve(text + decoder.decode()); } catch (error) { reject(error); }
      });
      stream.resume();
    });
    if (/<!\s*(DOCTYPE|ENTITY)/i.test(xml)) throw new Error('GGB 构造文档包含实体声明');
    const doc = new DOMParser().parseFromString(xml, 'application/xml');
    const construction = doc.documentElement.querySelector(':scope > construction');
    if (!construction || doc.querySelector('parsererror')) throw new Error('GGB 构造文档无效');
    const nodes = [...construction.children];
    if (nodes.length > 1500) throw new Error('GGB 构造对象过多');
    const points = [];
    const shapes = [];
    const elements = new Map(nodes.filter(node => node.localName === 'element').map(node => [node.getAttribute('label'), node]));
    const output = new Set();
    let skipped = 0;
    for (const node of nodes.filter(item => item.localName === 'command')) {
      const label = node.querySelector('output')?.getAttribute('a0');
      const kind = commands.get(node.getAttribute('name'));
      const inputs = Array.from(node.querySelector('input')?.attributes ?? []).map(attr => attr.value);
      if (!label || !kind || inputs.length < 2) { skipped++; continue; }
      output.add(label);
      const visible = elements.get(label)?.querySelector('show')?.getAttribute('object') !== 'false';
      if (kind === 'midpoint') points.push({ label, x: 0, y: 0, inputs: inputs.slice(0, 2), visible });
      else shapes.push({ label, kind, inputs, visible });
    }
    for (const [label, node] of elements) {
      if (!label || node.getAttribute('type') !== 'point' || output.has(label)) continue;
      const coords = node.querySelector('coords');
      if (!coords) continue;
      const z = Number(coords.getAttribute('z'));
      const x = Number(coords.getAttribute('x')) / z;
      const y = Number(coords.getAttribute('y')) / z;
      if (!Number.isFinite(x) || !Number.isFinite(y)) continue;
      points.push({ label, x, y, inputs: [], visible: node.querySelector('show')?.getAttribute('object') !== 'false' });
    }
    if (!points.length) throw new Error('GGB 文件没有可导入的二维点');
    return { points, shapes, skipped };
  }

  globalThis.ggbImport = { read };
})();
