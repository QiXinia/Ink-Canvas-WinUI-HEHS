import { FORMULA_MAX_LENGTH, FormulaLayout, layoutFormula, formulaPreview } from '@inkcanvas/core';
import { formulaOutline, paintFormula } from './FormulaPainter';

// The board, editor preview and assistant all paint the same baseline-relative
// layout. Keep large imported object frames from allocating oversized canvases.
@Component
export struct FormulaView {
  @Prop @Watch('changeSource') latex: string = '';
  @Prop @Watch('draw') ink: string = '#FF202020';
  @Prop @Watch('draw') paper: string = '';
  @Prop @Watch('draw') fontSize: number = 24;
  @State private layout: FormulaLayout = layoutFormula('');
  private canvas: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private ready: boolean = false;

  aboutToAppear(): void { this.changeSource(); }

  private changeSource(): void {
    this.layout = layoutFormula(this.latex);
    if (this.layout.Mode !== 'layout') this.ready = false;
    this.draw();
  }

  private draw(): void {
    if (this.ready) paintFormula(this.canvas, this.layout, this.ink, this.fontSize, formulaOutline(this.ink, this.paper));
  }

  build() {
    Stack() {
      if (this.layout.Mode === 'layout') {
        Canvas(this.canvas).width('100%').height('100%').constraintSize({ maxWidth: 1536, maxHeight: 768 })
          .onReady(() => { this.ready = true; this.draw(); }).onAreaChange(() => this.draw())
      } else {
        Text(formulaPreview(this.latex)).fontSize(this.fontSize).fontColor(this.ink).maxLines(5)
          .backgroundColor(formulaOutline(this.ink, this.paper) || Color.Transparent)
          .wordBreak(WordBreak.BREAK_ALL).textOverflow({ overflow: TextOverflow.Ellipsis })
      }
    }.width('100%').height('100%').clip(true)
      .accessibilityText(formulaPreview(this.layout.Plain, FORMULA_MAX_LENGTH))
  }
}
