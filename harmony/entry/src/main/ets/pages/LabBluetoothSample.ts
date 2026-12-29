export enum LabBluetoothMetric {
  Temperature = 'temperature',
  Humidity = 'humidity',
  Pressure = 'pressure'
}

const UUID_SUFFIX = '-0000-1000-8000-00805f9b34fb';
export const LAB_BLUETOOTH_SERVICE: string = '0000181a' + UUID_SUFFIX;

export function labBluetoothMetric(value?: string): LabBluetoothMetric | null {
  switch (value) {
    case LabBluetoothMetric.Temperature: return LabBluetoothMetric.Temperature;
    case LabBluetoothMetric.Humidity: return LabBluetoothMetric.Humidity;
    case LabBluetoothMetric.Pressure: return LabBluetoothMetric.Pressure;
    default: return null;
  }
}

export function labBluetoothCharacteristic(metric: LabBluetoothMetric): string {
  switch (metric) {
    case LabBluetoothMetric.Temperature: return '00002a6e' + UUID_SUFFIX;
    case LabBluetoothMetric.Humidity: return '00002a6f' + UUID_SUFFIX;
    case LabBluetoothMetric.Pressure: return '00002a6d' + UUID_SUFFIX;
  }
}

export function labBluetoothValue(metric: LabBluetoothMetric, buffer: ArrayBuffer): number | null {
  try {
    const view = new DataView(buffer);
    if (metric === LabBluetoothMetric.Pressure && view.byteLength === 4) {
      const pressure = view.getUint32(0, true);
      return pressure === 0xffffffff ? null : pressure / 1000;
    }
    if (view.byteLength !== 2) return null;
    if (metric === LabBluetoothMetric.Temperature) {
      const temperature = view.getInt16(0, true);
      return temperature < -27315 ? null : temperature / 100;
    }
    if (metric === LabBluetoothMetric.Humidity) {
      const humidity = view.getUint16(0, true);
      return humidity > 10000 ? null : humidity / 100;
    }
  } catch { /* A malformed SDK value must not be sent to the lab. */ }
  return null;
}

export interface LabBluetoothSamples {
  type: string;
  run: number;
  source: string;
  bleMetric: LabBluetoothMetric;
  rows: number[][];
}

export function labBluetoothSamples(run: number, metric: LabBluetoothMetric, seconds: number, value: number): LabBluetoothSamples {
  return { type: 'samples', run, source: 'bluetooth', bleMetric: metric, rows: [[seconds, value]] };
}
