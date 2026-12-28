import { systemDateTime } from '@kit.BasicServicesKit';
import { geoLocationManager } from '@kit.LocationKit';
import type { LabSamples } from './LabSamples';

export class LabLocation {
  private callback: ((location: geoLocationManager.Location) => void) | null = null;
  private failed: ((error: geoLocationManager.LocationError) => void) | null = null;

  available(): boolean {
    try { return geoLocationManager.isLocationEnabled(); } catch { return false; }
  }

  start(run: number, started: number, publish: (batch: LabSamples) => void, failure: () => void): void {
    this.stop();
    let previous = -1;
    const receive = (location: geoLocationManager.Location): void => {
      if (this.callback !== receive) return;
      const seconds = (systemDateTime.getUptime(systemDateTime.TimeType.STARTUP, true) - started) / 1e9;
      const row = [seconds, location.latitude, location.longitude, location.altitude, location.speed, location.accuracy];
      if (seconds <= previous || !row.every((value: number) => Number.isFinite(value))) return;
      previous = seconds;
      publish({ type: 'samples', run, source: 'location', rows: [row] });
    };
    this.callback = receive;
    this.failed = () => { if (this.callback === receive) failure(); };
    try {
      geoLocationManager.on('locationChange', { scenario: geoLocationManager.LocationRequestScenario.TRAJECTORY_TRACKING,
        timeInterval: 1, distanceInterval: 0 }, receive);
      try { geoLocationManager.on('locationError', this.failed); } catch {}
    } catch (error) {
      this.stop();
      throw error as Error;
    }
  }

  stop(): void {
    const previous = this.callback;
    const failed = this.failed;
    this.callback = null;
    this.failed = null;
    try { if (previous !== null) geoLocationManager.off('locationChange', previous); } catch {}
    try { if (failed !== null) geoLocationManager.off('locationError', failed); } catch {}
  }
}
