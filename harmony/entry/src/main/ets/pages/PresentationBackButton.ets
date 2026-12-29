import { t } from '@inkcanvas/core';
import { ToolbarGlyph, WindowsGlyph, themeTokens } from '@inkcanvas/controls';

@Component
export struct PresentationBackButton {
  @Prop dark: boolean = false;
  onBack: () => void = () => {};

  build() {
    Button({ type: ButtonType.Normal }) {
      ToolbarGlyph({ codepoint: WindowsGlyph.Back, symbol: 'chevron_left', iconSize: 22,
        color: themeTokens(this.dark).textPrimary })
    }.width(44).height(44).padding(0).borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
      .accessibilityText(t('dialogs.common.back')).bindTips(t('dialogs.common.back')).onClick(() => this.onBack())
  }
}
