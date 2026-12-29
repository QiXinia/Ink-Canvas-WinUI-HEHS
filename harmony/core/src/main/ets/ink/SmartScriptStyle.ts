// @parity src/InkCanvas.Core/Ink/SmartScriptEngine.cs

export enum SmartScriptStyle { Natural, Print, Running, SoftBrush, Rounded }

export interface SmartScriptStyleProfile {
  horizontalLift: number;
  latinSlant: number | null;
  roundCorners: boolean;
  squareAspect: number;
  tightenCenter: number;
  parallelAlign: number;
  radicalBalance: number;
  spacing: number;
  baselineGain: number;
  heightGain: number;
  customWidth: boolean;
  entryWeight: number;
  cornerWeight: number;
  midWeight: number;
  exitTaper: number;
  verticalBoost: number;
  horizontalSlim: number;
  uniformPull: number;
  minScale: number;
  maxScale: number;
}

const DEGREE: number = Math.PI / 180;
const NATURAL: SmartScriptStyleProfile = {
  horizontalLift: 0, latinSlant: null, roundCorners: false,
  squareAspect: 0, tightenCenter: 0, parallelAlign: 0, radicalBalance: 0,
  spacing: 1, baselineGain: 0.65, heightGain: 0.50, customWidth: false,
  entryWeight: 0, cornerWeight: 0, midWeight: 0, exitTaper: 0,
  verticalBoost: 0, horizontalSlim: 0, uniformPull: 0, minScale: 0.74, maxScale: 1.18
};
const PRINT: SmartScriptStyleProfile = {
  horizontalLift: -2.8 * DEGREE, latinSlant: 0, roundCorners: false,
  squareAspect: 0.38, tightenCenter: 0, parallelAlign: 0.72, radicalBalance: 0.45,
  spacing: 1.02, baselineGain: 0.82, heightGain: 0.72, customWidth: true,
  entryWeight: 0.14, cornerWeight: 0.22, midWeight: -0.05, exitTaper: -0.28,
  verticalBoost: 0.10, horizontalSlim: -0.07, uniformPull: 0, minScale: 0.72, maxScale: 1.24
};
const RUNNING: SmartScriptStyleProfile = {
  horizontalLift: -4.5 * DEGREE, latinSlant: 5.5 * DEGREE, roundCorners: false,
  squareAspect: 0.18, tightenCenter: 0, parallelAlign: 0.45, radicalBalance: 0.28,
  spacing: 0.94, baselineGain: 0.58, heightGain: 0.55, customWidth: true,
  entryWeight: 0.10, cornerWeight: 0.20, midWeight: -0.08, exitTaper: -0.38,
  verticalBoost: 0.12, horizontalSlim: -0.09, uniformPull: 0, minScale: 0.62, maxScale: 1.28
};
const SOFT_BRUSH: SmartScriptStyleProfile = {
  horizontalLift: -3.5 * DEGREE, latinSlant: null, roundCorners: false,
  squareAspect: 0.22, tightenCenter: 0.10, parallelAlign: 0.55, radicalBalance: 0.38,
  spacing: 1.04, baselineGain: 0.62, heightGain: 0.58, customWidth: true,
  entryWeight: 0.24, cornerWeight: 0.32, midWeight: -0.10, exitTaper: -0.46,
  verticalBoost: 0.22, horizontalSlim: -0.12, uniformPull: 0, minScale: 0.54, maxScale: 1.38
};
const ROUNDED: SmartScriptStyleProfile = {
  horizontalLift: 0, latinSlant: 0, roundCorners: true,
  squareAspect: 0.32, tightenCenter: 0, parallelAlign: 0.35, radicalBalance: 0.35,
  spacing: 1.07, baselineGain: 0.78, heightGain: 0.68, customWidth: true,
  entryWeight: 0.03, cornerWeight: 0.02, midWeight: 0, exitTaper: -0.06,
  verticalBoost: 0, horizontalSlim: 0, uniformPull: 0.72, minScale: 0.88, maxScale: 1.08
};

export function scriptStyleProfile(style: SmartScriptStyle): SmartScriptStyleProfile {
  switch (style) {
    case SmartScriptStyle.Print: return PRINT;
    case SmartScriptStyle.Running: return RUNNING;
    case SmartScriptStyle.SoftBrush: return SOFT_BRUSH;
    case SmartScriptStyle.Rounded: return ROUNDED;
    default: return NATURAL;
  }
}
