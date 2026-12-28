import { FrameCallback } from '@kit.ArkUI';

export class DocumentFrame extends FrameCallback {
  private run: (ms: number) => void;
  constructor(run: (ms: number) => void) {
    super();
    this.run = run;
  }
  onFrame(frameTimeInNano: number): void { this.run(frameTimeInNano / 1000000); }
}
