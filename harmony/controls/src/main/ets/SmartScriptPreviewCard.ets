import { InkStroke, Rect, SmartScriptMode, t } from '@inkcanvas/core';
import { handwritingSample } from './HandwritingSample';
import { SmartScriptPreviewModel, handwritingPreviewPlacement } from './SmartScriptPreview';
import type { SmartScriptPreviewOptions } from './SmartScriptPreview';
import { themeTokens } from './ThemeTokens';

@Component
export struct SmartScriptPreviewCard {
  @Prop @Watch('draw') dark: boolean = false;
  @Prop previewHeight: number = 142;
  @Prop @Watch('draw') options: SmartScriptPreviewOptions = {
    mode: SmartScriptMode.Off, characterSpacing: 1, lineSpacing: 1, straighten: true, align: true, optimizeCjk: true
  };
  paint: (context: CanvasRenderingContext2D, stroke: InkStroke) => void = () => {};
  private context: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private ready: boolean = false;
  private model: SmartScriptPreviewModel | null = null;
  private modelDark: boolean = false;

  private drawPane(offset: number, width: number, strokes: InkStroke[], bounds: Rect): void {
    const context = this.context;
    const placement = handwritingPreviewPlacement(bounds, width, context.height);
    if (placement.scale <= 0) return;
    context.save();
    context.translate(offset + placement.x, placement.y);
    context.scale(placement.scale, placement.scale);
    for (const stroke of strokes) this.paint(context, stroke);
    context.restore();
  }

  private draw(): void {
    const context = this.context;
    if (!this.ready || context.width <= 40 || context.height <= 12) return;
    context.clearRect(0, 0, context.width, context.height);
    if (this.model === null || this.modelDark !== this.dark) {
      this.modelDark = this.dark;
      this.model = new SmartScriptPreviewModel(handwritingSample(), this.dark ? 0xFFE7F1FF : 0xFF16263B);
    }
    const sample = this.model.evaluate(this.options);
    if (sample.originalBounds.isEmpty()) return;
    const width = (context.width - 8) / 2;
    context.fillStyle = themeTokens(this.dark).surface;
    context.fillRect(0, 0, width, context.height);
    context.fillRect(width + 8, 0, width, context.height);
    this.drawPane(0, width, sample.original, sample.originalBounds);
    this.drawPane(width + 8, width, sample.refined, sample.refinedBounds);
  }

  build() {
    Column({ space: 6 }) {
      Row({ space: 8 }) {
        Text(t('app.smartScript.original')).fontSize(13).maxLines(2).textAlign(TextAlign.Center)
          .layoutWeight(1).fontColor(themeTokens(this.dark).textSecondary)
        Text(t('app.smartScript.preview')).fontSize(13).maxLines(2).textAlign(TextAlign.Center)
          .layoutWeight(1).fontColor(themeTokens(this.dark).textSecondary)
      }.width('100%')
      Canvas(this.context).width('100%').height(this.previewHeight).borderRadius(7).clip(true)
        .onReady(() => { this.ready = true; this.draw(); }).onSizeChange(() => this.draw())
        .hitTestBehavior(HitTestMode.None).accessibilityLevel('no')
    }.width('100%').padding(9).borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
  }
}
