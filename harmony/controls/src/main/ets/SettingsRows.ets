import { ToolbarGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { themeTokens } from './ThemeTokens';
import { WindowsGlyph } from './WindowsGlyphs';

/** Keep the entire setting operable by touch, keyboard and screen reader. */
@Component
export struct SettingsSwitch {
  @Prop dark: boolean = false;
  @Prop label: string = '';
  @Prop checked: boolean = false;
  @Prop isEnabled: boolean = true;
  @Prop commandIcon: number = 0;
  onChanged: (value: boolean) => void = () => {};

  build() {
    Button({ type: ButtonType.Normal }) {
      Row({ space: 14 }) {
        if (this.commandIcon !== 0) {
          ToolbarGlyph({ codepoint: this.commandIcon, iconSize: 21, color: themeTokens(this.dark).textPrimary })
        }
        Text(this.label).fontSize(14).layoutWeight(1).fontColor(themeTokens(this.dark).textPrimary)
        Row() {
          Row().width(this.checked ? 16 : 14).height(this.checked ? 16 : 14).borderRadius(9)
            .backgroundColor(this.checked ? (this.dark ? '#FF202020' : '#FFFFFFFF') : themeTokens(this.dark).textSecondary)
        }.width(44).height(24).padding({ left: 4, right: 4 }).borderRadius(12)
          .justifyContent(this.checked ? FlexAlign.End : FlexAlign.Start)
          .backgroundColor(this.checked ? themeTokens(this.dark).accent : themeTokens(this.dark).surface)
          .border({ width: 1, radius: 12, color: this.checked ? themeTokens(this.dark).accent :
            (this.dark ? '#9EFFFFFF' : '#8A000000') })
      }.width('100%')
    }.width('100%').constraintSize({ minHeight: 52 }).borderRadius(8)
      .padding({ left: 14, right: 14, top: 8, bottom: 8 })
      .backgroundColor(themeTokens(this.dark).surfaceAlt)
      .accessibilityText(this.label).accessibilityRole(AccessibilityRoleType.SWITCH)
      .accessibilityChecked(this.checked).enabled(this.isEnabled).onClick(() => this.onChanged(!this.checked))
  }
}

/** Long translated labels and the complete language list stay readable at phone widths. */
@Component
export struct SettingsChoice {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop dark: boolean = false;
  @Prop useIconFont: boolean = false;
  @Prop label: string = '';
  @Prop options: string[] = [];
  @Prop selected: number = 0;
  @State private expanded: boolean = false;
  onPick: (index: number) => void = () => {};

  build() {
    Column() {
      Button({ type: ButtonType.Normal }) {
        Row({ space: 12 }) {
          Text(this.label).fontSize(14).layoutWeight(1).fontColor(themeTokens(this.dark).textPrimary)
          Text(this.options[this.selected] ?? '').fontSize(13).textAlign(TextAlign.End)
            .constraintSize({ maxWidth: '46%' }).fontColor(themeTokens(this.dark).textSecondary)
          Stack() {
            ToolbarGlyph({ codepoint: WindowsGlyph.ChevronDown, symbol: 'chevron_down', iconSize: 16,
              color: themeTokens(this.dark).textSecondary, regular: this.regular, useIconFont: this.useIconFont })
          }.width(18).height(18).rotate({ angle: this.expanded ? 180 : 0 })
        }.width('100%')
      }.width('100%').constraintSize({ minHeight: 52 }).borderRadius(8)
        .padding({ left: 14, right: 14, top: 10, bottom: 10 }).backgroundColor(Color.Transparent)
        .accessibilityText(this.label + ' ' + (this.options[this.selected] ?? ''))
        .onClick(() => { this.expanded = !this.expanded; })
      if (this.expanded) {
        Divider().color(themeTokens(this.dark).stroke)
        Column({ space: 2 }) {
          ForEach(this.options, (option: string, index: number) => {
            Button({ type: ButtonType.Normal }) {
              Row({ space: 12 }) {
                Stack() {
                  if (this.selected === index) {
                    Row().width(10).height(10).borderRadius(5).backgroundColor(themeTokens(this.dark).accent)
                  }
                }.width(18).height(18).border({ width: this.selected === index ? 2 : 1, radius: 9,
                  color: this.selected === index ? themeTokens(this.dark).accent : themeTokens(this.dark).textSecondary })
                Text(option).fontSize(14).layoutWeight(1).fontColor(themeTokens(this.dark).textPrimary)
              }.width('100%')
            }.width('100%').constraintSize({ minHeight: 48 }).borderRadius(6)
              .padding({ left: 12, right: 12, top: 6, bottom: 6 })
              .backgroundColor(this.selected === index ? themeTokens(this.dark).accentSoft : Color.Transparent)
              .accessibilityRole(AccessibilityRoleType.RADIO).accessibilityChecked(this.selected === index)
              .accessibilityText(option).onClick(() => {
                this.expanded = false;
                if (this.selected !== index) this.onPick(index);
              })
          }, (option: string, index: number) => index.toString() + option)
        }.width('100%').padding(5)
      }
    }.width('100%').borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
  }
}
