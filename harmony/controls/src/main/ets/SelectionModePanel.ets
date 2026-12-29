import { t } from '@inkcanvas/core';
import { SelectionRegionIcon } from './SelectionRegionIcon';
import { INK_ICON_REGULAR, ToolbarGlyph } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';
import { panelBackground, panelBlurStyle } from './PanelStyle';
import { SettingsSwitch } from './SettingsRows';
import { themeTokens } from './ThemeTokens';

@Component
export struct SelectionModePanel {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop dark: boolean = false;
  @Prop enableBlur: boolean = false;
  @Prop availableWidth: number = 360;
  @Prop availableHeight: number = 280;
  @Prop lasso: boolean = false;
  @Prop full: boolean = true;
  @Prop multiSelect: boolean = false;
  onCommand: (id: string) => void = () => {};
  onFull: (full: boolean) => void = () => {};

  private chosen(id: string): boolean {
    if (id === 'multiSelect') return this.multiSelect;
    return id === 'lasso' && this.lasso || id === 'rectangle' && !this.lasso;
  }

  @Builder
  private Action(id: string, label: string) {
    Button({ type: ButtonType.Normal }) {
      Row({ space: 6 }) {
        if (id === 'lasso') {
          SelectionRegionIcon({ color: this.chosen(id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary })
        } else {
          ToolbarGlyph({ codepoint: id === 'invert' ? WindowsGlyph.LRSwitch :
            id === 'multiSelect' ? WindowsGlyph.MultiselectLtr : WindowsGlyph.SelectWpf,
            symbol: id === 'multiSelect' ? 'square_dashed' : '',
            color: this.chosen(id) ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary,
            iconSize: 22, regular: this.regular, useIconFont: this.useIconFont })
        }
        Text(label).fontSize(14).minFontSize(11).maxFontSize(14).maxLines(2).layoutWeight(1)
          .textAlign(TextAlign.Start).textOverflow({ overflow: TextOverflow.Ellipsis })
          .fontColor(themeTokens(this.dark).textPrimary).accessibilityLevel('no')
      }.width('100%').alignItems(VerticalAlign.Center)
    }.layoutWeight(1).constraintSize({ minHeight: 48 })
      .padding({ left: 10, right: 10, top: 5, bottom: 5 }).borderRadius(8)
      .backgroundColor(this.chosen(id) ? themeTokens(this.dark).accentSoft : themeTokens(this.dark).surfaceAlt)
      .id('SelectionMode-' + id).accessibilityText(label).accessibilitySelected(this.chosen(id))
      .accessibilityDescription(id === 'multiSelect' ? t('controls.selectionPalette.multiSelectHint') : '')
      .bindTips(id === 'multiSelect' ? t('controls.selectionPalette.multiSelectHint') : label)
      .hoverEffect(HoverEffect.Highlight).onClick(() => this.onCommand(id))
  }

  build() {
    Scroll() {
      Column({ space: 6 }) {
        Row({ space: 6 }) {
          this.Action('rectangle', t('controls.selectionPalette.rectangle'))
          this.Action('lasso', t('controls.selectionPalette.lasso'))
        }.width('100%')
        Row() {
          this.Action('multiSelect', t('controls.selectionPalette.multiSelect'))
        }.width('100%')
        SettingsSwitch({ dark: this.dark, label: t('settings.canvas.fullRegion.title'), checked: this.full,
          onChanged: (value: boolean) => this.onFull(value) })
        Row({ space: 6 }) {
          this.Action('all', t('controls.selectionPalette.selectAll'))
          this.Action('invert', t('controls.selectionPalette.invert'))
        }.width('100%')
      }.width('100%').padding(8)
    }.width(Math.min(420, Math.max(1, this.availableWidth - 20)))
      .constraintSize({ maxHeight: Math.max(52, this.availableHeight) })
      .backgroundColor(panelBackground(this.dark, this.enableBlur)).backgroundBlurStyle(panelBlurStyle(this.enableBlur))
      .border({ width: 1, color: themeTokens(this.dark).stroke, radius: 14 })
      .borderRadius(14).clip(true).scrollBar(BarState.Auto)
  }
}
