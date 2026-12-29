import { t } from '@inkcanvas/core';
import type { PdfSearchHit } from '@inkcanvas/core';
import { panelBackground } from './PanelStyle';
import { INK_ICON_REGULAR, ToolbarGlyph } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';
import { themeTokens } from './ThemeTokens';

@Component
export struct PdfSearchBar {
  @StorageProp(INK_ICON_REGULAR) regularIcons: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop dark: boolean = false;
  @Prop busy: boolean = false;
  @Prop query: string = '';
  @Prop error: string = '';
  @Prop hits: PdfSearchHit[] = [];
  @Prop selected: number = -1;
  @State expanded: boolean = false;
  onQuery: (query: string) => void = () => {};
  onSubmit: () => void = () => {};
  onSelect: (index: number) => void = () => {};
  onStep: (direction: number) => void = () => {};
  onClose: () => void = () => {};

  private status(): string {
    if (this.error) return this.error;
    if (this.busy) return t('modules.pdf.sidebar.searching');
    if (!this.query.trim()) return t('modules.pdf.sidebar.typeToSearch');
    if (!this.hits.length) return t('modules.pdf.sidebar.noMatchesScanNote');
    return (this.selected + 1) + ' / ' + this.hits.length + '  ·  ' +
      t('modules.pdf.view.pageLabel', (this.hits[this.selected]?.page ?? 0) + 1) +
      (this.hits.length === 500 ? t('modules.pdf.view.limitNote') : '');
  }

  @Builder
  stepButton(direction: number) {
    Button({ type: ButtonType.Normal }) {
      ToolbarGlyph({ codepoint: direction < 0 ? WindowsGlyph.ChevronUp : WindowsGlyph.ChevronDown,
        symbol: direction < 0 ? 'chevron_up' : 'chevron_down', iconSize: 19,
        color: themeTokens(this.dark).textPrimary, regular: this.regularIcons, useIconFont: this.useIconFont })
    }.width(44).height(44).padding(0).borderRadius(7).backgroundColor(themeTokens(this.dark).surfaceAlt)
      .accessibilityText(t(direction < 0 ? 'modules.pdf.search.previousResult' : 'modules.pdf.search.nextResult'))
      .bindTips(t(direction < 0 ? 'modules.pdf.search.previousResult' : 'modules.pdf.search.nextResult'))
      .enabled(!this.busy && this.hits.length > 0)
      .opacity(!this.busy && this.hits.length > 0 ? 1 : 0.36)
      .onClick(() => this.onStep(direction))
  }

  build() {
    Column({ space: 4 }) {
      Row({ space: 4 }) {
        TextInput({ text: this.query, placeholder: t('modules.pdf.sidebar.searchPlaceholder') })
          .layoutWeight(1).maxLength(256).enterKeyType(EnterKeyType.Search)
          .id('pdfSearchInput').accessibilityText(t('modules.pdf.search.keywordName'))
          .onAppear(() => { this.getUIContext().getFocusController().requestFocus('pdfSearchInput'); })
          .onChange((text: string) => { this.expanded = false; this.onQuery(text); })
          .onSubmit(() => this.onSubmit())
        this.stepButton(-1)
        this.stepButton(1)
        Button({ type: ButtonType.Normal }) {
          ToolbarGlyph({ codepoint: WindowsGlyph.Close, symbol: 'xmark', iconSize: 19,
            color: themeTokens(this.dark).textPrimary, regular: this.regularIcons, useIconFont: this.useIconFont })
        }.width(44).height(44).padding(0).borderRadius(7).backgroundColor(themeTokens(this.dark).surfaceAlt)
          .accessibilityText(t('modules.pdf.search.close')).bindTips(t('modules.pdf.search.close')).onClick(() => this.onClose())
      }.width('100%')
      Row({ space: 6 }) {
        Text(this.status()).fontSize(13).layoutWeight(1).maxLines(2)
          .fontColor(this.dark ? '#ECEFF4' : '#28394C')
        if (this.hits.length > 0) {
          ToolbarGlyph({ codepoint: this.expanded ? WindowsGlyph.ChevronUp : WindowsGlyph.ChevronDown,
            symbol: this.expanded ? 'chevron_up' : 'chevron_down', iconSize: 16,
            color: themeTokens(this.dark).accent, regular: this.regularIcons, useIconFont: this.useIconFont })
        }
      }.width('100%').constraintSize({ minHeight: 28 }).padding({ left: 8, right: 8 })
        .accessibilityText(this.status() + ' ' + t('modules.pdf.view.searchResults'))
        .onClick(() => { if (this.hits.length) this.expanded = !this.expanded; })
      if (this.expanded && this.hits.length > 0) {
        List({ space: 3 }) {
          ForEach(this.hits, (hit: PdfSearchHit, index: number) => {
            ListItem() {
              Row({ space: 10 }) {
                Text(t('modules.pdf.view.pageLabel', hit.page + 1)).fontSize(13)
                  .fontColor(this.dark ? '#A6D4FF' : '#005FB8')
                Text(hit.preview).layoutWeight(1).fontSize(14).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
                  .fontColor(this.dark ? Color.White : Color.Black)
              }.width('100%').padding(8).constraintSize({ minHeight: 44 }).borderRadius(6)
                .backgroundColor(this.selected === index ? '#268299D1' : Color.Transparent)
                .onClick(() => { this.expanded = false; this.onSelect(index); })
            }
          }, (hit: PdfSearchHit, index: number) => index + ':' + hit.page + ':' + hit.preview)
        }.width('100%').height('100%').constraintSize({ maxHeight: 218 })
      }
    }.width('100%').padding(8).borderRadius(12).backgroundColor(panelBackground(this.dark, false))
  }
}
