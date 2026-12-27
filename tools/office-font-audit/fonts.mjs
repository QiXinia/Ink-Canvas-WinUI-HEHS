// Keep system-image fonts in memory. Never install them or save a converted font to disk.
import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { digest } from '../office-paired/paths.mjs';

const env = process.env;
const collection = `
import io, sys
from fontTools.ttLib import TTFont
# The API 28 fonts.xml uses collection face 2 for simplified Chinese.
font = TTFont(io.BytesIO(sys.stdin.buffer.read()), fontNumber=2, recalcTimestamp=False)
assert 'SC' in font['name'].getDebugName(1)
font.save(sys.stdout.buffer)
`;

export function fontFiles(root) {
  const sdk = env.ANDROID_HOME || env.ANDROID_SDK_ROOT || resolve(root, '.android-cache/sdk');
  const image = env.AUDIT_SYSTEM_IMG || join(sdk, 'system-images/android-28/default/x86/system.img');
  const seven = env.AUDIT_7Z || [join(env.ProgramFiles ?? '', '7-Zip/7z.exe'), '/usr/bin/7zz'].find(existsSync) || '7z';
  const fonts = new Map();
  const add = (name, family, weight, bytes) => {
    fonts.set(name, { bytes, info: { name, family, weight, sha256: digest(bytes) } });
  };
  const options = { maxBuffer: 64 * 1024 * 1024, windowsHide: true };
  if (!existsSync(image)) throw Error('Set AUDIT_SYSTEM_IMG to a local Android API 28 system.img');
  for (const [name, family] of [['Roboto', 'AndroidSans'], ['NotoSerif', 'AndroidSerif'],
    ['NotoSansThai', 'Thai'], ['NotoSansCJK', 'CjkSans'], ['NotoSerifCJK', 'CjkSerif']]) {
    const ttc = name.endsWith('CJK');
    for (const weight of ttc ? [400] : [400, 700]) {
      const filename = name + (weight === 400 ? '-Regular' : '-Bold') + (ttc ? '.ttc' : '.ttf');
      const input = execFileSync(seven, ['e', '-so', '-bsp0', '-bd', image, 'system/fonts/' + filename], options);
      const bytes = ttc ? execFileSync(env.AUDIT_PYTHON || 'python', ['-I', '-c', collection], { ...options, input }) : input;
      if (bytes.length < 1000) throw Error('Missing ' + filename);
      add(filename, family, weight, bytes);
    }
  }
  const folder = env.AUDIT_OPEN_FONTS || join(env.LOCALAPPDATA ?? '', 'Microsoft/Windows/Fonts');
  const optional = [['FiraSans-Regular.ttf', 'OpenLatin', 400], ['FiraSans-Bold.ttf', 'OpenLatin', 700],
    ['SourceHanSansSC-Regular.otf', 'OpenCjk', 400], ['SourceHanSansSC-Bold.otf', 'OpenCjk', 700]];
  if (optional.every(([name]) => existsSync(join(folder, name)))) {
    for (const [name, family, weight] of optional) add(name, family, weight, readFileSync(join(folder, name)));
  }
  return fonts;
}
