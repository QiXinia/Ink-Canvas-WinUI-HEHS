// Fingerprint the tested Kotlin implementation and transport, independently of other app features.
import { createHash } from 'node:crypto';
import { readFileSync, readdirSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../../', import.meta.url));
const app = 'android/app/src/main/java/hehs/inkcanvas/qiqi/';
const probe = 'tools/office-android-bridge/';

export function sourceDigest() {
  const sources = [
    'android/app/src/main/AndroidManifest.xml',
    'android/app/src/androidTest/metrics/hehs/inkcanvas/qiqi/OfficeDeviceMetrics.kt',
    'tools/android-office-cases.py',
    ...['host.mjs', 'protocol.mjs', 'relay.js', 'pdf_page.py'].map(file => 'tools/office-bridge/' + file),
    ...['source.mjs', 'run.ps1', 'cases.py', 'bridge.init.gradle'].map(file => probe + file)
  ];
  function include(folder, pattern) {
    for (const name of readdirSync(resolve(root, folder)))
      if (pattern.test(name)) sources.push(folder + name);
  }
  include(probe + 'kotlin/', /\.kt$/);
  include(app + 'features/', /^(Office\w+|Presentation\w*|FeatureSet|FeatureFiles|FeatureWindow|PagePreview)\.kt$/);
  include(app, /^(MainActivity|MobileEntryPoints|DocumentRoute|DocumentActions|DraftStore)\.kt$/);
  include(app, /^(PageInk\w+|PageFiles|PagePicker|PageRanges|RasterPdfWriter|PdfAppearance|PdfImport|PdfInkBinary)\.kt$/);
  include(app, /^(BoardLayout|FeatureHost|InkPalette|InkSheet|InkStrings|InkUi|MobileSizing)\.kt$/);
  include(app + 'board/', /^(BoardEngine|BoardImages|BoardModel|BoardSnapshot|BrushDynamics|InkBoard|InkGeometry|InkPainter)\.kt$/);
  const hash = createHash('sha256');
  for (const path of sources.sort()) hash.update(path).update('\0').update(readFileSync(resolve(root, path)));
  return hash.digest('hex');
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) console.log(sourceDigest());
