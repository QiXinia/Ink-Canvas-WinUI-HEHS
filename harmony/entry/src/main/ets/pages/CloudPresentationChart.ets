import { themeTokens } from '@inkcanvas/controls';
import { presentationChartRange } from './CloudPresentationViewport';
import type { LabChannel, LabFrame } from './LabBridgeProtocol';

const LIGHT: string[] = ['#005DAD', '#A12850', '#007F64', '#A14F00', '#6736A8', '#006F83'];
const DARK: string[] = ['#8AC3FF', '#FF9EB3', '#67D8B6', '#FFC077', '#DAB5FF', '#6CD9EF'];

@Component
export struct CloudPresentationChart {
  @Prop @Watch('draw') frame: LabFrame | null = null;
  @Prop @Watch('draw') dark: boolean = false;
  @Prop @Watch('draw') chartZoom: number = 1;
  @Prop @Watch('draw') focus: number = 0.5;
  @State @Watch('draw') private selected: number = 0;
  private context: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private ready: boolean = false;

  private seriesColor(index: number): string { return (this.dark ? DARK : LIGHT)[index]; }

  private tick(value: number): string {
    const magnitude = Math.abs(value);
    return magnitude > 1e5 || (magnitude > 0 && magnitude < 1e-3) ? value.toExponential(1) : String(Number(value.toPrecision(5)));
  }

  private draw(): void {
    const frame = this.frame;
    const ctx = this.context;
    if (!this.ready || ctx.width < 64 || ctx.height < 40) return;
    ctx.clearRect(0, 0, ctx.width, ctx.height);
    if (frame === null) return;
    const range = presentationChartRange(frame, this.selected, this.chartZoom, this.focus);
    const left = ctx.width < 360 ? 53 : 63;
    const top = 14;
    const width = Math.max(1, ctx.width - left - 15);
    const height = Math.max(1, ctx.height - top - 35);
    const fx = (value: number): number => left + (value - range.left) / (range.right - range.left) * width;
    const fy = (value: number): number => top + (range.top - value) / (range.top - range.bottom) * height;
    ctx.strokeStyle = themeTokens(this.dark).stroke;
    ctx.fillStyle = themeTokens(this.dark).textSecondary;
    ctx.lineWidth = 1;
    ctx.font = '11px sans-serif';
    ctx.beginPath();
    const horizontalTicks = ctx.width < 380 ? 2 : 4;
    const verticalTicks = ctx.height < 155 ? 2 : 4;
    for (let i = 0; i <= horizontalTicks; i++) {
      const x = left + width * i / horizontalTicks;
      ctx.moveTo(x, top);
      ctx.lineTo(x, top + height);
      ctx.textAlign = 'center';
      ctx.textBaseline = 'top';
      ctx.fillText(this.tick(range.left + (range.right - range.left) * i / horizontalTicks), x, top + height + 3, 60);
    }
    for (let i = 0; i <= verticalTicks; i++) {
      const y = top + height * i / verticalTicks;
      ctx.moveTo(left, y);
      ctx.lineTo(left + width, y);
      ctx.textAlign = 'right';
      ctx.textBaseline = 'middle';
      ctx.fillText(this.tick(range.top - (range.top - range.bottom) * i / verticalTicks), left - 5, y, left - 8);
    }
    ctx.stroke();
    ctx.textAlign = 'center';
    ctx.textBaseline = 'bottom';
    ctx.fillText(frame.xName + (frame.xUnit ? ' (' + frame.xUnit + ')' : ''), left + width * 0.5, ctx.height - 2, width);
    ctx.save();
    ctx.beginPath();
    ctx.rect(left, top, width, height);
    ctx.clip();
    for (const index of range.channels) {
      const data = frame.channels[index].values;
      ctx.strokeStyle = this.seriesColor(index);
      ctx.fillStyle = this.seriesColor(index);
      ctx.globalAlpha = index === this.selected ? 1 : 0.72;
      ctx.lineWidth = index === this.selected ? 2.3 : 1.5;
      ctx.beginPath();
      if (data.length === 1) {
        ctx.arc(fx(frame.x[0]), fy(data[0]), 3, 0, Math.PI * 2);
        ctx.fill();
      } else {
        ctx.moveTo(fx(frame.x[0]), fy(data[0]));
        for (let i = 1; i < data.length; i++) ctx.lineTo(fx(frame.x[i]), fy(data[i]));
        ctx.stroke();
      }
    }
    ctx.restore();
  }

  build() {
    Column({ space: 4 }) {
      if (this.frame !== null) {
        Scroll() {
          Row({ space: 5 }) {
            ForEach(this.frame.channels, (channel: LabChannel, index: number) => {
              Button({ type: ButtonType.Normal }) {
                Row({ space: 6 }) {
                  Row().width(8).height(8).borderRadius(4).backgroundColor(this.seriesColor(index))
                  Text(channel.name + (channel.unit ? ' · ' + channel.unit : '')).fontSize(13)
                    .fontColor(themeTokens(this.dark).textPrimary).maxLines(1)
                }
              }.height(44).padding({ left: 10, right: 10 }).borderRadius(8)
                .backgroundColor(this.selected === index ? themeTokens(this.dark).accentSoft : themeTokens(this.dark).surfaceAlt)
                .accessibilitySelected(this.selected === index).onClick(() => { this.selected = index; })
            }, (channel: LabChannel, index: number) => index + ':' + channel.name + ':' + channel.unit)
          }
        }.width('100%').height(44).scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Auto).align(Alignment.Start)
      }
      Canvas(this.context).width('100%').layoutWeight(1)
        .accessibilityText(this.frame?.title ?? '')
        .onReady(() => { this.ready = true; this.draw(); }).onSizeChange(() => this.draw())
    }.width('100%').height('100%')
  }
}
