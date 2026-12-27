import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { getNode } from '@ohos/hvigor';
import { hapTasks, OhosHapContext, OhosPluginId } from '@ohos/hvigor-ohos-plugin';

interface Locale {
  tag: string;
  platforms: string[];
  builtIn: { harmony: boolean };
  packId: string | null;
}

// The five baked-in tables stay in the ABC. Additional locales use the same generated
// packs as Windows, copied into the intermediate HAP only and loaded one at a time.
function bundleLanguagePacks(project: string, directory: string) {
  const catalog = JSON.parse(readFileSync(join(project, 'parity', 'i18n', 'locales.json'), 'utf8'));
  mkdirSync(directory, { recursive: true });
  for (const locale of catalog.locales as Locale[]) {
    if (!locale.platforms.includes('harmony') || locale.builtIn.harmony) continue;
    if (!locale.packId || !/^[A-Za-z0-9-]+$/.test(locale.tag) || !/^inkcanvas\.lang\.[a-z0-9-]+$/.test(locale.packId)) {
      throw new Error('Invalid language pack for ' + locale.tag);
    }
    const strings = readFileSync(join(project, 'language-packs', locale.packId, 'strings.json'), 'utf8');
    writeFileSync(join(directory, locale.tag + '.json'), JSON.stringify(JSON.parse(strings)));
  }
}

const node = getNode(__filename);
node.afterNodeEvaluate((entry) => {
  const context = entry.getContext(OhosPluginId.OHOS_HAP_PLUGIN) as OhosHapContext;
  const source = join(context.getModulePath(), '..', 'AppScope', 'resources', 'base', 'media');

  context.targets((target) => {
    const name = target.getTargetName();
    const media = join(target.getModulePathDetails().getIntermediatesRes(), 'resources', 'base', 'media');
    entry.registerTask({
      name: `${name}@BundleLanguagePacks`,
      dependencies: [`${name}@CompileResource`],
      postDependencies: [`${name}@PackageHap`],
      run() {
        bundleLanguagePacks(join(context.getModulePath(), '..', '..'),
          join(target.getModulePathDetails().getIntermediatesRes(), 'resources', 'rawfile', 'i18n'));
      }
    });
    entry.registerTask({
      name: `${name}@PreserveAppIconLayers`,
      dependencies: [`${name}@CompileResource`],
      postDependencies: [`${name}@PackageHap`],
      run() {
        // The SDK's icon transcoder reduces the layers to 512 px and changes the background alpha.
        for (const file of ['app_icon_foreground.png', 'app_icon_background.png']) {
          const compiled = join(media, file);
          const original = readFileSync(join(source, file));
          if (!readFileSync(compiled).equals(original)) {
            writeFileSync(compiled, original);
          }
        }
      }
    });
  });
});

export default {
  system: hapTasks,
  plugins: []
}
