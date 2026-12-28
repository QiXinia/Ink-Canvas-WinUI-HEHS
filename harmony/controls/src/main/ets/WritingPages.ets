import { image } from '@kit.ImageKit';
import { t } from '@inkcanvas/core';
import { BoardPageTile } from './BoardPageTile';
import type { BoardPreview } from './BoardPreview';
import { PdfThumbnail } from './PdfOrganizerPanel';
import { IconGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';
import { themeTokens } from './ThemeTokens';

import { PageNumbers } from './PageNumbers';

@Component
export struct WritingPages {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop dark: boolean = false;
  @Prop board: boolean = false;
  @Prop landscapePages: boolean = false;
  @Prop railWidth: number = 158;
  @Prop @Watch('reload') count: number = 1;
  @Prop @Watch('follow') current: number = 0;
  @Prop @Watch('refreshPage') revision: number = 0;
  @Prop busy: boolean = false;
  preview: (index: number, width: number, height: number) => BoardPreview =
    () => ({ name: '', paper: '#FFFFFFFF', paths: [], items: [] });
  load: (index: number) => Promise<image.PixelMap | null> = async () => null;
  onSelect: (index: number) => void = () => {};
  onOverview: () => void = () => {};
  onClose: () => void = () => {};
  private numbers: PageNumbers = new PageNumbers();
  private scroller: Scroller = new Scroller();
  private first: number = 0;
  private last: number = -1;
  private previous: number = 0;

  aboutToAppear(): void {
    this.previous = this.current;
    this.numbers.reset(this.count);
  }

  private reload(): void {
    this.numbers.reset(this.count);
    this.follow();
  }

  private refreshPage(): void {
    this.numbers.refresh(this.current);
  }

  private follow(): void {
    if (this.current < 0 || this.current >= this.count) return;
    this.numbers.refresh(this.previous);
    this.previous = this.current;
    if (this.current <= this.first || this.current >= this.last) {
      this.scroller.scrollToIndex(Math.max(0, this.current - 1), false, ScrollAlign.START);
    }
  }

  build() {
    Column() {
      Row() {
        Button({ type: ButtonType.Normal }) {
          Text(t('app.courseware.page') + ' ' + this.count).fontSize(13).maxLines(1)
            .textOverflow({ overflow: TextOverflow.Ellipsis }).fontColor(themeTokens(this.dark).accent)
        }.layoutWeight(1).height(44).borderRadius(6).backgroundColor(Color.Transparent).padding(0)
          .accessibilityText(t('board.toolbar.pageOverview')).onClick(() => this.onOverview())
        Button({ type: ButtonType.Normal }) {
          IconGlyph({ symbol: '', fallback: '×', size: 17, color: themeTokens(this.dark).textPrimary,
            enabled: false, fluentCodepoint: WindowsGlyph.Close, regular: this.regular, useIconFont: this.useIconFont })
        }.width(44).height(44).padding(0).backgroundColor(Color.Transparent).borderRadius(6)
          .accessibilityText(t('dialogs.common.close')).onClick(() => this.onClose())
      }.width('100%')
      List({ scroller: this.scroller, space: 8, initialIndex: Math.max(0, this.current - 1) }) {
        LazyForEach(this.numbers, (index: number) => {
          ListItem() {
            if (this.board) {
              BoardPageTile({ dark: this.dark, active: this.current === index, previewWidth: this.railWidth - 36,
                previewHeight: 82, model: this.preview(index, this.railWidth - 36, 82), onPick: () => this.onSelect(index) })
            } else {
              Column({ space: 3 }) {
                PdfThumbnail({ page: index, boxWidth: this.railWidth - 36, boxHeight: this.landscapePages ? 90 : 132,
                  load: this.load })
                Text((index + 1).toString()).fontSize(13).maxLines(1)
                  .fontColor(this.current === index ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
              }.width(this.railWidth - 20).padding(7).borderRadius(8)
                .backgroundColor(this.current === index ? themeTokens(this.dark).accentSoft : themeTokens(this.dark).surfaceAlt)
                .border({ radius: 8, width: this.current === index ? 1.5 : 0.5,
                  color: this.current === index ? themeTokens(this.dark).accent : themeTokens(this.dark).stroke })
                .focusable(true).accessibilityGroup(true).accessibilityText(t('modules.pdf.view.pageLabel', index + 1))
                .accessibilitySelected(this.current === index).onClick(() => this.onSelect(index))
            }
          }.enabled(!this.busy)
        }, (index: number) => index.toString())
      }.layoutWeight(1).width('100%').cachedCount(1).scrollBar(BarState.Auto)
        .onScrollIndex((first: number, last: number) => { this.first = first; this.last = last; })
    }.width(this.railWidth).padding({ left: 9, right: 8, bottom: 8 })
      .backgroundColor(themeTokens(this.dark).surface)
      .border({ width: { left: 0.7 }, color: themeTokens(this.dark).stroke })
      .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }
}
