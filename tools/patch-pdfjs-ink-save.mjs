import { readFileSync, writeFileSync } from 'node:fs';

// Apply to the pinned pdfjs-dist worker after upgrading or restoring the vendor files.
// PDF offsets are calculated against the complete source. Return just the new revision
// to the host, which already owns the unchanged original bytes.
const file = new URL('../harmony/entry/src/main/resources/rawfile/pdf-fallback/pdfjs/pdf.worker.min.mjs', import.meta.url);
const originalWorker = readFileSync(file, 'utf8');
let code = originalWorker;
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
  // A whiteboard import materializes only one page. Do not traverse document-level
  // attachments, outlines, forms or structure trees while building that temporary page.
  // The ordinary PDF editor path is unchanged. The host still sanitizes the result.
  ["o.push(h);s.push(this.#Xa(h));let u=0;",
    "o.push(h);if(t.inkCanvasBoardPage===!0){if(e!==this.#_a||c.length!==1||e.xref.trailer.has(\"Encrypt\")||e.xref.getCatalogObj().has(\"OCProperties\"))throw new Error(\"Unsupported board source\");h.inkCanvasBoardPage=!0}else s.push(this.#Xa(h));let u=0;"],
  ["s.push(e.getPage(t).then(e=>{this.oldPages[n]=new PageData(e,h)}))",
    "s.push(e.getPage(t).then(e=>{if(h.inkCanvasBoardPage&&([\"AA\",\"AF\",\"OC\"].some(t=>e.pageDict.has(t))||e.annotations?.length))throw new Error(\"Unsupported board annotations\");this.oldPages[n]=new PageData(e,h)}))"],
];
for (const [original, patched] of edits) {
  if (code.includes(patched)) continue;
  if (code.split(original).length !== 2) throw new Error('PDF.js worker no longer matches ' + original);
  code = code.replace(original, patched);
}
if (code !== originalWorker) writeFileSync(file, code);
