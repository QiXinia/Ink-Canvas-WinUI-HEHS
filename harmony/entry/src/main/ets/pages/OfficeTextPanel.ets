import type { OfficeTextBlock } from './OfficeTextReader';

@Component
export struct OfficeTextPanel {
  @Prop dark: boolean = false;
  @Prop title: string = '';
  @Prop blocks: OfficeTextBlock[] = [];
  onInsert: (text: string) => void = () => {};
  onClose: () => void = () => {};
  @State search: string = '';

  private visibleBlocks(): OfficeTextBlock[] {
    const query = this.search.trim().toLocaleLowerCase();
    return query.length === 0 ? this.blocks :
      this.blocks.filter((block: OfficeTextBlock): boolean => block.text.toLocaleLowerCase().includes(query));
  }

  build() {
    Stack({ alignContent: Alignment.Center }) {
      Row() {}.width('100%').height('100%').backgroundColor('#66000000').hitTestBehavior(HitTestMode.Block)
      Column({ space: 10 }) {
        Row({ space: 8 }) {
          Text(this.title).fontSize(18).fontWeight(FontWeight.Medium).layoutWeight(1)
          Text(this.visibleBlocks().length + ' / ' + this.blocks.length).fontSize(12)
          Button('关闭').onClick(() => this.onClose())
        }.width('100%')
        TextInput({ text: this.search, placeholder: '搜索文档文字' })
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
                  Button('插入白板').onClick(() => this.onInsert(block.text))
                }.width('100%')
              }
            }, (block: OfficeTextBlock, index: number) => index + ':' + block.style)
        }
        .width('100%').layoutWeight(1)
        .divider({ strokeWidth: 1, color: this.dark ? '#33333333' : '#1A000000', startMargin: 12, endMargin: 12 })
        if (this.visibleBlocks().length === 0) {
          Text(this.blocks.length === 0 ? '没有可读取的正文' : '没有匹配内容')
            .fontSize(14).fontColor(this.dark ? '#FFBBBBBB' : '#FF5F6368')
        }
      }
      .padding(16).width('94%').constraintSize({ maxWidth: 820, maxHeight: '90%' })
      .backgroundColor(this.dark ? '#FF202124' : Color.White).borderRadius(8)
    }.width('100%').height('100%').zIndex(28)
  }
}
