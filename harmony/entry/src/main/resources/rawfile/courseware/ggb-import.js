(() => {
  'use strict';
  const commands = new Map([
    ['Midpoint', 'midpoint'], ['Segment', 'segment'], ['Line', 'line'], ['Ray', 'ray'],
    ['Circle', 'circle'], ['Polygon', 'polygon'], ['Polyline', 'polyline'], ['PolyLine', 'polyline'], ['Vector', 'vector'],
    ['OrthogonalLine', 'perpendicular'], ['PerpendicularLine', 'perpendicular'], ['ParallelLine', 'parallel'],
    ['LineBisector', 'bisector'], ['PerpendicularBisector', 'bisector'], ['AngularBisector', 'angleBisector'],
    ['AngleBisector', 'angleBisector'], ['Center', 'center'], ['Centroid', 'centroid'], ['ClosestPoint', 'closest'],
    ['Intersect', 'intersection'], ['Intersection', 'intersection'], ['Translate', 'translate'], ['Mirror', 'reflect'],
    ['Rotate', 'rotate'], ['Dilate', 'dilate']
  ]);
  const pointKinds = new Set(['midpoint', 'center', 'centroid', 'intersection', 'closest', 'translate', 'reflect', 'rotate', 'dilate']);
  const arity = {
    midpoint: [1, 2], center: [1], centroid: [1], intersection: [2, 3], closest: [2], translate: [2],
    reflect: [2], rotate: [2, 3], dilate: [2, 3], line: [2], ray: [2], segment: [2], vector: [1, 2],
    parallel: [2], perpendicular: [2], bisector: [1, 2], angleBisector: [3], circle: [2, 3]
  };
  const valid = text => text && text.length <= 128 && !/\p{Cc}/u.test(text);

  function argumentsOf(node) {
    if (!node) return [];
    // XML attributes are unordered. Require contiguous a0, a1, ... so a missing argument never shifts the rest.
    const count = [...node.attributes].filter(attr => /^a\d+$/.test(attr.name)).length;
    if (count > 128) return [];
    const values = Array.from({ length: count }, (_, i) => node.getAttribute('a' + i)?.trim());
    return values.every(valid) ? values : [];
  }

  function number(text) {
    return /^[+-]?(?:\d+\.?\d*|\.\d+)(?:[Ee][+-]?\d+)?$/.test(text ?? '') ? Number(text) : NaN;
  }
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
    const visible = label => elements.get(label)?.querySelector(':scope > show')?.getAttribute('object') !== 'false';
    const numeric = input => {
      const node = elements.get(input);
      if (!['numeric', 'angle'].includes(node?.getAttribute('type'))) return input;
      const value = number(node.querySelector(':scope > value')?.getAttribute('val'));
      return Number.isFinite(value) ? String(value) : input;
    };
    let skipped = 0;
    for (const node of nodes.filter(item => item.localName === 'command')) {
      const outputs = argumentsOf(node.querySelector(':scope > output'));
      const label = outputs[0];
      const kind = commands.get(node.getAttribute('name'));
      const inputs = argumentsOf(node.querySelector(':scope > input'));
      if (!label || !kind || output.has(label) || (kind === 'polygon' ? inputs.length < 3 :
          kind === 'polyline' ? inputs.length < 2 : !arity[kind].includes(inputs.length))) { skipped++; continue; }
      if (kind === 'circle' || kind === 'rotate' || kind === 'dilate') inputs[1] = numeric(inputs[1]);
      if (pointKinds.has(kind)) {
        // Translate, Mirror, Rotate and Dilate also take non-point objects. Don't misrepresent them as points.
        if (elements.has(label) && elements.get(label).getAttribute('type') !== 'point') { skipped++; continue; }
        const intersection = kind === 'intersection';
        const branch = intersection && inputs.length === 3 ? number(numeric(inputs.pop())) - 1 : 0;
        if (branch !== 0 && branch !== 1) { skipped++; continue; }
        for (const [index, name] of outputs.slice(0, intersection ? 2 : 1).entries()) {
          if (output.has(name) || branch + index > 1) continue;
          output.add(name);
          points.push({ label: name, x: 0, y: 0, kind, inputs, visible: visible(name), branch: branch + index });
        }
      } else {
        output.add(label);
        shapes.push({ label, kind, inputs, visible: visible(label) });
        // Polygon exports name its edges separately. Resolve downstream lines and midpoints without drawing twice.
        if (kind === 'polygon') {
          for (const [index, name] of outputs.slice(1, inputs.length + 1).entries()) {
            if (output.has(name)) continue;
            output.add(name);
            shapes.push({ label: name, kind: 'segment', inputs: [inputs[index], inputs[(index + 1) % inputs.length]],
              visible: !visible(label) && visible(name) });
          }
        }
      }
    }
    for (const [label, node] of elements) {
      if (!valid(label) || node.getAttribute('type') !== 'point' || output.has(label)) continue;
      const coords = node.querySelector(':scope > coords');
      if (!coords) { skipped++; continue; }
      const z = number(coords.getAttribute('z') ?? '1');
      const x = number(coords.getAttribute('x')) / z;
      const y = number(coords.getAttribute('y')) / z;
      if (!Number.isFinite(x) || !Number.isFinite(y) || Math.max(Math.abs(x), Math.abs(y)) > 1e8) { skipped++; continue; }
      points.push({ label, x, y, inputs: [], visible: visible(label) });
    }
    if (!points.length) throw new Error('GGB 文件没有可导入的二维点');
    return { points, shapes, skipped };
  }

  // Only the editable 2D construction is exported. Never copy scripts, macros, media or
  // arbitrary command expressions from the source archive into a new teaching file.
  const names = new Map([
    ['midpoint', 'Midpoint'], ['center', 'Center'], ['centroid', 'Centroid'], ['closest', 'ClosestPoint'],
    ['intersection', 'Intersect'], ['translate', 'Translate'], ['reflect', 'Mirror'], ['rotate', 'Rotate'],
    ['dilate', 'Dilate'], ['segment', 'Segment'], ['line', 'Line'], ['ray', 'Ray'], ['vector', 'Vector'],
    ['polygon', 'Polygon'], ['polyline', 'PolyLine'], ['circle', 'Circle'], ['parallel', 'Line'],
    ['perpendicular', 'OrthogonalLine'], ['bisector', 'LineBisector'], ['angleBisector', 'AngularBisector']
  ]);
  const elementTypes = new Map([
    ['segment', 'segment'], ['ray', 'ray'], ['vector', 'vector'], ['polygon', 'polygon'],
    ['polyline', 'polyline'], ['circle', 'conic']
  ]);
  const check = ok => { if (!ok) throw new Error('GGB 构造对象或引用无效'); };
  const scalar = value => Number.isFinite(value) && Math.abs(value) <= 1e8;
  const xml = text => String(text).replaceAll('&', '&amp;').replaceAll('"', '&quot;')
    .replaceAll('<', '&lt;').replaceAll('>', '&gt;');

  function orderedNodes(model) {
    check(Array.isArray(model?.points) && model.points.length && Array.isArray(model.shapes));
    check(model.points.length + model.shapes.length <= 1500);
    const entries = new Map();
    for (const point of [true, false]) {
      for (const node of point ? model.points : model.shapes) {
        const { label, inputs, visible, branch = 0 } = node;
        check(typeof label === 'string' && valid(label) && !entries.has(label) &&
          /^[\p{L}][\p{L}\p{N}_'′]*(?:\{[\p{L}\p{N}]+\})?$/u.test(label));
        check(typeof visible === 'boolean' && Array.isArray(inputs) && inputs.length <= 128);
        const kind = node.kind ?? (point ? (inputs.length ? 'midpoint' : 'point') : '');
        check(kind === 'point' || names.has(kind));
        check(point === (kind === 'point' || pointKinds.has(kind)));
        check(!point || (scalar(node.x) && scalar(node.y)));
        check(branch === 0 || (kind === 'intersection' && branch === 1));
        check(kind === 'point' ? !inputs.length : kind === 'polygon' ? inputs.length >= 3 :
          kind === 'polyline' ? inputs.length >= 2 : kind === 'intersection' ? inputs.length === 2 :
          arity[kind].includes(inputs.length));
        entries.set(label, { label, inputs, kind, visible, branch, point, x: node.x, y: node.y });
      }
    }
    // Topological order makes dependent points portable even when the editor stores points
    // and shapes in separate arrays. Unknown references and cycles cannot be exported.
    const done = new Set();
    const ordered = [];
    while (done.size < entries.size) {
      const before = done.size;
      for (const node of entries.values()) {
        if (done.has(node.label)) continue;
        const ready = node.inputs.every((input, i) => {
          check(typeof input === 'string' && valid(input));
          if (entries.has(input)) return done.has(input);
          check(i === 1 && (node.kind === 'rotate' || node.kind === 'dilate' ||
            (node.kind === 'circle' && node.inputs.length === 2)));
          const literal = node.kind === 'rotate' && input.endsWith('°') ? input.slice(0, -1) : input;
          check(scalar(number(literal)));
          return true;
        });
        if (ready) {
          if (node.kind === 'intersection' && node.inputs.some(label => entries.get(label)?.kind === 'circle')) {
            node.inputs = [...node.inputs, String(node.branch + 1)];
          } else check(node.branch === 0);
          ordered.push(node);
          done.add(node.label);
        }
      }
      check(done.size > before);
    }
    return ordered;
  }

  async function write(model) {
    const text = typeof model === 'string' ? model : JSON.stringify(model);
    check(text && text.length <= 16000);
    const ordered = orderedNodes(JSON.parse(text));
    const body = ['<?xml version="1.0" encoding="utf-8"?><geogebra format="5.0" app="classic"><construction>'];
    for (const item of ordered) {
      const { label, kind, point, inputs } = item;
      const type = point ? 'point' : elementTypes.get(kind) ?? 'line';
      if (kind !== 'point') {
        const args = inputs.map((arg, i) => ' a' + i + '="' + xml(arg) + '"').join('');
        body.push('<command name="' + names.get(kind) + '"><input' + args + '/><output a0="' + xml(label) + '"/></command>');
      }
      body.push('<element type="' + type + '" label="' + xml(label) + '">');
      if (kind === 'point') body.push('<coords x="' + item.x + '" y="' + item.y + '" z="1"/>');
      body.push('<show object="' + item.visible + '" label="' + point + '"/>');
      if (point) body.push('<pointSize val="5"/><objColor r="0" g="103" b="192" alpha="0"/>');
      else body.push('<lineStyle thickness="3" type="0" typeHidden="1"/><objColor r="34" g="49" b="72" alpha="' +
        (kind === 'polygon' ? '0.12' : '0') + '"/>');
      body.push('</element>');
    }
    body.push('</construction></geogebra>');
    const encoded = new TextEncoder().encode(body.join(''));
    check(encoded.length <= limit);
    const zip = new JSZip();
    zip.file('geogebra.xml', encoded);
    return zip.generateAsync({ type: 'base64', compression: 'DEFLATE' });
  }

  globalThis.ggbImport = { read, write };
})();
