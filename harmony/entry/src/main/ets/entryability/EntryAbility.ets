// @parity src/InkCanvas.App/App.xaml.cs
import { AbilityConstant, UIAbility, Want } from '@kit.AbilityKit';
import { window } from '@kit.ArkUI';
import { hilog } from '@kit.PerformanceAnalysisKit';
import { DEBUG } from 'BuildProfile';
import { systemShare } from '@kit.ShareKit';
import { applySavedLanguage } from './AppLanguage';
import { is2in1, isPhone } from '@inkcanvas/platform';
import { IncomingCourseware, parseIncomingFile, parseSharedFile, VIEW_DOCUMENT, SHARE_DOCUMENT } from '../pages/IncomingCourseware';
import { INKCAST_STOP } from '../pages/InkCastPages';
import { desktopToolbar, supportsTabletToolbar } from './DesktopToolbar';

export default class EntryAbility extends UIAbility {
  private documentRequest: number = 0;
  private acceptedRequest: number = 0;

  onCreate(want: Want, launchParam: AbilityConstant.LaunchParam): void {
    hilog.info(0x0000, 'InkCanvas', 'onCreate');
    this.applyDiagnosticWant(want);
    applySavedLanguage(this.context);
    if (this.receiveDocument(want)) {
      AppStorage.setOrCreate('launchMode', isPhone() ? 'board' : 'document');
      return;
    }
    const mode = want.parameters !== undefined ? want.parameters['mode'] : undefined;
    AppStorage.setOrCreate('launchMode', typeof mode === 'string' ? mode : (isPhone() ? 'board' : 'annotate'));
  }

  onNewWant(want: Want, launchParam: AbilityConstant.LaunchParam): void {
    this.applyDiagnosticWant(want);
    this.receiveDocument(want);
  }

  private applyDiagnosticWant(want: Want): void {
    if (!DEBUG) return;
    const enabled = want.parameters?.['inkcanvasSmartScriptFrames'];
    if (typeof enabled === 'boolean') AppStorage.setOrCreate('inkcanvasSmartScriptFrames', enabled);
    const tiles = want.parameters?.['inkcanvasBoardPdfTiles'];
    if (typeof tiles === 'boolean') {
      AppStorage.setOrCreate('inkcanvasBoardPdfTiles', tiles);
      if (tiles) hilog.info(0, 'InkCanvasBoardPdf', 'stage=armed');
    }
  }

  private receiveDocument(want: Want): boolean {
    if (want.action !== VIEW_DOCUMENT && want.action !== SHARE_DOCUMENT) return false;
    const request = ++this.documentRequest;
    const own = this.context.abilityInfo.bundleName;
    if (want.action === SHARE_DOCUMENT) {
      void this.receiveShare(want, request, own);
    } else {
      this.queueDocument(request, parseIncomingFile(want.action, want.uri ?? '', want.type ?? '', want.flags ?? 0, own));
    }
    return true;
  }

  private async receiveShare(want: Want, request: number, own: string): Promise<void> {
    let file: IncomingCourseware | null = null;
    try {
      if (canIUse('SystemCapability.Collaboration.SystemShare')) {
        const records = (await systemShare.getSharedData(want)).getRecords();
        if (records.length === 1) {
          file = parseSharedFile(records[0].uri ?? '', records[0].utd, want.flags ?? 0, own);
        }
      }
    } catch {
      // A sender can revoke the grant or supply an invalid record. Nothing to log.
    }
    this.queueDocument(request, file);
  }

  private queueDocument(request: number, file: IncomingCourseware | null): void {
    // Keep one grant in memory. An earlier async share cannot replace a newer file,
    // even after the page consumed it. An invalid request never drops a pending file.
    if (request <= this.acceptedRequest) return;
    if (file !== null) this.acceptedRequest = request;
    else if (request !== this.documentRequest || AppStorage.get<string>('incomingCourseware')) return;
    AppStorage.setOrCreate('incomingCourseware', JSON.stringify(file));
  }

  onWindowStageCreate(windowStage: window.WindowStage): void {
    if (is2in1() || supportsTabletToolbar()) desktopToolbar.setMain(windowStage, windowStage.getMainWindowSync());
    windowStage.loadContent('pages/Index', (err) => {
      if (err.code) {
        hilog.error(0x0000, 'InkCanvas', 'loadContent failed: %{public}s', JSON.stringify(err));
      }
    });
    // 电脑悬浮窗与平板自由多窗需保留系统窗口布局和手势区域；沉浸式全屏
    // 仅用于手机主窗口，避免改变自由窗的内容尺寸和初次绘制区域。
    if (is2in1() || supportsTabletToolbar()) return;
    try {
      const main = windowStage.getMainWindowSync();
      main.setWindowLayoutFullScreen(true);
      main.setWindowSystemBarEnable([]);
    } catch (e) {
      hilog.warn(0x0000, 'InkCanvas', 'immersive setup failed: %{public}s', String(e));
    }
  }

  onBackground(): void {
    this.context.eventHub.emit(INKCAST_STOP);
  }

  onWindowStageDestroy(): void {
    this.acceptedRequest = ++this.documentRequest;
    AppStorage.setOrCreate('incomingCourseware', '');
    this.context.eventHub.emit(INKCAST_STOP);
    if (is2in1() || supportsTabletToolbar()) desktopToolbar.releaseStage();
  }
}
