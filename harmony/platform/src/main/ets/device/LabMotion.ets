import { systemDateTime } from '@kit.BasicServicesKit';
import { sensor } from '@kit.SensorServiceKit';
import { LabSampleBuffer, LabSensorClock } from './LabSamples';
import type { LabSampleDetails, LabSamples } from './LabSamples';

type Sample = (timestamp: number, values: number[], detail?: LabSampleDetails) => void;
type Unsubscribe = () => void;

interface LabSensor {
  name: string;
  id: sensor.SensorId;
  fallbackId?: sensor.SensorId;
  subscribe: (options: sensor.Options, sample: Sample) => Unsubscribe;
}

function subscribeMagnetic(options: sensor.Options, sample: Sample): Unsubscribe {
  const receive = (data: sensor.MagneticFieldResponse): void => {
    let detail: LabSampleDetails | undefined;
    if (data.accuracy === sensor.SensorAccuracy.ACCURACY_UNRELIABLE) detail = { accuracy: -1 };
    else if (data.accuracy === sensor.SensorAccuracy.ACCURACY_LOW || data.accuracy === sensor.SensorAccuracy.ACCURACY_MEDIUM ||
      data.accuracy === sensor.SensorAccuracy.ACCURACY_HIGH) detail = { accuracy: data.accuracy };
    sample(data.timestamp, [data.x, data.y, data.z], detail);
  };
  try {
    sensor.on(sensor.SensorId.MAGNETIC_FIELD, receive, options);
    return () => sensor.off(sensor.SensorId.MAGNETIC_FIELD, receive);
  } catch {
    const raw = (data: sensor.MagneticFieldUncalibratedResponse): void =>
      sample(data.timestamp, [data.x, data.y, data.z], { accuracy: 0 });
    sensor.on(sensor.SensorId.MAGNETIC_FIELD_UNCALIBRATED, raw, options);
    return () => sensor.off(sensor.SensorId.MAGNETIC_FIELD_UNCALIBRATED, raw);
  }
}

const MOTION: LabSensor[] = [
  { name: 'acceleration', id: sensor.SensorId.ACCELEROMETER, subscribe: (options: sensor.Options, sample: Sample): Unsubscribe => {
    const receive = (data: sensor.AccelerometerResponse): void => sample(data.timestamp, [data.x, data.y, data.z]);
    sensor.on(sensor.SensorId.ACCELEROMETER, receive, options);
    return () => sensor.off(sensor.SensorId.ACCELEROMETER, receive);
  } },
  { name: 'linear', id: sensor.SensorId.LINEAR_ACCELEROMETER, subscribe: (options: sensor.Options, sample: Sample): Unsubscribe => {
    const receive = (data: sensor.LinearAccelerometerResponse): void => sample(data.timestamp, [data.x, data.y, data.z]);
    sensor.on(sensor.SensorId.LINEAR_ACCELEROMETER, receive, options);
    return () => sensor.off(sensor.SensorId.LINEAR_ACCELEROMETER, receive);
  } },
  { name: 'gravity', id: sensor.SensorId.GRAVITY, subscribe: (options: sensor.Options, sample: Sample): Unsubscribe => {
    const receive = (data: sensor.GravityResponse): void => sample(data.timestamp, [data.x, data.y, data.z]);
    sensor.on(sensor.SensorId.GRAVITY, receive, options);
    return () => sensor.off(sensor.SensorId.GRAVITY, receive);
  } },
  { name: 'gyro', id: sensor.SensorId.GYROSCOPE, subscribe: (options: sensor.Options, sample: Sample): Unsubscribe => {
    const receive = (data: sensor.GyroscopeResponse): void => sample(data.timestamp, [data.x, data.y, data.z]);
    sensor.on(sensor.SensorId.GYROSCOPE, receive, options);
    return () => sensor.off(sensor.SensorId.GYROSCOPE, receive);
  } },
  { name: 'magnetic', id: sensor.SensorId.MAGNETIC_FIELD, fallbackId: sensor.SensorId.MAGNETIC_FIELD_UNCALIBRATED,
    subscribe: subscribeMagnetic },
  { name: 'orientation', id: sensor.SensorId.ORIENTATION, subscribe: (options: sensor.Options, sample: Sample): Unsubscribe => {
    const receive = (data: sensor.OrientationResponse): void => sample(data.timestamp, [data.alpha, data.beta, data.gamma]);
    sensor.on(sensor.SensorId.ORIENTATION, receive, options);
    return () => sensor.off(sensor.SensorId.ORIENTATION, receive);
  } },
  { name: 'rotation', id: sensor.SensorId.ROTATION_VECTOR, subscribe: (options: sensor.Options, sample: Sample): Unsubscribe => {
    const receive = (data: sensor.RotationVectorResponse): void => sample(data.timestamp, [data.x, data.y, data.z, data.w]);
    sensor.on(sensor.SensorId.ROTATION_VECTOR, receive, options);
    return () => sensor.off(sensor.SensorId.ROTATION_VECTOR, receive);
  } },
  { name: 'light', id: sensor.SensorId.AMBIENT_LIGHT, subscribe: (options: sensor.Options, sample: Sample): Unsubscribe => {
    const receive = (data: sensor.LightResponse): void => sample(data.timestamp, [data.intensity]);
    sensor.on(sensor.SensorId.AMBIENT_LIGHT, receive, options);
    return () => sensor.off(sensor.SensorId.AMBIENT_LIGHT, receive);
  } },
  { name: 'proximity', id: sensor.SensorId.PROXIMITY, subscribe: (options: sensor.Options, sample: Sample): Unsubscribe => {
    const receive = (data: sensor.ProximityResponse): void => sample(data.timestamp, [data.distance]);
    sensor.on(sensor.SensorId.PROXIMITY, receive, options);
    return () => sensor.off(sensor.SensorId.PROXIMITY, receive);
  } },
  { name: 'pressure', id: sensor.SensorId.BAROMETER, subscribe: (options: sensor.Options, sample: Sample): Unsubscribe => {
    const receive = (data: sensor.BarometerResponse): void => sample(data.timestamp, [data.pressure]);
    sensor.on(sensor.SensorId.BAROMETER, receive, options);
    return () => sensor.off(sensor.SensorId.BAROMETER, receive);
  } },
  { name: 'temperature', id: sensor.SensorId.AMBIENT_TEMPERATURE, subscribe: (options: sensor.Options, sample: Sample): Unsubscribe => {
    const receive = (data: sensor.AmbientTemperatureResponse): void => sample(data.timestamp, [data.temperature]);
    sensor.on(sensor.SensorId.AMBIENT_TEMPERATURE, receive, options);
    return () => sensor.off(sensor.SensorId.AMBIENT_TEMPERATURE, receive);
  } },
  { name: 'humidity', id: sensor.SensorId.HUMIDITY, subscribe: (options: sensor.Options, sample: Sample): Unsubscribe => {
    const receive = (data: sensor.HumidityResponse): void => sample(data.timestamp, [data.humidity]);
    sensor.on(sensor.SensorId.HUMIDITY, receive, options);
    return () => sensor.off(sensor.SensorId.HUMIDITY, receive);
  } },
  { name: 'steps', id: sensor.SensorId.PEDOMETER, subscribe: (options: sensor.Options, sample: Sample): Unsubscribe => {
    const receive = (data: sensor.PedometerResponse): void => sample(data.timestamp, [data.steps]);
    sensor.on(sensor.SensorId.PEDOMETER, receive, options);
    return () => sensor.off(sensor.SensorId.PEDOMETER, receive);
  } }
];

export class LabMotion {
  private subscriptions: Unsubscribe[] = [];
  private buffer: LabSampleBuffer = new LabSampleBuffer();
  private timer: number = -1;
  private initialTimeout: number = -1;
  onDiagnostic: (source: string, arrivalDelta: number, count: number) => void = () => {};
  onNoSamples: () => void = () => {};

  available(): string[] {
    try {
      const available = sensor.getSensorListSync().map((entry: sensor.Sensor) => entry.sensorId);
      return MOTION.filter((entry: LabSensor) => available.includes(entry.id) ||
        (entry.fallbackId !== undefined && available.includes(entry.fallbackId))).map((entry: LabSensor) => entry.name);
    } catch { return []; }
  }

  start(run: number, sources: string[], rate: number, publish: (batch: LabSamples) => void,
    started: number = systemDateTime.getUptime(systemDateTime.TimeType.STARTUP, true), sourceRates?: number[]): void {
    this.stop();
    const wanted = MOTION.filter((entry: LabSensor) => sources.includes(entry.name));
    if (!wanted.length) return;
    this.buffer.start(run, started, sources);
    const firstArrival: Map<string, number> = new Map<string, number>();
    const announced: Set<string> = new Set<string>();
    try {
      for (const source of wanted) {
        const frequency = sourceRates?.[sources.indexOf(source.name)] ?? rate;
        const options: sensor.Options = { interval: Math.round(1e9 / Math.max(1, Math.min(200, frequency))) };
        const clock = new LabSensorClock();
        const detach = source.subscribe(options, (timestamp: number, values: number[], detail?: LabSampleDetails) => {
          const boot = systemDateTime.getUptime(systemDateTime.TimeType.STARTUP, true);
          const awake = systemDateTime.getUptime(systemDateTime.TimeType.ACTIVE, true);
          if (!firstArrival.has(source.name)) firstArrival.set(source.name, Math.round((boot - started) / 1e6));
          this.buffer.append(run, source.name, clock.convert(timestamp, boot, awake, started), values, detail);
        });
        this.subscriptions.push(detach);
      }
      this.timer = setInterval(() => {
        const batches = this.buffer.take();
        for (const batch of batches) {
          if (!announced.has(batch.source)) {
            announced.add(batch.source);
            this.onDiagnostic(batch.source, firstArrival.get(batch.source) ?? 0, batch.rows.length);
          }
          publish(batch);
        }
      }, 32);
      this.initialTimeout = setTimeout(() => {
        for (const source of wanted) {
          if (!announced.has(source.name)) this.onDiagnostic(source.name, firstArrival.get(source.name) ?? 5500, 0);
        }
        if (announced.size === 0) this.onNoSamples();
      }, 5500);
    } catch (error) {
      this.stop();
      throw error as Error;
    }
  }

  stop(): void {
    clearInterval(this.timer);
    clearTimeout(this.initialTimeout);
    this.buffer.clear();
    for (const detach of this.subscriptions) {
      try { detach(); } catch {}
    }
    this.subscriptions = [];
  }
}
