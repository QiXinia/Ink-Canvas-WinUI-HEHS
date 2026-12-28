import { LengthMetricsUnit } from '@kit.ArkUI';
import { InkPoint } from '@inkcanvas/core';

export class ConstructionLabels {
  private context: OffscreenCanvasRenderingContext2D = new OffscreenCanvas(256, 24, LengthMetricsUnit.PX).getContext('2d');

  contours(label: string, left: number, top: number, scale: number): InkPoint[][] {
    const ctx = this.context;
    const text = Array.from(label).slice(0, 16).join('');
    ctx.clearRect(0, 0, 256, 24);
    ctx.font = 'bold 15px sans-serif';
    ctx.textBaseline = 'top';
    ctx.fillStyle = '#FFFFFF';
    ctx.fillText(text, 0, 1, 255);
    const width = Math.max(1, Math.min(256, Math.ceil(ctx.measureText(text).width) + 2));
    const pixels = ctx.getImageData(0, 0, width, 24).data;
    const result: InkPoint[][] = [];
    for (let row = 0; row < 24; row++) {
      let start = -1;
      for (let column = 0; column <= width; column++) {
        const opaque = column < width && pixels[(row * width + column) * 4 + 3] >= 96;
        if (opaque && start < 0) start = column;
        if (!opaque && start >= 0) {
          const x = left + start * scale;
          const end = left + column * scale;
          const y = top + row * scale;
          result.push([new InkPoint(x, y, 0.5, 1), new InkPoint(end, y, 0.5, 1),
            new InkPoint(end, y + scale, 0.5, 1), new InkPoint(x, y + scale, 0.5, 1)]);
          start = -1;
        }
      }
    }
    return result;
  }
}
