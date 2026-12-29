import { IconGlyph, themeTokens, WindowsGlyph } from '@inkcanvas/controls';
import { t } from '@inkcanvas/core';
import { VisualizerPackageSource } from './VisualizerPackageStore';

@Component
export struct VisualizerInstallPanel {
  @StorageProp('inkVisualizerInsets') safeInsets: number[] = [0, 0, 0, 0];
  @Prop dark: boolean = false;
  @Prop shortWindow: boolean = false;
  @Prop busy: boolean = false;
  @Prop installed: boolean = false;
  @Prop status: string = '';
  onInstall: (source: VisualizerPackageSource) => void = () => {};
  onOpen: () => void = () => {};
  onClose: () => void = () => {};

  @Builder
  private Action(label: string, primary: boolean, run: () => void) {
    Button({ type: ButtonType.Normal }) {
      Text(label).fontSize(15).fontWeight(FontWeight.Medium).minFontSize(13).maxFontSize(15).maxLines(2)
        .fontColor(primary ? Color.White : themeTokens(this.dark).textPrimary).textAlign(TextAlign.Center)
    }.width('100%').constraintSize({ minHeight: 44 }).padding({ left: 14, right: 14, top: 6, bottom: 6 })
      .borderRadius(9).backgroundColor(primary ? themeTokens(this.dark).accent : themeTokens(this.dark).surfaceAlt)
      .enabled(!this.busy).opacity(this.busy ? 0.5 : 1).accessibilityText(label).onClick(run)
  }

  build() {
    Stack({ alignContent: Alignment.Center }) {
      Row().width('100%').height('100%').hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
      Column({ space: 6 }) {
        Row({ space: 8 }) {
          Button({ type: ButtonType.Normal }) {
            IconGlyph({ symbol: 'chevron_left', fallback: '‹', size: 22, color: themeTokens(this.dark).textPrimary,
              enabled: true, fluentCodepoint: WindowsGlyph.Back, useIconFont: true })
          }.width(44).height(44).padding(0).backgroundColor(Color.Transparent)
            .accessibilityText(t('dialogs.common.back')).onClick(this.onClose)
          Text(t('modules.other.visualizer.module.name')).fontSize(19).fontWeight(FontWeight.Medium)
            .fontColor(themeTokens(this.dark).textPrimary).layoutWeight(1).maxLines(2)
          if (this.busy) LoadingProgress().width(22).height(22).color(themeTokens(this.dark).accent)
        }.width('100%')
        Scroll() {
          Column({ space: this.shortWindow ? 7 : 11 }) {
            Text(t('app.extensions.mobilePackageHint')).fontSize(14).fontColor(themeTokens(this.dark).textSecondary)
              .width('100%').padding({ bottom: 3 })
            if (this.status.length > 0) {
              Text(this.status).fontSize(14).fontColor(themeTokens(this.dark).textPrimary).width('100%')
            }
            if (this.installed) this.Action(t('dialogs.common.open'), true, this.onOpen)
            else {
              this.Action(t('app.extensions.mobileInstallBundled'), true, () => this.onInstall(VisualizerPackageSource.Bundled))
              this.Action(t('app.extensions.mobileInstallLocal'), false, () => this.onInstall(VisualizerPackageSource.Local))
              this.Action(t('app.extensions.mobileInstallOnline'), false, () => this.onInstall(VisualizerPackageSource.Repository))
            }
          }.width('100%').padding({ left: 8, right: 8, bottom: 9 })
        }.width('100%').layoutWeight(1).scrollBar(BarState.Auto).align(Alignment.TopStart)
      }.width('92%').height(this.shortWindow ? '90%' : 360).constraintSize({ maxWidth: 460, maxHeight: '92%' })
        .padding(12).borderRadius(14).backgroundColor(themeTokens(this.dark).surface)
        .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
    }.width('100%').height('100%').backgroundColor('#55000000')
      .padding({ top: this.safeInsets[0], right: this.safeInsets[1], bottom: this.safeInsets[2], left: this.safeInsets[3] })
      .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }
}
