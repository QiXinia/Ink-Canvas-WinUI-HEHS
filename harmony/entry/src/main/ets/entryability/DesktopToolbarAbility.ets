import { AbilityConstant, UIAbility, Want } from '@kit.AbilityKit';
import { display, window } from '@kit.ArkUI';
import { applySavedLanguage } from './AppLanguage';
import { is2in1 } from '@inkcanvas/platform';
import { hilog } from '@kit.PerformanceAnalysisKit';
import { desktopToolbar, DESKTOP_TOOLBAR_WIDTH, DESKTOP_TOOLBAR_HEIGHT } from './DesktopToolbar';

export default class DesktopToolbarAbility extends UIAbility {
  private win: window.Window | null = null;
  private keepMainVisible: boolean = false;

  onCreate(want: Want, _launchParam: AbilityConstant.LaunchParam): void {
    this.keepMainVisible = want.parameters?.['keepMainVisible'] === true;
  }

  onWindowStageCreate(stage: window.WindowStage): void {
    if (!is2in1()) {
      this.context.terminateSelf();
      return;
    }
    this.openToolbar(stage);
  }

  private async openToolbar(stage: window.WindowStage): Promise<void> {
    try {
      const win = stage.getMainWindowSync();
      this.win = win;
      desktopToolbar.attach(win, () => { this.context.terminateSelf(); }, () =>
        this.context.startAbility({ bundleName: this.context.abilityInfo.bundleName, abilityName: 'EntryAbility' }), stage);
      applySavedLanguage(this.context);
      await new Promise<void>((resolve, reject) => {
        stage.loadContent('pages/DesktopToolbarPage', error => {
          if (error.code) reject(error);
          else resolve();
        });
      });
      win.setWindowTitleButtonVisible(false, false, false);
      win.setWindowDecorVisible(false);
      win.setWindowBackgroundColor('#FF232327');
      const target = display.getDisplayByIdSync(win.getWindowProperties().displayId);
      const density = target.densityPixels;
      const width = Math.round(DESKTOP_TOOLBAR_WIDTH * density);
      const height = Math.round(DESKTOP_TOOLBAR_HEIGHT * density);
      try {
        await win.setWindowLimits({ minHeight: height, minWidth: width, maxHeight: height, maxWidth: width });
      } catch (error) {
        hilog.warn(0, 'InkToolbar', 'Window limits unavailable: %{public}s', String(error));
      }
      await win.resizeAsync(width, height);
      await win.moveWindowToAsync(Math.max(0, Math.round((target.width - width) / 2)),
        Math.max(0, target.height - height - Math.round(108 * density)));
      await win.showWindow();
      await win.setWindowTopmost(true);
      try { await win.setWindowFocusable(false); } catch (error) { void error; }
      if (!desktopToolbar.finishOpening(win)) {
        await this.context.terminateSelf();
        return;
      }
      if (this.keepMainVisible) return;
      try {
        await desktopToolbar.minimizeMain();
      } catch (error) {
        hilog.warn(0, 'InkToolbar', 'Canvas minimization failed: %{public}s', String(error));
      }
    } catch (error) {
      hilog.error(0, 'InkToolbar', 'Floating window failed: %{public}s', JSON.stringify(error));
      if (this.win !== null) desktopToolbar.detach(this.win);
      await this.context.terminateSelf();
    }
  }

  onWindowStageDestroy(): void {
    if (this.win !== null) desktopToolbar.detach(this.win);
    this.win = null;
  }

  onForeground(): void {
    const win = this.win;
    if (win !== null && win.isWindowShowing() && win.isInFreeWindowMode()) {
      win.setWindowTopmost(true).catch(() => {});
    }
  }
}
