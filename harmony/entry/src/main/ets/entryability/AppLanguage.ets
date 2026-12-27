// @parity src/InkCanvas.App/App.xaml.cs
import { common } from '@kit.AbilityKit';
import { fileIo } from '@kit.CoreFileKit';
import { util } from '@kit.ArkTS';
import { hilog } from '@kit.PerformanceAnalysisKit';
import { parseSettings, setLanguage } from '@inkcanvas/core';

// Called before either Ability creates UI. The board can also pass already-loaded settings.
export function applySavedLanguage(context: common.Context, requested?: string): void {
  let language = requested ?? 'auto';
  if (requested === undefined) {
    try {
      const path = context.filesDir + '/Settings.json';
      if (fileIo.accessSync(path)) {
        language = parseSettings(fileIo.readTextSync(path)).appearance.language;
      }
    } catch (e) {
      hilog.warn(0, 'InkCanvas', 'language settings unavailable: %{public}s', String(e));
    }
  }
  setLanguage(language, (tag: string): string => {
    const bytes = context.resourceManager.getRawFileContentSync('i18n/' + tag + '.json');
    return util.TextDecoder.create('utf-8', { fatal: true }).decodeToString(bytes);
  });
}
