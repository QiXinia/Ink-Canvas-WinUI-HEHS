export interface PresentationScreenFrame {
  width: number;
  height: number;
  rgba: ArrayBuffer;
}

export const start: (width: number, height: number) => number;
export const stop: () => void;
export const status: () => number;
export const poll: () => PresentationScreenFrame | null;
