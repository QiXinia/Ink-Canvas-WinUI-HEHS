import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { getNode } from '@ohos/hvigor';
import { hapTasks, OhosHapContext, OhosPluginId } from '@ohos/hvigor-ohos-plugin';

const node = getNode(__filename);
node.afterNodeEvaluate((entry) => {
  const context = entry.getContext(OhosPluginId.OHOS_HAP_PLUGIN) as OhosHapContext;
  const source = join(context.getModulePath(), '..', 'AppScope', 'resources', 'base', 'media');

  context.targets((target) => {
    const name = target.getTargetName();
    const media = join(target.getModulePathDetails().getIntermediatesRes(), 'resources', 'base', 'media');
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
