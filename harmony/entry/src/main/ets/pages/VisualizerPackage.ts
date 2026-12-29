export const VISUALIZER_PACKAGE_MAX_BYTES: number = 32 * 1024;
export const VISUALIZER_PACKAGE_EXTENSION: string = '.icplugin';

const SCHEMA = 'inkcanvas.mobile.plugin.v1';
const ID = 'inkcanvas.visualizer';
const CAPABILITY = 'visualizer.capture.v1';
const LIVE_CONTROLS: string[] = ['switch', 'torch', 'zoomOut', 'zoomIn', 'freeze', 'capture'];
const FROZEN_CONTROLS: string[] = ['resume', 'rotate', 'mirror', 'annotate', 'undo', 'insert', 'share'];

export interface VisualizerPackageControls {
  live: string[];
  frozen: string[];
}

export interface VisualizerPackage {
  schema: string;
  id: string;
  version: string;
  apiVersion: number;
  capability: string;
  controls: VisualizerPackageControls;
  palette: string[];
  strokeWidths: number[];
}

export interface VisualizerPackageRelease {
  version: string;
  size: number;
  sha256: string;
}

export interface ApprovedVisualizerPackage {
  raw: string;
  manifest: VisualizerPackage;
}

export async function approveVisualizerPackage(bytes: Uint8Array, release: VisualizerPackageRelease,
  digest: (data: Uint8Array) => Promise<string>, decode: (data: Uint8Array) => string): Promise<ApprovedVisualizerPackage | null> {
  if (bytes.byteLength !== release.size || bytes.byteLength <= 0 || bytes.byteLength > VISUALIZER_PACKAGE_MAX_BYTES) return null;
  if (await digest(bytes) !== release.sha256) return null;
  const raw = decode(bytes);
  const manifest = parseVisualizerPackage(raw);
  if (manifest === null || manifest.version !== release.version) return null;
  return { raw, manifest };
}

function hasOnlyKeys(value: Object | null | undefined, keys: string[]): boolean {
  if (value === null || value === undefined || typeof value !== 'object' || Array.isArray(value)) return false;
  const actual = Object.keys(value);
  return actual.length === keys.length && actual.every((key: string): boolean => keys.includes(key));
}

function hasKnownControls(input: string[], allowed: string[]): boolean {
  return Array.isArray(input) && input.length === allowed.length &&
    input.every((name: string): boolean => typeof name === 'string' && allowed.includes(name)) &&
    new Set<string>(input).size === input.length;
}

function versionParts(version: string): number[] {
  if (typeof version !== 'string' || !/^(0|[1-9][0-9]{0,9})(\.(0|[1-9][0-9]{0,9})){2}$/.test(version)) return [];
  const parts = version.split('.').map((value: string): number => Number(value));
  return parts.every((value: number): boolean => value <= 2147483647) ? parts : [];
}

export function visualizerPackageIsNewer(version: string, current: string): boolean {
  const proposed = versionParts(version);
  const installed = versionParts(current);
  if (proposed.length !== 3 || installed.length !== 3) return false;
  for (let index = 0; index < proposed.length; index++) {
    if (proposed[index] !== installed[index]) return proposed[index] > installed[index];
  }
  return false;
}

export function parseVisualizerPackage(text: string): VisualizerPackage | null {
  if (!text || text.length > VISUALIZER_PACKAGE_MAX_BYTES) return null;
  let parsed: VisualizerPackage;
  try { parsed = JSON.parse(text) as VisualizerPackage; } catch { return null; }
  if (!hasOnlyKeys(parsed, ['schema', 'id', 'version', 'apiVersion', 'capability', 'controls', 'palette', 'strokeWidths']) ||
    parsed.schema !== SCHEMA || parsed.id !== ID || parsed.apiVersion !== 1 || parsed.capability !== CAPABILITY ||
    versionParts(parsed.version).length !== 3 || !hasOnlyKeys(parsed.controls, ['live', 'frozen'])) return null;

  const live = parsed.controls.live;
  const frozen = parsed.controls.frozen;
  if (!hasKnownControls(live, LIVE_CONTROLS) || !hasKnownControls(frozen, FROZEN_CONTROLS)) return null;

  if (!Array.isArray(parsed.palette) || parsed.palette.length === 0 || parsed.palette.length > 8 ||
    !parsed.palette.every((color: string): boolean => typeof color === 'string' && /^#[0-9a-fA-F]{6}$/.test(color))) return null;
  const palette = parsed.palette.map((color: string): string => color.toUpperCase());
  if (new Set<string>(palette).size !== palette.length) return null;

  const widths = parsed.strokeWidths;
  if (!Array.isArray(widths) || widths.length === 0 || widths.length > 6 ||
    !widths.every((width: number): boolean => Number.isFinite(width) && width >= 1 && width <= 24) ||
    new Set<number>(widths).size !== widths.length) return null;

  return { schema: SCHEMA, id: ID, version: parsed.version, apiVersion: 1, capability: CAPABILITY,
    controls: { live: live.slice(), frozen: frozen.slice() }, palette, strokeWidths: widths.slice() };
}
