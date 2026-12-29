import { SmartScriptMorphEvent } from '@inkcanvas/ink';

type Report = (stage: SmartScriptMorphEvent, frames: number, elapsedMs: number, distinct: boolean) => void;

export class SmartScriptFrameDiagnostics {
  private tracking: boolean = false;
  private first: number = -1;
  private frames: number = 0;
  private morphFrames: number = 0;
  private distinct: boolean = false;
  private readonly report: Report;

  constructor(report: Report) {
    this.report = report;
  }

  event(stage: SmartScriptMorphEvent, now: number): void {
    const retarget = stage === SmartScriptMorphEvent.OnlineRetarget || stage === SmartScriptMorphEvent.SelectionRetarget;
    if (retarget || stage === SmartScriptMorphEvent.Online || stage === SmartScriptMorphEvent.Selection) {
      this.end(retarget ? SmartScriptMorphEvent.Retargeted : SmartScriptMorphEvent.Superseded, now);
      this.tracking = true;
    }
    this.report(stage, 0, 0, false);
  }

  paint(now: number, drewPose: boolean, changed: boolean, end: SmartScriptMorphEvent | null): void {
    if (!this.tracking) return;
    if (drewPose || end !== null) {
      if (this.first < 0) this.first = now;
      this.frames++;
    }
    if (drewPose) {
      if (this.morphFrames > 0 && changed) this.distinct = true;
      this.morphFrames++;
    }
    if (end !== null) this.end(end, now);
  }

  end(stage: SmartScriptMorphEvent, now: number): void {
    if (!this.tracking) return;
    this.report(stage, this.frames, this.first < 0 ? 0 : Math.round(Math.max(0, now - this.first)), this.distinct);
    this.tracking = false;
    this.first = -1;
    this.frames = 0;
    this.morphFrames = 0;
    this.distinct = false;
  }
}
