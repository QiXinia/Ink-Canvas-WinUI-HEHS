// @parity src/InkCanvas.App/Views/LotteryWindow.cs
import { t } from '@inkcanvas/core';
import { panelBackground, panelBlurStyle, panelTransition, sharedId, ToolbarGlyph, WindowsGlyph } from '@inkcanvas/controls';

/** Keep the last draw and the editable roster independent of this resizable view. */
@Component
export struct LotteryPanel {
  @Prop dark: boolean = false;
  @Prop blurEnabled: boolean = false;
  @Prop reduced: boolean = false;
  @Prop viewWidth: number = 400;
  @Prop viewHeight: number = 640;
  @Link names: string;
  @Link replacements: string;
  @Link count: number;
  @Link single: boolean;
  @Prop noRepeat: boolean = false;
  @Prop busy: boolean = false;
  @Prop groups: string[] = [];
  @Prop result: string = '';
  @Prop remaining: number = -1;
  @State private editingRules: boolean = false;
  onToggle: () => void = () => {};
  onImport: () => void = () => {};
  onDraw: () => void = () => {};
  onReset: () => void = () => {};
  onEdit: () => void = () => {};
  onRosterEdited: () => void = () => {};
  onClose: () => void = () => {};

  @Builder
  private Action(label: () => string, accented: () => boolean, run: () => void, enabled: () => boolean = () => true) {
    Button({ type: ButtonType.Normal }) {
      Text(label()).fontSize(14).textAlign(TextAlign.Center)
        .fontColor(accented() ? Color.White : this.dark ? '#FFECF2F8' : '#FF16202D')
    }.backgroundColor(accented() ? '#FF0067C0' : this.dark ? '#FF393E46' : '#FFF0F3F8')
      .padding({ top: 8, bottom: 8, left: 6, right: 6 }).borderRadius(9)
      .layoutWeight(1).constraintSize({ minHeight: 46 })
      .accessibilityText(label()).focusable(enabled()).enabled(enabled()).onClick(run)
  }

  @Builder
  private Options() {
    TextArea({ text: this.names, placeholder: t('app.lottery.namesPlaceholder') })
      .width('100%').height(this.viewHeight < 420 ? 76 : 112)
      .onChange((value: string) => {
        if (value !== this.names) { this.names = value; this.onRosterEdited(); }
      })
    if (this.editingRules) {
      TextArea({ text: this.replacements, placeholder: t('app.lottery.replacePlaceholder') })
        .width('100%').height(80)
        .onChange((value: string) => {
          if (value !== this.replacements) { this.replacements = value; this.onRosterEdited(); }
        })
    }
    Row({ space: 6 }) {
      Text(t('dialogs.lottery.countTitle')).fontSize(14).layoutWeight(1)
        .fontColor(this.dark ? Color.White : Color.Black)
      Button({ type: ButtonType.Normal }) {
        ToolbarGlyph({ codepoint: WindowsGlyph.Subtract, symbol: 'minus', iconSize: 20,
          color: this.dark ? '#FF85CAFF' : '#FF0067C0' })
      }.width(46).height(46).padding(0).borderRadius(8).backgroundColor(Color.Transparent)
        .accessibilityText(t('dialogs.lottery.decrease')).focusable(true)
        .onClick(() => { this.count = Math.max(1, this.count - 1); })
      Text(this.count.toString()).fontSize(18).fontColor(this.dark ? Color.White : Color.Black)
      Button({ type: ButtonType.Normal }) {
        ToolbarGlyph({ codepoint: WindowsGlyph.Add, symbol: 'plus', iconSize: 20,
          color: this.dark ? '#FF85CAFF' : '#FF0067C0' })
      }.width(46).height(46).padding(0).borderRadius(8).backgroundColor(Color.Transparent)
        .accessibilityText(t('dialogs.lottery.increase')).focusable(true)
        .onClick(() => { this.count = Math.min(99, this.count + 1); })
    }.width('100%')
    Row({ space: 8 }) {
      this.Action(() => this.noRepeat ? t('app.lottery.noRepeatOn') : t('app.lottery.noRepeatOff'), () => this.noRepeat, this.onToggle)
      this.Action(() => this.single ? t('app.lottery.singleOn') : t('app.lottery.singleOff'), () => this.single,
        () => { this.single = !this.single; })
    }.width('100%')
    Row({ space: 8 }) {
      this.Action(() => this.editingRules ? t('app.lottery.hideReplacements') : t('app.lottery.replacements'),
        () => this.editingRules, () => { this.editingRules = !this.editingRules; })
      this.Action(() => t('dialogs.lottery.importAccessible'), () => false, this.onImport)
    }.width('100%')
  }

  build() {
    Stack({ alignContent: Alignment.Center }) {
      Row().width('100%').height('100%').hitTestBehavior(HitTestMode.Block)
      Column({ space: 8 }) {
        Row({ space: 8 }) {
          Text(t('app.lottery.title')).fontSize(20).fontWeight(FontWeight.Medium).layoutWeight(1)
            .fontColor(this.dark ? Color.White : Color.Black)
          Text(t('dialogs.common.close')).fontSize(15).height(48).constraintSize({ minWidth: 48 })
            .fontColor(this.dark ? '#FF85CAFF' : '#FF0067C0').focusable(true).onClick(this.onClose)
        }.width('100%')
        Scroll() {
          Column({ space: 8 }) {
            if (this.groups.length === 0 && !this.busy) {
              this.Options()
            }
            if (this.groups.length > 0) {
              ForEach(this.groups, (group: string, index: number) => {
                Text(group).fontSize(this.groups.length > 1 ? 22 : 32)
                  .fontColor(this.dark ? '#FF85CAFF' : '#FF0067C0').textAlign(TextAlign.Center)
                  .wordBreak(WordBreak.BREAK_ALL)
              }, (group: string, index: number) => index.toString() + ':' + group)
            } else if (this.result.length > 0) {
              Text(this.result).fontSize(this.busy ? 30 : 17)
                .fontColor(this.dark ? '#FF85CAFF' : '#FF0067C0').textAlign(TextAlign.Center)
            }
            if (this.noRepeat && this.remaining > 0 && !this.busy) {
              Row({ space: 8 }) {
                Text(t('dialogs.lottery.remaining', this.remaining)).fontSize(14).layoutWeight(1)
                  .fontColor(this.dark ? Color.White : Color.Black)
                this.Action(() => t('dialogs.lottery.resetRound'), () => false, this.onReset)
              }.width('100%')
            }
          }.width('100%')
        }
        .width('100%').constraintSize({ maxHeight: Math.max(54, this.viewHeight - 176) })
        Row({ space: 8 }) {
          if (this.groups.length > 0) {
            this.Action(() => t('dialogs.lottery.options'), () => false, this.onEdit)
          }
          if (this.noRepeat && this.remaining === 0 && !this.busy) {
            this.Action(() => t('dialogs.lottery.resetRound'), () => true, this.onReset)
          } else {
            this.Action(() => this.busy ? t('app.lottery.rolling') : this.groups.length > 0 ?
              t('app.lottery.drawAgain') : t('app.lottery.draw'), () => !this.busy, this.onDraw, () => !this.busy)
          }
        }.width('100%')
      }
      .width(Math.max(240, Math.min(480, this.viewWidth - 16))).padding({ left: 14, right: 14, bottom: 14, top: 4 })
      .backgroundColor(panelBackground(this.dark, this.blurEnabled))
      .backgroundBlurStyle(panelBlurStyle(this.blurEnabled))
      .borderRadius(16).geometryTransition(sharedId('lottery', this.reduced))
      .transition(panelTransition(this.reduced))
    }.width('100%').height('100%')
  }
}
