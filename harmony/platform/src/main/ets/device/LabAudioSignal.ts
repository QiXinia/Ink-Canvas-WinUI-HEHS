const LAB_TONE_RATE = 48000;
const AUDIO_RATES: number[] = [8000, 11025, 12000, 16000, 22050, 24000, 32000, 44100, 48000];

export function labAudioRate(requested: number): number {
  let rate = 16000;
  for (const candidate of AUDIO_RATES) {
    if (Math.abs(candidate - requested) < Math.abs(rate - requested)) rate = candidate;
  }
  return rate;
}

export function labTonePcm(frequency: number, endFrequency: number, duration: number, amplitude: number): ArrayBuffer {
  if (![frequency, endFrequency, duration, amplitude].every((number: number) => Number.isFinite(number)) ||
    Math.min(frequency, endFrequency) < 20 || Math.max(frequency, endFrequency) > 16000 ||
    duration <= 0 || duration > 8 || amplitude < 0 || amplitude > 0.25) return new ArrayBuffer(0);
  const samples = Math.ceil(duration * LAB_TONE_RATE);
  const fade = Math.max(1, Math.min(Math.floor(samples / 2), LAB_TONE_RATE * 0.008));
  const slope = (endFrequency - frequency) / duration;
  const data = new ArrayBuffer(samples * 2);
  const view = new DataView(data);
  for (let index = 0; index < samples; index++) {
    const seconds = index / LAB_TONE_RATE;
    const envelope = Math.min(1, index / fade, (samples - 1 - index) / fade);
    const phase = 2 * Math.PI * (frequency * seconds + 0.5 * slope * seconds * seconds);
    view.setInt16(index * 2, Math.round(Math.sin(phase) * amplitude * envelope * 32767), true);
  }
  return data;
}
