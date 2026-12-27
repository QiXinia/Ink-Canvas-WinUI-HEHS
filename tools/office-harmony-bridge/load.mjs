import { existsSync, readFileSync } from 'node:fs';
import { registerHooks, stripTypeScriptTypes } from 'node:module';
import { createHash } from 'node:crypto';
import { loadAdapter } from '../../parity/node/arkts-adapter.mjs';

const root = new URL('../../', import.meta.url);
const pages = 'harmony/entry/src/main/ets/pages/';
const platform = 'harmony/platform/src/main/ets/';
const probe = 'tools/harmony-office-device/probe/';
const kit = 'tools/office-harmony-bridge/kits.mjs';
const url = path => new URL(path, root).href;
const sources = new Set([kit, probe + 'ProbeCase.ets', probe + 'ProbeMetrics.ts',
  ...['load.mjs', 'run.mjs', 'images.mjs', 'images.py', 'recovery.mjs'].map(name => 'tools/office-harmony-bridge/' + name),
  ...['host.mjs', 'protocol.mjs', 'relay.js', 'pdf_page.py'].map(name => 'tools/office-bridge/' + name),
  'tools/android-office-cases.py', 'parity/node/arkts-adapter.mjs', 'parity/node/arkts-shim.mjs']);
export function sourceDigest() {
  const hash = createHash('sha256');
  for (const path of [...sources].sort()) {
    hash.update(path).update('\0').update(readFileSync(new URL(path, root)));
  }
  return hash.digest('hex');
}

// Node preserves named imports that were only types in ArkTS. Supply those erased
// names on fixed import adapters, keeping the production and device code intact.
const expose = (file, types = '') => 'export * from ' + JSON.stringify(url(file)) + ';' +
  types.split(' ').filter(Boolean).map(name => 'export const ' + name + '=undefined;').join('');
const adapters = {
  '@inkcanvas/core': expose('parity/node/core-shim.ts'),
  '@inkcanvas/ink': expose('harmony/ink/Index.ts'),
  '@inkcanvas/features': expose('harmony/features/src/main/ets/courseware/CoursewareSession.ts'),
  '@inkcanvas/platform': expose(platform + 'pdf/PdfPageSource.ets') +
    expose(platform + 'storage/CoursewareFiles.ets') + 'export {readOfficePackage} from ' + JSON.stringify(url(kit)),
  './ProbeIdentity': expose(kit),
  './ProbeMetrics': expose(probe + 'ProbeMetrics.ts', 'Frame PageMetrics'),
  './OfficePageSource': expose(pages + 'OfficePageSource.ets', 'OfficePage'),
  './OfficeTextReader': expose(pages + 'OfficeTextReader.ets', 'OfficeTextBlock'),
  './OfficeOutput': expose(pages + 'OfficeOutput.ets'),
  './OfficeSearch': expose(pages + 'OfficeSearch.ts', 'OfficeMatch'),
  './OfficePdf': expose(pages + 'OfficePdf.ts', 'CoursewareJpeg'),
  './PdfEditableInk': expose(pages + 'PdfEditableInk.ts', 'PdfInkRecord'),
  './PdfPlanOutput': expose(pages + 'PdfPlanOutput.ts', 'PdfPlanSize PdfPlanResult'),
  './PaperScanModel': expose(pages + 'PaperScanModel.ts', 'ScanPreview')
};
for (const name of ['AbilityKit', 'ArkWeb', 'CoreFileKit', 'ImageKit', 'ArkTS', 'PDFKit',
  'BasicServicesKit', 'CryptoArchitectureKit', 'ArkUI']) adapters['@kit.' + name] = expose(kit);

export async function loadProduction() {
  const hooks = registerHooks({
    resolve(specifier, context, next) {
      if (specifier.startsWith('.') && context.parentURL?.startsWith(root.href)) {
        for (const ext of ['.ts', '.ets']) {
          const file = new URL(specifier + ext, context.parentURL);
          if (file.href.startsWith(root.href) && existsSync(file)) return { url: file.href, shortCircuit: true };
        }
      }
      return next(specifier, context);
    },
    load(path, context, next) {
      if (!path.startsWith(root.href) || !/\.e?ts$/.test(path)) return next(path, context);
      sources.add(path.slice(root.href.length));
      const source = stripTypeScriptTypes(readFileSync(new URL(path), 'utf8'), { mode: 'transform' });
      return { format: 'module', source, shortCircuit: true };
    }
  });
  try {
    const { runCase } = await loadAdapter(new URL(probe + 'ProbeCase.ets', root), adapters);
    const source = await import(url(pages + 'OfficePageSource.ets'));
    return { runCase, ...source };
  } finally { hooks.deregister(); }
}
