// One-stage multi-person pose estimation with RTMO, ported from
// src/MovingMovies.Core/Pose/RtmoEstimator.cs.
//
// Input: BGR float tensor [1, 3, H, W], letterboxed into the top-left corner, padding 114,
// no normalisation. Outputs: dets [1, N, 5] (x0, y0, x1, y1, score) and keypoints [1, N, 17, 3].

import { createSession } from './ort.js';

export class Rtmo {
  static async create(url, wanted = 'wasm') {
    const { ort, session, backend } = await createSession(url, wanted);
    // NOTE: The exports have dynamic input sizes, so the size comes from the model's name,
    // as in the C# version.
    const size = url.includes('rtmo-s') ? 640 : 416;
    return new Rtmo(ort, session, backend, size);
  }

  constructor(ort, session, backend, size) {
    this.ort = ort;
    this.session = session;
    this.backend = backend;
    this.inW = size;
    this.inH = size;
    this.input = new Float32Array(3 * size * size);
    this.scoreThreshold = 0.35;
  }

  /** `frame` is { width, height, data } with RGBA bytes (ImageData-like). */
  async estimate(frame) {
    const ratio = this.preprocess(frame);
    const tensor = new this.ort.Tensor('float32', this.input, [1, 3, this.inH, this.inW]);
    const results = await this.session.run({ [this.session.inputNames[0]]: tensor });

    let dets = null;
    let kps = null;
    for (const name of this.session.outputNames) {
      const t = results[name];
      if (t.dims.length === 3 && t.dims[2] === 5) dets = t;
      else if (t.dims.length === 4) kps = t;
    }
    if (!dets || !kps) throw new Error('Unexpected RTMO outputs; expected dets [1,N,5] and keypoints [1,N,K,3].');
    return this.postprocess(dets, kps, ratio, frame.width, frame.height);
  }

  postprocess(dets, kps, ratio, imgW, imgH) {
    const n = dets.dims[1];
    const k = kps.dims[2];
    const d = dets.data;
    const p = kps.data;
    const clamp = (v, max) => Math.min(max, Math.max(0, v));
    const poses = [];
    for (let i = 0; i < n; i++) {
      const score = d[i * 5 + 4];
      if (score < this.scoreThreshold) continue;
      const box = {
        x0: clamp(d[i * 5] / ratio, imgW),
        y0: clamp(d[i * 5 + 1] / ratio, imgH),
        x1: clamp(d[i * 5 + 2] / ratio, imgW),
        y1: clamp(d[i * 5 + 3] / ratio, imgH),
      };
      if (box.x1 - box.x0 < 2 || box.y1 - box.y0 < 2) continue;
      const kp = [];
      for (let j = 0; j < 17; j++) {
        if (j >= k) {
          kp.push({ x: 0, y: 0, s: 0 });
          continue;
        }
        const o = (i * k + j) * 3;
        kp.push({ x: p[o] / ratio, y: p[o + 1] / ratio, s: p[o + 2] });
      }
      poses.push({ box, score, kp });
    }
    return poses;
  }

  /** Bilinear letterbox resize into the planar BGR input. Returns the scale ratio. */
  preprocess(frame) {
    const { width, height, data } = frame;
    const ratio = Math.min(this.inH / height, this.inW / width);
    const newW = Math.max(1, Math.floor(width * ratio));
    const newH = Math.max(1, Math.floor(height * ratio));
    const plane = this.inW * this.inH;
    const input = this.input;
    input.fill(114);

    const inv = 1 / ratio;
    const maxX = width - 1;
    const maxY = height - 1;
    const stride = width * 4;
    for (let y = 0; y < newH; y++) {
      const sy = Math.min(maxY, Math.max(0, (y + 0.5) * inv - 0.5));
      const y0 = Math.floor(sy);
      const y1 = Math.min(y0 + 1, maxY);
      const fy = sy - y0;
      const row0 = y0 * stride;
      const row1 = y1 * stride;
      const dstRow = y * this.inW;
      for (let x = 0; x < newW; x++) {
        const sx = Math.min(maxX, Math.max(0, (x + 0.5) * inv - 0.5));
        const x0 = Math.floor(sx);
        const x1 = Math.min(x0 + 1, maxX);
        const fx = sx - x0;
        const a = row0 + x0 * 4;
        const b = row0 + x1 * 4;
        const c = row1 + x0 * 4;
        const e = row1 + x1 * 4;
        const dst = dstRow + x;
        // Planes are B, G, R; the frame is R, G, B, A.
        for (let ch = 0; ch < 3; ch++) {
          const src = 2 - ch;
          const top = data[a + src] + (data[b + src] - data[a + src]) * fx;
          const bottom = data[c + src] + (data[e + src] - data[c + src]) * fx;
          input[ch * plane + dst] = top + (bottom - top) * fy;
        }
      }
    }
    return ratio;
  }
}
