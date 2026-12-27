import type { OfficeTextBlock } from './OfficeTextReader';
import { KeyboardAvoidMode } from '@kit.ArkUI';
import { IconGlyph, INK_ICON_REGULAR, WindowsGlyph, themeTokens, mobileLayout } from '@inkcanvas/controls';
import { t } from '@inkcanvas/core';

@Component
export struct OfficeTextPanel {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop dark: boolean = false;
  @Prop useIconFont: boolean = false;
  @Prop viewWidth: number = 360;
  @Prop viewHeight: number = 720;
  private keyboardMode: KeyboardAvoidMode = KeyboardAvoidMode.OFFSET;
  @Prop title: string = '';
  @Prop blocks: OfficeTextBlock[] = [];
  onInsert: (text: string) => void = () => {};
  onClose: () => void = () => {};
  @State search: string = '';

  aboutToAppear(): void {
    this.keyboardMode = this.getUIContext().getKeyboardAvoidMode();
    this.getUIContext().setKeyboardAvoidMode(KeyboardAvoidMode.RESIZE_WITH_CARET);
  }

  aboutToDisappear(): void { this.getUIContext().setKeyboardAvoidMode(this.keyboardMode); }

  private compact(): boolean {
    return mobileLayout(this.viewWidth, this.viewHeight, 'courseware', false).compact;
  }

  @Builder
  private Action(title: string, icon: number, fallback: string, action: () => void) {
    if (this.compact()) {
      Row() {
        IconGlyph({ symbol: '', fallback: fallback, size: 21, color: themeTokens(this.dark).textPrimary,
          enabled: false, fluentCodepoint: icon, regular: this.regular, useIconFont: this.useIconFont })
      }.width(48).height(48).justifyContent(FlexAlign.Center)
        .backgroundColor(themeTokens(this.dark).surfaceAlt).borderRadius(10)
        .focusable(true).accessibilityText(title).bindTips(title).onClick(action)
    } else {
      Button(title).constraintSize({ maxWidth: 182 }).onClick(action)
    }
  }

  private visibleBlocks(): OfficeTextBlock[] {
    const query = this.search.trim().toLocaleLowerCase();
    return query.length === 0 ? this.blocks :
      this.blocks.filter((block: OfficeTextBlock): boolean => block.text.toLocaleLowerCase().includes(query));
  }

  build() {
    Stack({ alignContent: Alignment.Center }) {
      Row() {}.width('100%').height('100%').backgroundColor('#66000000').hitTestBehavior(HitTestMode.Block)
      Column({ space: this.viewHeight < 360 ? 4 : 10 }) {
        Row({ space: 8 }) {
          Text(this.title).fontSize(18).fontWeight(FontWeight.Medium).layoutWeight(1)
            .fontColor(themeTokens(this.dark).textPrimary).maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
          Text(this.visibleBlocks().length + ' / ' + this.blocks.length).fontSize(12)
          this.Action(t('dialogs.common.close'), WindowsGlyph.Close, '×', () => this.onClose())
        }.width('100%')
        TextInput({ text: this.search, placeholder: t('modules.pdf.view.searchBoxName') })
          .height(46).maxLength(512).accessibilityText(t('modules.pdf.view.searchBoxName'))
          .onChange((value: string) => { this.search = value; })
        List() {
            ForEach(this.visibleBlocks(), (block: OfficeTextBlock, index: number) => {
              ListItem() {
                Row({ space: 8 }) {
                  Text(block.text)
                    .fontSize(block.style.toLowerCase().includes('title') ||
                      block.style.toLowerCase().includes('heading1') ? 20 : 15)
                    .fontWeight(block.style.toLowerCase().includes('heading') ||
                      block.style.toLowerCase().includes('title') ? FontWeight.Medium : FontWeight.Regular)
                    .fontColor(this.dark ? Color.White : '#FF202124')
                    .layoutWeight(1).padding({ top: 4, bottom: 4 })
                    .textSelectable(TextSelectableMode.SELECTABLE_FOCUSABLE)
                    .copyOption(CopyOptions.LocalDevice)
                  this.Action(t('modules.pdf.regionImport.insertToBoard'), WindowsGlyph.AddPage, '+', () => this.onInsert(block.text))
                }.width('100%')
              }
            }, (block: OfficeTextBlock, index: number) => this.search + ':' + index + ':' + block.style)
        }
        .width('100%').layoutWeight(1)
        .divider({ strokeWidth: 1, color: this.dark ? '#33333333' : '#1A000000', startMargin: 12, endMargin: 12 })
        if (this.visibleBlocks().length === 0) {
          Text(this.blocks.length === 0 ? t('app.office.noSelectableText') : t('app.officeTextPanel.noMatches'))
            .fontSize(14).fontColor(this.dark ? '#FFBBBBBB' : '#FF5F6368')
        }
      }
      .padding(this.compact() ? 10 : 16).width(this.compact() ? '100%' : '94%')
      .height(this.compact() ? '100%' : '90%').constraintSize({ maxWidth: 920, maxHeight: 1120 })
      .backgroundColor(this.dark ? '#FF202124' : Color.White).borderRadius(this.compact() ? 0 : 12)
    }.width('100%').height('100%').zIndex(28)
  }
}
