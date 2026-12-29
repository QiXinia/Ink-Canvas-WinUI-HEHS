// Strictly translate the two production JavaScript call formats into data.
// No expressions, property paths or code from a client are evaluated.
import contract from '../../shared/courseware/contract.json' with { type: 'json' };

const uint = (n, max = 0x7fffffff) => Number.isInteger(n) && n >= 0 && n <= max;
const index = n => uint(n, contract.maxPages - 1);
const kind = value => typeof value === 'string' && Object.hasOwn(contract.types, value);
const shortList = list => Array.isArray(list) && list.length <= contract.maxPages && list.every(index);
const checks = new Map([
  ['begin', a => a.length === 1 && uint(a[0], contract.documentBytes) && a[0] > 0],
  ['append', a => a.length === 1 && typeof a[0] === 'string' && a[0].length <= 4 * Math.ceil(contract.chunkBytes / 3)
    && a[0].length % 4 === 0 && /^[A-Za-z0-9+/]+={0,2}$/.test(a[0])],
  ['open', a => a.length === 2 && kind(a[0]) && index(a[1])],
  ['page', a => (a.length === 2 || a.length === 3 && uint(a[2], 1800) && a[2] >= 64) && index(a[0]) && uint(a[1])],
  ['textPage', a => a.length === 1 && index(a[0])],
  ['findText', a => a.length === 3 && typeof a[0] === 'string' && a[0].length <= 512
    && index(a[1]) && uint(a[2], 16) && a[2] > 0],
  ['attachmentText', a => a.length === 1 && kind(a[0])],
  ['fingerprints', a => a.length === 2 && index(a[0]) && uint(a[1], 10)],
  ['paragraphs', a => a.length === 1 && uint(a[0])],
  ['replaceParagraph', a => a.length === 3 && uint(a[0]) && typeof a[1] === 'string' && a[1].length <= 24000 && index(a[2])],
  ['pdfInk', a => a.length === 1 && ['read', 'readPages'].includes(a[0]) ||
    a.length === 2 && Array.isArray(a[1]) && (
      a[0] === 'prepareBoardPages' && a[1].length > 0 && a[1].length <= contract.pdf.maxPages &&
        a[1].every(i => uint(i, contract.pdf.maxPages - 1)) ||
      a[0] === 'validateBoardPage' && !a[1].length)],
  ['takeBoardPdfPage', a => (a.length === 2 || a.length === 3 && uint(a[2], 3)) &&
    uint(a[0], contract.pdf.maxPages - 1) && uint(a[1], 24 * 1024 * 1024) && a[1] > 0],
  ['stripPdfInk', a => a.length === 1 && shortList(a[0])],
  ['status', a => a.length === 1 && uint(a[0])],
  ['take', a => a.length === 3 && uint(a[0]) && uint(a[1], 132 * 1024 * 1024) && uint(a[2], contract.chunkBytes)]
]);
for (const name of ['wordXml', 'wordFile', 'clearResult', 'commit', 'discard', 'close']) checks.set(name, a => !a.length);

export function parseCall(source) {
  if (source === '!!window.courseware' || source === "!!window.courseware && typeof window.courseware.open === 'function'")
    return { method: 'ready', args: [] };
  if (typeof source !== 'string' || source.length > 380000) throw new Error('Invalid Office call length');
  const match = /^(?:window\.)?courseware\.([a-zA-Z]+)\((.*)\)$/su.exec(source);
  if (!match || !contract.methods.includes(match[1]) || !checks.has(match[1])) throw new Error('Unsupported Office call');
  const method = match[1];
  // ArkTS uses single quotes only around a fixed literal PDF operation.
  const body = method === 'pdfInk' ? match[2].replace(/^'([a-zA-Z]+)'(?=,|$)/, '"$1"') : match[2];
  let args;
  try { args = JSON.parse('[' + body + ']'); } catch { throw new Error('Expected JSON arguments'); }
  if (!checks.get(method)(args)) throw new Error('Invalid arguments for ' + method);
  return { method, args };
}
