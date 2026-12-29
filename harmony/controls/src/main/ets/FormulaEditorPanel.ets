import { FORMULA_MAX_EDITABLE, formulaPreview, t } from '@inkcanvas/core';
import { panelBackground } from './PanelStyle';
import { themeTokens } from './ThemeTokens';
import { FormulaView } from './FormulaView';

import { FORMULA_TEMPLATES, applyFormulaTemplate } from './FormulaEdit';
import { INK_ICON_REGULAR, ToolbarGlyph } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';

@Component
export struct FormulaEditorPanel {
  @StorageProp(INK_ICON_REGULAR) regularIcons: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop dark: boolean = false;
  @Prop editing: boolean = false;
  @Prop initial: string = '';
  @Prop availableHeight: number = 680;
  onClose: () => void = () => {};
  onSave: (source: string) => void = () => {};
  onDelete: () => void = () => {};
  @State private draft: string = '';
  @State private readOnly: boolean = false;
  private editor: TextAreaController | undefined = undefined;
  private first: number = 0;
  private last: number = 0;

  aboutToAppear(): void {
    if (canIUse('SystemCapability.ArkUI.ArkUI.Full')) {
      this.editor = new TextAreaController();
    }
    this.readOnly = this.initial.length > FORMULA_MAX_EDITABLE;
    this.draft = this.initial;
    this.first = this.draft.length;
    this.last = this.first;
  }

  aboutToDisappear(): void { this.editor = undefined; }

  private insert(template: string[]): void {
    const next = applyFormulaTemplate(this.draft, this.first, this.last, template);
    this.draft = next.text;
    this.first = next.start;
    this.last = next.end;
    setTimeout(() => {
      if (this.draft !== next.text || this.editor === undefined) return;
      if (next.start === next.end) this.editor.caretPosition(next.start);
      else this.editor.setTextSelection(next.start, next.end);
    }, 0);
  }

  build() {
    Column({ space: 10 }) {
      Row({ space: 8 }) {
        Text(this.editing ? t('board.object.editFormula') : t('board.aiCard.latexLabel'))
          .fontSize(18).fontWeight(FontWeight.Medium).fontColor(themeTokens(this.dark).textPrimary)
          .layoutWeight(1).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
        Button({ type: ButtonType.Normal }) {
          ToolbarGlyph({ codepoint: WindowsGlyph.Close, symbol: 'xmark', iconSize: 20,
            color: themeTokens(this.dark).textPrimary, useIconFont: this.useIconFont, regular: this.regularIcons })
        }.width(44).height(44).padding(0).backgroundColor(themeTokens(this.dark).surfaceAlt)
          .accessibilityText(t('dialogs.common.close')).onClick(() => this.onClose())
        Button(this.editing ? t('dialogs.common.save') : t('floatingBar.more.insert')).height(44)
          .enabled(!this.readOnly && this.draft.length <= FORMULA_MAX_EDITABLE && this.draft.trim().length > 0)
          .onClick(() => this.onSave(this.draft))
      }.width('100%')
      Scroll() {
        Column({ space: 10 }) {
          FormulaView({
            latex: this.draft || this.initial || '\\frac{-b\\pm\\sqrt{b^2-4ac}}{2a}',
            ink: this.draft ? themeTokens(this.dark).textPrimary : themeTokens(this.dark).textSecondary,
            fontSize: 25
          }).width('100%').height(this.availableHeight < 460 ? 82 : 108)
            .backgroundColor(themeTokens(this.dark).surfaceAlt).borderRadius(10)
          if (this.draft.length > FORMULA_MAX_EDITABLE) {
            Text(this.draft.length + ' / ' + FORMULA_MAX_EDITABLE).fontSize(13).width('100%')
              .fontColor(this.dark ? '#FFFFABA0' : '#FF9B2119')
          }
          if (this.readOnly) {
            Text(formulaPreview(this.initial)).fontFamily('monospace').fontSize(16).width('100%')
              .fontColor(themeTokens(this.dark).textSecondary)
            Button(t('dialogs.common.replace')).width('100%').height(44).onClick(() => {
              this.draft = '';
              this.first = 0;
              this.last = 0;
              this.readOnly = false;
            })
          } else {
            Scroll() {
              Row({ space: 6 }) {
                ForEach(FORMULA_TEMPLATES, (entry: string[]) => {
                  Button(entry[0]).height(44).constraintSize({ minWidth: 46 }).fontSize(17)
                    .fontColor(themeTokens(this.dark).accent).backgroundColor(themeTokens(this.dark).accentSoft)
                    .accessibilityText(entry[0]).onClick(() => this.insert(entry))
                }, (entry: string[]) => entry[0])
              }
            }.width('100%').scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off)
            TextArea({ text: this.draft, placeholder: 'x=\\frac{-b\\pm\\sqrt{b^2-4ac}}{2a}', controller: this.editor })
              .width('100%').height(this.availableHeight < 460 ? 82 : 106)
              .fontFamily('monospace').fontSize(16)
              .accessibilityText(t('board.aiCard.latexLabel'))
              .onChange((value: string) => { this.draft = value; })
              .onTextSelectionChange((start: number, end: number) => { this.first = start; this.last = end; })
          }
          if (this.editing) {
            Button(t('dialogs.common.delete')).width('100%').height(44)
              .fontColor(this.dark ? '#FFFFABA0' : '#FF9B2119').backgroundColor(themeTokens(this.dark).surfaceAlt)
              .onClick(() => this.onDelete())
          }
        }.width('100%')
      }.layoutWeight(1).width('100%').align(Alignment.Top)
    }.width('94%').constraintSize({ maxWidth: 540 }).padding(14)
      .height(Math.min(this.editing ? 434 : 380, Math.max(184, this.availableHeight - 28)))
      .backgroundColor(panelBackground(this.dark, false)).borderRadius(16)
      .border({ width: 1, color: themeTokens(this.dark).stroke })
  }
}
