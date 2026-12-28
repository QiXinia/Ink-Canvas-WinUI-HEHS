// The reader owns the edit session. The panel keeps no second copy of unsaved text.
import { KeyboardAvoidMode } from '@kit.ArkUI';
import { IconGlyph, INK_ICON_REGULAR, WindowsGlyph, themeTokens, mobileLayout } from '@inkcanvas/controls';
import { t } from '@inkcanvas/core';

@Component
export struct WordEditorPanel {
  @StorageProp(INK_ICON_REGULAR) regular: boolean = true;
  @Prop dark: boolean = false;
  @Prop useIconFont: boolean = false;
  @Prop viewWidth: number = 360;
  @Prop viewHeight: number = 720;
  @Prop rows: string[] = [];
  @Prop first: number = 0;
  @Prop total: number = 0;
  @Prop index: number = -1;
  @Link draft: string;
  @Prop dirty: boolean = false;
  @Prop busy: boolean = false;
  @Prop hasAnswer: boolean = false;
  onEdit: (index: number) => void = () => {};
  onLoad: (offset: number) => void = () => {};
  onApply: () => void = () => {};
  onUseAnswer: () => void = () => {};
  onSave: () => void = () => {};
  onClose: (leave: boolean) => void = () => {};
  private keyboardMode: KeyboardAvoidMode = KeyboardAvoidMode.OFFSET;

  aboutToAppear(): void {
    this.keyboardMode = this.getUIContext().getKeyboardAvoidMode();
    this.getUIContext().setKeyboardAvoidMode(KeyboardAvoidMode.RESIZE_WITH_CARET);
  }

  aboutToDisappear(): void { this.getUIContext().setKeyboardAvoidMode(this.keyboardMode); }

  private compact(): boolean {
    return mobileLayout(this.viewWidth, this.viewHeight, 'courseware', false).compact;
  }

  @Builder
  private Action(title: string, code: number, fallback: string, enabled: boolean, command: () => void) {
    Row({ space: 6 }) {
      if (this.useIconFont || this.compact()) {
        IconGlyph({ symbol: '', fallback: fallback, size: 21, color: themeTokens(this.dark).textPrimary,
          enabled: false, fluentCodepoint: code, regular: this.regular, useIconFont: this.useIconFont })
      }
      if (!this.compact()) {
        Text(title).fontSize(14).maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
          .fontColor(themeTokens(this.dark).textPrimary).constraintSize({ maxWidth: 148 })
      }
    }.height(48).constraintSize({ minWidth: 48 }).justifyContent(FlexAlign.Center)
      .padding({ left: 10, right: 10 }).borderRadius(10)
      .backgroundColor(themeTokens(this.dark).surfaceAlt)
      .enabled(enabled && !this.busy).opacity(enabled && !this.busy ? 1 : 0.38).focusable(enabled && !this.busy)
      .accessibilityText(title).bindTips(title).onClick(command)
  }

  @Builder
  private Paragraphs() {
    if (this.total > 0) {
      List({ space: 4 }) {
        ForEach(this.rows, (row: string, i: number) => {
          ListItem() {
            Row({ space: 10 }) {
              Text((this.first + i + 1).toString()).fontSize(13).fontColor(themeTokens(this.dark).textSecondary)
                .textAlign(TextAlign.End).constraintSize({ minWidth: 26, maxWidth: 56 })
              Text(row || t('app.office.emptyParagraph')).fontSize(16).maxLines(3)
                .textOverflow({ overflow: TextOverflow.Ellipsis }).layoutWeight(1)
                .fontColor(row ? themeTokens(this.dark).textPrimary : themeTokens(this.dark).textSecondary)
            }.width('100%').constraintSize({ minHeight: 52 }).padding(10).borderRadius(9)
              .backgroundColor(themeTokens(this.dark).surfaceAlt).focusable(!this.busy).enabled(!this.busy)
              .onClick(() => this.onEdit(this.first + i))
          }
        }, (row: string, i: number) => (this.first + i) + ':' + row)
      }.width('100%').layoutWeight(1).scrollBar(BarState.Auto)
      if (this.total > 24) {
        Row({ space: 6 }) {
          this.Action(t('app.office.previousGroup'), WindowsGlyph.PageLeft, '‹', this.first > 0,
            () => this.onLoad(this.first - 24))
          Text((this.first + 1) + '–' + Math.min(this.first + 24, this.total) + ' / ' + this.total)
            .fontSize(14).minFontSize(11).maxFontSize(14).maxLines(1)
            .layoutWeight(1).fontColor(themeTokens(this.dark).textSecondary).textAlign(TextAlign.Center)
          this.Action(t('app.office.nextGroup'), WindowsGlyph.PageRight, '›', this.first + 24 < this.total,
            () => this.onLoad(this.first + 24))
        }.width('100%')
      }
    } else {
      Text(t('app.office.noEditableParagraphs')).layoutWeight(1).textAlign(TextAlign.Center)
        .fontSize(15).fontColor(themeTokens(this.dark).textSecondary)
    }
  }

  @Builder
  private Draft() {
    TextArea({ text: this.draft }).layoutWeight(1).width('100%').maxLength(24000)
      .fontSize(16).fontColor(themeTokens(this.dark).textPrimary).backgroundColor(themeTokens(this.dark).surfaceAlt)
      .borderRadius(10).padding(12).enabled(!this.busy)
      .accessibilityText(t('app.office.wordBody') + ' ' + (this.index + 1))
      .onChange((value: string) => { this.draft = value; })
    Row({ space: 6 }) {
      this.Action(t('dialogs.common.cancel'), WindowsGlyph.Undo, '↶', true, () => this.onClose(false))
      if (this.hasAnswer) {
        this.Action(t('app.office.useAssistantBody'), WindowsGlyph.Agent, 'AI', true, () => this.onUseAnswer())
      }
      Text(t('app.office.applyChanges')).fontSize(15).fontWeight(FontWeight.Medium).fontColor(Color.White)
        .height(48).textAlign(TextAlign.Center).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
        .layoutWeight(1).borderRadius(10).backgroundColor('#FF0067C0').opacity(this.busy ? 0.42 : 1)
        .focusable(!this.busy).enabled(!this.busy).accessibilityText(t('app.office.applyChanges'))
        .onClick(() => this.onApply())
    }.width('100%')
  }

  build() {
    Stack({ alignContent: this.compact() ? Alignment.Bottom : Alignment.Center }) {
      Row() {}.width('100%').height('100%').backgroundColor('#66000000').hitTestBehavior(HitTestMode.Block)
      Column({ space: this.compact() ? 6 : 12 }) {
        Row({ space: 6 }) {
          this.Action(t('dialogs.common.back'), WindowsGlyph.Back, '←', true, () => this.onClose(this.index < 0))
          Text(t('app.office.wordBody') + (this.index >= 0 ? ' · ' + (this.index + 1) : ''))
            .fontSize(18).fontWeight(FontWeight.Medium).fontColor(themeTokens(this.dark).textPrimary)
            .layoutWeight(1).maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
          if (this.dirty) {
            Text('*').fontSize(19).fontWeight(FontWeight.Bold).fontColor(themeTokens(this.dark).accent)
              .accessibilityText(t('app.office.unsavedChanges.title'))
          }
          this.Action(t('app.courseware.saveAsDocx'), WindowsGlyph.SaveStrokes, '↓', true, () => this.onSave())
        }.width('100%')
        if (this.index < 0) {
          this.Paragraphs()
        } else {
          this.Draft()
        }
      }.padding(this.compact() ? 10 : 18).width(this.compact() ? '100%' : '92%')
        .height(this.compact() ? '100%' : '82%').constraintSize({ maxWidth: this.compact() ? 900 : 720, maxHeight: 1080 })
        .borderRadius(this.compact() ? 0 : 14).backgroundColor(themeTokens(this.dark).surface)
    }.width('100%').height('100%').zIndex(25)
  }
}
