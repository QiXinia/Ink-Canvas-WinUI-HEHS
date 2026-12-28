export interface LabSampleDetails {
  accuracy?: number;
  zwgs84?: number;
  z?: number;
  dir?: number;
  zAccuracy?: number;
  status?: number;
  satellites?: number;
  iso?: number;
  shutterSpeed?: number;
  aperture?: number;
  redLinearMean?: number;
  greenLinearMean?: number;
  blueLinearMean?: number;
}

export interface LabSamples {
  type: string;
  run: number;
  source: string;
  rows: number[][];
  details?: LabSampleDetails[];
}

interface LabSeries {
  previous: number;
  rows: number[][];
  details: LabSampleDetails[] | null;
}

const CLOCK_TOLERANCE = 5e9;
const SENSOR_UNITS: number[] = [1, 1000, 1000000];

// Sensor drivers may use active uptime or boot time. Normalize at the device boundary,
// with the delivery clock as a fallback for streams without usable timestamps.
export class LabSensorClock {
  private units: number = 0;
  private active: boolean = false;
  private initialized: boolean = false;

  convert(value: number, boot: number, awake: number, started: number): number {
    if (!this.initialized) {
      this.initialized = true;
      let closest = CLOCK_TOLERANCE;
      if (Number.isFinite(value) && value > 0) {
        for (const unit of SENSOR_UNITS) {
          const candidate = value * unit;
          const bootDifference = Math.abs(boot - candidate);
          const activeDifference = Math.abs(awake - candidate);
          if (Math.min(bootDifference, activeDifference) < closest) {
            this.units = unit;
            this.active = activeDifference < bootDifference;
            closest = Math.min(bootDifference, activeDifference);
          }
        }
      }
    }
    if (this.units > 0 && Number.isFinite(value)) {
      const translated = value * this.units + (this.active ? boot - awake : 0);
      if (translated >= started && Math.abs(translated - boot) <= CLOCK_TOLERANCE) return Math.min(boot, translated);
    }
    return boot;
  }
}

export class LabSampleBuffer {
  private run: number = 0;
  private started: number = 0;
  private sources: Map<string, LabSeries> = new Map<string, LabSeries>();

  start(run: number, started: number, sources: string[]): void {
    this.clear();
    this.run = run;
    this.started = started;
    for (const source of sources) this.sources.set(source, { previous: -1, rows: [], details: null });
  }

  append(run: number, source: string, timestamp: number, values: number[], detail?: LabSampleDetails): void {
    if (this.run !== run || !Number.isFinite(timestamp) || !values.length ||
      values.length > 6 || values.some((number: number) => !Number.isFinite(number))) return;
    const series = this.sources.get(source);
    const seconds = (timestamp - this.started) / 1e9;
    if (series === undefined || seconds < 0 || seconds <= series.previous) return;
    series.previous = seconds;
    if (series.rows.length === 512) {
      series.rows.shift();
      series.details?.shift();
    }
    if (detail !== undefined && series.details === null) {
      const empty: LabSampleDetails = {};
      series.details = new Array<LabSampleDetails>(series.rows.length).fill(empty);
    }
    series.rows.push([seconds].concat(values));
    if (series.details !== null) series.details.push(detail ?? {});
  }

  take(): LabSamples[] {
    const batches: LabSamples[] = [];
    this.sources.forEach((series: LabSeries, source: string) => {
      if (series.rows.length) {
        const batch: LabSamples = { type: 'samples', run: this.run, source, rows: series.rows };
        if (series.details !== null) batch.details = series.details;
        batches.push(batch);
        series.rows = [];
        series.details = null;
      }
    });
    return batches;
  }

  clear(): void {
    this.run = 0;
    this.sources.clear();
  }
}
