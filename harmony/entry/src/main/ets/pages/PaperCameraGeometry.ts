export interface CameraPoint {
  x: number;
  y: number;
}

export interface CameraSize {
  width: number;
  height: number;
}

export interface CameraViewport {
  zoom: number;
  x: number;
  y: number;
}

export type CameraCaptureMode = 'photo' | 'scan' | 'freeze';

export function cameraShutterMode(photoAvailable: boolean, scan: boolean): CameraCaptureMode {
  return photoAvailable ? (scan ? 'scan' : 'photo') : 'freeze';
}

export function defaultCameraViewport(): CameraViewport { return { zoom: 1, x: 0, y: 0 }; }

export function panCameraViewport(zoom: number, x: number, y: number): CameraViewport {
  const limit = (zoom - 1) * 0.5;
  if (limit <= 0) return defaultCameraViewport();
  return { zoom, x: Math.max(-limit, Math.min(limit, x)), y: Math.max(-limit, Math.min(limit, y)) };
}

export function zoomCameraViewport(view: CameraViewport, factor: number, fromX: number = 0.5, fromY: number = 0.5,
  toX: number = fromX, toY: number = fromY): CameraViewport {
  if (!(factor > 0) || !Number.isFinite(factor) || !Number.isFinite(fromX + fromY + toX + toY)) return view;
  const nextZoom = Math.max(1, Math.min(6, view.zoom * factor));
  const scale = nextZoom / view.zoom;
  return panCameraViewport(nextZoom, (view.x + 0.5 - fromX) * scale + toX - 0.5,
    (view.y + 0.5 - fromY) * scale + toY - 0.5);
}

export function cameraViewportPoint(view: CameraViewport, x: number, y: number): CameraPoint {
  return { x: (x - 0.5 - view.x) / view.zoom + 0.5, y: (y - 0.5 - view.y) / view.zoom + 0.5 };
}

export function containCameraViewport(view: CameraViewport, fittedWidth: number, fittedHeight: number): CameraViewport {
  const x = Math.max(0, (view.zoom * fittedWidth - 1) * 0.5);
  const y = Math.max(0, (view.zoom * fittedHeight - 1) * 0.5);
  return { zoom: view.zoom, x: x > 0 ? Math.max(-x, Math.min(x, view.x)) : 0,
    y: y > 0 ? Math.max(-y, Math.min(y, view.y)) : 0 };
}

export function cameraComparisonIsHorizontal(width: number, height: number): boolean {
  return width >= 620 || (width >= 450 && width > height * 1.15);
}

export function cameraRotation(angle: number): number {
  return ((Math.round(angle / 90) * 90) % 360 + 360) % 360;
}

export function cameraViewSize(width: number, height: number, rotation: number): CameraSize {
  return rotation % 180 === 0 ? { width, height } : { width: height, height: width };
}

export function fitCameraView(width: number, height: number, maxWidth: number, maxHeight: number): CameraSize {
  const scale = Math.min(Math.max(1, maxWidth) / width, Math.max(1, maxHeight) / height);
  return { width: width * scale, height: height * scale };
}

export function cameraSideControls(width: number, height: number): number {
  if (width < 500 || height >= 530 || width < height * 1.35) return 0;
  return Math.min(164, Math.max(132, Math.round(width * 0.23)));
}

export function cameraShutterRowHeight(height: number, still: boolean): number {
  return cameraUsesCompactControls(height) ? (still ? 54 : 64) : 84;
}

export function cameraUsesCompactControls(height: number): boolean { return height < 420; }

export function cameraViewPoint(x: number, y: number, rotation: number, mirror: boolean): CameraPoint {
  const angle = cameraRotation(rotation);
  const px = angle === 90 ? 1 - y : angle === 180 ? 1 - x : angle === 270 ? y : x;
  const py = angle === 90 ? x : angle === 180 ? 1 - y : angle === 270 ? 1 - x : y;
  return { x: mirror ? 1 - px : px, y: py };
}

export function cameraSourcePoint(x: number, y: number, rotation: number, mirror: boolean): CameraPoint {
  return cameraViewPoint(mirror ? 1 - x : x, y, -rotation, false);
}
