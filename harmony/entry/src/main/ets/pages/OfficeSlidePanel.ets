import { image } from '@kit.ImageKit';
import { KeyboardAvoidMode } from '@kit.ArkUI';
import { IconGlyph, INK_ICON_REGULAR, WindowsGlyph, mobileLayout, themeTokens } from '@inkcanvas/controls';
import { t, documentPageIndex } from '@inkcanvas/core';
import { OfficeMatch, OFFICE_SEARCH_BATCH } from './OfficeSearch';

export interface OfficeSlideThumbnail {
  index: number;
  bitmap: image.PixelMap;
}

@Component
export struct OfficeSlidePanel {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop dark: boolean = false;
  @Prop current: number = 0;
  @Prop count: number = 0;
  @Prop start: number = 0;
  // PixelMaps are native handles. A deep @Prop copy loses the image on devices.
  @Link thumbnails: OfficeSlideThumbnail[];
  @Prop busy: boolean = false;
  @Prop wordPages: boolean = false;
  @Prop viewWidth: number = 600;
  @Prop viewHeight: number = 640;
  @Prop focusSearch: boolean = false;
  @State private query: string = '';
  @State private jump: string = '';
  @State private results: OfficeMatch[] = [];
  @State private report: string = '';
  @State private running: boolean = false;
  @State private showingHits: boolean = false;
  @State private availableHeight: number = 0;
  @State private searchFocused: boolean = false;
  @State private jumpFocused: boolean = false;
  private keyboardMode: KeyboardAvoidMode = KeyboardAvoidMode.OFFSET;
  private searchInput: TextInputController = new TextInputController();
  private generation: number = 0;
  onFind: (query: string, start: number, count: number) => Promise<OfficeMatch[]> =
    async (query: string, start: number, count: number): Promise<OfficeMatch[]> => [];
  cancelThumbnails: () => void = () => {};
  onNavigate: (index: number) => void = () => {};
  onPage: (start: number) => void = () => {};
  onClose: () => void = () => {};

  aboutToAppear(): void {
    this.keyboardMode = this.getUIContext().getKeyboardAvoidMode();
    this.getUIContext().setKeyboardAvoidMode(KeyboardAvoidMode.RESIZE_WITH_CARET);
  }

  aboutToDisappear(): void {
    this.generation++;
    this.getUIContext().setKeyboardAvoidMode(this.keyboardMode);
  }

  private compact(): boolean {
    return mobileLayout(this.viewWidth, this.viewHeight, 'courseware', false).compact;
  }

  private shortView(): boolean {
    return (this.availableHeight || this.viewHeight) < 300;
  }

  private panelHeight(): number {
    if (this.showingHits || this.focusSearch) return 760;
    const columns = this.viewWidth < 480 ? 2 : this.viewWidth < 740 ? 3 : 4;
    const cell = (Math.min(980, this.viewWidth * 0.96) - 24) / columns;
    const rows = Math.ceil(Math.min(16, this.count) / columns);
    const grid = rows * (cell * (this.wordPages ? 1.25 : 0.75) + 43);
    return Math.max(330, Math.min(940, 156 + grid + (this.count > 16 ? 56 : 0)));
  }

  private hideNavigation(): boolean {
    return this.shortView() && (this.searchFocused || this.showingHits) && !this.jumpFocused;
  }

  private updateQuery(value: string): void {
    if (this.query === value) return;
    this.query = value;
    this.report = '';
    if (!this.showingHits) return;
    if (!value.trim()) {
      this.overview();
      return;
    }
    // Discard hits from the previous term, including a batch still in flight.
    this.generation++;
    this.running = false;
    this.results = [];
    this.report = t('modules.pdf.sidebar.typeToSearch');
  }

  private goto(): void {
    const index = documentPageIndex(this.jump, this.count);
    if (index >= 0) this.onNavigate(index);
    else this.report = t('app.board.pageMissing');
  }

  private overview(): void {
    this.generation++;
    this.running = false;
    this.report = '';
    this.results = [];
    this.showingHits = false;
    this.onPage(Math.floor(this.current / 16) * 16);
  }

  private async find(): Promise<void> {
    const term = this.query.trim();
    if (!term) {
      if (this.showingHits) this.overview();
      else this.report = t('modules.pdf.sidebar.typeToSearch');
      return;
    }
    this.searchInput.stopEditing();
    const ticket = ++this.generation;
    this.cancelThumbnails();
    this.results = [];
    this.showingHits = true;
    this.running = true;
    this.report = t('modules.pdf.sidebar.searching');
    try {
      for (let first = 0; first < this.count; first += OFFICE_SEARCH_BATCH) {
        const size = Math.min(OFFICE_SEARCH_BATCH, this.count - first);
        const batch = await this.onFind(term, first, size);
        if (ticket !== this.generation) return;
        this.results = this.results.concat(batch);
        this.report = t('modules.pdf.sidebar.searching') + ' ' + (first + size) + ' / ' + this.count;
      }
      this.report = this.results.length ? this.results.length + ' / ' + this.count : t('app.officeTextPanel.noMatches');
    } catch {
      if (ticket === this.generation) this.report = t('dialogs.toast.officeTextReadFailed');
    } finally {
      if (ticket === this.generation) this.running = false;
    }
  }

  @Builder
  private Action(label: string, glyph: number, fallback: string, action: () => void, available: boolean, primary: boolean) {
    Row() {
      if (this.compact()) {
        IconGlyph({ symbol: '', fallback: fallback, size: 21,
          color: primary ? '#FFFFFFFF' : themeTokens(this.dark).textPrimary, enabled: false,
          fluentCodepoint: glyph, regular: this.regular, useIconFont: this.useIconFont })
      } else {
        Text(label).fontSize(14).fontColor(primary ? Color.White : themeTokens(this.dark).textPrimary)
          .textAlign(TextAlign.Center).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
          .constraintSize({ maxWidth: Math.min(156, this.viewWidth * 0.2) })
      }
    }.padding({ left: 10, right: 10 }).height(48).constraintSize({ minWidth: 48 }).justifyContent(FlexAlign.Center)
      .backgroundColor(primary ? '#FF0067C0' : themeTokens(this.dark).surfaceAlt).borderRadius(10)
      .enabled(available).opacity(available ? 1 : 0.42).focusable(available).accessibilityText(label).bindTips(label)
      .onClick(action)
  }

  @Builder
  private Hits() {
    List({ space: 5 }) {
      ForEach(this.results, (hit: OfficeMatch) => {
        ListItem() {
          Column({ space: 5 }) {
            Text(t('modules.pdf.view.pageLabel', hit.page + 1)).fontColor(this.dark ? '#FF85CAFF' : '#FF0067C0')
              .fontSize(14).fontWeight(FontWeight.Medium)
            Text(hit.excerpt).fontSize(15).fontColor(this.dark ? Color.White : '#FF222222')
              .maxLines(3).textOverflow({ overflow: TextOverflow.Ellipsis })
          }.width('100%').alignItems(HorizontalAlign.Start).padding(10).borderRadius(8)
            .backgroundColor(hit.page === this.current ? '#242A72C7' : this.dark ? '#FF303234' : '#FFF6F7FA')
            .focusable(true).onClick(() => { this.onNavigate(hit.page); })
        }
      }, (hit: OfficeMatch) => hit.page + ':' + hit.excerpt)
    }.layoutWeight(1).width('100%')
  }

  @Builder
  private GridPages() {
    Scroll() {
      Flex({ wrap: FlexWrap.Wrap, justifyContent: FlexAlign.Start, alignItems: ItemAlign.Start }) {
        ForEach(this.thumbnails, (item: OfficeSlideThumbnail) => {
          Column({ space: 4 }) {
            Image(item.bitmap).objectFit(ImageFit.Contain).width('100%').aspectRatio(this.wordPages ? 0.8 : 4 / 3)
              .backgroundColor(Color.White).borderRadius(4)
              .border({ width: item.index === this.current ? 2 : 0.5, radius: 4,
                color: item.index === this.current ? themeTokens(this.dark).accent : themeTokens(this.dark).stroke })
            Text(t('modules.pdf.view.pageLabel', item.index + 1)).fontSize(13).maxLines(1)
              .fontColor(item.index === this.current ? themeTokens(this.dark).accent : themeTokens(this.dark).textSecondary)
          }
          .width(this.viewWidth < 480 ? '48%' : this.viewWidth < 740 ? '31%' : '23%')
          .margin({ right: '2%', bottom: 8 }).padding(5).borderRadius(8)
          .backgroundColor(item.index === this.current ? themeTokens(this.dark).accentSoft : Color.Transparent)
          .accessibilityText(t('modules.pdf.view.pageLabel', item.index + 1)).focusable(true)
          .onClick(() => this.onNavigate(item.index))
        }, (item: OfficeSlideThumbnail) => item.index.toString())
      }.width('100%')
    }.width('100%').layoutWeight(1).align(Alignment.TopStart)
    if (this.count > 16 || this.busy) {
      Row({ space: 6 }) {
        this.Action(t('app.office.previousGroup'), WindowsGlyph.PageLeft, '‹', () => this.onPage(Math.max(0, this.start - 16)),
          !this.busy && this.start > 0, false)
        Text(this.busy ? t('app.office.slidePanel.generating') : (Math.min(this.count, this.start + 16) + ' / ' + this.count))
          .fontSize(12).fontColor(themeTokens(this.dark).textSecondary).textAlign(TextAlign.Center)
          .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis }).layoutWeight(1)
        this.Action(t('app.office.nextGroup'), WindowsGlyph.PageRight, '›', () => this.onPage(this.start + 16),
          !this.busy && this.start + 16 < this.count, false)
      }.width('100%')
    }
  }

  build() {
    Stack({ alignContent: Alignment.Center }) {
      Row() {}.width('100%').height('100%').backgroundColor('#45000000').hitTestBehavior(HitTestMode.Block)
        .onClick(() => this.onClose())
      Column({ space: this.shortView() ? 4 : 8 }) {
        if (!this.hideNavigation()) {
          Row({ space: 6 }) {
            this.Action(t('dialogs.common.back'), WindowsGlyph.Back, '←', () => this.onClose(), true, false)
            Text(this.wordPages ? t('board.pageNavigator.overview') : t('app.office.slidePanel.title'))
              .fontSize(17).fontWeight(FontWeight.Medium).layoutWeight(1).maxLines(1)
              .fontColor(themeTokens(this.dark).textPrimary).textOverflow({ overflow: TextOverflow.Ellipsis })
            TextInput({ text: this.jump, placeholder: (this.current + 1).toString() }).type(InputType.Number)
              .width(this.compact() ? 66 : 80).height(48).maxLength(5).textAlign(TextAlign.Center)
              .backgroundColor(themeTokens(this.dark).surfaceAlt).fontColor(themeTokens(this.dark).textPrimary)
              .placeholderColor(themeTokens(this.dark).textSecondary)
              .border({ radius: 7, width: 1, color: themeTokens(this.dark).stroke })
              .padding({ left: 6, right: 6 }).accessibilityText(t('modules.pdf.contextMenu.goToPage'))
              .onFocus(() => { this.jumpFocused = true; }).onBlur(() => { this.jumpFocused = false; })
              .onChange((value: string) => { this.jump = value; }).onSubmit(() => this.goto())
            Text('/ ' + this.count).fontSize(13).fontColor(themeTokens(this.dark).textSecondary)
              .maxLines(1).constraintSize({ maxWidth: 70 })
            if (this.jump.length) {
              this.Action(t('modules.pdf.contextMenu.goToPage'), WindowsGlyph.PageRight, '→', () => this.goto(), true, true)
            }
          }.width('100%')
        }
        if (!this.shortView() || !this.jumpFocused) {
          Row({ space: 6 }) {
            if (this.hideNavigation()) {
              this.Action(t('dialogs.common.back'), WindowsGlyph.Back, '←', () => this.onClose(), true, false)
            }
            if (this.showingHits && !this.running) {
              this.Action(t('board.pageNavigator.overview'), WindowsGlyph.SlideList, '▦', () => this.overview(), true, false)
            }
            TextInput({ text: this.query, placeholder: t('modules.pdf.sidebar.searchPlaceholder'), controller: this.searchInput })
              .layoutWeight(1).height(48).maxLength(512).defaultFocus(this.focusSearch).enterKeyType(EnterKeyType.Search)
              .backgroundColor(themeTokens(this.dark).surfaceAlt).fontColor(themeTokens(this.dark).textPrimary)
              .placeholderColor(themeTokens(this.dark).textSecondary)
              .border({ radius: 7, width: 1, color: themeTokens(this.dark).stroke })
              .accessibilityText(t('modules.pdf.view.searchBoxName'))
              .onFocus(() => { this.searchFocused = true; }).onBlur(() => { this.searchFocused = false; })
              .onChange((value: string) => { this.updateQuery(value); })
              .onSubmit(() => { void this.find(); })
            this.Action(this.running ? t('dialogs.common.cancel') : t('modules.pdf.contextMenu.searchDocument'),
              this.running ? WindowsGlyph.Close : WindowsGlyph.Search, this.running ? '×' : '⌕',
              () => { if (this.running) this.overview(); else void this.find(); }, true, true)
          }.width('100%')
        }
        if (this.report) {
          Text(this.report).fontSize(13).fontColor(themeTokens(this.dark).textSecondary)
            .maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
        }
        if (this.showingHits) {
          this.Hits()
        } else if (!this.shortView() || (!this.searchFocused && !this.jumpFocused)) {
          this.GridPages()
        }
      }
      .padding(this.shortView() ? 6 : 12).width('96%').height('94%').constraintSize({ maxWidth: 980, maxHeight: this.panelHeight() })
      .backgroundColor(themeTokens(this.dark).surface).borderRadius(12)
      .shadow({ radius: 22, color: '#26000000', offsetY: 6 }).clip(true)
      .onAreaChange((_, area: Area) => {
        const height = Math.round(Number(area.height));
        if (height > 0 && height !== this.availableHeight) this.availableHeight = height;
      })
    }.width('100%').height('100%').zIndex(28)
  }
}
