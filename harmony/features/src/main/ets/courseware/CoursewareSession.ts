// @parity src/InkCanvas.Features/Ppt/PptInkSession.cs（课件会话的纯逻辑部分）
// HarmonyOS 无 PPT COM：课件 = PDF 逐页 + 每页独立墨迹；manifest 与 WinUI3 PPT 存档同格式。
import {
  InkDocument,
  InkStroke,
  UndoStack,
  StrokeAttributes,
  parsePptManifest,
  stringifyPptManifest,
  parseIcink,
  stringifyIcink
} from '@inkcanvas/core';
import type { PptManifest, PptManifestSlide } from '@inkcanvas/core';

export interface CoursewarePageFile {
  File: string;
  Content: string;
}

export interface CoursewareBundle {
  Manifest: string;
  Pages: CoursewarePageFile[];
}

interface CachedInkPage {
  version: number;
  content: string;
  retainNewIdentity: boolean;
}

export class CoursewareSession {
  private checkpointPages = new Map<number, CachedInkPage>();
  PageCount: number = 0;
  CurrentIndex: number = 0;
  private pages: Map<number, InkDocument> = new Map<number, InkDocument>();
  private officeHistory: Map<number, UndoStack> = new Map<number, UndoStack>();
  private savedVersions: Map<number, number> = new Map<number, number>();

  // Merely visiting a lazy page must not prompt to save. Erasing the last annotation must.
  get InkChanged(): boolean {
    return this.changedOutside([]);
  }

  get ChangedPages(): number[] {
    const changed: number[] = [];
    this.pages.forEach((doc: InkDocument, page: number) => {
      if (doc.Count > 0 ? this.savedVersions.get(page) !== doc.Version : this.savedVersions.has(page)) {
        changed.push(page);
      }
    });
    return changed;
  }

  // Recovered edits still need saving, including a page whose very last stroke was erased.
  markRecovered(changed: number[]): void {
    for (const page of changed) {
      this.pageDocument(page);
      this.savedVersions.set(page, -1);
    }
  }

  matchesVersions(versions: Map<number, number>): boolean {
    let count = 0;
    let matches = true;
    this.pages.forEach((doc: InkDocument, page: number) => {
      if (doc.Count > 0) {
        count++;
        if (versions.get(page) !== doc.Version) matches = false;
      }
    });
    return matches && count === versions.size;
  }

  changedOutside(included: number[]): boolean {
    const covered = new Set<number>(included);
    let changed = false;
    this.pages.forEach((doc: InkDocument, page: number) => {
      if (!covered.has(page) && (doc.Count > 0 ? this.savedVersions.get(page) !== doc.Version : this.savedVersions.has(page))) {
        changed = true;
      }
    });
    return changed;
  }

  captureVersions(): Map<number, number> {
    const versions = new Map<number, number>();
    this.pages.forEach((doc: InkDocument, page: number) => {
      if (doc.Count > 0) versions.set(page, doc.Version);
    });
    return versions;
  }

  markSaved(versions: Map<number, number> = this.captureVersions()): void {
    this.savedVersions = versions;
  }

  // A copy may exclude or reorder pages. Acknowledge only the versions actually written.
  // A missing entry in the snapshot means that page was exported without any remaining ink.
  markExported(versions: Map<number, number>, included: number[] | null): void {
    if (included === null) {
      this.markSaved(versions);
      return;
    }
    for (const page of included) {
      const version = versions.get(page);
      if (version === undefined) this.savedVersions.delete(page);
      else this.savedVersions.set(page, version);
    }
  }

  open(pageCount: number): void {
    this.pages = new Map<number, InkDocument>();
    this.officeHistory.clear();
    this.savedVersions.clear();
    this.checkpointPages.clear();
    this.PageCount = Math.max(0, pageCount);
    this.CurrentIndex = 0;
  }

  get Current(): InkDocument {
    let doc = this.pages.get(this.CurrentIndex);
    if (doc === undefined) {
      doc = new InkDocument();
      this.pages.set(this.CurrentIndex, doc);
    }
    return doc;
  }

  // A Word reflow or new document starts a new session. Ordinary page turns keep each page's edits.
  get CurrentOfficeHistory(): UndoStack {
    let history = this.officeHistory.get(this.CurrentIndex);
    if (history === undefined) {
      history = new UndoStack();
      this.officeHistory.set(this.CurrentIndex, history);
    }
    return history;
  }

  /** 指定页的墨迹文档（懒建；D8 批注写回按页枚举用）。 */
  pageDocument(index: number): InkDocument {
    let doc = this.pages.get(index);
    if (doc === undefined) {
      doc = new InkDocument();
      this.pages.set(index, doc);
    }
    return doc;
  }

  next(): boolean {
    if (this.CurrentIndex + 1 >= this.PageCount) {
      return false;
    }
    this.CurrentIndex += 1;
    return true;
  }

  previous(): boolean {
    if (this.CurrentIndex <= 0) {
      return false;
    }
    this.CurrentIndex -= 1;
    return true;
  }

  goto(index: number): boolean {
    if (index < 0 || index >= this.PageCount) {
      return false;
    }
    this.CurrentIndex = index;
    return true;
  }

  manifest(): PptManifest {
    const slides: PptManifestSlide[] = [];
    const keys: number[] = [];
    this.pages.forEach((doc: InkDocument, key: number) => {
      if (doc.Count > 0) {
        keys.push(key);
      }
    });
    keys.sort((a: number, b: number): number => a - b);
    for (let i = 0; i < keys.length; i++) {
      const index = keys[i];
      const slideId = index + 1;
      slides.push({ SlideId: slideId, SlideIndex: slideId, File: 'slide-' + slideId + '.icink' });
    }
    return {
      Version: 1,
      LastSlideIndex: this.PageCount > 0 ? this.CurrentIndex + 1 : null,
      LastShowPosition: null,
      Slides: slides
    };
  }

  saveBundle(checkpoint: boolean = false, retainNewIdentity: boolean = false): CoursewareBundle {
    // Repeated checkpoints serialize only changed pages within a bounded cache.
    // Durable saves rebuild everything, including edits from older controllers.
    const cache = new Map<number, CachedInkPage>();
    let remaining = 8 * 1024 * 1024;
    const pages: CoursewarePageFile[] = [];
    const manifest = this.manifest();
    for (let i = 0; i < manifest.Slides.length; i++) {
      const slide = manifest.Slides[i];
      const doc = this.pages.get(slide.SlideIndex - 1);
      if (doc !== undefined) {
        const old = checkpoint ? this.checkpointPages.get(slide.SlideIndex) : undefined;
        const content = old !== undefined && old.version === doc.Version && old.retainNewIdentity === retainNewIdentity ?
          old.content : stringifyIcink(doc.Strokes, retainNewIdentity);
        if (checkpoint && content.length <= remaining) {
          cache.set(slide.SlideIndex, { version: doc.Version, content, retainNewIdentity });
          remaining -= content.length;
        }
        pages.push({ File: slide.File, Content: content });
      }
    }
    this.checkpointPages = cache;
    return { Manifest: stringifyPptManifest(manifest), Pages: pages };
  }

  loadBundle(bundle: CoursewareBundle, pageCount: number): void {
    this.open(pageCount);
    const manifest = parsePptManifest(bundle.Manifest);
    const files = new Map<string, string>();
    for (const file of bundle.Pages) files.set(file.File, file.Content);
    for (const slide of manifest.Slides) {
      if (!Number.isInteger(slide.SlideIndex) || slide.SlideIndex < 1 || slide.SlideIndex > pageCount) continue;
      const file = files.get(slide.File);
      if (file === undefined) continue;
      const doc = new InkDocument();
      doc.addRange(parseIcink(file));
      this.pages.set(slide.SlideIndex - 1, doc);
    }
    this.markSaved();
    if (manifest.LastSlideIndex !== null && manifest.LastSlideIndex >= 1 && manifest.LastSlideIndex <= pageCount) {
      this.CurrentIndex = manifest.LastSlideIndex - 1;
    }
  }
}

export interface CoursewareSummary {
  PageCount: number;
  Current: number;
  InkPages: number;
}

export function coursewareNavigate(pageCount: number, steps: number[]): CoursewareSummary {
  const session = new CoursewareSession();
  session.open(pageCount);
  for (let i = 0; i < steps.length; i++) {
    const step = steps[i];
    if (step === 1) {
      session.next();
    } else if (step === -1) {
      session.previous();
    } else {
      session.goto(step);
    }
  }
  return { PageCount: session.PageCount, Current: session.CurrentIndex, InkPages: 0 };
}

export function coursewareManifestSummary(pageCount: number, current: number, inkPages: number[]): PptManifest {
  const session = new CoursewareSession();
  session.open(pageCount);
  for (let i = 0; i < inkPages.length; i++) {
    if (session.goto(inkPages[i])) {
      const stroke = new InkStroke(new StrokeAttributes());
      stroke.addPoint(0, 0);
      stroke.complete();
      session.Current.add(stroke);
    }
  }
  session.goto(current);
  return session.manifest();
}

// @parity src/InkCanvas.Features/Ppt/PptInkSession.cs（RecommendedPollInterval）
// C#：无事件订阅时宿主按此节奏轮询——放映中 200ms（低延迟墨迹切换）、空闲 1000ms。
// HarmonyOS 课件为 PDF 本地渲染、无 COM 附着；保留纯函数供宿主计时器对齐节奏语义（G17）。
export function recommendedPollIntervalMs(slideShowRunning: boolean): number {
  return slideShowRunning ? 200 : 1000;
}
