import { ToolbarGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { themeTokens } from './ThemeTokens';

@Component
export struct SelectionLayerButton {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop dark: boolean = false;
  @Prop useIconFont: boolean = false;
  @Prop showLabel: boolean = false;
  @Prop canArrange: boolean = false;
  @Prop glyph: number = 0;
  @Prop action: number = 0;
  @Prop label: string = '';
  onArrange: (action: number) => void = () => {};

  build() {
    Button({ type: ButtonType.Normal }) {
      Row({ space: 6 }) {
        ToolbarGlyph({ codepoint: this.glyph, iconSize: 22, regular: this.regular,
          useIconFont: this.useIconFont, color: themeTokens(this.dark).textPrimary })
        if (this.showLabel || !this.useIconFont) {
          Text(this.label).fontSize(13).fontColor(themeTokens(this.dark).textPrimary).maxLines(2)
            .constraintSize({ maxWidth: 92 }).textOverflow({ overflow: TextOverflow.Ellipsis })
        }
      }
    }.height(48).constraintSize({ minWidth: 44 }).padding({ left: 8, right: 8 }).borderRadius(8)
      .backgroundColor(Color.Transparent).enabled(this.canArrange).opacity(this.canArrange ? 1 : 0.36)
      .id('SelectionLayer-' + this.action).accessibilityText(this.label).bindTips(this.label)
      .onClick(() => { if (this.canArrange) this.onArrange(this.action); })
  }
}
