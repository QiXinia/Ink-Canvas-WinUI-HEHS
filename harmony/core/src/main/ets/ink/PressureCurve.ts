// @parity src/InkCanvas.Core/Ink/PressureCurve.cs
export enum PressureCurve { Linear, Const, Sqrt, Cbrt, Pow2, Pow3 }

function clamp(value: number, low: number, high: number): number {
  return Math.max(low, Math.min(high, value));
}

export class PressureCalibration {
  readonly Min: number;
  readonly Max: number;
  readonly Sensitivity: number;

  constructor(min: number = 0, max: number = 1, sensitivity: number = 1) {
    const floor = Number.isFinite(min) ? clamp(min, 0, 0.45) : 0;
    const ceiling = Number.isFinite(max) && max > 0 ? max : 1;
    this.Max = clamp(ceiling, Math.min(1, floor + 0.15), 1);
    this.Min = this.Max - floor < 0.15 ? Math.max(0, this.Max - 0.15) : floor;
    this.Sensitivity = Number.isFinite(sensitivity) && sensitivity > 0 ? clamp(sensitivity, 0.4, 2.2) : 1;
  }

  get IsDefault(): boolean {
    return Math.abs(this.Min) < 1e-4 && Math.abs(this.Max - 1) < 1e-4 && Math.abs(this.Sensitivity - 1) < 1e-4;
  }

  normalize(pressure: number): number {
    const value = Number.isFinite(pressure) ? clamp(pressure, 0, 1) : 0.5;
    if (this.IsDefault) return value;
    const unit = clamp((value - this.Min) / Math.max(0.15, this.Max - this.Min), 0, 1);
    return Math.abs(this.Sensitivity - 1) < 1e-4 ? unit : Math.pow(unit, 1 / this.Sensitivity);
  }
}

export function evaluatePressureCurve(curve: PressureCurve, pressure: number, calibration?: PressureCalibration): number {
  const p = calibration === undefined ? (Number.isFinite(pressure) ? clamp(pressure, 0, 1) : 0.5) : calibration.normalize(pressure);
  switch (curve) {
    case PressureCurve.Const: return 0.5;
    case PressureCurve.Sqrt: return Math.sqrt(p);
    case PressureCurve.Cbrt: return Math.cbrt(p);
    case PressureCurve.Pow2: return p * p;
    case PressureCurve.Pow3: return p * p * p;
    default: return p;
  }
}
