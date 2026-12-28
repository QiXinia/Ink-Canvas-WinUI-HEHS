import { t } from '@inkcanvas/core';
import { IconGlyph, WindowsGlyph, themeTokens } from '@inkcanvas/controls';

@Component
export struct PresentationBackButton {
  @Prop dark: boolean = false;
  onBack: () => void = () => {};

  build() {
    Button({ type: ButtonType.Normal }) {
      IconGlyph({ symbol: 'chevron_left', fallback: '‹', size: 22, color: themeTokens(this.dark).textPrimary,
        fluentCodepoint: WindowsGlyph.Back, useIconFont: true, enabled: true })
    }.width(44).height(44).padding(0).borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
      .accessibilityText(t('dialogs.common.back')).bindTips(t('dialogs.common.back')).onClick(() => this.onBack())
  }
}
