// Load non-UI ArkTS adapters for tests. The test supplies just the native Kit dependencies.
import { readFileSync } from 'node:fs';
import { registerHooks, stripTypeScriptTypes } from 'node:module';

export async function loadAdapter(url, kits) {
  const hooks = registerHooks({
    resolve(specifier, context, next) {
      if (Object.hasOwn(kits, specifier)) {
        return { url: 'data:text/javascript,' + encodeURIComponent(kits[specifier]), shortCircuit: true };
      }
      return next(specifier, context);
    },
    load(path, context, next) {
      if (!path.startsWith(new URL('../', url).href) || !path.endsWith('.ets')) return next(path, context);
      const source = stripTypeScriptTypes(readFileSync(new URL(path), 'utf8'), { mode: 'transform' });
      return { format: 'module', source, shortCircuit: true };
    }
  });
  try { return await import(url.href); }
  finally { hooks.deregister(); }
}
