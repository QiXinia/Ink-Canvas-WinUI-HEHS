import { InkController, PointerSample } from '@inkcanvas/ink';
import { penPressure } from './InputAdapter';

export class TouchInkHistory {
  private latest: Map<number, number> = new Map<number, number>();

  begin(sample: PointerSample): void {
    this.latest.set(sample.Id, sample.TimeMs);
  }

  end(pointerId: number): void {
    this.latest.delete(pointerId);
  }

  move(event: TouchEvent, sample: PointerSample, controller: InkController, offsetX: number, offsetY: number,
    width: number, height: number, usePressure: boolean): void {
    const previous = this.latest.get(sample.Id);
    if (previous !== undefined && sample.TimeMs >= previous && controller.liveStrokeFor(sample.Id) !== null) {
      this.applyHistoricalMoves(event, sample, controller, previous, offsetX, offsetY, width, height, usePressure);
    }
    if (previous !== undefined) this.latest.set(sample.Id, Math.max(previous, sample.TimeMs));
    controller.onPointerMove(sample);
  }

  private applyHistoricalMoves(event: TouchEvent, sample: PointerSample, controller: InkController,
    previous: number, offsetX: number, offsetY: number, width: number, height: number, usePressure: boolean): void {
    const points = event.getHistoricalPoints();
    if (points.length === 0) return;
    points.sort((a: HistoricalPoint, b: HistoricalPoint) => a.timestamp - b.timestamp);
    for (const point of points) {
      const touch = point.touchObject;
      const time = point.timestamp / 1000000;
      if (touch.id !== sample.Id || !Number.isFinite(time) || time <= previous || time >= sample.TimeMs) continue;
      if (!Number.isFinite(touch.x) || !Number.isFinite(touch.y) || (touch.x === 0 && touch.y === 0) ||
        touch.x < -1 || touch.y < -1 || touch.x > width + 1 || touch.y > height + 1) continue;
      const pressure = penPressure(usePressure, true, touch.pressure, point.force / 65535);
      controller.onPointerMove(new PointerSample(sample.Id, touch.x + offsetX, touch.y + offsetY,
        pressure.HasPressure ? pressure.Pressure : sample.Pressure, sample.ContactWidth, sample.ContactHeight, sample.Kind,
        time, false, false, sample.TiltX, sample.TiltY, pressure.HasPressure || sample.HasPressure));
      previous = time;
    }
  }
}
