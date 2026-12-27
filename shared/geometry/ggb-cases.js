// Test-only browser fixture. The courseware harness opts in once previous jobs are complete.
globalThis.verifyGgbRoundtrip = async function verifyGgbRoundtrip() {
  const api = globalThis.courseware;
  const check = (ok, what) => { if (!ok) throw new Error('GGB ' + what); };
  const result = async id => {
    for (let n = 0; n < 1500; n++) {
      const state = api.status(id);
      if (!state) { await new Promise(resolve => setTimeout(resolve, 10)); continue; }
      if (state !== 'ok') throw new Error(state);
      let data = '';
      for (;;) {
        const chunk = api.take(id, data.length, 32768);
        data += chunk;
        if (chunk.length < 32768) break;
      }
      api.clearResult();
      return JSON.parse(data);
    }
    throw new Error('GGB timeout');
  };
  const free = (label, x, y, visible = true) => ({ label, x, y, visible, inputs: [] });
  const object = (label, kind, ...inputs) => ({ label, kind, inputs, visible: true });
  const point = (label, kind, ...inputs) => ({ ...object(label, kind, ...inputs), x: 0, y: 0 });
  const model = {
    points: [{ ...point('J', 'intersection', 'axis', 'circ'), branch: 1 },
      point('I', 'intersection', 'axis', 'circ'), point('K', 'rotate', 'B', '90°', 'A'),
      { ...point('M', 'midpoint', 'A', 'B'), kind: undefined },
      free('A', -2.5, 3), free('B', 4, 0, false), free('C', 1, 2)],
    shapes: [object('circ', 'circle', 'M', '4.5'), object('axis', 'line', 'A', 'B'),
      object('poly', 'polygon', 'A', 'B', 'C'), object('r', 'perpendicular', 'C', 'axis'),
      object('v', 'vector', 'C', 'K'), object('u', 'polyline', 'C', 'M', 'J')],
    skipped: 0
  };
  const encoded = await result(api.writeGgb(JSON.stringify(model)));
  const archive = await JSZip.loadAsync(encoded, { base64: true, checkCRC32: true });
  check(Object.keys(archive.files).join() === 'geogebra.xml', 'unexpected archive entry');
  const xml = await archive.file('geogebra.xml').async('string');
  const doc = new DOMParser().parseFromString(xml, 'application/xml');
  check(!doc.querySelector('parsererror'), 'malformed XML');
  check(doc.querySelector('geogebra > construction > command[name="OrthogonalLine"]'), 'perpendicular mapping');
  check(doc.querySelector('geogebra > construction > element[type="conic"][label="circ"]'), 'circle style');
  check(xml.indexOf('label="A"') < xml.indexOf('name="Midpoint"') &&
    xml.indexOf('name="Circle"') < xml.indexOf('name="Intersect"'), 'dependency order');
  check(api.begin(atob(encoded).length) && api.append(encoded), 'bridge input');
  const loaded = await result(api.readGgb());
  check(!loaded.skipped && loaded.points.length === model.points.length &&
    loaded.shapes.length === model.shapes.length, 'object count');
  for (const expected of [...model.points, ...model.shapes]) {
    const actual = [...loaded.points, ...loaded.shapes].find(n => n.label === expected.label);
    check(actual && actual.visible === expected.visible && actual.kind === (expected.kind ??
      (expected.inputs.length ? 'midpoint' : undefined)), 'metadata ' + expected.label);
    check((actual.branch || 0) === (expected.branch || 0) &&
      JSON.stringify(actual.inputs) === JSON.stringify(expected.inputs), 'dependencies ' + expected.label);
    if (!expected.inputs.length) check(actual.x === expected.x && actual.y === expected.y, 'coordinate');
  }
  for (const extra of [point('X', 'rotate', 'A', 'text()', 'C'), point('Y', 'unknown', 'A'),
      free('A', 1, 2), point('Z', 'midpoint', 'A', 'Z'), point('D', 'reflect', 'B', 'Missing')]) {
    let refused = false;
    try { await globalThis.ggbImport.write({ ...model, points: [...model.points, extra] }); }
    catch { refused = true; }
    check(refused, 'unsupported or ambiguous dependency');
  }
  return loaded;
};
