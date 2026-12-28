import { readFileSync, writeFileSync } from 'node:fs';

// Apply to the pinned pdfjs-dist worker after upgrading or restoring the vendor files.
// PDF offsets are calculated against the complete source. Return just the new revision
// to the host, which already owns the unchanged original bytes.
const file = new URL('../harmony/entry/src/main/resources/rawfile/pdf-fallback/pdfjs/pdf.worker.min.mjs', import.meta.url);
let code = readFileSync(file, 'utf8');
if (!code.includes('pdfjsVersion = 6.5.438')) throw new Error('Unexpected PDF.js worker version');
const edits = [
  ['xfaData:c=null,useXrefStream:h=!1})', 'xfaData:c=null,useXrefStream:h=!1,inkRevisionOnly:p=!1})'],
  ['const w=e.length+Math.sumPrecise(m.map(e=>e.length)),j=new Uint8Array(w);j.set(e);let k=e.length;',
    'const w=(p?0:e.length)+Math.sumPrecise(m.map(e=>e.length)),j=new Uint8Array(w);if(!p)j.set(e);let k=p?0:e.length;'],
  ['supportsPrintToPDF:r,filename:s}){const i=[n.requestLoadedStream(),n.ensureCatalog("acroForm")',
    'supportsPrintToPDF:r,filename:s,inkSource:p}){const i=[p?Promise.resolve({bytes:{length:p.length,at:()=>p.lastByte}}):n.requestLoadedStream(),n.ensureCatalog("acroForm")'],
  ['else for(let e=0;e<t;e++)l.push(n.getPage(e).then(function(t){const n=new WorkerTask(`Save: page ${e}`);',
    'else if(!p)for(let e=0;e<t;e++)l.push(n.getPage(e).then(function(t){const n=new WorkerTask(`Save: page ${e}`);'],
  ['if(!y)return h.bytes}else if(0===o.size)return h.bytes;',
    'if(!y)return p?new Uint8Array(0):h.bytes}else if(0===o.size)return p?new Uint8Array(0):h.bytes;'],
  ['xfaData:y,useXrefStream:isDict(g.topDict,"XRef")}',
    'xfaData:y,useXrefStream:isDict(g.topDict,"XRef"),inkRevisionOnly:!!p}'],
];
for (const [original, patched] of edits) {
  if (code.includes(patched)) continue;
  if (code.split(original).length !== 2) throw new Error('PDF.js worker no longer matches ' + original);
  code = code.replace(original, patched);
}
writeFileSync(file, code);
