// Brightens dark camera frames with a gamma curve towards a target mean brightness, so the
// pose models (trained on normally lit photos) still see people in a dark living room;
// ported from src/MovingMovies.Core/Pose/AutoBrightness.cs.

const MIN_GAMMA = 0.3;

export class AutoBrightness {
  constructor(target = 110) {
    this.target = target;
    this.adaptation = 0.15;
    this.gamma = 1;
    this.lut = new Uint8ClampedArray(256);
    this.rebuild();
  }

  /** Adapts to the frame's brightness and applies the curve to the RGBA data in place. */
  process(data) {
    const wanted = gammaFor(meanLuma(data), this.target);
    const next = this.gamma + (wanted - this.gamma) * this.adaptation;
    if (Math.abs(next - this.gamma) > 1e-3) {
      this.gamma = next;
      this.rebuild();
    }
    if (this.gamma >= 0.999) return;
    const lut = this.lut;
    for (let i = 0; i < data.length; i += 4) {
      data[i] = lut[data[i]];
      data[i + 1] = lut[data[i + 1]];
      data[i + 2] = lut[data[i + 2]];
    }
  }

  rebuild() {
    for (let v = 0; v < 256; v++) this.lut[v] = Math.round(255 * (v / 255) ** this.gamma);
  }
}

function meanLuma(data) {
  let sum = 0;
  let n = 0;
  for (let i = 0; i + 2 < data.length; i += 4 * 7) {
    sum += (77 * data[i] + 150 * data[i + 1] + 29 * data[i + 2]) >> 8;
    n++;
  }
  return n === 0 ? 0 : sum / n;
}

function gammaFor(mean, target) {
  if (target <= 0 || mean >= target) return 1;
  if (mean < 1) return MIN_GAMMA;
  return Math.min(1, Math.max(MIN_GAMMA, Math.log(target / 255) / Math.log(mean / 255)));
}
