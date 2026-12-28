// @parity src/InkCanvas.Core/Ink/HardwarePressureProfile.cs
import { InkPoint } from './InkPoint';
import { PressureCalibration, PressureCurve, evaluatePressureCurve } from './PressureCurve';
import { TaperKind } from './StrokeAttributes';

// One profile per stroke, active from the first valid stylus pressure packet.
// Missing packets retain the last pressure. The filter only writes the latest sample.
export class HardwarePressureProfile {
  private readonly soft: boolean;
  private readonly minimum: number;
  private readonly maximum: number;
  private readonly curve: PressureCurve;
  private readonly calibration: PressureCalibration;
  private previous: number = 0;
  private filtered: number = 0;
  private time: number = 0;
  private initialized: boolean = false;

  constructor(kind: TaperKind, highlighter: boolean, curve: PressureCurve = PressureCurve.Linear,
    calibration: PressureCalibration = new PressureCalibration()) {
    this.soft = !highlighter &&
      (kind === TaperKind.SoftPen || kind === TaperKind.Calligraphy || kind === TaperKind.InkWash);
    this.minimum = highlighter ? 0.3 : (this.soft ? 0.04 : 0.12);
    this.maximum = highlighter ? 1.4 : (this.soft ? 2 : 1.75);
    this.curve = curve;
    this.calibration = calibration;
  }

  apply(point: InkPoint, width: number): void {
    if (point.HasPressure) this.previous = point.Pressure;
    if (this.initialized) {
      const elapsed = point.TimeMs - this.time;
      let response = 0.5;
      if (elapsed > 0 && elapsed < 100) {
        const delta = this.previous - this.filtered;
        const difference = Math.abs(delta);
        const tau = delta < 0 && difference < 0.12 ? 6 + 10 * (1 - difference) : 4 + 8 * (1 - difference);
        response = 1 - Math.exp(-elapsed / tau);
      } else if (elapsed !== 0) response = 1;
      this.filtered += response * (this.previous - this.filtered);
    } else {
      this.filtered = this.previous;
      this.initialized = true;
    }
    this.time = point.TimeMs;
    if (this.curve === PressureCurve.Const) {
      point.Width = Math.max(0.05, width);
      return;
    }
    const effective = this.curve === PressureCurve.Linear && this.calibration.IsDefault ? this.filtered :
      evaluatePressureCurve(this.curve, this.filtered, this.calibration);
    let ratio: number;
    if (effective <= 0.5) {
      let unit = effective * 2;
      if (this.soft) unit *= unit;
      ratio = this.minimum + (1 - this.minimum) * unit;
    } else {
      ratio = 1 + (this.maximum - 1) * ((effective - 0.5) * 2);
    }
    point.Width = Math.max(0.05, width * ratio);
  }
}
