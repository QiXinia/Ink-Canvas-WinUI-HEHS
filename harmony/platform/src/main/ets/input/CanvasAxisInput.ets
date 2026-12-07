import { InkController } from '@inkcanvas/ink';

export class CanvasAxisInput {
  private pinchScale: number = 1;

  apply(event: AxisEvent, ink: InkController): void {
    if (event.action === AxisAction.BEGIN || event.action === AxisAction.END || event.action === AxisAction.CANCEL) {
      this.pinchScale = 1;
    }
    if (event.action === AxisAction.END || event.action === AxisAction.CANCEL) return;
    if (event.hasAxis(AxisType.PINCH_AXIS)) {
      const scale = event.getPinchAxisScaleValue();
      if (Number.isFinite(scale) && scale > 0) {
        ink.adjustViewport(event.x, event.y, 0, 0, scale / this.pinchScale);
        this.pinchScale = scale;
      }
      return;
    }
    const horizontal = event.getHorizontalAxisValue();
    const vertical = event.getVerticalAxisValue();
    if (event.sourceTool === SourceTool.TOUCHPAD) {
      ink.adjustViewport(event.x, event.y, -horizontal, -vertical, 1);
    } else if (vertical !== 0) {
      ink.adjustViewport(event.x, event.y, 0, 0, Math.exp(Math.max(-0.28, Math.min(0.28, -vertical / 400))));
    }
  }
}
