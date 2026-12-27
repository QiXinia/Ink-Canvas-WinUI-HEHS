// Generated references only, served to the isolated loopback browser.
import { existsSync, readFileSync, realpathSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

export function officeCases(artifacts, holdout = false, kind, nativeWord = false) {
  const corpus = nativeWord ? 'current-office-native-word' : holdout ? 'current-office-holdout' : 'current-office';
  const dir = join(realpathSync(artifacts), corpus);
  if (realpathSync(dir) !== dir) throw new Error('Expected an ordinary Office artifacts folder');
  const path = name => {
    const filename = join(dir, name);
    if (existsSync(filename) && realpathSync(filename) !== filename) throw new Error('Unexpected file link');
    return filename;
  };
  if (kind && !['word', 'slides'].includes(kind)) throw new Error('Unexpected Office filter');
  const cases = JSON.parse(readFileSync(path('manifest.json'), 'utf8')).filter(item => !kind || item.name.startsWith(kind + '-'));
  const inputs = new Set(['manifest.json']);
  const outputs = new Set(['rewritten.docx', 'assistant.pptx']);
  if (cases.length < 1 || cases.length > 200) throw new Error('Unexpected corpus size');
  for (const item of cases) {
    if (!/^(?:word-[a-z]+\.docx?|slides-[a-z]+\.(?:pptx?|ppsx?))$/.test(item.name) ||
        !item.pages.length || item.pages.length > 40) throw new Error('Unexpected Office manifest');
    inputs.add(item.name);
    for (const [index, page] of item.pages.entries()) {
      if (page.image !== item.name + '-' + index + '.png') throw new Error('Unexpected reference image');
      inputs.add(page.image);
      outputs.add(item.name + '-' + index + '.jpg');
    }
  }
  async function serve(req, res, name) {
    if (req.method === 'GET' && inputs.has(name)) {
      if (name === 'manifest.json') {
        return res.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' }).end(JSON.stringify(cases));
      }
      const contentType = name.endsWith('.json') ? 'application/json' : (name.endsWith('.png') ? 'image/png' : 'application/octet-stream');
      return res.writeHead(200, { 'Content-Type': contentType, 'Cache-Control': 'no-store' }).end(readFileSync(path(name)));
    }
    if (req.method === 'POST' && outputs.has(name)) {
      const chunks = [];
      let total = 0;
      for await (const chunk of req) {
        total += chunk.length;
        if (total > 8 * 1024 * 1024) throw new Error('Too much result data');
        chunks.push(chunk);
      }
      const bytes = Buffer.concat(chunks);
      if (bytes.length < 64 || bytes.readUInt16BE(0) !== (name.endsWith('.jpg') ? 0xffd8 : 0x504b)) {
        throw new Error('Unexpected generated file type');
      }
      if (!kind || name.endsWith('.jpg')) writeFileSync(path(name), bytes);
      outputs.delete(name);
      return res.writeHead(204).end();
    }
    return res.writeHead(404).end();
  }
  function summarize(rows) {
    if (rows?.length !== cases.length || rows.some((row, i) => row.name !== cases[i].name)) {
      throw new Error('Incomplete corpus response');
    }
    writeFileSync(path(kind ? 'browser-report-' + kind + '.json' : 'browser-report.json'), JSON.stringify(rows, null, 2) + '\n');
    const types = [...new Set(rows.map(row => row.name.split('.').at(-1)))];
    const counts = types.map(type => {
      const sample = rows.filter(row => row.name.endsWith('.' + type));
      const count = key => sample.filter(row => row[key]).length;
      return { type, files: sample.length, opened: count('opened'), pageCount: count('pageCount'),
        contents: count('contents'), layout: count('layout'), annotations: count('annotations'),
        passed: count('passed'), percentage: Math.round(count('passed') * 1000 / sample.length) / 10 };
    });
    console.table(counts);
    for (const row of rows.filter(row => !row.passed)) {
      console.warn('FAIL', row.name, row.error ?? ['pageCount', 'contents', 'layout', 'annotations'].filter(k => !row[k]).join(' '));
    }
    if (counts.some(c => c.percentage < 90)) throw new Error('Fewer than 90% passed for one or more Office formats');
  }
  return { serve, summarize };
}
