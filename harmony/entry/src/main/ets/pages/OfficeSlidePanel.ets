import { image } from '@kit.ImageKit';
import { t } from '@inkcanvas/core';

export interface OfficeSlideThumbnail {
  index: number;
  bitmap: image.PixelMap;
}

@Component
export struct OfficeSlidePanel {
  @Prop dark: boolean = false;
  @Prop current: number = 0;
  @Prop count: number = 0;
  @Prop start: number = 0;
  @Prop thumbnails: OfficeSlideThumbnail[] = [];
  @Prop busy: boolean = false;
  onNavigate: (index: number) => void = () => {};
  onPage: (start: number) => void = () => {};
  onClose: () => void = () => {};

  build() {
    Stack({ alignContent: Alignment.Center }) {
      Row() {}.width('100%').height('100%').backgroundColor('#66000000').hitTestBehavior(HitTestMode.Block)
      Column({ space: 12 }) {
        Row({ space: 8 }) {
          Text(t('app.office.slidePanel.title')).fontSize(18).fontWeight(FontWeight.Medium)
          Text((this.current + 1) + ' / ' + this.count).fontSize(12)
          Blank()
          Button(t('dialogs.common.close')).onClick(() => this.onClose())
        }.width('100%')
        Scroll() {
          Flex({ wrap: FlexWrap.Wrap, justifyContent: FlexAlign.Start, alignItems: ItemAlign.Start }) {
            ForEach(this.thumbnails, (item: OfficeSlideThumbnail) => {
              Column({ space: 4 }) {
                Image(item.bitmap).objectFit(ImageFit.Contain).width('100%').aspectRatio(16 / 9)
                Text((item.index + 1).toString()).fontSize(12)
              }
              .width('31%').margin({ right: '2%', bottom: 10 }).padding(6).borderRadius(6)
              .backgroundColor(item.index === this.current ? '#332A72C7' : Color.Transparent)
              .onClick(() => this.onNavigate(item.index))
            }, (item: OfficeSlideThumbnail) => item.index.toString())
          }.width('100%')
        }.width('100%').layoutWeight(1)
        Row({ space: 8 }) {
          Button(t('app.office.previousGroup')).enabled(!this.busy && this.start > 0)
            .onClick(() => this.onPage(Math.max(0, this.start - 16)))
          Button(this.busy ? t('app.office.slidePanel.generating') : (Math.min(this.count, this.start + 16) + ' / ' + this.count))
            .enabled(!this.busy && this.start + 16 < this.count)
            .onClick(() => this.onPage(this.start + 16))
          Button(t('app.office.nextGroup')).enabled(!this.busy && this.start + 16 < this.count)
            .onClick(() => this.onPage(this.start + 16))
        }.width('100%').justifyContent(FlexAlign.End)
      }
      .padding(16).width('94%').constraintSize({ maxWidth: 980, maxHeight: '90%' })
      .backgroundColor(this.dark ? '#FF202124' : Color.White).borderRadius(8)
    }.width('100%').height('100%').zIndex(28)
  }
}
