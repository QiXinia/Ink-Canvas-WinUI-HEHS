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

export class BoardArchive {
  readonly Json: string;
  readonly SideJson: string | null;
  readonly SidePage: number;
  private readonly sideBoard: Object | undefined;
  private readonly sideBlobs: BlobReference[] = [];
  private readonly retained: Map<string, Uint8Array> = new Map<string, Uint8Array>();

  private constructor(json: string, manifest: Manifest, entries: Map<string, Uint8Array>) {
    this.Json = json;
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

  static async load(bytes: Uint8Array, inflate: InflateEntry): Promise<BoardArchive> {
    const zipped = isBoardZip(bytes);
    const entries = zipped ? await readBoardZip(bytes, inflate) : new Map<string, Uint8Array>();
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
    return new BoardArchive(JSON.stringify(manifest), manifest, entries);
  }

  static save(pack: BoardPackSummary, prior: BoardArchive | null = null,
    sidePack?: BoardPackSummary, sidePage: number = 0): Uint8Array {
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
    if (manifest['SideBoard'] !== undefined || pack.Pages.some(page => page.SlideId !== undefined || page.SlideSize !== undefined ||
      (page.TextObjects?.length ?? 0) > 0 || (page.FormulaObjects?.length ?? 0) > 0)) manifest['Version'] = 4;
    manifest['Blobs'] = blobs;
    entries.set('board.json', encoder.encodeInto(JSON.stringify(manifest)));
    return writeBoardZip(entries);
  }
}
