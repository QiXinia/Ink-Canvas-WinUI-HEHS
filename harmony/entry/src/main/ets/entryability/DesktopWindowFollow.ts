import { display, window } from '@kit.ArkUI';
import { abilityAccessCtrl, common } from '@kit.AbilityKit';
import { image } from '@kit.ImageKit';
import { InkDocument, Matrix3x2, multiplyMatrix } from '@inkcanvas/core';
import { FrameAnchor, FOLLOW_HEIGHT, FOLLOW_WIDTH, matchWindowAnchor, matchWindowFrame } from './WindowFrameMatch';
import { matchPresentation } from './PresentationFrameMatch';

export interface WindowInkPlacement {
  target: number;
  view: Matrix3x2;
  clip: number[];
  page?: number;
  document?: InkDocument;
}

export interface FollowPresentation {
  slides: Uint8Array[];
  ratio: number;
  documentAt: (index: number) => InkDocument;
}

export async function listFollowWindows(context: common.UIAbilityContext, excluded: number[]): Promise<window.MainWindowInfo[]> {
  const access = abilityAccessCtrl.createAtManager();
  const result = await access.requestPermissionsFromUser(context, ['ohos.permission.CUSTOM_SCREEN_CAPTURE']);
  if (result.authResults[0] !== 0) throw new Error('需要允许截取所选窗口以对齐批注');
  return (await window.getAllMainWindowInfo()).filter((entry: window.MainWindowInfo) =>
    !excluded.includes(entry.windowId) && entry.label.length > 0);
}

export class DesktopWindowFollow {
  private reference: Uint8Array | null = null;
  private rectangle: window.Rect | null = null;
  private unmatched: Uint8Array | null = null;
  private placement: WindowInkPlacement | null = null;
  private timer: number = -1;
  private stopped: boolean = false;
  private reported: boolean = false;
  private ready: boolean = false;

  constructor(private target: window.MainWindowInfo, private overlayId: number,
    private onPlacement: (placement: WindowInkPlacement | null) => void,
    private inkAnchor: (placement: WindowInkPlacement) => FrameAnchor | null,
    private presentation: FollowPresentation | null = null) {}

  start(): void { void this.update(); }

  stop(): void {
    this.stopped = true;
    if (this.timer >= 0) clearTimeout(this.timer);
    this.timer = -1;
    this.reference = null;
    this.unmatched = null;
  }

  private publish(placement: WindowInkPlacement | null): void {
    if (this.stopped) return;
    if (placement === null && this.reported && !this.ready) return;
    this.reported = true;
    this.ready = placement !== null;
    this.onPlacement(placement);
  }

  private async update(): Promise<void> {
    try {
      const target = (await window.getAllMainWindowInfo()).find((item: window.MainWindowInfo) =>
        item.windowId === this.target.windowId && item.displayId === this.target.displayId && item.showing);
      if (this.stopped) return;
      if (target === undefined) {
        this.publish(null);
        return;
      }
      const snapshots = await window.getMainWindowSnapshot([target.windowId], { useCache: false });
      const snapshot = snapshots[0];
      if (snapshot === undefined) {
        this.publish(null);
        return;
      }
      try {
        if (this.stopped) return;
        const size = snapshot.getImageInfoSync().size;
        const options: window.WindowInfoOptions = { excludeSystemWindows: true, foregroundBelowWindow: this.overlayId };
        const layouts = await window.getAllWindowLayoutInfo(target.displayId, options);
        const matching = layouts.filter((layout: window.WindowLayoutInfo) =>
          Math.abs(layout.windowRect.width - size.width) <= 3 && Math.abs(layout.windowRect.height - size.height) <= 3);
        if (matching.length !== 1 || size.width < 160 || size.height < 120) {
          this.publish(null);
          return;
        }
        const rect = matching[0].windowRect;
        await snapshot.applyScale(FOLLOW_WIDTH / size.width, FOLLOW_HEIGHT / size.height,
          image.AntiAliasingLevel.MEDIUM);
        const buffer = new ArrayBuffer(FOLLOW_WIDTH * FOLLOW_HEIGHT * 4);
        await snapshot.readPixels({
          pixels: buffer, offset: 0, stride: FOLLOW_WIDTH * 4,
          region: { x: 0, y: 0, size: { width: FOLLOW_WIDTH, height: FOLLOW_HEIGHT } }
        });
        const bytes = new Uint8Array(buffer);
        const gray = new Uint8Array(FOLLOW_WIDTH * FOLLOW_HEIGHT);
        let visible = false;
        for (let i = 0; i < gray.length; i++) {
          gray[i] = (bytes[4 * i] * 29 + bytes[4 * i + 1] * 150 + bytes[4 * i + 2] * 77) >> 8;
          visible = visible || gray[i] > 10;
        }
        if (visible && !this.stopped) this.align(gray, rect, display.getDisplayByIdSync(target.displayId).densityPixels);
        else this.publish(null);
      } finally {
        await snapshot.release();
      }
    } catch {
      this.publish(null);
    } finally {
      if (!this.stopped) this.timer = setTimeout(() => { void this.update(); }, 280);
    }
  }

  private align(frame: Uint8Array, rect: window.Rect, density: number): void {
    if (this.presentation !== null) {
      this.alignPresentation(frame, rect, density, this.presentation);
      return;
    }
    const reference = this.reference;
    const previous = this.rectangle;
    const current = this.placement;
    let view = new Matrix3x2(1, 0, 0, 1, rect.left / density, rect.top / density);
    if (reference !== null && previous !== null && current !== null) {
      if (this.unmatched !== null && this.sameFrame(this.unmatched, frame)) return;
      let after = matchWindowFrame(reference, frame);
      if (after === null) {
        const anchor = this.inkAnchor(current);
        if (anchor !== null) after = matchWindowAnchor(reference, frame, anchor);
      }
      if (after === null) {
        this.unmatched = frame;
        this.publish(null);
        return;
      }
      this.unmatched = null;
      const sx = rect.width / previous.width * after.scale;
      const sy = rect.height / previous.height * after.scale;
      const tx = (rect.left - previous.left * sx + after.x * rect.width / FOLLOW_WIDTH) / density;
      const ty = (rect.top - previous.top * sy + after.y * rect.height / FOLLOW_HEIGHT) / density;
      if (sx === 1 && sy === 1 && tx === 0 && ty === 0 && this.ready) {
        this.reference = frame;
        return;
      }
      view = multiplyMatrix(current.view, new Matrix3x2(sx, 0, 0, sy, tx, ty));
    }
    this.reference = frame;
    this.rectangle = rect;
    this.placement = {
      target: this.target.windowId, view,
      clip: [rect.left / density, rect.top / density, (rect.left + rect.width) / density,
        (rect.top + rect.height) / density]
    };
    this.publish(this.placement);
  }

  private sameFrame(before: Uint8Array, after: Uint8Array): boolean {
    let difference = 0;
    for (let i = 0; i < before.length; i++) difference += Math.abs(before[i] - after[i]);
    return difference < before.length * 0.45;
  }

  private alignPresentation(frame: Uint8Array, rect: window.Rect, density: number, deck: FollowPresentation): void {
    const ratio = deck.ratio * rect.height / rect.width * FOLLOW_WIDTH / FOLLOW_HEIGHT;
    const match = matchPresentation(frame, deck.slides, ratio);
    if (match === null) {
      this.publish(null);
      return;
    }
    const x = (rect.left + match.left * rect.width / FOLLOW_WIDTH) / density;
    const y = (rect.top + match.top * rect.height / FOLLOW_HEIGHT) / density;
    const width = match.width * rect.width / FOLLOW_WIDTH / density;
    const height = match.height * rect.height / FOLLOW_HEIGHT / density;
    const scale = width / 1000;
    if (this.ready && this.placement?.page === match.index && this.placement.view.M31 === x &&
      this.placement.view.M32 === y && this.placement.view.M11 === scale) return;
    this.placement = { target: this.target.windowId, page: match.index, document: deck.documentAt(match.index),
      view: new Matrix3x2(scale, 0, 0, scale, x, y), clip: [x, y, x + width, y + height] };
    this.publish(this.placement);
  }
}
