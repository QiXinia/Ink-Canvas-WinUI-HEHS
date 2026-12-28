import type { LabFrame } from './LabBridgeProtocol';

export interface PresentationZoom {
  scale: number;
  x: number;
  y: number;
}

export interface PresentationChartRange {
  left: number;
  right: number;
  bottom: number;
  top: number;
  channels: number[];
}

export function presentationScale(value: number): number {
  return Number.isFinite(value) ? Math.max(1, Math.min(6, value)) : 1;
}

export function containPresentationZoom(imageWidth: number, imageHeight: number, viewWidth: number, viewHeight: number,
  requested: PresentationZoom): PresentationZoom {
  const scale = presentationScale(requested.scale);
  if (!(imageWidth > 0 && imageHeight > 0 && viewWidth > 0 && viewHeight > 0)) return { scale: 1, x: 0, y: 0 };
  const fit = Math.min(viewWidth / imageWidth, viewHeight / imageHeight);
  const xLimit = Math.max(0, (imageWidth * fit * scale - viewWidth) * 0.5);
  const yLimit = Math.max(0, (imageHeight * fit * scale - viewHeight) * 0.5);
  return { scale: scale,
    x: xLimit > 0 && Number.isFinite(requested.x) ? Math.max(-xLimit, Math.min(xLimit, requested.x)) : 0,
    y: yLimit > 0 && Number.isFinite(requested.y) ? Math.max(-yLimit, Math.min(yLimit, requested.y)) : 0 };
}

export function chartFocus(scale: number, requested: number): number {
  const half = 0.5 / presentationScale(scale);
  return Number.isFinite(requested) ? Math.max(half, Math.min(1 - half, requested)) : 0.5;
}

function padRange(min: number, max: number): number[] {
  if (min === max) {
    const pad = Math.max(1, Math.abs(min) * 0.05);
    return [min - pad, max + pad];
  }
  return [min, max];
}

export function presentationChartRange(frame: LabFrame, selected: number, scale: number, focus: number): PresentationChartRange {
  const x = padRange(Math.min(...frame.x), Math.max(...frame.x));
  const span = x[1] - x[0];
  const half = span * 0.5 / presentationScale(scale);
  const center = x[0] + span * chartFocus(scale, focus);
  const unit = frame.channels[selected]?.unit ?? frame.channels[0].unit;
  const channels: number[] = [];
  let bottom = Infinity;
  let top = -Infinity;
  for (let i = 0; i < frame.channels.length; i++) {
    if (frame.channels[i].unit !== unit) continue;
    channels.push(i);
    const values = frame.channels[i].values;
    bottom = Math.min(bottom, Math.min(...values));
    top = Math.max(top, Math.max(...values));
  }
  const y = padRange(bottom, top);
  const verticalPad = (y[1] - y[0]) * 0.05;
  return { left: center - half, right: center + half, bottom: y[0] - verticalPad, top: y[1] + verticalPad, channels: channels };
}
