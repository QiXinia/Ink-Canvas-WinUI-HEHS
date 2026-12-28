import { InkStroke, PressureCurve, StrokePathMode, t } from '@inkcanvas/core';
import { penDynamicsPreviewStroke } from './PenPreview';
import type { PenDynamicsPreviewOptions } from './PenPreview';
import { themeTokens } from './ThemeTokens';

@Component
export struct PenDynamicsPreview {
  @Prop @Watch('draw') dark: boolean = false;
  @Prop @Watch('draw') options: PenDynamicsPreviewOptions = {
    style: 0, width: 5, nib: 0, path: StrokePathMode.Simple, curve: PressureCurve.Linear, minimum: 0,
    maximum: 1, sensitivity: 1, hardware: true, tilt: true
  };
  paint: (ctx: CanvasRenderingContext2D, stroke: InkStroke) => void = () => {};
  private context: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private ready: boolean = false;

  private draw(): void {
    const ctx = this.context;
    if (!this.ready || ctx.width <= 0 || ctx.height <= 0) return;
    ctx.clearRect(0, 0, ctx.width, ctx.height);
    const width = Math.min(ctx.width, 520);
    ctx.save();
    ctx.translate((ctx.width - width) * 0.5, 0);
    ctx.beginPath();
    ctx.moveTo(10, ctx.height / 2);
    ctx.lineTo(width - 10, ctx.height / 2);
    ctx.strokeStyle = themeTokens(this.dark).stroke;
    ctx.lineWidth = 1;
    ctx.stroke();
    this.paint(ctx, penDynamicsPreviewStroke(this.options, this.dark ? 0xFF91C5FF : 0xFF0F5289, width, ctx.height));
    ctx.restore();
  }

  build() {
    Canvas(this.context).width('100%').height(74).borderRadius(8)
      .backgroundColor(themeTokens(this.dark).surface)
      .onReady(() => { this.ready = true; this.draw(); }).onSizeChange(() => this.draw())
      .hitTestBehavior(HitTestMode.None).accessibilityText(t('settings.writing.preview.title'))
  }
}

@Component
export struct WritingChoices {
  @Prop dark: boolean = false;
  @Prop label: string = '';
  @Prop labels: string[] = [];
  @Prop active: number = 0;
  @Prop columns: number = 3;
  @Prop compactHorizontal: boolean = false;
  onPick: (index: number) => void = () => {};

  private rows(): number[] {
    const rows: number[] = [];
    for (let i = 0; i < this.labels.length; i += this.columns) rows.push(i);
    return rows;
  }

  private order(start: number): number[] {
    const row: number[] = [];
    for (let i = start; i < Math.min(this.labels.length, start + this.columns); i++) row.push(i);
    return row;
  }

  @Builder
  private Option(index: number, compact: boolean = false) {
    Button({ type: ButtonType.Normal }) {
      Text(this.labels[index]).width('100%').fontSize(compact ? 12 : 13).maxLines(compact ? 2 : 3).textAlign(TextAlign.Center)
        .textOverflow({ overflow: TextOverflow.Ellipsis })
        .fontColor(this.active === index ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
    }.layoutWeight(compact ? 0 : 1).width(compact ? Math.max(98, Math.min(154, this.labels[index].length * 6 + 18)) : undefined)
      .constraintSize({ minHeight: compact ? 44 : 46 }).padding({ left: 5, right: 5, top: compact ? 3 : 6, bottom: compact ? 3 : 6 })
      .border({ width: 1, color: this.active === index ? themeTokens(this.dark).accent : themeTokens(this.dark).stroke })
      .borderRadius(8).backgroundColor(this.active === index ? themeTokens(this.dark).accentSoft : Color.Transparent)
      .accessibilityText(this.labels[index]).accessibilitySelected(this.active === index).bindTips(this.labels[index])
      .onClick(() => this.onPick(index))
  }

  build() {
    Column({ space: 6 }) {
      if (this.label.length > 0) {
        Text(this.label).fontSize(14).width('100%').fontColor(themeTokens(this.dark).textPrimary)
      }
      if (this.compactHorizontal) {
        Scroll() {
          Row({ space: 4 }) {
            ForEach(this.labels, (_label: string, index: number) => this.Option(index, true),
              (label: string, index: number) => index.toString() + ':' + label)
          }
        }.width('100%').height(44).align(Alignment.Start).scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Auto)
      } else {
        ForEach(this.rows(), (start: number) => {
          Row({ space: 6 }) {
            ForEach(this.order(start), (index: number) => this.Option(index), (index: number) => String(index))
          }.width('100%')
        }, (start: number) => this.columns + ':' + start)
      }
    }.width('100%').padding(this.compactHorizontal ? 4 : 10).borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
  }
}
