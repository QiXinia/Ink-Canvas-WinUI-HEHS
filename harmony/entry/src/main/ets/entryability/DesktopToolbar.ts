import { display, window } from '@kit.ArkUI';
import { deviceInfo } from '@kit.BasicServicesKit';
import type { AppSettings } from '@inkcanvas/core';
import { t } from '@inkcanvas/core';
import { DesktopWindowFollow, FollowPresentation, WindowInkPlacement } from './DesktopWindowFollow';
import type { FrameAnchor } from './WindowFrameMatch';

export const DESKTOP_TOOLBAR_WIDTH: number = 568;
export const DESKTOP_TOOLBAR_HEIGHT: number = 46;
export const DESKTOP_TOOLBAR_TOOL: string = 'desktopToolbarSelectedTool';
export const DESKTOP_TOOLBAR_MAIN_VISIBLE: string = 'desktopToolbarMainVisible';
export const DESKTOP_INK_MODE: string = 'desktopInkMode';
export const DESKTOP_DOT_HINT: string = 'desktopInkDotHint';
export const DESKTOP_FOLLOW_STATUS: string = 'desktopFollowStatus';
export const TABLET_TOOLBAR_HEIGHT: number = 54;

export function supportsTabletToolbar(): boolean {
  return deviceInfo.deviceType === 'tablet' && deviceInfo.sdkApiVersion >= 26;
}

interface ToolbarDrag {
  win: window.Window;
  left: number;
  top: number;
  density: number;
  x: number;
  y: number;
  targetX: number;
  targetY: number;
  moving: boolean;
}

class DesktopToolbar {
  inkSettings: AppSettings | null = null;
  interactionHints: boolean = false;
  private main: window.Window | null = null;
  private stage: window.WindowStage | null = null;
  private toolbar: window.Window | null = null;
  private dispatch: ((id: string) => void) | null = null;
  private onVisible: ((visible: boolean) => void) | null = null;
  private terminate: (() => void) | null = null;
  private reopenMain: (() => Promise<void>) | null = null;
  private desktopStage: window.WindowStage | null = null;
  private inkWindow: window.Window | null = null;
  private controlsWindow: window.Window | null = null;
  private inkCommand: ((id: string) => void) | null = null;
  private followSink: ((active: boolean, placement: WindowInkPlacement | null) => void) | null = null;
  private followAnchor: ((placement: WindowInkPlacement) => FrameAnchor | null) | null = null;
  private followSession: DesktopWindowFollow | null = null;
  private followPlacement: WindowInkPlacement | null = null;
  private inkMode: string = 'mouse';
  private switchingInk: boolean = false;
  private inkInputUpdate: Promise<void> = Promise.resolve();
  private drag: ToolbarDrag | null = null;
  private onMainWindowEvent = (event: window.WindowEventType): void => {
    if (event === window.WindowEventType.WINDOW_SHOWN || event === window.WindowEventType.WINDOW_ACTIVE) {
      AppStorage.setOrCreate(DESKTOP_TOOLBAR_MAIN_VISIBLE, true);
    } else if (event === window.WindowEventType.WINDOW_HIDDEN) {
      AppStorage.setOrCreate(DESKTOP_TOOLBAR_MAIN_VISIBLE, false);
    }
  };

  setMain(stage: window.WindowStage, main: window.Window): void {
    this.stage = stage;
    this.main = main;
    if (!supportsTabletToolbar()) {
      AppStorage.setOrCreate(DESKTOP_TOOLBAR_MAIN_VISIBLE, true);
      main.on('windowEvent', this.onMainWindowEvent);
    }
  }

  bind(dispatch: (id: string) => void, onVisible: (visible: boolean) => void): void {
    this.dispatch = dispatch;
    this.onVisible = onVisible;
  }

  releaseHost(): void {
    this.dispatch = null;
    this.onVisible = null;
    this.close();
  }

  releaseStage(): void {
    this.releaseHost();
    if (!supportsTabletToolbar() && this.main !== null) {
      this.main.off('windowEvent', this.onMainWindowEvent);
    }
    this.main = null;
    this.stage = null;
  }

  async openTablet(): Promise<void> {
    const main = this.main;
    const stage = this.stage;
    if (!supportsTabletToolbar() || main === null || stage === null || this.toolbar !== null) return;
    if (!main.isInFreeWindowMode()) throw new Error(t('app.desktopToolbar.freeWindowRequired'));
    const screen = display.getDisplayByIdSync(main.getWindowProperties().displayId);
    const density = screen.densityPixels;
    const width = Math.min(Math.round(480 * density), screen.width);
    const height = Math.round(TABLET_TOOLBAR_HEIGHT * density);
    const win = await stage.createSubWindowWithOptions('InkCanvasTabletToolbar', {
      title: t('floatingBar.window.title'),
      decorEnabled: false,
      maximizeSupported: false,
      zLevelAboveParentLoosened: true,
      windowRect: {
        left: Math.max(0, Math.round((screen.width - width) / 2)),
        top: Math.max(0, screen.height - height - Math.round(92 * density)),
        width: width,
        height: height
      }
    });
    if (this.main !== main || this.dispatch === null) {
      await win.destroyWindow();
      return;
    }
    const onMode = (isFree: boolean): void => {
      if (!isFree && this.toolbar === win) this.close();
    };
    let watchingMode = false;
    const onShow = (event: window.WindowEventType): void => {
      if (this.toolbar === win &&
        (event === window.WindowEventType.WINDOW_SHOWN || event === window.WindowEventType.WINDOW_ACTIVE) &&
        main.isInFreeWindowMode() &&
        !win.isWindowShowing()) win.showWindow({ focusOnShow: false }).catch(() => {});
    };
    this.attach(win, () => {
      win.destroyWindow().catch(() => {});
      if (watchingMode) {
        main.off('freeWindowModeChange', onMode);
        main.off('windowEvent', onShow);
      }
    });
    try {
      await win.loadContent('pages/DesktopToolbarPage');
      if (this.toolbar !== win) return;
      win.setWindowBackgroundColor('#FF242833');
      await win.showWindow();
      if (this.toolbar !== win) return;
      main.on('freeWindowModeChange', onMode);
      main.on('windowEvent', onShow);
      watchingMode = true;
      if (!main.isInFreeWindowMode() || !this.finishOpening(win)) this.close();
    } catch (error) {
      if (this.toolbar === win) this.close();
      throw new Error((error as Error).message);
    }
  }

  attach(win: window.Window, terminate: () => void, reopenMain: (() => Promise<void>) | null = null,
    desktopStage: window.WindowStage | null = null): void {
    this.toolbar = win;
    this.terminate = terminate;
    this.reopenMain = reopenMain;
    this.desktopStage = desktopStage;
    if (desktopStage !== null) {
      AppStorage.setOrCreate(DESKTOP_INK_MODE, 'mouse');
      AppStorage.setOrCreate(DESKTOP_FOLLOW_STATUS, '');
    }
  }

  finishOpening(win: window.Window): boolean {
    if (this.toolbar !== win || this.dispatch === null) return false;
    this.onVisible?.(true);
    return true;
  }

  detach(win: window.Window): void {
    if (this.toolbar !== win) return;
    this.closeInk();
    this.toolbar = null;
    this.terminate = null;
    this.reopenMain = null;
    this.desktopStage = null;
    this.drag = null;
    this.onVisible?.(false);
  }

  close(): void {
    const terminate = this.terminate;
    this.closeInk();
    this.toolbar = null;
    this.terminate = null;
    this.reopenMain = null;
    this.desktopStage = null;
    this.drag = null;
    this.onVisible?.(false);
    terminate?.();
  }

  async showMain(): Promise<void> {
    const main = this.main;
    if (main === null) return;
    const reopen = this.reopenMain;
    if (reopen !== null && !main.isWindowShowing()) {
      // A minimized UIAbility must return to the foreground before its window can be raised.
      await reopen();
    } else {
      await main.showWindow();
    }
  }

  async minimizeMain(): Promise<void> {
    const main = this.main;
    if (main === null) return;
    await main.minimize();
    if (!supportsTabletToolbar()) AppStorage.setOrCreate(DESKTOP_TOOLBAR_MAIN_VISIBLE, false);
  }

  async rejoin(): Promise<void> {
    if (this.switchingInk) return;
    await this.suspendInk();
    if (!supportsTabletToolbar()) await this.showMain();
    this.close();
  }

  move(): void {
    this.toolbar?.startMoving().catch(() => {});
  }

  beginDesktopDrag(x: number, y: number): void {
    const win = this.toolbar;
    if (win === null) return;
    const properties = win.getWindowProperties();
    const rect = properties.windowRect;
    const screen = display.getDisplayByIdSync(properties.displayId);
    this.drag = { win: win, left: rect.left, top: rect.top, density: screen.densityPixels,
      x: x, y: y, targetX: rect.left, targetY: rect.top, moving: false };
  }

  updateDesktopDrag(x: number, y: number): void {
    const drag = this.drag;
    if (drag === null) return;
    drag.targetX = Math.round(drag.left + (x - drag.x) * drag.density);
    drag.targetY = Math.round(drag.top + (y - drag.y) * drag.density);
    if (!drag.moving) this.moveDesktopWindow(drag);
  }

  private async moveDesktopWindow(drag: ToolbarDrag): Promise<void> {
    drag.moving = true;
    try {
      while (this.drag === drag) {
        const x = drag.targetX;
        const y = drag.targetY;
        await drag.win.moveWindowToAsync(x, y);
        const controls = this.controlsWindow;
        if (controls !== null) {
          const bounds = drag.win.getWindowProperties().windowRect;
          await controls.moveWindowToAsync(bounds.left, bounds.top);
        }
        if (x === drag.targetX && y === drag.targetY) break;
      }
    } catch {
      // The window can disappear while the system is applying a move.
    } finally {
      drag.moving = false;
    }
  }

  async activate(id: string): Promise<void> {
    if (this.main === null || this.dispatch === null) return;
    if ((id === 'screen' || id === 'mcp') && deviceInfo.deviceType === 'tablet') return;
    if (this.desktopStage !== null) {
      if (this.switchingInk) return;
      if (id === 'follow' && this.followSession !== null) {
        this.stopFollow();
        return;
      }
      if (id === 'pen' || id === 'eraser' || id === 'mouse' || id === 'laser' || id === 'undoDots') {
        await this.selectInkTool(id === 'undoDots' ? 'mouse' : id, id === 'undoDots');
        return;
      }
      if (id === 'clear' || ((id === 'undo' || id === 'redo') &&
        (this.inkWindow?.isWindowShowing() || !this.main.isWindowShowing()))) {
        this.inkCommand?.(id);
        return;
      }
      if (id === 'screen' || id === 'main' || id === 'library' || id === 'tools' || id === 'mcp' || id === 'follow') {
        await this.suspendInk();
      }
    }
    if (id === 'hide') {
      await this.minimizeMain();
      return;
    }
    if (id === 'main' || id === 'library' || id === 'tools' || id === 'mcp' || id === 'follow') {
      await this.showMain();
    }
    if (id !== 'main') this.dispatch?.(id);
  }

  bindInk(command: ((id: string) => void) | null): void {
    this.inkCommand = command;
    command?.(this.inkMode);
  }

  ownWindowIds(): number[] {
    const result: number[] = [];
    if (this.main !== null) result.push(this.main.getWindowProperties().id);
    if (this.toolbar !== null) result.push(this.toolbar.getWindowProperties().id);
    return result;
  }

  get desktopDetached(): boolean { return this.desktopStage !== null; }

  bindFollow(sink: ((active: boolean, placement: WindowInkPlacement | null) => void) | null,
    anchor: ((placement: WindowInkPlacement) => FrameAnchor | null) | null = null): void {
    this.followSink = sink;
    this.followAnchor = anchor;
    sink?.(this.followSession !== null, this.followPlacement);
  }

  async followWindow(target: window.MainWindowInfo, presentation: FollowPresentation | null = null): Promise<void> {
    if (this.switchingInk || this.desktopStage === null) throw new Error(t('app.desktopToolbar.detachFirst'));
    const toolbar = this.toolbar;
    if (toolbar === null || target.displayId !== toolbar.getWindowProperties().displayId) {
      throw new Error(t('app.desktopToolbar.chooseWindowOnToolbarScreen'));
    }
    this.switchingInk = true;
    try {
      this.stopFollow(false);
      if (this.inkWindow === null) await this.openInk();
      const ink = this.inkWindow;
      if (ink === null) throw new Error(t('app.desktopToolbar.annotationLayerFailed'));
      await this.minimizeMain();
      await this.setInkTouchable(ink, false);
      if (!ink.isWindowShowing()) await ink.showWindow({ focusOnShow: false });
      this.setInkMode('mouse');
      const session = new DesktopWindowFollow(target, ink.getWindowProperties().id, (placement) => {
        if (this.followSession !== session || this.inkWindow !== ink) return;
        const wasReady = this.followPlacement !== null;
        this.followPlacement = placement;
        AppStorage.setOrCreate(DESKTOP_FOLLOW_STATUS, placement === null ? t('app.desktopToolbar.followPaused') :
          placement.page === undefined ? t('app.desktopToolbar.following') : t('app.desktopToolbar.followingPage', placement.page + 1));
        this.followSink?.(true, placement);
        if (wasReady !== (placement !== null) && this.inkMode !== 'mouse') {
          void this.setInkTouchable(ink, placement !== null).catch(() => {});
        }
      }, (placement: WindowInkPlacement) => this.followAnchor?.(placement) ?? null, presentation);
      this.followSession = session;
      AppStorage.setOrCreate(DESKTOP_FOLLOW_STATUS, t('app.desktopToolbar.aligning'));
      this.followSink?.(true, null);
      session.start();
    } finally {
      this.switchingInk = false;
    }
  }

  private stopFollow(resetInk: boolean = true): void {
    if (this.followSession === null) return;
    this.followSession.stop();
    this.followSession = null;
    this.followPlacement = null;
    this.followSink?.(false, null);
    AppStorage.setOrCreate(DESKTOP_FOLLOW_STATUS, '');
    if (resetInk && this.inkWindow !== null) {
      void this.setInkTouchable(this.inkWindow, this.inkMode !== 'mouse').catch(() => {});
    }
  }

  private setInkMode(id: string): void {
    this.inkMode = id;
    this.inkCommand?.(id);
    AppStorage.setOrCreate(DESKTOP_INK_MODE, id);
  }

  private setInkTouchable(win: window.Window, touchable: boolean): Promise<void> {
    const update = this.inkInputUpdate.catch(() => {}).then(async () => {
      if (this.inkWindow === win) await win.setWindowTouchable(touchable);
    });
    this.inkInputUpdate = update;
    return update;
  }

  private async selectInkTool(id: string, removeDots: boolean = false): Promise<void> {
    if (id === 'mouse' && this.inkWindow === null) return;
    this.switchingInk = true;
    try {
      if (id !== 'mouse' && this.inkWindow === null) await this.openInk();
      const win = this.inkWindow;
      if (win === null) return;
      if (id !== 'mouse' && !win.isWindowShowing()) {
        await this.minimizeMain();
        await win.showWindow({ focusOnShow: false });
      }
      if (this.inkWindow !== win) return;
      await this.setInkTouchable(win, id !== 'mouse' && (this.followSession === null || this.followPlacement !== null));
      if (removeDots) this.inkCommand?.('undoDots');
      this.setInkMode(id);
    } catch (error) {
      if (id === 'mouse') await this.suspendInk();
      else this.closeInk();
      throw new Error(String(error));
    } finally {
      this.switchingInk = false;
    }
  }

  private async openInk(): Promise<void> {
    const stage = this.desktopStage;
    const toolbar = this.toolbar;
    if (stage === null || toolbar === null) return;
    if (!toolbar.isInFreeWindowMode()) throw new Error(t('app.desktopToolbar.freeWindowRequired'));
    await this.minimizeMain();
    if (this.toolbar !== toolbar) return;
    const props = toolbar.getWindowProperties();
    const screen = display.getDisplayByIdSync(props.displayId);
    const ink = await stage.createSubWindowWithOptions('InkCanvasDesktopInk', {
      title: t('app.desktopToolbar.inkWindowTitle'), decorEnabled: false, outlineEnabled: false, zLevel: 0,
      windowRect: { left: 0, top: 0, width: screen.width, height: screen.height }
    });
    if (this.toolbar !== toolbar) {
      await ink.destroyWindow();
      return;
    }
    this.inkWindow = ink;
    await ink.loadContent('pages/DesktopInkPage');
    if (this.inkWindow !== ink) return;
    ink.setWindowBackgroundColor('#00000000');
    await ink.setWindowFocusable(false);
    await this.setInkTouchable(ink, false);
    const controls = await stage.createSubWindowWithOptions('InkCanvasDesktopInkControls', {
      title: t('floatingBar.window.title'), decorEnabled: false, outlineEnabled: false, zLevel: 1,
      windowRect: toolbar.getWindowProperties().windowRect
    });
    if (this.toolbar !== toolbar) {
      await controls.destroyWindow();
      return;
    }
    this.controlsWindow = controls;
    await controls.loadContent('pages/DesktopToolbarPage');
    if (this.controlsWindow !== controls) return;
    controls.setWindowBackgroundColor('#FF232327');
    await controls.setWindowFocusable(false);
    // Keep the controls above the ink, which initially passes input through.
    await controls.showWindow({ focusOnShow: false });
    await ink.showWindow({ focusOnShow: false });
  }

  private async suspendInk(): Promise<void> {
    const win = this.inkWindow;
    if (win === null) return;
    this.setInkMode('mouse');
    try {
      await this.setInkTouchable(win, false);
      await win.minimize();
    } catch {
      this.closeInk();
    }
  }

  private closeInk(): void {
    this.stopFollow(false);
    const ink = this.inkWindow;
    const controls = this.controlsWindow;
    this.inkWindow = null;
    this.controlsWindow = null;
    if (ink !== null || controls !== null) this.setInkMode('mouse');
    this.inkCommand = null;
    this.followSink = null;
    this.followAnchor = null;
    ink?.destroyWindow().catch(() => {});
    controls?.destroyWindow().catch(() => {});
  }
}

export const desktopToolbar: DesktopToolbar = new DesktopToolbar();
