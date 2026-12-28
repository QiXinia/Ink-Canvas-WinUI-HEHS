import { currentLanguage, t } from '@inkcanvas/core';
import { IconGlyph, INK_ICON_REGULAR } from './IconGlyph';
import { themeTokens } from './ThemeTokens';
import { WindowsGlyph } from './WindowsGlyphs';

@Component
export struct BoardLibraryPanel {
  @StorageProp(INK_ICON_REGULAR) regularIcons: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop dark: boolean = false;
  @Prop desktop: boolean = false;
  @Prop widthVp: number = 360;
  @Prop heightVp: number = 720;
  @Prop busy: boolean = false;
  @Prop naming: boolean = false;
  @Prop canSave: boolean = true;
  @Prop files: string[] = [];
  @Prop snapshots: string[] = [];
  onOpen: (name: string) => void = () => {};
  onRestore: (name: string) => void = () => {};
  onCheckpoint: () => void = () => {};
  onSave: (name: string) => void = () => {};
  onName: (edit: boolean) => void = () => {};
  onImport: () => void = () => {};
  onClose: () => void = () => {};
  @State title: string = '';
  @State search: string = '';
  @State history: boolean = false;
  private list: Scroller = new Scroller();

  private filterFiles(): string[] {
    const filter = this.search.trim().toLocaleLowerCase();
    return filter.length === 0 ? this.files :
      this.files.filter((name: string) => name.slice(0, -6).toLocaleLowerCase().includes(filter));
  }

  private resetScroll(): void {
    if (this.history ? this.snapshots.length > 0 : this.filterFiles().length > 0) this.list.scrollToIndex(0);
  }

  private rowTitle(name: string, history: boolean): string {
    if (!history) return name.slice(0, -6);
    return t('controls.boardLibrary.restoreCopy', new Date(Number(name.split('-')[0])).toLocaleString(currentLanguage()));
  }

  private submit(): void {
    if (!this.busy && this.canSave && this.title.trim().length > 0) this.onSave(this.title.trim());
  }

  @Builder
  private Glyph(code: number, fallback: string, size: number = 20, accent: boolean = false) {
    IconGlyph({ symbol: '', fallback: fallback, size: this.useIconFont ? size : 15,
      color: accent ? themeTokens(this.dark).accent : themeTokens(this.dark).textSecondary, enabled: false,
      fluentCodepoint: code, regular: this.regularIcons, useIconFont: this.useIconFont })
  }

  @Builder
  private Tab(label: string, history: boolean) {
    Button({ type: ButtonType.Normal }) {
      Text(label).fontSize(14).fontWeight(this.history === history ? FontWeight.Medium : FontWeight.Regular)
        .fontColor(this.history === history ? themeTokens(this.dark).accent : themeTokens(this.dark).textSecondary)
        .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
    }.layoutWeight(1).height(44).borderRadius(6).padding({ left: 6, right: 6 })
    .backgroundColor(this.history === history ? themeTokens(this.dark).surfaceAlt : Color.Transparent)
    .accessibilityText(label).accessibilitySelected(this.history === history)
    .onClick(() => {
      this.resetScroll();
      this.history = history;
    })
  }

  @Builder
  private Action(label: string, code: number, active: boolean, enabled: boolean, run: () => void) {
    Button({ type: ButtonType.Normal }) {
      Row({ space: 6 }) {
        if (this.useIconFont && this.widthVp >= 460) {
          this.Glyph(code, '', 19, active)
        }
        Text(label).fontSize(14).fontWeight(FontWeight.Medium).maxLines(2)
          .fontColor(active ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
          .textAlign(TextAlign.Center).textOverflow({ overflow: TextOverflow.Ellipsis })
      }.justifyContent(FlexAlign.Center).width('100%')
    }.layoutWeight(1).height(46).borderRadius(7).padding({ left: 6, right: 6 })
    .backgroundColor(active ? themeTokens(this.dark).accentSoft : themeTokens(this.dark).surface)
    .enabled(enabled && !this.busy).accessibilityText(label).onClick(() => run())
  }

  @Builder
  private Entry(name: string, history: boolean) {
    Row({ space: 12 }) {
      this.Glyph(history ? WindowsGlyph.ReplayWpf : WindowsGlyph.Document, history ? '↺' : '▤', 22, true)
      Text(this.rowTitle(name, history)).fontSize(14).fontColor(themeTokens(this.dark).textPrimary)
        .layoutWeight(1).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
      this.Glyph(WindowsGlyph.PageRight, '›', 15)
    }.width('100%').constraintSize({ minHeight: 52 }).padding({ left: 12, right: 10, top: 7, bottom: 7 })
    .borderRadius(7).hoverEffect(HoverEffect.Highlight).accessibilityGroup(true).focusable(true)
    .accessibilityText(this.rowTitle(name, history)).enabled(!this.busy)
    .onClick(() => { if (history) this.onRestore(name); else this.onOpen(name); })
  }

  @Builder
  private Contents() {
    Row() {
      this.Tab(t('controls.boardLibrary.localBoards'), false)
      this.Tab(t('controls.boardLibrary.historySnapshots'), true)
    }.width('100%').padding(3).borderRadius(9).backgroundColor(themeTokens(this.dark).surface)
    if (!this.history && this.files.length > 0) {
      TextInput({ text: this.search, placeholder: t('controls.boardLibrary.searchPlaceholder') })
        .fontSize(14).height(42).borderRadius(7).backgroundColor(themeTokens(this.dark).surface)
        .fontColor(themeTokens(this.dark).textPrimary).placeholderColor(themeTokens(this.dark).textSecondary)
        .cancelButton({ style: CancelButtonStyle.INPUT })
        .onChange((value: string) => { this.resetScroll(); this.search = value; })
    }
    if (this.history ? this.snapshots.length === 0 : this.filterFiles().length === 0) {
      Column({ space: 10 }) {
        if (this.heightVp >= 410) {
          this.Glyph(this.history ? WindowsGlyph.ReplayWpf : WindowsGlyph.Library, '▤', 36)
        }
        Text(this.history ? t('controls.boardLibrary.noSnapshots') : this.files.length === 0 ?
          t('controls.boardLibrary.noBoards') : t('modules.pdf.view.noMatches'))
          .fontSize(14).fontColor(themeTokens(this.dark).textSecondary).textAlign(TextAlign.Center)
      }.layoutWeight(1).width('100%').justifyContent(FlexAlign.Center)
    } else {
      List({ scroller: this.list }) {
        ForEach(this.history ? this.snapshots : this.filterFiles(), (name: string) => {
          ListItem() { this.Entry(name, this.history) }
        }, (name: string) => (this.history ? 'history-' : 'board-') + name)
      }.layoutWeight(1).width('100%').scrollBar(BarState.Auto)
      .divider({ strokeWidth: 1, color: themeTokens(this.dark).stroke, startMargin: 44 })
    }
    if (!this.history || this.canSave) {
      Row({ space: 8 }) {
        if (this.history) {
          this.Action(t('controls.boardLibrary.createSnapshot'), WindowsGlyph.Add, true, true, () => this.onCheckpoint())
        } else {
          this.Action(t('controls.boardLibrary.openFromFile'), WindowsGlyph.OpenStrokes, !this.canSave, true,
            () => this.onImport())
          if (this.canSave) {
            this.Action(t('controls.boardLibrary.saveCopy'), WindowsGlyph.SaveStrokes, true, true,
              () => { this.title = ''; this.search = ''; this.onName(true); })
          }
        }
      }.width('100%')
    }
  }

  build() {
    Column({ space: this.heightVp < 420 ? 5 : 10 }) {
      Row({ space: 6 }) {
        Text(this.naming ? t('modules.library.window.saveTitle') : t('modules.library.window.title'))
          .fontSize(19).fontWeight(FontWeight.Medium).fontColor(themeTokens(this.dark).textPrimary)
          .layoutWeight(1).maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
        if (this.busy) {
          LoadingProgress().width(22).height(22).color(themeTokens(this.dark).accent)
        }
        Button({ type: ButtonType.Normal }) { this.Glyph(WindowsGlyph.Close, '×') }
          .backgroundColor(Color.Transparent).borderRadius(7).width(44).height(44).enabled(!this.busy)
          .accessibilityText(t('dialogs.common.close')).onClick(() => this.onClose())
      }.width('100%')
      if (this.naming) {
        TextInput({ text: this.title, placeholder: t('modules.library.window.boardName') }).maxLength(48)
          .fontSize(15).height(46).borderRadius(7).defaultFocus(true).enabled(!this.busy)
          .backgroundColor(themeTokens(this.dark).surface).fontColor(themeTokens(this.dark).textPrimary)
          .placeholderColor(themeTokens(this.dark).textSecondary).enterKeyType(EnterKeyType.Done)
          .onChange((value: string) => { this.title = value; }).onSubmit(() => this.submit())
        Row({ space: 8 }) {
          this.Action(t('dialogs.common.cancel'), WindowsGlyph.Close, false, true, () => this.onName(false))
          this.Action(t('board.common.save'), WindowsGlyph.SaveStrokes, true, this.title.trim().length > 0,
            () => this.submit())
        }.width('100%')
      } else {
        this.Contents()
      }
    }
    .padding({ left: 16, right: 16, top: 6, bottom: 14 })
    .width('94%').height(this.naming ? 182 : Math.min(this.files.length || this.snapshots.length ? 610 : 356,
      Math.max(215, this.heightVp - (this.heightVp < 420 ? 12 : 64))))
    .constraintSize({ maxWidth: this.naming ? 420 : this.desktop || this.widthVp >= 650 ? 540 : 460 })
    .backgroundColor(themeTokens(this.dark).surfaceAlt).borderRadius(14)
    .border({ width: 1, color: themeTokens(this.dark).stroke })
    .onClick(() => {})
  }
}
