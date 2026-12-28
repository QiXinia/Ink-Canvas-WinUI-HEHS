import { systemDateTime } from '@kit.BasicServicesKit';
import { geoLocationManager } from '@kit.LocationKit';
import { labSatellitesUsed, matchLabGnssFix, readLabGnssFix } from './LabGnss';
import type { LabGnssFix } from './LabGnss';
import type { LabSampleDetails, LabSamples } from './LabSamples';

export class LabLocation {
  private callback: ((location: geoLocationManager.Location) => void) | null = null;
  private failed: ((error: geoLocationManager.LocationError) => void) | null = null;
  private nmea: ((message: string) => void) | null = null;
  private satellites: ((info: geoLocationManager.SatelliteStatusInfo) => void) | null = null;
  private pendingReport: (() => void) | null = null;
  private reportTimer: number = -1;

  available(): boolean {
    try { return geoLocationManager.isLocationEnabled(); } catch { return false; }
  }

  start(run: number, started: number, publish: (batch: LabSamples) => void, failure: () => void, precise: boolean): void {
    this.stop();
    let previous = -1;
    let lastFix: LabGnssFix | null = null;
    let fixArrival = -1;
    let used: number | undefined;
    let satellitesArrival = -1;
    const matchingFix = (location: geoLocationManager.Location, arrival: number): LabGnssFix | null =>
      lastFix !== null && Math.abs(arrival - fixArrival) <= 1e9 &&
        matchLabGnssFix(lastFix, location.timeStamp, location.latitude, location.longitude) ? lastFix : null;
    const receive = (location: geoLocationManager.Location): void => {
      if (this.callback !== receive) return;
      const arrival = systemDateTime.getUptime(systemDateTime.TimeType.STARTUP, true);
      const seconds = (arrival - started) / 1e9;
      const row = [seconds, location.latitude, location.longitude, location.altitude, location.speed, location.accuracy];
      if (seconds < 0 || seconds <= previous || !row.every((value: number) => Number.isFinite(value)) ||
        Math.abs(location.latitude) > 90 || Math.abs(location.longitude) > 180 || location.accuracy < 0) return;
      previous = seconds;
      this.flushReport();
      const measuredByGnss = precise && !location.isFromMock &&
        (location.sourceType === geoLocationManager.LocationSourceType.GNSS || location.sourceType === geoLocationManager.LocationSourceType.RTK);
      const report = (): void => {
        if (this.callback !== receive) return;
        const detail: LabSampleDetails = { status: 1 };
        if (measuredByGnss) {
          const fix = matchingFix(location, arrival);
          if (fix?.details.z !== undefined) detail.z = fix.details.z;
          if (fix?.details.zwgs84 !== undefined) detail.zwgs84 = fix.details.zwgs84;
          const count = fix?.details.satellites ?? (Math.abs(arrival - satellitesArrival) <= 1e9 ? used : undefined);
          if (count !== undefined) detail.satellites = count;
          if (location.direction >= 0 && location.direction <= 360 &&
            (location.speed > 0 || (location.directionAccuracy ?? 0) > 0)) detail.dir = location.direction % 360;
          const accuracy = location.altitudeAccuracy;
          if (accuracy !== undefined && Number.isFinite(accuracy) && accuracy > 0) detail.zAccuracy = accuracy;
        }
        publish({ type: 'samples', run, source: 'location', rows: [row], details: [detail] });
      };
      if (measuredByGnss && this.nmea !== null && matchingFix(location, arrival) === null) {
        // The provider may deliver the matching GGA sentence shortly after the location callback.
        this.pendingReport = report;
        this.reportTimer = setTimeout(() => this.flushReport(), 240);
      } else {
        report();
      }
    };
    this.callback = receive;
    this.failed = () => { if (this.callback === receive) failure(); };
    try {
      geoLocationManager.on('locationChange', { scenario: geoLocationManager.LocationRequestScenario.TRAJECTORY_TRACKING,
        timeInterval: 1, distanceInterval: 0 }, receive);
      try { geoLocationManager.on('locationError', this.failed); } catch {}
      if (precise) {
        const nmea = (message: string): void => {
          if (this.callback !== receive) return;
          const fix = readLabGnssFix(message);
          if (fix === null) return;
          lastFix = fix;
          fixArrival = systemDateTime.getUptime(systemDateTime.TimeType.STARTUP, true);
        };
        const satellites = (info: geoLocationManager.SatelliteStatusInfo): void => {
          if (this.callback !== receive) return;
          used = labSatellitesUsed(info.satellitesNumber, info.satelliteAdditionalInfo,
            geoLocationManager.SatelliteAdditionalInfo.SATELLITES_ADDITIONAL_INFO_USED_IN_FIX);
          satellitesArrival = systemDateTime.getUptime(systemDateTime.TimeType.STARTUP, true);
        };
        try { geoLocationManager.on('nmeaMessage', nmea); this.nmea = nmea; } catch {}
        try { geoLocationManager.on('satelliteStatusChange', satellites); this.satellites = satellites; } catch {}
      }
    } catch (error) {
      this.stop();
      throw error as Error;
    }
  }

  private flushReport(): void {
    clearTimeout(this.reportTimer);
    const report = this.pendingReport;
    this.pendingReport = null;
    if (report !== null) report();
  }

  stop(): void {
    const previous = this.callback;
    const failed = this.failed;
    const nmea = this.nmea;
    const satellites = this.satellites;
    this.callback = null;
    this.failed = null;
    this.nmea = null;
    this.satellites = null;
    this.pendingReport = null;
    clearTimeout(this.reportTimer);
    try { if (previous !== null) geoLocationManager.off('locationChange', previous); } catch {}
    try { if (failed !== null) geoLocationManager.off('locationError', failed); } catch {}
    try { if (nmea !== null) geoLocationManager.off('nmeaMessage', nmea); } catch {}
    try { if (satellites !== null) geoLocationManager.off('satelliteStatusChange', satellites); } catch {}
  }
}
