import { t } from '@inkcanvas/core';

export function selectionToolLabel(active: boolean, lasso: boolean, label: string): string {
  return active ? t(lasso ? 'controls.selectionPalette.lasso' : 'controls.selectionPalette.rectangle') : label;
}

@Component
export struct SelectionRegionIcon {
  @Prop @Watch('paint') color: string = '#FF000000';
  @Prop @Watch('paint') iconSize: number = 24;
  private canvas: CanvasRenderingContext2D = new CanvasRenderingContext2D(new RenderingContextSettings(true));
  private ready: boolean = false;

  private paint(): void {
    if (!this.ready) return;
    const ctx = this.canvas;
    ctx.clearRect(0, 0, this.iconSize, this.iconSize);
    ctx.save();
    ctx.scale(this.iconSize / 24, this.iconSize / 24);
    // Center the actual cubic bounds of the Windows SelectionPalette path in logical coordinates.
    ctx.translate(12 - 14.8888 * 0.8, 12 - 13.5816 * 0.8);
    ctx.scale(0.8, 0.8);
    ctx.strokeStyle = this.color;
    ctx.lineWidth = 1.5;
    ctx.lineCap = 'round';
    ctx.setLineDash([3, 1.5]);
    ctx.beginPath();
    ctx.moveTo(5, 22);
    ctx.bezierCurveTo(24, 31, 34, 8, 19, 4);
    ctx.bezierCurveTo(2, -1, -1, 16, 10, 22);
    ctx.bezierCurveTo(15, 25, 20, 20, 15, 17);
    ctx.stroke();
    ctx.restore();
  }

  build() {
    Canvas(this.canvas).width(this.iconSize).height(this.iconSize).hitTestBehavior(HitTestMode.None)
      .onReady(() => { this.ready = true; this.paint(); })
  }
}
