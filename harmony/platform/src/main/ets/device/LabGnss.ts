import type { LabSampleDetails } from './LabSamples';

export interface LabGnssFix {
  utcSeconds: number;
  latitude: number;
  longitude: number;
  details: LabSampleDetails;
}

function coordinate(data: string, degrees: number, maximum: number): number {
  const decimal = data.indexOf('.');
  if (!/^\d+(?:\.\d+)?$/.test(data) || (decimal < 0 ? data.length : decimal) !== degrees + 2) return NaN;
  const whole = Number(data.slice(0, degrees));
  const minutes = Number(data.slice(degrees));
  const value = whole + minutes / 60;
  return minutes < 60 && value <= maximum ? value : NaN;
}

function meters(value: string, unit: string): number {
  return unit === 'M' && /^[+-]?\d+(?:\.\d+)?$/.test(value) ? Number(value) : NaN;
}

export function readLabGnssFix(message: string): LabGnssFix | null {
  if (message.length > 160) return null;
  const sentence = /^\$((?:GP|GN|GL|GA|GB|BD|GQ|GI)GGA,[^*\r\n]+)\*([0-9a-fA-F]{2})$/.exec(message.trim());
  if (sentence === null) return null;
  let checksum = 0;
  for (let i = 0; i < sentence[1].length; i++) checksum ^= sentence[1].charCodeAt(i);
  if (checksum !== Number.parseInt(sentence[2], 16)) return null;
  const fields = sentence[1].split(',');
  if (fields.length < 13 || !/^[1-5]$/.test(fields[6]) || !/^\d{6}(?:\.\d+)?$/.test(fields[1]) ||
    !/^[NS]$/.test(fields[3]) || !/^[EW]$/.test(fields[5])) return null;
  const hours = Number(fields[1].slice(0, 2));
  const minutes = Number(fields[1].slice(2, 4));
  const seconds = Number(fields[1].slice(4));
  const latitude = coordinate(fields[2], 2, 90) * (fields[3] === 'N' ? 1 : -1);
  const longitude = coordinate(fields[4], 3, 180) * (fields[5] === 'E' ? 1 : -1);
  if (hours >= 24 || minutes >= 60 || seconds >= 60 || !Number.isFinite(latitude) || !Number.isFinite(longitude)) return null;

  const details: LabSampleDetails = {};
  if (/^\d{1,3}$/.test(fields[7])) details.satellites = Number(fields[7]);
  const height = meters(fields[9], fields[10]);
  const separation = meters(fields[11], fields[12]);
  if (Number.isFinite(height)) {
    details.z = height;
    // GGA supplies an orthometric height and the signed geoid separation in meters.
    if (Number.isFinite(height + separation)) details.zwgs84 = height + separation;
  }
  return { utcSeconds: (hours * 60 + minutes) * 60 + seconds, latitude, longitude, details };
}

export function matchLabGnssFix(fix: LabGnssFix, timestamp: number, latitude: number, longitude: number): boolean {
  if (!Number.isFinite(timestamp) || timestamp <= 0 || !(Math.abs(latitude) <= 90 && Math.abs(longitude) <= 180)) return false;
  const clock = Math.abs(timestamp % 86400000 / 1000 - fix.utcSeconds);
  const delta = Math.abs(longitude - fix.longitude);
  return Math.min(clock, 86400 - clock) <= 0.5 && Math.abs(latitude - fix.latitude) <= 0.0001 &&
    Math.min(delta, 360 - delta) <= 0.0001;
}

export function labSatellitesUsed(total: number, flags: number[] | undefined, usedInFix: number): number | undefined {
  if (!Number.isInteger(total) || total < 0 || total > 256 || flags === undefined || flags.length !== total) return undefined;
  let used = 0;
  for (const flag of flags) {
    if (!Number.isInteger(flag) || flag < 0 || flag > 0xffff) return undefined;
    if ((flag & usedInFix) !== 0) used++;
  }
  return used;
}
