// @parity src/InkCanvas.Controls/Controls/FloatingBar.cs（浮窗材质/圆角/动效 token；AI 卡片为新增）
// AI 助教浮窗：360vp 宽、按窗口高度限高、Acrylic 材质（API26 门控）、头部状态点/模式 Tab/关闭、
// 流式回答 + 公式卡 + 操作区 + 追问输入；浮窗内部事件不向白板冒泡（entry 按矩形拦截触摸）。
import { AssistantMode, AssistantState, formulaPreview, t } from '@inkcanvas/core';
import { FormulaView } from './FormulaView';
import { ThemeTokens, themeTokens } from './ThemeTokens';
import { panelBackground, panelBlurStyle } from './PanelStyle';
import { StreamMessage } from './StreamMessage';
import { MOTION_STANDARD } from './Motion';
import { INK_ICON_REGULAR, ToolbarGlyph } from './IconGlyph';
import { WindowsGlyph } from './WindowsGlyphs';

export const AI_CARD_WIDTH: number = 360;
export const AI_CARD_CORNER: number = 8;

@Component
export struct AssistantCard {
  @StorageProp(INK_ICON_REGULAR) regularIcons: boolean = true;
  @Prop useIconFont: boolean = false;
  @Prop dark: boolean = false;
  @Prop state: number = AssistantState.Idle;
  @Prop mode: number = AssistantMode.Auto;
  @Prop content: string = '';
  @Prop formula: string = '';
  @Prop choices: string[] = [];
  @Prop statusText: string = '';
  @Prop errorText: string = '';
  @Prop reduceMotion: boolean = false;
  @Prop materialBlur: boolean = false;
  @Prop thumbnailBase64: string = '';
  @Prop pendingImage: boolean = false;
  @Prop pendingQuestion: string = '';
  @Prop attachmentImages: string[] = [];
  onPreviewImage: (index: number) => void = () => {};
  onRemoveImage: (index: number) => void = () => {};
  @Prop cardWidth: number = AI_CARD_WIDTH;
  @Prop cardMaxHeight: number = 480;
  @Prop canPaste: boolean = false;
  @Prop canExportSlides: boolean = false;
  @Prop modeEnabled: boolean = true;
  @Prop demoMode: boolean = false;
  @Prop modelName: string = '';
  @Prop attachmentCount: number = 0;
  onLibrary: () => void = () => {};
  @Prop @Watch('clearDraft') sessionId: string = '';
  @State private question: string = '';
  private offsetX: number = 0;
  private offsetY: number = 0;
  private clearDraft(): void {
    this.question = '';
  }
  onClose: () => void = () => {
  };
  onStop: () => void = () => {
  };
  onRetry: () => void = () => {
  };
  onRephrase: () => string = () => '';
  onMode: (mode: number) => void = (mode: number) => {
    void mode;
  };
  onFollowUp: (text: string) => void = (text: string) => {
    void text;
  };
  onPaste: () => void = () => {
  };
  onPasteFormula: (value: string) => void = () => {};
  onExportSlides: () => void = () => {};
  onCopy: () => void = () => {
  };
  onDrag: (dx: number, dy: number) => void = (dx: number, dy: number) => {
    void dx;
    void dy;
  };

  private tokens(): ThemeTokens {
    return themeTokens(this.dark);
  }

  private statusColor(): ResourceColor {
    if (this.state === AssistantState.Error) {
      return '#FFE81123';
    }
    if (this.state === AssistantState.Done) {
      return '#FF107C10';
    }
    return this.tokens().accent;
  }

  private statusLabel(): string {
    if (this.state === AssistantState.Capturing) {
      return t('controls.assistant.status.capturing');
    }
    if (this.state === AssistantState.Recognizing) {
      return this.statusText.length > 0 ? this.statusText : t('controls.assistant.status.recognizing');
    }
    if (this.state === AssistantState.Streaming) {
      return t('controls.assistant.status.streaming');
    }
    if (this.state === AssistantState.Done) {
      return t('controls.assistant.status.done');
    }
    if (this.state === AssistantState.Error) {
      return t('controls.assistant.status.error');
    }
    return t('controls.assistant.status.idle');
  }

  private entryTransition(): TransitionEffect {
    if (this.reduceMotion) {
      return TransitionEffect.IDENTITY;
    }
    return TransitionEffect.OPACITY
      .combine(TransitionEffect.scale({ x: 0.96, y: 0.96 }))
      .animation({ duration: 200, curve: Curve.EaseOut });
  }

  build() {
    Column() {
      Row({ space: 8 }) {
        Circle()
          .width(8)
          .height(8)
          .fill(this.statusColor())
        Text(t('controls.assistant.title'))
          .fontSize(14)
          .fontWeight(FontWeight.Medium)
          .fontColor(this.tokens().textPrimary)
          .maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis }).layoutWeight(1)
        Button({ type: ButtonType.Normal }) {
          ToolbarGlyph({ codepoint: WindowsGlyph.Close, symbol: 'xmark', iconSize: 17,
            color: this.tokens().textSecondary, useIconFont: this.useIconFont, regular: this.regularIcons })
        }.padding(0).width(44).height(44).backgroundColor(Color.Transparent)
          .accessibilityText(t('dialogs.common.close'))
          .bindTips(t('dialogs.common.close'))
          .borderRadius(6)
          .onClick(() => {
            this.onClose();
          })
      }
      .width('100%')
      .padding({ left: 12, right: 4 })
      .gesture(
        PanGesture()
          .onActionStart(() => { this.offsetX = 0; this.offsetY = 0; })
          .onActionUpdate((event: GestureEvent) => {
            this.onDrag(event.offsetX - this.offsetX, event.offsetY - this.offsetY);
            this.offsetX = event.offsetX;
            this.offsetY = event.offsetY;
          })
      )

      Row({ space: 8 }) {
        Text(this.modelName).fontSize(12).fontColor(this.tokens().textSecondary)
          .maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis }).layoutWeight(1)
        Text(t('controls.assistantLibrary.attachments') + ' (' + this.attachmentCount + ')')
          .fontSize(12).fontColor(this.tokens().accent)
      }.padding({ left: 12, right: 12 }).width('100%').height(this.cardMaxHeight < 350 ? 32 : 44)
        .accessibilityText(t('app.menu.aiLibrary') + ' · ' + this.modelName + ' · ' +
          t('controls.assistantLibrary.attachments') + ' ' + this.attachmentCount)
        .onClick(() => this.onLibrary())

      Scroll() {
        Column({ space: 8 }) {
          if (this.thumbnailBase64.length > 0 || this.hasPictures()) {
            this.ModeTabs()
          }
          if (this.thumbnailBase64.length > 0) {
            Row({ space: 4 }) {
              Image('data:image/jpeg;base64,' + this.thumbnailBase64)
                .layoutWeight(1).height(this.cardMaxHeight < 350 ? 60 : 116).objectFit(ImageFit.Contain)
                .backgroundColor(this.dark ? '#33000000' : '#0A000000').borderRadius(6)
                .accessibilityText(t('modules.ai.visualContext.selection')).onClick(() => this.onPreviewImage(-1))
              Button({ type: ButtonType.Normal }) {
                ToolbarGlyph({ codepoint: WindowsGlyph.Close, symbol: 'xmark', iconSize: 20,
                  color: this.tokens().textPrimary, useIconFont: this.useIconFont, regular: this.regularIcons })
              }.width(44).height(44).padding(0).backgroundColor(this.tokens().surfaceAlt)
                .enabled(this.modeEnabled).accessibilityText(t('controls.panel.remove')).onClick(() => this.onRemoveImage(-1))
            }.width('100%')
            if (this.pendingQuestion) {
              Text(this.pendingQuestion).fontSize(13).fontColor(this.tokens().textPrimary).width('100%')
            }
          }
          if (this.hasPictures()) {
            Scroll() {
              Row({ space: 8 }) {
                ForEach(this.attachmentImages, (picture: string, index: number) => {
                  if (this.attachmentImages[index]) {
                    Image('data:image/jpeg;base64,' + this.attachmentImages[index])
                      .width(84).height(66).objectFit(ImageFit.Contain)
                      .backgroundColor(this.tokens().surfaceAlt).borderRadius(6)
                      .accessibilityText(t('controls.assistantLibrary.attachments') + ' ' + (index + 1))
                      .onClick(() => this.onPreviewImage(index))
                  }
                }, (picture: string, index: number) => String(index))
              }
            }.width('100%').scrollable(ScrollDirection.Horizontal).align(Alignment.Start)
          }
          if (!this.demoMode && (this.thumbnailBase64.length > 0 || this.attachmentCount > 0)) {
            Text(t('app.assistant.sendNotice', this.modelName || t('app.assistant.environmentDefault')))
              .fontSize(12).fontColor(this.tokens().textSecondary).width('100%')
          }

          if (this.demoMode) {
            Text(t('controls.assistant.demo'))
              .fontSize(12)
              .fontColor(this.tokens().textSecondary)
              .width('100%')
              .padding({ left: 12, right: 12, top: 4, bottom: 4 })
          }
          if (this.state === AssistantState.Recognizing) {
            Row({ space: 10 }) {
              LoadingProgress().width(18).height(18).color(this.tokens().accent)
              Text(this.statusLabel())
                .fontSize(12)
                .fontColor(this.tokens().textSecondary)
            }
            .width('100%')
            .padding({ left: 12, right: 12, top: 8, bottom: 4 })
            .accessibilityText(this.statusLabel())
          } else {
            Text(this.statusLabel())
              .fontSize(11)
              .fontColor(this.tokens().textSecondary)
              .width('100%')
              .padding({ left: 12, right: 12, top: 2, bottom: 2 })
          }

          if (this.state === AssistantState.Error) {
            Column({ space: 8 }) {
              Text(this.errorText.length > 0 ? this.errorText : t('controls.assistant.errorFallback'))
                .fontSize(13)
                .fontColor('#FFE81123')
                .width('100%')
              Row({ space: 8 }) {
                this.SmallButton(t('controls.assistant.retry'), true, () => {
                  this.onRetry();
                })
                this.SmallButton(t('controls.assistant.rephrase'), false, () => {
                  this.question = this.onRephrase();
                })
              }
              .width('100%')
            }
            .width('100%')
            .padding({ left: 12, right: 12, top: 6, bottom: 6 })
            .accessibilityText(this.errorText.length > 0 ? this.errorText : t('controls.assistant.errorShort'))
          }

          if (this.canExportSlides && this.state === AssistantState.Done) {
            Row() {
              this.SmallButton(t('controls.assistant.exportPptx'), false, () => this.onExportSlides())
            }.padding({ left: 12, right: 12 })
          }

          if (this.formula.length > 0) {
            Column({ space: 4 }) {
              Row() {
                Text('LaTeX')
                  .fontSize(11)
                  .fontColor(this.tokens().textSecondary)
                Blank()
                Text(t('controls.ai.result.copy'))
                  .fontSize(11)
                  .fontColor(this.tokens().accent)
                  .onClick(() => {
                    this.onCopy();
                  })
              }
              .width('100%')
              FormulaView({ latex: this.formula, fontSize: 18, ink: this.tokens().textPrimary })
                .width('100%').height(68)
              Text(formulaPreview(this.formula))
                .fontSize(11)
                .fontColor(this.tokens().textSecondary)
                .width('100%')
                .maxLines(2)
                .textOverflow({ overflow: TextOverflow.Ellipsis })
            }
            .width('100%')
            .padding(8)
            .borderRadius(6)
            .backgroundColor(this.dark ? '#334CC2FF' : '#0F0067C0')
            .border({ width: 1, color: this.tokens().accentSoft })
          }
          StreamMessage({
            dark: this.dark,
            text: this.content,
            streaming: this.state === AssistantState.Streaming
          })
          if (this.state === AssistantState.Done && this.canPaste && this.choices.length > 0) {
            Scroll() {
              Row({ space: 8 }) {
                ForEach(this.choices, (item: string, index: number) => {
                  Column({ space: 4 }) {
                    FormulaView({ latex: item, fontSize: 18, ink: this.tokens().textPrimary })
                      .width('100%').height(64)
                    Text(t('modules.infinite.assistant.insertFormula') +
                      (this.choices.length > 1 ? ' ' + (index + 1) + '/' + this.choices.length : ''))
                      .fontSize(12).fontColor(this.tokens().accent).maxLines(2)
                  }.width(Math.max(132, Math.min(230, this.cardWidth - 52))).padding(8)
                    .borderRadius(8).backgroundColor(this.tokens().accentSoft)
                    .accessibilityText(t('modules.infinite.assistant.insertFormula') + ' ' + formulaPreview(item, 128))
                    .onClick(() => this.onPasteFormula(item))
                }, (item: string, index: number) => String(index) + '-' + item)
              }
            }.width('100%').scrollable(ScrollDirection.Horizontal).align(Alignment.Start)
          }
        }
        .width('100%')
        .padding({ left: 12, right: 12, top: 6, bottom: 6 })
        .alignItems(HorizontalAlign.Start)
      }
      .width('100%')
      .layoutWeight(1)
      .align(Alignment.TopStart)
      .scrollBar(BarState.Auto)
      .accessibilityText(this.statusLabel())

      Row({ space: 8 }) {
        if (this.state === AssistantState.Streaming || this.state === AssistantState.Recognizing) {
          this.SmallButton(t('controls.assistant.stop'), true, () => {
            this.onStop();
          })
        }
        if (this.state === AssistantState.Done && this.canPaste) {
          this.SmallButton(t('controls.ai.result.copy'), false, () => {
            this.onCopy();
          })
          this.SmallButton(t('controls.assistant.pasteBack'), true, () => {
            this.onPaste();
          })
        }
        Blank()
        Text(this.canPaste ? t('controls.assistant.pasteReady') : '')
          .fontSize(10)
          .fontColor(this.tokens().textSecondary)
      }
      .width('100%')
      .padding({ left: 12, right: 12, top: 4, bottom: 4 })

      Row({ space: 6 }) {
        TextInput({ placeholder: this.state === AssistantState.Idle ? t('modules.ai.window.inputPlaceholder') :
          t('controls.assistant.followUpPlaceholder'), text: this.question })
          .fontSize(12)
          .fontColor(this.tokens().textPrimary)
          .placeholderColor(this.tokens().textSecondary)
          .backgroundColor(this.dark ? '#33000000' : '#0A000000')
          .borderRadius(6)
          .layoutWeight(1)
          .height(44)
          .enabled(this.modeEnabled)
          .onChange((value: string) => {
            this.question = value;
          })
          .onSubmit(() => {
            this.submitQuestion();
          })
        Button(t('controls.assistant.send')).height(44).constraintSize({ minWidth: 56, maxWidth: '44%' })
          .fontSize(14).fontColor(Color.White).backgroundColor(this.tokens().accent)
          .enabled(this.canSend()).borderRadius(8).onClick(() => this.submitQuestion())
      }
      .width('100%')
      .padding({ left: 12, right: 12, top: 4, bottom: 10 })

      if (this.cardMaxHeight >= 400 && this.cardWidth >= 340) {
        Text(t('controls.assistant.escHint')).fontSize(9).fontColor(this.tokens().textSecondary)
          .width('100%').textAlign(TextAlign.Center).padding({ bottom: 6 })
      }
    }
    .width(this.cardWidth)
    .height(this.cardMaxHeight)
    .backgroundColor(panelBackground(this.dark, this.materialBlur))
    .backgroundBlurStyle(panelBlurStyle(this.materialBlur))
    .borderRadius(AI_CARD_CORNER)
    .border({ width: 1, color: this.dark ? '#33FFFFFF' : '#CCFFFFFF' })
    .shadow({ radius: 32, color: '#2E000000', offsetY: 8 })
    .transition(this.entryTransition())
    .accessibilityText(t('controls.assistant.a11yFormat', this.statusLabel()));
  }

  private hasPictures(): boolean {
    return this.attachmentImages.some((item: string): boolean => item.length > 0);
  }

  private canSend(): boolean {
    return this.modeEnabled && (this.question.trim().length > 0 || this.pendingImage || this.hasPictures());
  }

  private submitQuestion(): void {
    const value = this.question.trim();
    if (!this.canSend()) {
      return;
    }
    this.question = '';
    this.onFollowUp(value);
  }

  @Builder
  ModeTabs() {
    Scroll() {
      Row() {
        this.ModeTab(t('controls.assistant.mode.formula'), AssistantMode.Formula)
        this.ModeTab(t('controls.assistant.mode.solve'), AssistantMode.Solve)
        this.ModeTab(t('controls.assistant.mode.shape'), AssistantMode.Shape)
        this.ModeTab(t('controls.assistant.mode.chat'), AssistantMode.Chat)
      }
    }.width('100%').scrollable(ScrollDirection.Horizontal).align(Alignment.Start)
    .padding(2)
    .borderRadius(6)
    .backgroundColor(this.dark ? '#22FFFFFF' : '#0A000000')
  }

  @Builder
  ModeTab(label: string, value: number) {
    Text(label)
      .fontSize(13).height(44).constraintSize({ minWidth: 52 }).textAlign(TextAlign.Center)
      .fontColor(this.mode === value ? this.tokens().textPrimary : this.tokens().textSecondary)
      .padding({ left: 6, right: 6, top: 3, bottom: 3 })
      .borderRadius(4)
      .backgroundColor(this.mode === value ? this.tokens().accentSoft : Color.Transparent)
      .onClick(() => {
        if (this.modeEnabled) this.onMode(value);
      })
  }

  @Builder
  SmallButton(label: string, primary: boolean, action: () => void) {
    Text(label)
      .fontSize(12)
      .fontColor(primary ? Color.White : this.tokens().textPrimary)
      .padding({ left: 10, right: 10, top: 5, bottom: 5 })
      .backgroundColor(primary ? this.tokens().accent : (this.dark ? '#22FFFFFF' : '#0F000000'))
      .borderRadius(5)
      .onClick(() => {
        action();
      })
  }
}
