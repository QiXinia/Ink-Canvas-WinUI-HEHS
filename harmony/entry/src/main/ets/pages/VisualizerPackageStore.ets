import { common } from '@kit.AbilityKit';
import { util } from '@kit.ArkTS';
import { fileIo, picker } from '@kit.CoreFileKit';
import { http } from '@kit.NetworkKit';
import { coursewareFileName, documentDataSha256, readDocumentBuffer } from '@inkcanvas/platform';
import type { StorageService } from '@inkcanvas/platform';
import { approveVisualizerPackage, VISUALIZER_PACKAGE_EXTENSION, VISUALIZER_PACKAGE_MAX_BYTES } from './VisualizerPackage';
import type { VisualizerPackage } from './VisualizerPackage';
import { VisualizerRelease } from './GeneratedVisualizerRelease';

const STORED_PACKAGE = 'visualizer-package.json';
const STORED_PACKAGE_MAX_BYTES = VISUALIZER_PACKAGE_MAX_BYTES * 2 + 128;

export enum VisualizerPackageSource {
  Bundled = 'bundled',
  Local = 'local',
  Repository = 'repository'
}

export interface InstalledVisualizerPackage {
  source: VisualizerPackageSource;
  manifest: VisualizerPackage;
  raw: string;
}

interface SavedVisualizerPackage {
  version: number;
  source: VisualizerPackageSource;
  raw: string;
}

export interface VisualizerPackageInstall {
  installed: InstalledVisualizerPackage | null;
  cancelled: boolean;
}

async function verifyPackage(bytes: Uint8Array, source: VisualizerPackageSource): Promise<InstalledVisualizerPackage | null> {
  const approved = await approveVisualizerPackage(bytes,
    { version: VisualizerRelease.version, size: VisualizerRelease.size, sha256: VisualizerRelease.sha256 },
    documentDataSha256, (data: Uint8Array): string => util.TextDecoder.create('utf-8', { fatal: true }).decodeWithStream(data));
  return approved === null ? null : { source, manifest: approved.manifest, raw: approved.raw };
}

export class VisualizerPackageStore {
  private request: http.HttpRequest | null = null;
  private downloadGeneration: number = 0;
  private downloading: boolean = false;

  async load(storage: StorageService): Promise<InstalledVisualizerPackage | null> {
    const path = storage.fullPathPublic(STORED_PACKAGE);
    try {
      if (!storage.exists(STORED_PACKAGE)) return null;
      const file = await fileIo.open(path, fileIo.OpenMode.READ_ONLY);
      try {
        const size = (await fileIo.stat(file.fd)).size;
        if (size <= 0 || size > STORED_PACKAGE_MAX_BYTES) return null;
        const bytes = await readDocumentBuffer(file.fd, size, 'Incomplete visualizer package');
        const text = util.TextDecoder.create('utf-8', { fatal: true }).decodeWithStream(new Uint8Array(bytes));
        const saved = JSON.parse(text) as SavedVisualizerPackage;
        if (saved === null || saved.version !== 1 || typeof saved.raw !== 'string' || saved.raw.length > VisualizerRelease.size ||
          (saved.source !== VisualizerPackageSource.Bundled && saved.source !== VisualizerPackageSource.Local &&
            saved.source !== VisualizerPackageSource.Repository)) return null;
        return await verifyPackage(util.TextEncoder.create('utf-8').encodeInto(saved.raw), saved.source);
      } finally { await fileIo.close(file); }
    } catch { return null; }
  }

  save(storage: StorageService, installed: InstalledVisualizerPackage): boolean {
    const saved: SavedVisualizerPackage = { version: 1, source: installed.source, raw: installed.raw };
    return storage.writeTextAtomic(STORED_PACKAGE, JSON.stringify(saved), true);
  }

  remove(storage: StorageService): boolean {
    return !storage.exists(STORED_PACKAGE) || storage.delete(STORED_PACKAGE);
  }

  async install(context: common.UIAbilityContext, source: VisualizerPackageSource): Promise<VisualizerPackageInstall> {
    try {
      let bytes: Uint8Array;
      if (source === VisualizerPackageSource.Bundled) {
        bytes = await context.resourceManager.getRawFileContent(VisualizerRelease.path);
      } else if (source === VisualizerPackageSource.Local) {
        const uris = await new picker.DocumentViewPicker(context).select({ maxSelectNumber: 1,
          fileSuffixFilters: [VISUALIZER_PACKAGE_EXTENSION] });
        if (uris.length === 0) return { installed: null, cancelled: true };
        if (uris.length !== 1 || !coursewareFileName(uris[0]).toLowerCase().endsWith(VISUALIZER_PACKAGE_EXTENSION)) {
          return { installed: null, cancelled: false };
        }
        const file = await fileIo.open(uris[0], fileIo.OpenMode.READ_ONLY);
        try {
          const size = (await fileIo.stat(file.fd)).size;
          if (size !== VisualizerRelease.size || size <= 0 || size > VISUALIZER_PACKAGE_MAX_BYTES) {
            return { installed: null, cancelled: false };
          }
          bytes = new Uint8Array(await readDocumentBuffer(file.fd, size, 'Incomplete visualizer package'));
        } finally { await fileIo.close(file); }
      } else {
        return await this.installRepository();
      }
      return { installed: await verifyPackage(bytes, source), cancelled: false };
    } catch { return { installed: null, cancelled: false }; }
  }

  private async installRepository(): Promise<VisualizerPackageInstall> {
    if (this.downloading) return { installed: null, cancelled: false };
    const generation = ++this.downloadGeneration;
    this.downloading = true;
    try {
      for (const url of [VisualizerRelease.url, VisualizerRelease.mirrorUrl]) {
        if (generation !== this.downloadGeneration) return { installed: null, cancelled: true };
        const installed = await this.readApprovedRelease(url);
        if (generation !== this.downloadGeneration) return { installed: null, cancelled: true };
        if (installed !== null) return { installed, cancelled: false };
      }
      return { installed: null, cancelled: false };
    } finally {
      if (generation === this.downloadGeneration) this.downloading = false;
    }
  }

  private async readApprovedRelease(url: string): Promise<InstalledVisualizerPackage | null> {
    if (!url.startsWith('https://')) return null;
    const request = http.createHttp();
    this.request = request;
    try {
      const response = await request.request(url, { method: http.RequestMethod.GET,
        expectDataType: http.HttpDataType.ARRAY_BUFFER, usingCache: false, maxRedirects: 0,
        maxLimit: VISUALIZER_PACKAGE_MAX_BYTES, connectTimeout: 8000, readTimeout: 12000 });
      if (this.request !== request || response.responseCode !== 200 || !(response.result instanceof ArrayBuffer)) return null;
      return await verifyPackage(new Uint8Array(response.result), VisualizerPackageSource.Repository);
    } catch { return null; }
    finally {
      if (this.request === request) {
        this.request = null;
        try { request.destroy(); } catch {}
      }
    }
  }

  cancelDownload(): void {
    this.downloadGeneration++;
    this.downloading = false;
    const request = this.request;
    this.request = null;
    if (request !== null) {
      try { request.destroy(); } catch {}
    }
  }
}
