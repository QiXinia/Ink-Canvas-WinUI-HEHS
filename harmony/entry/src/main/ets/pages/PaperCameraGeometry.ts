export interface CameraPoint {
  x: number;
  y: number;
}

export interface CameraSize {
  width: number;
  height: number;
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
