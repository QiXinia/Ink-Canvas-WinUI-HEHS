import { UIAbility } from '@kit.AbilityKit';
import { window } from '@kit.ArkUI';
import { hilog } from '@kit.PerformanceAnalysisKit';

export default class OfficeProbeAbility extends UIAbility {
  onWindowStageCreate(stage: window.WindowStage): void {
    stage.loadContent('pages/OfficeProbe', (error) => {
      if (error.code) hilog.error(0, 'OfficeProbe', 'Test screen unavailable');
    });
  }
}
