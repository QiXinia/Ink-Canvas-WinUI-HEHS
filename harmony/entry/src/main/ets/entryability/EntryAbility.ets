// @parity src/InkCanvas.App/App.xaml.cs
import { AbilityConstant, UIAbility, Want } from '@kit.AbilityKit';
import { window } from '@kit.ArkUI';
import { hilog } from '@kit.PerformanceAnalysisKit';
import { fileIo } from '@kit.CoreFileKit';
import { parseSettings, setLanguage } from '@inkcanvas/core';
import { is2in1 } from '@inkcanvas/platform';
import { desktopToolbar, supportsTabletToolbar } from './DesktopToolbar';

// 在页面构建前装载语言：读取 Settings.json 的 appearance.language。
// 读取失败（首次启动 / 文件损坏）时回退 auto，由系统语言决定。
function applySavedLanguage(filesDir: string): void {
  let language = 'auto';
  try {
    const path = filesDir + '/Settings.json';
    if (fileIo.accessSync(path)) {
      language = parseSettings(fileIo.readTextSync(path)).appearance.language;
    }
  } catch (e) {
    hilog.warn(0x0000, 'InkCanvas', 'language settings unavailable: %{public}s', String(e));
  }
  setLanguage(language);
}

export default class EntryAbility extends UIAbility {
  onCreate(want: Want, launchParam: AbilityConstant.LaunchParam): void {
    hilog.info(0x0000, 'InkCanvas', 'onCreate');
    applySavedLanguage(this.context.filesDir);
    const mode = want.parameters !== undefined ? want.parameters['mode'] : undefined;
    AppStorage.setOrCreate('launchMode', typeof mode === 'string' ? mode : 'annotate');
  }

  onWindowStageCreate(windowStage: window.WindowStage): void {
    if (is2in1() || supportsTabletToolbar()) desktopToolbar.setMain(windowStage, windowStage.getMainWindowSync());
    windowStage.loadContent('pages/Index', (err) => {
      if (err.code) {
        hilog.error(0x0000, 'InkCanvas', 'loadContent failed: %{public}s', JSON.stringify(err));
      }
    });
    // 电脑/平板的主页面仍需先完成全屏布局初始化。电脑悬浮工具栏使用独立
    // Ability，主窗口随后可由工具栏最小化；直接启动时不能让主页面停留在
    // 一个未完成布局的小型自由窗中，否则 ArkUI 内容会被裁剪成空白区域。
    try {
      const main = windowStage.getMainWindowSync();
      main.setWindowLayoutFullScreen(true);
      main.setWindowSystemBarEnable([]);
    } catch (e) {
      hilog.warn(0x0000, 'InkCanvas', 'immersive setup failed: %{public}s', String(e));
    }
  }

  onWindowStageDestroy(): void {
    if (is2in1() || supportsTabletToolbar()) desktopToolbar.releaseStage();
  }
}
