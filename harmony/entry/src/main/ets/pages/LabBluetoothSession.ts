import { LabBluetoothMetric, labBluetoothValue } from './LabBluetoothSample';

export interface LabBluetoothLink {
  allowed(): boolean;
  connect(ready: () => void, disconnected: () => void): void;
  prepare(metric: LabBluetoothMetric): Promise<boolean>;
  read(): Promise<ArrayBuffer | null>;
  close(): void;
}

export interface LabBluetoothClock {
  now(): number;
  after(callback: () => void, milliseconds: number): number;
  cancel(timer: number): void;
}

const SAMPLE_PERIOD_MS = 1000;
const NO_SAMPLE_LIMIT_MS = 12000;

interface BluetoothReadRun {
  link: LabBluetoothLink;
  metric: LabBluetoothMetric;
  onSample: (seconds: number, value: number) => void;
  onStopped: () => void;
  opening: boolean;
  started: number;
  last: number;
  next: number;
  deadline: number;
}

export class LabBluetoothSession {
  private readonly clock: LabBluetoothClock;
  private current: BluetoothReadRun | null = null;

  constructor(clock: LabBluetoothClock) { this.clock = clock; }

  start(link: LabBluetoothLink, metric: LabBluetoothMetric,
    onSample: (seconds: number, value: number) => void, onStopped: () => void): void {
    this.stop();
    const run: BluetoothReadRun = { link, metric, onSample, onStopped, opening: true,
      started: 0, last: -1, next: -1, deadline: -1 };
    this.current = run;
    this.wait(run);
    try {
      if (!run.link.allowed()) {
        this.finish(run);
        return;
      }
      run.link.connect((): void => { void this.opened(run); }, (): void => this.finish(run));
    } catch { this.finish(run); }
  }

  stop(): void {
    const run = this.current;
    this.current = null;
    if (run === null) return;
    if (run.next >= 0) this.clock.cancel(run.next);
    if (run.deadline >= 0) this.clock.cancel(run.deadline);
    run.link.close();
  }

  stopLink(link: LabBluetoothLink): void {
    if (this.current?.link === link) this.stop();
  }

  private finish(run: BluetoothReadRun): void {
    if (this.current !== run) return;
    this.stop();
    run.onStopped();
  }

  private wait(run: BluetoothReadRun): void {
    if (run.deadline >= 0) this.clock.cancel(run.deadline);
    run.deadline = this.clock.after((): void => this.finish(run), NO_SAMPLE_LIMIT_MS);
  }

  private async opened(run: BluetoothReadRun): Promise<void> {
    if (this.current !== run || !run.opening) return;
    run.opening = false;
    try {
      if (!run.link.allowed() || !await run.link.prepare(run.metric)) {
        this.finish(run);
        return;
      }
      if (this.current !== run) return;
      run.started = this.clock.now();
      await this.read(run);
    } catch { this.finish(run); }
  }

  private async read(run: BluetoothReadRun): Promise<void> {
    if (this.current !== run) return;
    try {
      if (!run.link.allowed()) {
        this.finish(run);
        return;
      }
      const bytes = await run.link.read();
      if (this.current !== run) return;
      if (!run.link.allowed()) {
        this.finish(run);
        return;
      }
      const value = bytes === null ? null : labBluetoothValue(run.metric, bytes);
      const seconds = (this.clock.now() - run.started) / 1000;
      if (value !== null && Number.isFinite(seconds) && seconds >= 0 && seconds > run.last) {
        run.last = seconds;
        this.wait(run);
        run.onSample(seconds, value);
      }
      if (this.current === run) run.next = this.clock.after((): void => { void this.read(run); }, SAMPLE_PERIOD_MS);
    } catch { this.finish(run); }
  }
}
