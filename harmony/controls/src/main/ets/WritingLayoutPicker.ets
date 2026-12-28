import { t } from '@inkcanvas/core';
import { themeTokens } from './ThemeTokens';
import { IconGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';

@Component
export struct WritingLayoutPicker {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop dark: boolean = false;
  @Prop topBar: boolean = false;
  @Prop useIconFont: boolean = false;
  choose: (top: boolean) => void = () => {};

  @Builder
  private Preview(top: boolean) {
    Button({ type: ButtonType.Normal }) {
      Column({ space: 5 }) {
        Stack({ alignContent: top ? Alignment.Top : Alignment.Bottom }) {
          Column({ space: 5 }) {
            Row().width('58%').height(3).borderRadius(2).backgroundColor(themeTokens(this.dark).stroke)
            Row().width('80%').height(3).borderRadius(2).backgroundColor(themeTokens(this.dark).stroke)
            Row().width('68%').height(3).borderRadius(2).backgroundColor(themeTokens(this.dark).stroke)
          }.padding({ left: 7, top: top ? 20 : 7 }).width(58).height(48)
            .alignItems(HorizontalAlign.Start).backgroundColor(themeTokens(this.dark).surfaceAlt)
          Row({ space: 4 }) {
            ForEach(['#0067C0', '#DB4554', '#F6BA3B', '#16A779', '#7553CE'], (color: string) => {
              Row().width(5).height(5).borderRadius(3).backgroundColor(color)
            }, (color: string) => color)
          }.width(top ? '100%' : 58).height(14).justifyContent(FlexAlign.Center)
            .borderRadius(top ? 1 : 5).backgroundColor(this.dark ? '#484C53' : '#FFFFFF')
            .shadow({ radius: 3, color: '#20000000', offsetY: 1 }).margin({ bottom: top ? 0 : 4 })
        }.width('100%').height(49).backgroundColor(this.dark ? '#FF17191E' : '#FFE4EAF2').borderRadius(5).clip(true)
        Row({ space: 5 }) {
          if (top === this.topBar) {
            IconGlyph({ symbol: '', fallback: '✓', size: 16, enabled: false, useIconFont: this.useIconFont,
              regular: this.regular, fluentCodepoint: WindowsGlyph.CheckMark, color: themeTokens(this.dark).accent })
          }
          Text(t(top ? 'settings.appearance.toolbar.topWriting' : 'settings.appearance.toolbar.floating'))
            .fontSize(13).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis }).maxFontScale(1.25)
            .fontColor(top === this.topBar ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
        }.height(32)
      }.width('100%')
    }.layoutWeight(1).height(103).padding(8).borderRadius(9)
      .backgroundColor(top === this.topBar ? themeTokens(this.dark).accentSoft : themeTokens(this.dark).surfaceAlt)
      .border({ radius: 9, width: top === this.topBar ? 1.5 : 0.7,
        color: top === this.topBar ? themeTokens(this.dark).accent : themeTokens(this.dark).stroke })
      .accessibilitySelected(top === this.topBar)
      .accessibilityText(t(top ? 'settings.appearance.toolbar.topWriting' : 'settings.appearance.toolbar.floating'))
      .onClick(() => { if (top !== this.topBar) this.choose(top); })
  }

  build() {
    Column({ space: 9 }) {
      Text(t('settings.appearance.toolbar.layout')).fontSize(15).fontWeight(FontWeight.Medium)
        .width('100%').fontColor(themeTokens(this.dark).textPrimary)
      Row({ space: 10 }) {
        this.Preview(false)
        this.Preview(true)
      }.width('100%')
    }.width('100%').padding(12).borderRadius(9).backgroundColor(themeTokens(this.dark).surfaceAlt)
  }
}
