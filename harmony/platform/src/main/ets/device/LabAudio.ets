import { audio } from '@kit.AudioKit';
import { systemDateTime } from '@kit.BasicServicesKit';
import { labAudioRate, labTonePcm } from './LabAudioSignal';

export interface LabAudioSamples {
  type: string;
  run: number;
  t: number;
  rate: number;
  samples: number[];
}

function labAudioStream(rate: number): audio.AudioStreamInfo {
  return { samplingRate: rate, channels: audio.AudioChannel.CHANNEL_1,
    sampleFormat: audio.AudioSampleFormat.SAMPLE_FORMAT_S16LE, encodingType: audio.AudioEncodingType.ENCODING_TYPE_RAW };
}

export class LabAudio {
  private capturer: audio.AudioCapturer | null = null;
  private renderer: audio.AudioRenderer | null = null;
  private captureVersion: number = 0;
  private toneVersion: number = 0;

  microphoneAvailable(): boolean {
    try {
      return audio.getAudioManager().getRoutingManager().getDevicesSync(audio.DeviceFlag.INPUT_DEVICES_FLAG).length > 0;
    } catch { return false; }
  }

  toneAvailable(): boolean {
    try {
      return audio.getAudioManager().getRoutingManager().getDevicesSync(audio.DeviceFlag.OUTPUT_DEVICES_FLAG).length > 0;
    } catch { return false; }
  }

  async startCapture(run: number, started: number, requested: number, publish: (event: LabAudioSamples) => void,
    interrupted: () => void): Promise<void> {
    const closed = this.stopCapture();
    const version = this.captureVersion;
    await closed;
    if (version !== this.captureVersion) return;
    const rate = labAudioRate(requested);
    const capture = await audio.createAudioCapturer({ streamInfo: labAudioStream(rate),
      capturerInfo: { source: audio.SourceType.SOURCE_TYPE_MIC, capturerFlags: 0 } });
    if (version !== this.captureVersion) {
      await capture.release();
      return;
    }
    this.capturer = capture;
    let delivered = 0;
    let first = -1;
    try {
      capture.on('readData', (buffer: ArrayBuffer) => {
        if (this.capturer !== capture || version !== this.captureVersion || buffer.byteLength < 2) return;
        const count = Math.floor(buffer.byteLength / 2);
        if (first < 0) {
          const elapsed = (systemDateTime.getUptime(systemDateTime.TimeType.STARTUP, true) - started) / 1e9;
          first = Math.max(0, elapsed - count / rate);
        }
        const pcm = new DataView(buffer);
        for (let offset = 0; offset < count; offset += 4096) {
          const samples: number[] = [];
          for (let at = offset; at < Math.min(count, offset + 4096); at++) samples.push(pcm.getInt16(at * 2, true) / 32768);
          publish({ type: 'audio', run, t: first + (delivered + offset) / rate, rate, samples });
        }
        delivered += count;
      });
      capture.on('audioInterrupt', (event: audio.InterruptEvent) => {
        if (this.capturer === capture && (event.hintType === audio.InterruptHint.INTERRUPT_HINT_STOP ||
          event.hintType === audio.InterruptHint.INTERRUPT_HINT_PAUSE)) interrupted();
      });
      await capture.start();
    } catch (error) {
      if (this.capturer === capture) {
        await this.stopCapture();
        throw error as Error;
      }
    }
  }

  async playTone(frequency: number, endFrequency: number, duration: number, amplitude: number): Promise<void> {
    const buffer = labTonePcm(frequency, endFrequency, duration, amplitude);
    if (!buffer.byteLength) throw new Error('Invalid laboratory tone');
    const closing = this.stopTone();
    const version = this.toneVersion;
    await closing;
    if (version !== this.toneVersion) return;
    const player = await audio.createAudioRenderer({ streamInfo: labAudioStream(48000),
      rendererInfo: { usage: audio.StreamUsage.STREAM_USAGE_MUSIC, rendererFlags: 0 } });
    if (version !== this.toneVersion) {
      await player.release();
      return;
    }
    this.renderer = player;
    try {
      await player.start();
      let offset = 0;
      while (offset < buffer.byteLength && version === this.toneVersion) {
        const written = await player.write(buffer.slice(offset, Math.min(buffer.byteLength, offset + 8192)));
        if (written <= 0) break;
        offset += written;
      }
      if (version === this.toneVersion) await player.drain();
    } finally {
      if (this.renderer === player) await this.stopTone();
    }
  }

  async stopCapture(): Promise<void> {
    this.captureVersion++;
    const capture = this.capturer;
    this.capturer = null;
    if (capture === null) return;
    try { capture.off('readData'); } catch {}
    try { capture.off('audioInterrupt'); } catch {}
    try { await capture.stop(); } catch {}
    try { await capture.release(); } catch {}
  }

  async stopTone(): Promise<void> {
    this.toneVersion++;
    const renderer = this.renderer;
    this.renderer = null;
    if (renderer === null) return;
    try { await renderer.stop(); } catch {}
    try { await renderer.release(); } catch {}
  }
}
