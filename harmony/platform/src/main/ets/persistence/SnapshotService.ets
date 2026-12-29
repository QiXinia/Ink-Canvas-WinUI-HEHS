// @parity src/InkCanvas.Features/Tools/Tools.cs (ScreenshotService 的应用内替代)
// HarmonyOS 无跨应用截图：仅截取本应用组件（componentSnapshot）。
import { componentSnapshot } from '@kit.ArkUI';
import { image } from '@kit.ImageKit';
import { fileIo, fileUri } from '@kit.CoreFileKit';
import { common } from '@kit.AbilityKit';
import { systemShare } from '@kit.ShareKit';
import { uniformTypeDescriptor } from '@kit.ArkData';
import { util } from '@kit.ArkTS';
import { writeDocumentBytes } from '../storage/DocumentIO';

export async function captureComponentToPng(componentId: string, path: string): Promise<boolean> {
  let pixelMap: image.PixelMap | null = null;
  let packer: image.ImagePacker | null = null;
  try {
    const dir = path.substring(0, path.lastIndexOf('/'));
    if (dir.length > 0 && !fileIo.accessSync(dir)) {
      fileIo.mkdirSync(dir, true);
    }
    pixelMap = await componentSnapshot.get(componentId, { waitUntilRenderFinished: true });
    packer = image.createImagePacker();
    const data = await packer.packToData(pixelMap, { format: 'image/png', quality: 100 });
    await writeDocumentBytes(path, new Uint8Array(data));
    return true;
  } catch (e) {
    return false;
  } finally {
    if (packer !== null) {
      try { await packer.release(); } catch (e) { void e; }
    }
    if (pixelMap !== null) {
      try { await pixelMap.release(); } catch (e) { void e; }
    }
  }
}

// Do not reuse a URI after the share sheet hands it to another app. Only prune our own expired cache entries.
async function shareCachePath(context: common.UIAbilityContext, suffix: string): Promise<string> {
  const dir = context.cacheDir + '/ink-share';
  const now = Date.now();
  if (fileIo.accessSync(dir)) {
    const items = await fileIo.listFile(dir);
    for (const name of items) {
      if (!/^InkCanvas-\d{13}-[a-fA-F0-9-]{36}\.(png|jpg)$/.test(name) ||
        now - Number(name.slice(10, 23)) < 86400000) continue;
      try { await fileIo.unlink(dir + '/' + name); } catch {}
    }
  } else {
    try { fileIo.mkdirSync(dir, true); } catch { if (!fileIo.accessSync(dir)) throw new Error('Share cache unavailable'); }
  }
  return dir + '/InkCanvas-' + now + '-' + util.generateRandomUUID() + suffix;
}

async function showShareSheet(context: common.UIAbilityContext, path: string, type: string): Promise<void> {
  const data = new systemShare.SharedData({ utd: type, uri: fileUri.getUriFromPath(path) });
  const controller = new systemShare.ShareController(data);
  await controller.show(context, { selectionMode: systemShare.SelectionMode.SINGLE,
    previewMode: systemShare.SharePreviewMode.DETAIL });
}

export async function shareVisibleCanvas(context: common.UIAbilityContext, componentId: string): Promise<boolean> {
  try {
    const path = await shareCachePath(context, '.png');
    if (!await captureComponentToPng(componentId, path)) return false;
    await showShareSheet(context, path, uniformTypeDescriptor.UniformDataType.PNG);
    return true;
  } catch {
    return false;
  }
}

export async function shareVisualizerJpeg(context: common.UIAbilityContext, bytes: Uint8Array,
  stillAvailable: () => boolean): Promise<boolean> {
  let path = '';
  try {
    if (!stillAvailable() || bytes.byteLength === 0) return false;
    path = await shareCachePath(context, '.jpg');
    await writeDocumentBytes(path, bytes);
    if (!stillAvailable()) throw new Error('Share cancelled');
    await showShareSheet(context, path, uniformTypeDescriptor.UniformDataType.JPEG);
    return true;
  } catch {
    if (path) await fileIo.unlink(path).catch(() => {});
    return false;
  }
}
