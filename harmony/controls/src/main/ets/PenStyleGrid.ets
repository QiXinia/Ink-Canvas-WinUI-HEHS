import { InkStroke, PEN_STYLE_KEYS, t } from '@inkcanvas/core';
import { penPreviewStroke } from './PenPreview';
import { themeTokens } from './ThemeTokens';

@Component
export struct InkStrokeSample {
  @Prop @Watch('draw') styleIndex: number = 0;
  @Prop @Watch('draw') colorValue: number = 0xFF000000;
  @Prop @Watch('draw') thickness: number = 3;
  @Prop @Watch('draw') nib: number = 0;
  @Prop @Watch('draw') marker: boolean = false;
  @Prop @Watch('draw') alphaValue: number = 140;
  @Prop @Watch('draw') dark: boolean = false;
  @Prop icon: boolean = false;
  paint: (ctx: CanvasRenderingContext2D, stroke: InkStroke) => void = () => {};
  private context: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private ready: boolean = false;

  private draw(): void {
    const ctx = this.context;
    if (!this.ready || ctx.width < 1 || ctx.height < 1) return;
    ctx.clearRect(0, 0, ctx.width, ctx.height);
    ctx.save();
    if (this.icon) {
      const scale = Math.min(ctx.width / 96, ctx.height / 32);
      ctx.translate((ctx.width - 96 * scale) / 2, (ctx.height - 32 * scale) / 2);
      ctx.scale(scale, scale);
      this.paint(ctx, penPreviewStroke(this.styleIndex, this.colorValue, true, 96, 32));
    } else {
      const size = 12;
      const luminance = ((this.colorValue >>> 16) & 255) * 0.2126 + ((this.colorValue >>> 8) & 255) * 0.7152 +
        (this.colorValue & 255) * 0.0722;
      const darkPaper = luminance > 144;
      ctx.fillStyle = darkPaper ? '#393F49' : '#E8EDF5';
      ctx.fillRect(0, 0, ctx.width, ctx.height);
      ctx.fillStyle = darkPaper ? '#48505D' : '#D2DBE9';
      for (let row = 0; row * size < ctx.height; row++) {
        for (let col = row % 2; col * size < ctx.width; col += 2) {
          ctx.fillRect(col * size, row * size, size, size);
        }
      }
      const scale = Math.min(1, ctx.height / (this.thickness * 1.5 + 10));
      ctx.scale(scale, scale);
      this.paint(ctx, penPreviewStroke(this.styleIndex, this.colorValue, false, ctx.width / scale,
        ctx.height / scale, this.thickness, this.nib, this.marker, this.alphaValue));
    }
    ctx.restore();
  }

  build() {
    Canvas(this.context)
      .width('100%').height(this.icon ? 23 : this.marker ? 88 : 60).borderRadius(this.icon ? 0 : 6)
      .onReady(() => { this.ready = true; this.draw(); }).onSizeChange(() => this.draw())
      .hitTestBehavior(HitTestMode.None)
      .accessibilityLevel(this.icon ? 'no' : 'yes')
      .accessibilityText(this.icon ? '' : t('controls.penStrokePreview.name'))
  }
}

@Component
export struct PenStyleGrid {
  @Prop current: number = 0;
  @Prop dark: boolean = false;
  @Prop ordinaryOnly: boolean = false;
  paint: (ctx: CanvasRenderingContext2D, stroke: InkStroke) => void = () => {};
  choose: (style: number) => void = () => {};

  @Builder
  private Style(index: number) {
    Button({ type: ButtonType.Normal }) {
      Column({ space: 1 }) {
        InkStrokeSample({ icon: true, styleIndex: index, paint: this.paint,
          colorValue: this.current === index ? 0xFFFFFFFF : this.dark ? 0xFFF3F5F8 : 0xFF1C2026 })
        Text(t(PEN_STYLE_KEYS[index])).maxLines(2).fontSize(11).minFontSize(9).maxFontSize(11)
          .constraintSize({ maxHeight: 24 }).textAlign(TextAlign.Center)
          .textOverflow({ overflow: TextOverflow.Ellipsis })
          .fontColor(this.current === index ? Color.White : themeTokens(this.dark).textPrimary)
      }.width('100%').justifyContent(FlexAlign.Center)
    }.layoutWeight(1).height(54).padding({ left: 3, right: 3 }).borderRadius(6)
      .border({ width: 0.8, radius: 6, color: this.current === index ? '#FF0067C0' : themeTokens(this.dark).stroke })
      .backgroundColor(this.current === index ? '#FF0067C0' : themeTokens(this.dark).surfaceAlt)
      .accessibilityText(t(PEN_STYLE_KEYS[index])).bindTips(t('controls.penStylePicker.desc' + index))
      .onClick(() => this.choose(index))
  }

  build() {
    Column({ space: 5 }) {
      Row({ space: 5 }) {
        this.Style(0)
        this.Style(1)
        this.Style(2)
        this.Style(3)
      }.width('100%')
      Row({ space: 5 }) {
        this.Style(4)
        this.Style(5)
        this.Style(6)
        if (!this.ordinaryOnly) this.Style(7)
        else Row().layoutWeight(1)
      }.width('100%')
    }.width('100%')
  }
}
