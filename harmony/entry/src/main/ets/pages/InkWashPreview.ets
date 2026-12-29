// @parity src/InkCanvas.App/Views/SettingsWindow.Categories.cs
import { InkColor, InkStroke, StrokeAttributes, TaperKind, t } from '@inkcanvas/core';
import { sceneCommandForStroke } from '@inkcanvas/ink';
import { CanvasInkRenderer } from '@inkcanvas/platform';

@Component
export struct InkWashPreview {
  @Prop @Watch('draw') brushWidth: number = 30;
  @Prop @Watch('draw') dryness: number = 0.42;
  @Prop @Watch('draw') angle: number = 44;
  @Prop @Watch('draw') flatness: number = 0.44;
  @Prop @Watch('draw') dark: boolean = false;
  @Prop @Watch('draw') packedColor: number = 0xFF151821;
  private context: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private ready: boolean = false;

  private draw(): void {
    if (!this.ready || this.context.width <= 0 || this.context.height <= 0) return;
    const w = this.context.width;
    const h = this.context.height;
    this.context.clearRect(0, 0, w, h);
    const pen = new StrokeAttributes();
    pen.Color = InkColor.fromPackedArgb(this.packedColor);
    const luminance = ((this.packedColor >>> 16) & 255) * 0.2126 + ((this.packedColor >>> 8) & 255) * 0.7152 +
      (this.packedColor & 255) * 0.0722;
    this.context.fillStyle = luminance > 144 ? '#252A33' : '#FDFCF9';
    this.context.fillRect(0, 0, w, h);
    pen.TaperKind = TaperKind.InkWash;
    pen.BaseWidth = this.brushWidth;
    const stroke = new InkStroke(pen);
    stroke.InkWash = { Dryness: this.dryness, Angle: this.angle, Flatness: this.flatness };
    stroke.InkWashSeed = 2317;
    const margin = Math.min(w / 4, Math.max(22, this.brushWidth * 0.45));
    for (let i = 0; i <= 96; i++) {
      const u = i / 96;
      const y = h * (0.5 + Math.sin(2.5 * Math.PI * u) * 0.2);
      stroke.addPoint(margin + (w - margin * 2) * u, y, 0.5, i * 6);
    }
    stroke.complete();
    CanvasInkRenderer.drawCommands(this.context, [sceneCommandForStroke(stroke)]);
  }

  build() {
    Canvas(this.context)
      .width('100%').height(Math.max(112, this.brushWidth * 1.6))
      .backgroundColor(this.dark ? '#FF252A33' : '#FFFDFCF9').borderRadius(8)
      .accessibilityText(t('settings.writing.inkWashPreview.title'))
      .onReady(() => { this.ready = true; this.draw(); })
      .onAreaChange(() => this.draw())
  }
}
