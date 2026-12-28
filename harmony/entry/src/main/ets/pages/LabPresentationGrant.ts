import type { LabFrame } from './LabBridgeProtocol';

export const LAB_PRESENTATION_APPROVAL_MS = 60000;
export const LAB_PRESENTATION_IDLE_MS = 12000;

export class LabPresentationGrant {
  private static nextId: number = 0;
  readonly id: number;
  readonly target: string;
  readonly title: string;
  readonly allowsLive: boolean;
  readonly firstSeq: number;
  readonly sources: string[];
  private active: boolean = true;

  constructor(target: string, first: LabFrame, sources: string[] = []) {
    this.id = ++LabPresentationGrant.nextId;
    this.target = target;
    this.title = first.title;
    this.allowsLive = first.running;
    this.firstSeq = first.seq;
    this.sources = sources.slice();
  }

  get valid(): boolean { return this.active; }

  permits(frame: LabFrame): boolean {
    return this.active && frame.seq >= this.firstSeq && frame.title === this.title && (this.allowsLive || !frame.running);
  }

  availableFrom(sources: string[]): boolean {
    return this.active && this.sources.every((source: string): boolean => sources.includes(source));
  }

  revoke(): void { this.active = false; }
}
