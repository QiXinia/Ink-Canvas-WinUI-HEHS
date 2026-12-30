import { t } from '@inkcanvas/core';
import { panelBackground, ToolbarGlyph, WindowsGlyph } from '@inkcanvas/controls';
import { calculateClassroom, classroomDecimal, ClassroomScores } from './ClassroomMath';

@Component
export struct ClassroomPanel {
  @Prop dark: boolean = false;
  @Prop viewWidth: number = 400;
  @Prop viewHeight: number = 640;
  @Prop scoring: boolean = false;
  board: ClassroomScores = new ClassroomScores();
  onClose: () => void = () => {};
  onInsert: (text: string) => void = () => {};
  @State private scores: number[] = [];
  @State private labels: string[] = [];
  @State private canUndo: boolean = false;
  @State private editing: boolean = false;
  @State private expression: string = '';
  @State private answer: string = '';
  @State private invalid: boolean = false;
  private keypad: string[][] = [
    ['C', '(', ')', 'backspace'], ['7', '8', '9', '÷'], ['4', '5', '6', '×'],
    ['1', '2', '3', '−'], ['0', '.', '%', '+']
  ];

  aboutToAppear(): void {
    this.refresh();
  }

  private refresh(): void {
    this.scores = this.board.scores;
    this.labels = this.board.labels;
    this.canUndo = this.board.canUndo;
  }

  private titleFor(i: number): string {
    return this.labels[i] || t('app.classroom.team', i + 1);
  }

  private changeTeams(by: number): void {
    this.board.setTeams(this.scores.length + by);
    this.refresh();
  }

  private changePoints(i: number, by: number): void {
    this.board.add(i, by);
    this.refresh();
  }

  private press(key: string): void {
    this.invalid = false;
    if (key === '=') {
      const value = calculateClassroom(this.expression);
      this.invalid = value === null;
      this.answer = value !== null ? classroomDecimal(value) : '';
      return;
    }
    if (key === 'C') this.expression = '';
    else if (key === 'backspace') this.expression = this.expression.slice(0, -1);
    else {
      const start = this.answer.length === 0 ? this.expression :
        ('+−×÷%'.indexOf(key) >= 0 ? this.answer : '');
      if (start.length >= 128) { this.invalid = true; return; }
      this.expression = start + key;
    }
    this.answer = '';
  }

  private insert(): void {
    if (this.scoring) {
      const lines: string[] = [];
      for (let i = 0; i < this.scores.length; i++) {
        lines.push(this.titleFor(i) + '   ' + this.scores[i].toString());
      }
      this.onInsert(lines.join('\n'));
    } else if (this.answer) this.onInsert(this.expression + ' = ' + this.answer);
  }

  @Builder
  private Key(title: string, description: string, active: boolean, available: () => boolean, tap: () => void, glyph: number = 0) {
    Button({ type: ButtonType.Normal }) {
      if (glyph === 0) {
        Text(title).fontSize(18).textAlign(TextAlign.Center).fontColor(active || this.dark ? Color.White : '#FF16202D')
      } else {
        ToolbarGlyph({ codepoint: glyph, iconSize: 21, color: active || this.dark ? Color.White : '#FF16202D',
          symbol: glyph === WindowsGlyph.Add ? 'plus' : glyph === WindowsGlyph.Subtract ? 'minus' : 'delete_left' })
      }
    }.backgroundColor(active ? '#FF0067C0' : this.dark ? '#FF393E46' : '#FFF0F3F8')
      .padding({ left: 4, right: 4, top: 6, bottom: 6 }).layoutWeight(1).constraintSize({ minHeight: 48 })
      .borderRadius(9).opacity(available() ? 1 : 0.45).enabled(available()).focusable(available())
      .accessibilityText(description).onClick(tap)
  }

  @Builder
  private ScoreCard(i: number) {
    Row({ space: 8 }) {
      if (this.editing) {
        TextInput({ text: this.labels[i], placeholder: t('app.classroom.team', i + 1) })
          .layoutWeight(1).maxLength(32).height(48)
          .onChange((text: string) => { this.labels[i] = text; })
      } else {
        Text(this.labels[i] || t('app.classroom.team', i + 1)).fontSize(16).maxLines(3).layoutWeight(1.6)
          .textOverflow({ overflow: TextOverflow.Ellipsis }).fontColor(this.dark ? Color.White : Color.Black)
        this.Key('', this.titleFor(i) + ' ' + t('app.classroom.subtractPoint'), false,
          () => this.scores[i] > -9999, () => { this.changePoints(i, -1); }, WindowsGlyph.Subtract)
      }
      Text(this.scores[i].toString()).fontSize(27).minFontSize(17).maxFontSize(27).maxLines(1)
        .width(78).textAlign(TextAlign.Center).fontWeight(FontWeight.Medium)
        .fontColor(this.dark ? '#FF85CAFF' : '#FF0067C0')
      if (!this.editing) {
        this.Key('', this.titleFor(i) + ' ' + t('app.classroom.addPoint'), true,
          () => this.scores[i] < 9999, () => { this.changePoints(i, 1); }, WindowsGlyph.Add)
      }
    }.width('100%').padding({ top: 4, bottom: 4 })
  }

  @Builder
  private ScoreboardView() {
    Row({ space: 8 }) {
      if (!this.editing) {
        Text(t('app.classroom.teams')).fontSize(15).layoutWeight(1.5).fontColor(this.dark ? Color.White : Color.Black)
        this.Key('', t('app.classroom.teams') + ' −1', false, () => this.scores.length > 2,
          () => { this.changeTeams(-1); }, WindowsGlyph.Subtract)
        Text(this.scores.length.toString()).fontSize(18).fontColor(this.dark ? Color.White : Color.Black)
        this.Key('', t('app.classroom.teams') + ' +1', false, () => this.scores.length < 8,
          () => { this.changeTeams(1); }, WindowsGlyph.Add)
      }
      if (this.editing) {
        this.Key(t('board.common.confirm'), t('board.common.confirm'), true, () => true, () => {
          for (let i = 0; i < this.labels.length; i++) this.board.rename(i, this.labels[i]);
          this.refresh();
          this.editing = false;
        })
      } else {
        this.Key(t('dialogs.lottery.options'), t('dialogs.lottery.options'), false, () => true, () => { this.editing = true; })
      }
    }.width('100%')
    ForEach(this.scores, (points: number, i: number) => {
      this.ScoreCard(i)
    }, (points: number, i: number) => i.toString())
    if (!this.editing) {
      Row({ space: 8 }) {
        this.Key(t('board.toolbar.undo'), t('board.toolbar.undo'), false, () => this.canUndo, () => {
          this.board.undo();
          this.refresh();
        })
        this.Key(t('app.classroom.resetScores'), t('app.classroom.resetScores'), false, () => true, () => {
          this.board.reset();
          this.refresh();
        })
      }.width('100%')
    }
  }

  @Builder
  private CalculatorView() {
    TextInput({ text: this.expression, placeholder: '0' }).fontSize(22).height(54).maxLength(128)
      .direction(Direction.Ltr).textAlign(TextAlign.End).onChange((text: string) => {
        if (this.expression !== text) { this.expression = text; this.answer = ''; this.invalid = false; }
      }).onSubmit(() => { this.press('='); })
    Text(this.invalid ? t('app.classroom.invalidCalculation') : this.answer ? '= ' + this.answer : ' ')
      .fontSize(this.invalid ? 15 : 25).width('100%').textAlign(TextAlign.End)
      .wordBreak(WordBreak.BREAK_ALL).fontColor(this.invalid ? this.dark ? '#FFFFB4AB' : '#FFB42318' :
        this.dark ? '#FF85CAFF' : '#FF0067C0')
    ForEach(this.keypad, (row: string[]) => {
      Row({ space: 6 }) {
        ForEach(row, (key: string) => {
          if (key === 'backspace') {
            this.Key('', t('dialogs.common.delete'), false, () => this.expression.length > 0,
              () => { this.press(key); }, WindowsGlyph.Backspace)
          } else {
            this.Key(key, key === 'C' ? t('floatingBar.clear.label') : key, false, () => true, () => { this.press(key); })
          }
        }, (key: string) => key)
      }.width('100%').direction(Direction.Ltr)
    }, (row: string[]) => row[0])
    Row() {
      this.Key('=', '=', true, () => this.expression.length > 0, () => { this.press('='); })
    }.width('100%')
  }

  build() {
    Stack({ alignContent: Alignment.Center }) {
      Row().width('100%').height('100%').backgroundColor('#36000000').hitTestBehavior(HitTestMode.Block)
      Column({ space: 8 }) {
        Row({ space: 8 }) {
          Text(this.scoring ? t('app.classroom.scoreboard') : t('app.classroom.calculator')).fontSize(20)
            .layoutWeight(1).fontWeight(FontWeight.Medium).fontColor(this.dark ? Color.White : Color.Black)
          Text(t('dialogs.common.close')).fontSize(15).height(48).constraintSize({ minWidth: 48 })
            .fontColor(this.dark ? '#FF85CAFF' : '#FF0067C0').focusable(true).onClick(this.onClose)
        }.width('100%')
        Scroll() {
          Column({ space: 7 }) {
            if (this.scoring) {
              this.ScoreboardView()
            } else {
              this.CalculatorView()
            }
            if (!this.editing && (this.scoring || (this.answer && !this.invalid))) {
              Row() {
                this.Key(t('app.construction.insertBoard'), t('app.construction.insertBoard'), false, () => true,
                  () => { this.insert(); })
              }.width('100%')
            }
          }.width('100%')
        }.width('100%').constraintSize({ maxHeight: Math.max(80, this.viewHeight - 104) })
      }
      .width(Math.max(220, Math.min(this.scoring ? 560 : 420, this.viewWidth - 16)))
      .padding({ top: 4, bottom: 14, left: 14, right: 14 }).borderRadius(16)
      .backgroundColor(panelBackground(this.dark, false))
    }.width('100%').height('100%')
  }
}
