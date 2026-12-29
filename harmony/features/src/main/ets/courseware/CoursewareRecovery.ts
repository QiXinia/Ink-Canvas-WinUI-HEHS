// The durable sidecar and a pending checkpoint have separate lifetimes. Loading, asking
// a question and cancelling a candidate document never acknowledge or erase either one.
import type { PptManifest } from '@inkcanvas/core';
import { CoursewareSession } from './CoursewareSession';
import type { CoursewareBundle } from './CoursewareSession';

export interface CoursewareVaultPort {
  read(path: string): string | null;
  replace(path: string, data: string): boolean;
  remove(path: string): boolean;
  seal(path: string, plaintext: string): string;
  sealLater(path: string, plaintext: string): Promise<string>;
  unseal(path: string, stored: string): string;
  digest(stored: string): string;
}

interface LayoutPage {
  page: number;
  digest: string;
}

interface SavedCourseware {
  count: number;
  bundle: CoursewareBundle;
  version?: number;
  kind?: string;
  // In a checkpoint, this names the durable revision it was based on. In the durable
  // file, this names the checkpoint already consumed if removal failed after publication.
  parent?: string;
  changed?: number[];
  layout?: LayoutPage[];
  sourceInk?: string;
}

interface LoadedCourseware {
  session: CoursewareSession;
  layout: Map<number, string>;
  changed: number[];
  parent: string;
  sourceInk: string;
  legacy: boolean;
}

function requireField(ok: boolean): void {
  if (!ok) throw new Error('Invalid local courseware archive');
}

function decodeSaved(text: string, kind: string, draft: boolean, legacy: boolean): LoadedCourseware {
  const data = JSON.parse(text) as SavedCourseware;
  const count = data.count;
  requireField(Number.isSafeInteger(count) && count > 0 && count <= 1000000);
  requireField(legacy ? !draft && data.version === undefined : data.version === 2 && data.kind === kind);
  const bundle = data.bundle;
  requireField(typeof bundle.Manifest === 'string' && Array.isArray(bundle.Pages) && bundle.Pages.length <= count);

  // The public .icink and PPT importers intentionally tolerate partial records. Local
  // snapshots are stricter. An incomplete load must never replace the only surviving copy.
  const index = JSON.parse(bundle.Manifest) as PptManifest;
  requireField(index.Version === 1 && Array.isArray(index.Slides) && index.Slides.length === bundle.Pages.length);
  if (index.LastSlideIndex !== null) {
    requireField(Number.isInteger(index.LastSlideIndex) && index.LastSlideIndex >= 1 && index.LastSlideIndex <= count);
  }
  const byFile = new Map<string, number>();
  for (const item of index.Slides) {
    requireField(Number.isInteger(item.SlideIndex) && item.SlideIndex >= 1 && item.SlideIndex <= count &&
      item.SlideId === item.SlideIndex && item.File === 'slide-' + item.SlideIndex + '.icink' && !byFile.has(item.File));
    byFile.set(item.File, item.SlideIndex - 1);
  }
  const session = new CoursewareSession();
  session.loadBundle(bundle, count);
  for (const file of bundle.Pages) {
    const page = byFile.get(file.File);
    if (page === undefined) throw new Error('Unmatched archive page');
    byFile.delete(file.File);
    const strokes = (JSON.parse(file.Content) as Record<string, Object>)['Strokes'];
    const doc = session.pageDocument(page);
    requireField(Array.isArray(strokes) && doc.Count > 0 && doc.Count === strokes.length);
    for (let i = 0; i < doc.Count; i++) {
      const raw = (strokes as Record<string, Object>[])[i]['Points'];
      requireField(Array.isArray(raw) && raw.length > 0 && doc.Strokes[i].Points.length === raw.length);
      for (const point of raw as number[][]) {
        requireField(Array.isArray(point) && point.length >= 4 && point.every((n: number): boolean => Number.isFinite(n)));
      }
    }
  }
  const layout = new Map<number, string>();
  const changed = data.changed ?? [];
  if (!legacy) {
    requireField(typeof data.parent === 'string' && Array.isArray(data.changed) && Array.isArray(data.layout));
    requireField(draft ? changed.length > 0 && changed.length <= count : changed.length === 0);
    requireField(changed.every((page: number) => Number.isInteger(page) && page >= 0 && page < count) &&
      new Set<number>(changed).size === changed.length);
    for (const row of data.layout ?? []) {
      requireField(Number.isInteger(row.page) && row.page >= 0 && row.page < count && !layout.has(row.page) &&
        typeof row.digest === 'string' && /^[A-Za-z0-9_-]{43}$/.test(row.digest));
      layout.set(row.page, row.digest);
    }
    if (kind === 'pdf') requireField(typeof data.sourceInk === 'string');
    if (kind === 'doc' || kind === 'docx') {
      requireField(index.Slides.every(item => layout.has(item.SlideIndex - 1)));
      requireField(changed.every((page: number) => layout.has(page)));
    }
  }
  return { session, layout, changed, parent: data.parent ?? '', sourceInk: data.sourceInk ?? '', legacy };
}

export class CoursewareRecovery {
  readonly key: string;
  readonly kind: string;
  private vault: CoursewareVaultPort;
  private finalPath: string;
  private draftPath: string;
  private approved: boolean;
  private unlocked: boolean = true;
  private failed: boolean = false;
  private baseRevision: string = '';
  private draftRevision: string = '';
  private base: LoadedCourseware | null = null;
  private draft: LoadedCourseware | null = null;
  private active: CoursewareSession = new CoursewareSession();
  private layout: Map<number, string> = new Map<number, string>();
  private recovered: number[] = [];
  private ignored: boolean = false;
  private sourceInk: string = '';
  private legacyStored: boolean = false;
  private savedCheckpoint: Map<number, number> | null = null;
  private generation: number = 0;
  private writing: boolean = false;

  constructor(key: string, kind: string, vault: CoursewareVaultPort, allowSave: boolean) {
    requireField(/^[A-Za-z0-9_-]{43}$/.test(key) && /^(?:pdf|docx?|pptx?|ppsx?)$/.test(kind));
    this.key = key;
    this.kind = kind;
    this.vault = vault;
    this.finalPath = 'courseware/' + key + '.json';
    this.draftPath = 'courseware/' + key + '.recovery';
    this.approved = allowSave;
  }

  get session(): CoursewareSession { return this.active; }
  get writable(): boolean { return this.approved && this.unlocked; }
  get unavailable(): boolean { return this.failed; }
  get pendingPages(): number { return this.draft?.changed.length ?? 0; }
  get privateLegacy(): boolean {
    return !this.approved && this.base?.legacy === true && this.base.session.manifest().Slides.length > 0;
  }
  get legacyWord(): boolean {
    return this.isWord() && this.base?.legacy === true && this.base.session.manifest().Slides.length > 0;
  }
  get hasHistory(): boolean { return this.baseRevision.length > 0 || this.draftRevision.length > 0; }

  private isWord(): boolean { return this.kind === 'doc' || this.kind === 'docx'; }

  private revision(path: string): string {
    const raw = this.vault.read(path);
    return raw === null ? '' : this.vault.digest(raw);
  }

  private block(): void {
    this.generation++;
    this.failed = true;
    this.unlocked = false;
    this.savedCheckpoint = null;
  }

  read(): void {
    try {
      const final = this.vault.read(this.finalPath);
      if (final !== null) {
        this.baseRevision = this.vault.digest(final);
        const legacy = final.trimStart().startsWith('{');
        this.legacyStored = legacy;
        const json = legacy ? final.trimStart() : this.vault.unseal(this.finalPath, final);
        this.base = decodeSaved(json, this.kind, false, legacy);
      }
      const pending = this.vault.read(this.draftPath);
      if (pending !== null) {
        this.draftRevision = this.vault.digest(pending);
        if (this.base?.parent === this.draftRevision) return;
        const decoded = decodeSaved(this.vault.unseal(this.draftPath, pending), this.kind, true, false);
        requireField(decoded.parent === this.baseRevision);
        this.draft = decoded;
      }
    } catch {
      this.block();
    }
  }

  // No file operations here. A later render, commit or password check may still fail.
  select(recover: boolean, allowLegacy: boolean): void {
    const selected = recover && this.draft !== null ? this.draft : this.base;
    this.ignored = !recover && this.draft !== null;
    if (selected === null) return;
    if (selected.legacy && (this.legacyWord || this.privateLegacy) && !allowLegacy) {
      this.unlocked = false;
      return;
    }
    this.active = selected.session;
    this.layout = selected.layout;
    this.recovered = selected.changed;
    this.sourceInk = selected.sourceInk;
  }

  // A Word copy has a new fingerprint. Never replace a pre-existing archive for it.
  attachCopy(session: CoursewareSession): boolean {
    if (!this.writable || this.hasHistory || this.kind !== 'docx') return false;
    this.active = session;
    return true;
  }

  private rejectLayout(): void {
    this.block();
    this.active = new CoursewareSession();
    this.layout.clear();
    this.recovered = [];
  }

  requireCount(count: number): void {
    if (this.active.PageCount !== 0 && this.active.PageCount !== count) this.rejectLayout();
  }

  // Page contents and annotation ordering can change when the PDF reader gains or loses
  // support for a particular editable stamp. Never apply an old deletion to a new base.
  requirePdfInk(ids: string[] | null): void {
    if (this.kind !== 'pdf') return;
    if (ids === null) {
      this.rejectLayout();
      return;
    }
    const digest = this.vault.digest(JSON.stringify(ids));
    if (this.sourceInk && digest !== this.sourceInk) this.rejectLayout();
    this.sourceInk = digest;
  }

  async verifyWord(first: number, digest: string, render: (page: number) => Promise<string>): Promise<void> {
    if (!this.isWord()) return;
    const pages = new Set<number>(this.recovered);
    for (const slide of this.active.manifest().Slides) pages.add(slide.SlideIndex - 1);
    pages.add(first);
    try {
      for (const page of Array.from(pages)) {
        const actual = page === first ? digest : await render(page);
        requireField(/^[A-Za-z0-9_-]{43}$/.test(actual));
        const expected = this.layout.get(page);
        if (expected !== undefined && expected !== actual) throw new Error('Word layout changed');
        this.layout.set(page, actual);
      }
    } catch { this.rejectLayout(); }
  }

  recordLayout(index: number, digest: string): void {
    if (!this.isWord() || !this.unlocked) return;
    const previous = this.layout.get(index);
    if (!/^[A-Za-z0-9_-]{43}$/.test(digest) || (previous !== undefined && previous !== digest)) {
      this.block();
      return;
    }
    this.layout.set(index, digest);
  }

  // Only after the source and the first page are committed.
  activate(): void {
    this.active.markSaved();
    if (this.recovered.length > 0) {
      this.active.markRecovered(this.recovered);
      this.savedCheckpoint = this.active.captureVersions();
    }
    if (this.ignored && this.unlocked && !this.discard()) this.block();
    // An encrypted source must never have a new plaintext sidecar. Only migrate an
    // existing local archive when its exact pages have been selected and verified.
    if (this.unlocked && this.privateLegacy && this.active === this.base?.session) {
      try {
        const data = this.snapshot([], this.draftRevision);
        const sealed = this.vault.seal(this.finalPath, data);
        if (this.vault.unseal(this.finalPath, sealed) !== data || !this.publish(false, sealed)) this.block();
      } catch { this.block(); }
    }
    this.draft = null;
    this.base = null;
  }

  private snapshot(changed: number[], parent: string): string {
    const bundle = this.active.saveBundle(changed.length > 0, this.kind === 'pdf');
    const layout: LayoutPage[] = [];
    if (this.isWord()) {
      const pages = new Set<number>(changed);
      for (const entry of this.active.manifest().Slides) pages.add(entry.SlideIndex - 1);
      for (const page of Array.from(pages)) {
        const digest = this.layout.get(page);
        if (!digest) throw new Error('Missing Word page layout');
        layout.push({ page, digest });
      }
    }
    const saved: SavedCourseware = { version: 2, count: this.active.PageCount, kind: this.kind,
      bundle, layout, changed, parent, sourceInk: this.sourceInk };
    return JSON.stringify(saved);
  }

  private publish(draft: boolean, ciphertext: string): boolean {
    if (this.revision(this.finalPath) !== this.baseRevision || this.revision(this.draftPath) !== this.draftRevision) {
      this.block();
      return false;
    }
    const path = draft ? this.draftPath : this.finalPath;
    const revision = this.vault.digest(ciphertext);
    if (!this.vault.replace(path, ciphertext)) return false;
    if (draft) this.draftRevision = revision;
    else this.baseRevision = revision;
    return true;
  }

  private removeCheckpoint(): boolean {
    if (!this.draftRevision) return true;
    if (this.revision(this.draftPath) !== this.draftRevision || !this.vault.remove(this.draftPath)) return false;
    this.draftRevision = '';
    return true;
  }

  discard(): boolean {
    this.generation++;
    this.savedCheckpoint = null;
    try { return !this.draftRevision || (this.unlocked && this.removeCheckpoint()); } catch { return false; }
  }

  cancelCheckpoint(): void {
    this.generation++;
  }

  stop(): void {
    this.generation++;
    this.unlocked = false;
  }

  get needsCheckpoint(): boolean {
    if (!this.writable) return false;
    if (!this.active.InkChanged) return this.savedCheckpoint !== null;
    return this.savedCheckpoint === null || !this.active.matchesVersions(this.savedCheckpoint);
  }

  // Periodic encryption runs off the UI thread. A synchronous close, source replacement or
  // newer checkpoint always invalidates its right to publish.
  async checkpoint(): Promise<boolean> {
    if (this.writing || !this.needsCheckpoint) return true;
    if (!this.active.InkChanged) return this.discard();
    const version = ++this.generation;
    this.writing = true;
    try {
      const versions = this.active.captureVersions();
      const data = this.snapshot(this.active.ChangedPages, this.baseRevision);
      const sealed = await this.vault.sealLater(this.draftPath, data);
      if (this.generation !== version || !this.writable || !this.active.matchesVersions(versions)) return true;
      if (!this.publish(true, sealed)) return false;
      this.savedCheckpoint = versions;
      return true;
    } catch { return version !== this.generation; }
    finally { this.writing = false; }
  }

  flush(): boolean {
    this.generation++;
    if (!this.needsCheckpoint) return true;
    if (!this.active.InkChanged) return this.discard();
    try {
      const data = this.snapshot(this.active.ChangedPages, this.baseRevision);
      if (!this.publish(true, this.vault.seal(this.draftPath, data))) return false;
      this.savedCheckpoint = this.active.captureVersions();
      return true;
    } catch { return false; }
  }

  save(): boolean {
    this.generation++;
    if (!this.writable || this.active.PageCount === 0) return false;
    try {
      const data = this.snapshot([], this.draftRevision);
      const sealed = this.vault.seal(this.finalPath, data);
      if (this.legacyStored && this.vault.unseal(this.finalPath, sealed) !== data) return false;
      if (!this.publish(false, sealed)) return false;
      this.legacyStored = false;
      this.active.markSaved();
      this.savedCheckpoint = null;
      // A cleanup failure is recoverable. The durable record references this exact draft.
      try { this.removeCheckpoint(); } catch {}
      return true;
    } catch { return false; }
  }
}
