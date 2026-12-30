export const PLUGIN_INKCAST: string = 'inkcanvas.inkcast';
export const PLUGIN_EASYTIER: string = 'inkcanvas.easytier';
export const PLUGIN_CLOUD: string = 'inkcanvas.cloud-sync';
export const PLUGIN_GEOMETRY: string = 'inkcanvas.analytic-geometry';
export const PLUGIN_VISUALIZER: string = 'inkcanvas.visualizer';
export const PLUGIN_PHYSICS: string = 'inkcanvas.physics-lab';
export const PLUGIN_SHAPE_EXPANSION: string = 'inkcanvas.shape-expansion';

interface PluginPreferences {
  version: number;
  known: string[];
  disabled: string[];
}

export function mobilePluginForCommand(command: string): string {
  switch (command) {
    case 'inkCast': return PLUGIN_INKCAST;
    case 'boardCloud':
    case 'publishCloudScreen':
    case 'watchCloudPresentation': return PLUGIN_CLOUD;
    case 'geometryConstruction': return PLUGIN_GEOMETRY;
    case 'visualizer': return PLUGIN_VISUALIZER;
    case 'physicsLab': return PLUGIN_PHYSICS;
    default: return '';
  }
}

function validIds(values: string[]): boolean {
  return Array.isArray(values) && values.length <= 64 && values.every((id: string) =>
    typeof id === 'string' && /^[a-z0-9][a-z0-9.-]{2,63}$/.test(id)) && new Set<string>(values).size === values.length;
}

function parsePluginPrefs(input: string | undefined | null): PluginPreferences | null {
  if (!input || input.length > 8192) return null;
  try {
    const prefs = JSON.parse(input) as PluginPreferences;
    if (prefs === null || typeof prefs !== 'object' || Array.isArray(prefs) || prefs.version !== 1 ||
      !validIds(prefs.known) || !validIds(prefs.disabled) || prefs.disabled.some((id: string) => !prefs.known.includes(id))) return null;
    return prefs;
  } catch { return null; }
}

export function readDisabledMobilePlugins(input: string | undefined | null, known: string[], defaults: string[]): string[] {
  const prefs = parsePluginPrefs(input);
  return known.filter((id: string) => (prefs !== null && prefs.known.includes(id)) ?
    prefs.disabled.includes(id) : defaults.includes(id));
}

export function writeDisabledMobilePlugins(disabled: string[], known: string[]): string {
  const prefs: PluginPreferences = { version: 1, known: known,
    disabled: known.filter((id: string) => disabled.includes(id)) };
  return JSON.stringify(prefs);
}

export function revokedMobilePlugins(known: string[], previous: string[], current: string[], unavailable: string[],
  ready: (id: string, disabled: string[], unavailable: string[]) => boolean): string[] {
  return known.filter((id: string) => ready(id, previous, unavailable) && !ready(id, current, unavailable));
}
