// Only the generated, app-bundled catalog enters this resolver. A capability
// identifies a protocol. The host still owns every permission and session.
export interface MobileRequirement {
  id: string;
  minimumVersion: string;
  maximumVersionExclusive: string;
  capability: string;
  optional: boolean;
}

export interface MobilePlugin {
  id: string;
  nameKey: string;
  version: string;
  defaultEnabled: boolean;
  provides: string[];
  requirements: MobileRequirement[];
}

export interface MobileDependency extends MobileRequirement {
  version: string;
  state: string;
}

function copyRule(rule: MobileRequirement): MobileRequirement {
  return { id: rule.id, minimumVersion: rule.minimumVersion, maximumVersionExclusive: rule.maximumVersionExclusive,
    capability: rule.capability, optional: rule.optional };
}

function copyPlugin(p: MobilePlugin): MobilePlugin {
  return { id: p.id, nameKey: p.nameKey, version: p.version, defaultEnabled: p.defaultEnabled,
    provides: p.provides.slice(), requirements: p.requirements.map(copyRule) };
}

function components(v: string): number[] {
  if (v.length > 43 || !/^(0|[1-9][0-9]{0,9})(\.(0|[1-9][0-9]{0,9})){1,3}$/.test(v)) return [];
  const parts = v.split('.').map((n: string) => Number(n));
  if (parts.some((n: number) => n > 2147483647)) return [];
  while (parts.length < 4) parts.push(0);
  return parts;
}

function compare(a: number[], b: number[]): number {
  for (let i = 0; i < 4; i++) if (a[i] !== b[i]) return a[i] - b[i];
  return 0;
}

function matches(v: string, requirement: MobileRequirement): boolean {
  const actual = components(v);
  if (actual.length !== 4) return false;
  if (requirement.minimumVersion) {
    const min = components(requirement.minimumVersion);
    if (min.length !== 4 || compare(actual, min) < 0) return false;
  }
  if (requirement.maximumVersionExclusive) {
    const max = components(requirement.maximumVersionExclusive);
    if (max.length !== 4 || compare(actual, max) >= 0) return false;
  }
  return true;
}

class Resolution {
  private readonly disabled: Set<string>;
  private readonly unavailable: Set<string>;
  private readonly entries: Map<string, MobilePlugin>;
  private readonly visiting: Set<string> = new Set<string>();
  private readonly results: Map<string, string> = new Map<string, string>();

  constructor(entries: Map<string, MobilePlugin>, disabled: string[], unavailable: string[]) {
    this.entries = entries;
    this.disabled = new Set<string>(disabled);
    this.unavailable = new Set<string>(unavailable);
  }

  dependency(rule: MobileRequirement): string {
    const p = this.entries.get(rule.id);
    if (!p) return 'Missing';
    if (this.disabled.has(p.id)) return 'Disabled';
    if (!matches(p.version, rule)) return 'IncompatibleVersion';
    if (rule.capability && !p.provides.includes(rule.capability)) return 'CapabilityMissing';
    return this.status(p.id);
  }

  status(id: string): string {
    const p = this.entries.get(id);
    if (!p) return 'Missing';
    if (this.disabled.has(id)) return 'Disabled';
    if (this.unavailable.has(id)) return 'Unavailable';
    if (this.visiting.has(id)) return 'Cycle';
    const cached = this.results.get(id);
    if (cached !== undefined) return cached;
    if (this.visiting.size >= 64) return 'Unavailable';
    this.visiting.add(id);
    let result = 'Ready';
    for (const req of p.requirements) {
      if (req.optional) continue;
      const state = this.dependency(req);
      if (state !== 'Ready') {
        result = state === 'Cycle' ? 'Cycle' : 'Unavailable';
        break;
      }
    }
    this.visiting.delete(id);
    this.results.set(id, result);
    return result;
  }
}

export class PluginCatalog {
  private readonly entries: Map<string, MobilePlugin> = new Map<string, MobilePlugin>();

  constructor(plugins: MobilePlugin[]) {
    for (const plugin of plugins) {
      if (this.entries.has(plugin.id)) throw new Error('Duplicate plugin');
      this.entries.set(plugin.id, copyPlugin(plugin));
    }
  }

  all(): MobilePlugin[] {
    return Array.from(this.entries.values()).map(copyPlugin);
  }

  get(id: string): MobilePlugin | undefined {
    const p = this.entries.get(id);
    return p ? copyPlugin(p) : undefined;
  }

  ready(id: string, disabled: string[], unavailable: string[]): boolean {
    return new Resolution(this.entries, disabled, unavailable).status(id) === 'Ready';
  }

  available(id: string, capability: string, disabled: string[], unavailable: string[]): boolean {
    const p = this.entries.get(id);
    return p !== undefined && p.provides.includes(capability) && this.ready(id, disabled, unavailable);
  }

  canUse(consumerId: string, providerId: string, capability: string, disabled: string[], unavailable: string[]): boolean {
    const consumer = this.entries.get(consumerId);
    if (consumer === undefined || capability.trim().length === 0) return false;
    const resolution = new Resolution(this.entries, disabled, unavailable);
    if (resolution.status(consumerId) !== 'Ready') return false;
    return consumer.requirements.some((rule: MobileRequirement): boolean =>
      rule.id === providerId && rule.capability === capability && resolution.dependency(rule) === 'Ready');
  }

  inspect(id: string, disabled: string[], unavailable: string[]): MobileDependency[] {
    const p = this.entries.get(id);
    const context = new Resolution(this.entries, disabled, unavailable);
    if (!p) return [];
    return p.requirements.map((r: MobileRequirement): MobileDependency => {
      return { id: r.id, version: this.entries.get(r.id)?.version ?? '', capability: r.capability,
        minimumVersion: r.minimumVersion, maximumVersionExclusive: r.maximumVersionExclusive,
        optional: r.optional, state: context.dependency(r) };
    });
  }
}
