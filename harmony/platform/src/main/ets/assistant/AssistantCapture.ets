// @parity src/InkCanvas.Features/Tools/Tools.cs（ScreenshotService 区域截图；选区裁剪+压缩为新增）
// 选区截图：componentSnapshot 按区域截取本应用组件（鸿蒙无跨应用截图），
// 超出长边 1600 时等比缩小，输出无前缀 base64（JPEG）。
import { componentSnapshot, display } from '@kit.ArkUI';
import { image } from '@kit.ImageKit';
import { util } from '@kit.ArkTS';

export const CAPTURE_MAX_EDGE: number = 1600;

function clampFloor(value: number): number {
  return Math.floor(value < 0 ? 0 : value);
}

export async function captureRegionBase64(
  componentId: string,
  left: number,
  top: number,
  right: number,
  bottom: number,
  maxEdge: number = CAPTURE_MAX_EDGE
): Promise<string> {
  let pixelMap: image.PixelMap | null = null;
  try {
    const density = display.getDefaultDisplaySync().densityPixels;
    const region: componentSnapshot.SnapshotRegion = {
      left: clampFloor(left * density),
      top: clampFloor(top * density),
      right: clampFloor(right * density),
      bottom: clampFloor(bottom * density)
    };
    pixelMap = await componentSnapshot.get(componentId, { region: region, waitUntilRenderFinished: true });
    return await encodeCaptureBase64(pixelMap, maxEdge);
  } catch (e) {
    return '';
  } finally {
    if (pixelMap !== null) {
      try {
        await pixelMap.release();
      } catch (releaseError) {
        void releaseError;
      }
    }
  }
}

// Callers own the source PixelMap. Only freshly encoded pixels enter a chat.
export async function encodeCaptureBase64(pixelMap: image.PixelMap, maxEdge: number = CAPTURE_MAX_EDGE): Promise<string> {
  const packer = image.createImagePacker();
  try {
    const info = await pixelMap.getImageInfo();
    if (info.size.width < 1 || info.size.height < 1) return '';
    const longEdge = Math.max(info.size.width, info.size.height);
    if (longEdge > maxEdge && longEdge > 0) {
      const ratio = maxEdge / longEdge;
      await pixelMap.scale(ratio, ratio);
    }
    const data = await packer.packToData(pixelMap, { format: 'image/jpeg', quality: 86 });
    const helper = new util.Base64Helper();
    return helper.encodeToStringSync(new Uint8Array(data));
  } catch (e) {
    return '';
  } finally {
    try { await packer.release(); } catch (releaseError) { void releaseError; }
  }
}
