// @parity src/InkCanvas.Features/Board/BoardService.Persistence.cs
import { util } from '@kit.ArkTS';
import { parseBoardPack, validFileId } from './BoardPackCodec';
import { isBoardZip, readBoardZip, writeBoardZip, MAX_BOARD_BYTES } from './BoardZip';
import type { BoardPackSummary, BoardAssetSummary } from './BoardPackCodec';
import type { InflateEntry } from './BoardZip';

type Manifest = Record<string, Object>;

interface BlobReference {
  Page: number;
  Index: number;
  Kind: string;
  Entry: string;
  Length: number;
  Scope?: string | null;
}

const encoder = util.TextEncoder.create('utf-8');
const decoder = util.TextDecoder.create('utf-8');
const base64 = new util.Base64Helper();

export const MAX_BOARD_PDF_BYTES: number = 200 * 1024 * 1024;
const PDF_SOURCE_PREFIX = 'inkcanvas.pdf-page.v1:';
const PDF_SOURCE_ENTRY = /^pdf-source\/[0-9a-f]{64}\.pdf$/;
const PDF_SOURCE_DIGEST = /^[0-9a-f]{64}$/;

export interface BoardPdfReference {
  sha256: string;
  length: number;
}
export type BoardPdfVerifier = (bytes: Uint8Array, sha256: string) => Promise<boolean>;

export function readBoardPdfReference(metadata: string | undefined): BoardPdfReference | null {
  if (!metadata?.startsWith(PDF_SOURCE_PREFIX) || metadata.length > 160) return null;
  try {
    const value = JSON.parse(metadata.slice(PDF_SOURCE_PREFIX.length)) as BoardPdfReference;
    if (value === null || typeof value.sha256 !== 'string' || !PDF_SOURCE_DIGEST.test(value.sha256) ||
      !Number.isInteger(value.length) || value.length <= 0 || value.length > MAX_BOARD_PDF_BYTES ||
      Object.keys(value).length !== 2) return null;
    return value;
  } catch {
    return null;
  }
}

export class VerifiedBoardPdf {
  readonly Sha256: string;
  readonly Bytes: Uint8Array;

  private constructor(sha256: string, bytes: Uint8Array) {
    this.Sha256 = sha256;
    this.Bytes = bytes;
  }

  get Metadata(): string {
    const reference: BoardPdfReference = { sha256: this.Sha256, length: this.Bytes.length };
    return PDF_SOURCE_PREFIX + JSON.stringify(reference);
  }

  static async verify(bytes: Uint8Array, sha256: string, verifier: BoardPdfVerifier): Promise<VerifiedBoardPdf | null> {
    if (bytes.length < 8 || bytes.length > MAX_BOARD_PDF_BYTES || !PDF_SOURCE_DIGEST.test(sha256) ||
      bytes[0] !== 37 || bytes[1] !== 80 || bytes[2] !== 68 || bytes[3] !== 70 || bytes[4] !== 45) return null;
    try {
      return await verifier(bytes, sha256) ? new VerifiedBoardPdf(sha256, bytes) : null;
    } catch {
      return null;
    }
  }
}

function pdfEntry(sha256: string): string {
  return 'pdf-source/' + sha256 + '.pdf';
}

function imageEntries(pages: Manifest[]): Manifest[] {
  const result: Manifest[] = [];
  for (const page of pages) {
    const images = page['Images'] as Manifest[] | undefined;
    if (!Array.isArray(images)) continue;
    for (const image of images) {
      if (image !== null && typeof image === 'object') result.push(image);
    }
  }
  return result;
}

function pdfReference(asset: Manifest): BoardPdfReference | null {
  const metadata = asset['Metadata'];
  if (typeof metadata !== 'string' || !metadata.startsWith(PDF_SOURCE_PREFIX)) return null;
  const mime = asset['ContentType'];
  const reference = mime === 'image/png' || mime === 'image/jpeg' ? readBoardPdfReference(metadata) : null;
  if (reference === null) delete asset['Metadata'];
  return reference;
}

export class BoardArchive {
  readonly Json: string;
  readonly SideJson: string | null;
  readonly SidePage: number;
  private readonly sideBoard: Object | undefined;
  private readonly sideBlobs: BlobReference[] = [];
  private readonly retained: Map<string, Uint8Array> = new Map<string, Uint8Array>();
  private readonly pdfSources: Map<string, VerifiedBoardPdf>;

  private constructor(json: string, manifest: Manifest, entries: Map<string, Uint8Array>,
    pdfSources: Map<string, VerifiedBoardPdf> = new Map<string, VerifiedBoardPdf>()) {
    this.Json = json;
    this.pdfSources = pdfSources;
    this.sideBoard = manifest['SideBoard'] ?? undefined;
    const side = this.sideBoard as Manifest | undefined;
    const pages = side?.['Pages'];
    this.SideJson = Array.isArray(pages) && pages.length > 0 ? JSON.stringify({
      Format: 'inkcanvas-board', Version: 4, Background: manifest['Background'],
      GridSpacing: manifest['GridSpacing'], Pages: pages
    }) : null;
    const index = side?.['PageIndex'];
    this.SidePage = typeof index === 'number' && Number.isInteger(index) ? index : 0;
    entries.forEach((data: Uint8Array, name: string): void => {
      if (name === 'archive.json' || /^extensions\/[a-z0-9.-]+\.bin$/i.test(name)) {
        this.retained.set(name, data);
      }
    });
    const references = manifest['Blobs'] as BlobReference[] | undefined;
    if (Array.isArray(references)) {
      for (const reference of references) {
        if (reference.Scope === 'side') {
          this.sideBlobs.push(reference);
          const data = entries.get(reference.Entry);
          if (data !== undefined) this.retained.set(reference.Entry, data);
        }
      }
    }
  }

  getPdfSource(metadata: string | undefined): VerifiedBoardPdf | undefined {
    const reference = readBoardPdfReference(metadata);
    if (reference === null) return undefined;
    const source = this.pdfSources.get(reference.sha256);
    return source?.Bytes.length === reference.length ? source : undefined;
  }

  collectRetainedSidePdfSources(sources: Map<string, VerifiedBoardPdf>): void {
    const side = this.sideBoard as Manifest | undefined;
    const pages = side?.['Pages'] as Manifest[] | undefined;
    for (const asset of imageEntries(Array.isArray(pages) ? pages : [])) {
      const source = this.getPdfSource(asset['Metadata'] as string | undefined);
      if (source !== undefined) sources.set(source.Sha256, source);
    }
  }

  static async load(bytes: Uint8Array, inflate: InflateEntry, verifyPdf: BoardPdfVerifier | null = null): Promise<BoardArchive> {
    const zipped = isBoardZip(bytes);
    const entries = zipped ? await readBoardZip(bytes, inflate, 'board.json', MAX_BOARD_BYTES, 10000,
      (name: string) => PDF_SOURCE_ENTRY.test(name)) : new Map<string, Uint8Array>();
    const content = zipped ? entries.get('board.json') as Uint8Array : bytes;
    const text = decoder.decodeToString(content).replace(/^\uFEFF/, '');
    const manifest = JSON.parse(text) as Manifest;
    if (!zipped) return new BoardArchive(text, manifest, entries);
    const pack = parseBoardPack(text);
    if (pack.Version < 2) throw new Error('不支持此画板包版本');
    const pages = manifest['Pages'] as Manifest[] | undefined;
    const side = manifest['SideBoard'] as Manifest | undefined;
    const references = manifest['Blobs'] as BlobReference[] | undefined;
    if (!Array.isArray(pages) || pages.length === 0 || (references != null && !Array.isArray(references))) {
      throw new Error('画板条目无效');
    }
    const assigned = new Set<string>();
    const encoded = new Map<string, string>();
    let hydrated = 0;
    for (const reference of references ?? []) {
      const scope = reference.Scope ?? '';
      if (scope !== '' && scope !== 'main' && scope !== 'side') throw new Error('未知画板区域');
      const targetPages = scope === 'side' ? side?.['Pages'] as Manifest[] | undefined : pages;
      const data = entries.get(reference.Entry);
      const key = (scope === 'side' ? 'side' : 'main') + '/' + reference.Page + '/' + reference.Index + '/' + reference.Kind;
      if (!reference.Entry.startsWith('media/') || data === undefined || data.length === 0 ||
        data.length !== reference.Length || assigned.has(key) || !Array.isArray(targetPages)) {
        throw new Error('画板媒体引用无效');
      }
      const page = targetPages[reference.Page];
      const kind = reference.Kind;
      const assets = page?.[kind === 'image' ? 'Images' : 'Media'] as Manifest[] | undefined;
      const asset = Array.isArray(assets) ? assets[reference.Index] : undefined;
      if (asset === undefined || (kind !== 'image' && kind !== 'video' && kind !== 'poster')) {
        throw new Error('画板媒体对象不存在');
      }
      assigned.add(key);
      hydrated += data.length;
      if (hydrated > MAX_BOARD_BYTES) throw new Error('画板媒体超过加载上限');
      let value = encoded.get(reference.Entry);
      if (value === undefined) {
        value = base64.encodeToStringSync(data);
        encoded.set(reference.Entry, value);
      }
      asset[kind === 'poster' ? 'PosterData' : 'Data'] = value;
    }
    const sidePages = side?.['Pages'] as Manifest[] | undefined;
    for (const page of pages.concat(Array.isArray(sidePages) ? sidePages : [])) {
      for (const key of ['Images', 'Media']) {
        const assets = page[key] as Manifest[] | undefined;
        for (const asset of assets ?? []) {
          if (typeof asset['Data'] !== 'string' || (asset['Data'] as string).length === 0) {
            throw new Error('画板媒体数据缺失');
          }
        }
      }
    }
    const pdfSources = new Map<string, VerifiedBoardPdf>();
    const checked = new Set<string>();
    let pdfSize = 0;
    const imageAssets = imageEntries(pages.concat(Array.isArray(sidePages) ? sidePages : []));
    for (const asset of imageAssets) {
      const reference = pdfReference(asset);
      if (reference === null) continue;
      const data = entries.get(pdfEntry(reference.sha256));
      if (data?.length === reference.length && verifyPdf !== null && !checked.has(reference.sha256)) {
        checked.add(reference.sha256);
        if (pdfSize + data.length <= MAX_BOARD_PDF_BYTES) {
          const source = await VerifiedBoardPdf.verify(data, reference.sha256, verifyPdf);
          if (source !== null) {
            pdfSources.set(reference.sha256, source);
            pdfSize += data.length;
          }
        }
      }
      if (pdfSources.get(reference.sha256)?.Bytes.length !== reference.length) delete asset['Metadata'];
    }
    return new BoardArchive(JSON.stringify(manifest), manifest, entries, pdfSources);
  }

  static save(pack: BoardPackSummary, prior: BoardArchive | null = null,
    sidePack?: BoardPackSummary, sidePage: number = 0, currentPdfSources?: Map<string, VerifiedBoardPdf>): Uint8Array {
    const entries = new Map<string, Uint8Array>();
    prior?.retained.forEach((data: Uint8Array, name: string): void => {
      if (sidePack === undefined || !name.startsWith('media/')) entries.set(name, data);
    });
    const blobs: BlobReference[] = prior === null || sidePack !== undefined ? [] : prior.sideBlobs.slice();
    const manifest = JSON.parse(JSON.stringify(pack)) as Manifest;
    const mainPages = manifest['Pages'] as Manifest[];
    const side = sidePack === undefined ? undefined : JSON.parse(JSON.stringify(sidePack)) as Manifest;
    const sidePages = side === undefined ? [] : side['Pages'] as Manifest[];
    const pages = mainPages.concat(sidePages);
    let nextBlob = 0;
    let stored = 0;
    for (let page = 0; page < pages.length; page++) {
      const model = pages[page];
      const images = model['Images'] as BoardAssetSummary[];
      const media = model['Media'] as BoardAssetSummary[];
      for (let index = 0; index < images.length + media.length; index++) {
        const isImage = index < images.length;
        const slot = isImage ? index : index - images.length;
        const asset = isImage ? images[slot] : media[slot];
        if (!validFileId(asset.Id)) asset.Id = util.generateRandomUUID();
        const payloads = isImage ? [asset.Data] : [asset.Data, asset.PosterData ?? ''];
        for (let part = 0; part < payloads.length; part++) {
          if (payloads[part].length === 0) {
            if (part === 0) throw new Error('画板媒体数据缺失');
            continue;
          }
          let entry = 'media/harmony-' + nextBlob++ + '.bin';
          while (entries.has(entry)) entry = 'media/harmony-' + nextBlob++ + '.bin';
          const data = base64.decodeSync(payloads[part]);
          stored += data.length;
          if (stored > MAX_BOARD_BYTES) throw new Error('画板媒体超过保存上限');
          entries.set(entry, data);
          const kind = isImage ? 'image' : (part === 0 ? 'video' : 'poster');
          const isSide = page >= mainPages.length;
          blobs.push({ Page: isSide ? page - mainPages.length : page, Index: slot, Kind: kind,
            Entry: entry, Length: data.length, Scope: isSide ? 'side' : undefined });
        }
        asset.Data = '';
        if (!isImage) asset.PosterData = '';
      }
    }
    manifest['Version'] = 3;
    if (side !== undefined) {
      manifest['SideBoard'] = { Version: 1, PageIndex: sidePage, Pages: sidePages };
    } else if (prior?.sideBoard !== undefined) {
      // Retained media is still in the original ZIP entries.
      const retainedSide = JSON.parse(JSON.stringify(prior.sideBoard)) as Manifest;
      const retainedPages = retainedSide['Pages'] as Manifest[];
      for (const blob of prior.sideBlobs) {
        const page = retainedPages[blob.Page];
        const assets = page[blob.Kind === 'image' ? 'Images' : 'Media'] as Manifest[];
        assets[blob.Index][blob.Kind === 'poster' ? 'PosterData' : 'Data'] = '';
      }
      manifest['SideBoard'] = retainedSide;
    }
    const savedSide = manifest['SideBoard'] as Manifest | undefined;
    const savedSidePages = savedSide?.['Pages'] as Manifest[] | undefined;
    if (savedSide !== undefined || pack.Pages.some(page => page.SlideId !== undefined || page.SlideSize !== undefined ||
      (page.TextObjects?.length ?? 0) > 0 || (page.FormulaObjects?.length ?? 0) > 0)) manifest['Version'] = 4;
    manifest['Blobs'] = blobs;
    // The ZIP stores all entries uncompressed. Reserve its directory, metadata,
    // and every required entry before spending any space on the optional PDFs.
    let remaining: number | null = null;
    const savedPdf = new Set<string>();
    let pdfSize = 0;
    for (const asset of imageEntries(mainPages.concat(Array.isArray(savedSidePages) ? savedSidePages : []))) {
      const reference = pdfReference(asset);
      if (reference === null) continue;
      const source = currentPdfSources?.get(reference.sha256) ?? prior?.getPdfSource(asset['Metadata'] as string);
      if (source === undefined || source.Sha256 !== reference.sha256 || source.Bytes.length !== reference.length) {
        delete asset['Metadata'];
        continue;
      }
      if (!savedPdf.has(reference.sha256)) {
        if (remaining === null) {
          let required = 22 + 76 + 2 * 'board.json'.length + encoder.encodeInto(JSON.stringify(manifest)).length;
          entries.forEach((bytes: Uint8Array, path: string): void => {
            required += bytes.length + 76 + 2 * encoder.encodeInto(path).length;
          });
          remaining = MAX_BOARD_BYTES - required;
        }
        const size = source.Bytes.length;
        const path = pdfEntry(reference.sha256);
        const zipSize = size + 76 + 2 * path.length;
        if (pdfSize + size > MAX_BOARD_PDF_BYTES || zipSize > remaining || entries.size >= 9999) {
          delete asset['Metadata'];
          continue;
        }
        entries.set(path, source.Bytes);
        remaining -= zipSize;
        pdfSize += size;
        savedPdf.add(reference.sha256);
      }
    }
    entries.set('board.json', encoder.encodeInto(JSON.stringify(manifest)));
    return writeBoardZip(entries);
  }
}
