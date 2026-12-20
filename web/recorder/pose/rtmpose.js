// Follows one person's pose with RTMPose-t, a top-down estimator that only looks at the box
// around the person; ported from src/MovingMovies.Core/Pose/RtmPoseTracker.cs.
//
// Input: RGB float tensor [N, 3, 256, 192] (N people at once), normalised with ImageNet mean and std.
// Outputs: simcc_x [1, 17, 384] and simcc_y [1, 17, 512] (half-pixel bins).

import { createSession } from './ort.js';

export const INPUT_WIDTH = 192;
export const INPUT_HEIGHT = 256;
const MEAN = [123.675, 116.28, 103.53]; // R, G, B
const STD = [58.395, 57.12, 57.375];

export class RtmPose {
  static async create(url, wanted = 'wasm') {
    const { ort, session, backend } = await createSession(url, wanted);
    return new RtmPose(ort, session, backend);
  }

  constructor(ort, session, backend) {
    this.ort = ort;
    this.session = session;
    this.backend = backend;
    this.input = new Float32Array(3 * INPUT_WIDTH * INPUT_HEIGHT);
    this.trackThreshold = 0.4;
    this.seedThreshold = 0.3;
    this.minKeypoints = 4;
  }

  /** The box in which to look for the person of an RTMO pose; null if the pose is too vague. */
  seedBox(pose) {
    return followBox(pose.kp, this.seedThreshold, this.minKeypoints);
  }

  /**
   * The pose in each of `boxes` and the box for the next frame (null for a person who was
   * lost), all people in one run of the network: on a phone, each run has a high fixed cost.
   */
  async trackAll(frame, boxes) {
    const plane = 3 * INPUT_WIDTH * INPUT_HEIGHT;
    const valid = boxes.map((box) => box.x1 - box.x0 > 1 && box.y1 - box.y0 > 1);
    const used = boxes.filter((_, i) => valid[i]);
    if (used.length === 0) return boxes.map(() => null);
    if (this.input.length < used.length * plane) this.input = new Float32Array(used.length * plane);
    used.forEach((box, i) => {
      preprocess(frame, (box.x0 + box.x1) / 2, (box.y0 + box.y1) / 2, box.x1 - box.x0, box.y1 - box.y0,
        this.input.subarray(i * plane, (i + 1) * plane));
    });

    const tensor = new this.ort.Tensor('float32', this.input.subarray(0, used.length * plane), [used.length, 3, INPUT_HEIGHT, INPUT_WIDTH]);
    const outputs = await this.session.run({ [this.session.inputNames[0]]: tensor });
    const simccX = outputs.simcc_x.data;
    const simccY = outputs.simcc_y.data;
    const binsX = INPUT_WIDTH * 2;
    const binsY = INPUT_HEIGHT * 2;

    let n = 0;
    return boxes.map((box, index) => {
      if (!valid[index]) return null;
      const i = n++;
      const cx = (box.x0 + box.x1) / 2;
      const cy = (box.y0 + box.y1) / 2;
      const w = box.x1 - box.x0;
      const h = box.y1 - box.y0;
      const kp = [];
      let scoreSum = 0;
      for (let k = 0; k < 17; k++) {
        const ox = (i * 17 + k) * binsX;
        const oy = (i * 17 + k) * binsY;
        const bx = argMax(simccX, ox, binsX);
        const by = argMax(simccY, oy, binsY);
        const x = cx - w / 2 + ((bx / 2) * w) / INPUT_WIDTH;
        const y = cy - h / 2 + ((by / 2) * h) / INPUT_HEIGHT;
        const s = Math.min(simccX[ox + bx], simccY[oy + by]);
        kp.push({ x, y, s });
        scoreSum += s;
      }
      const next = followBox(kp, this.trackThreshold, this.minKeypoints);
      if (!next) return null;
      return { pose: { box: boxOf(kp, this.trackThreshold), score: scoreSum / 17, kp }, next };
    });
  }

  /** The pose in `box` and the box for the next frame; null if the person was lost. */
  async track(frame, box) {
    return (await this.trackAll(frame, [box]))[0];
  }
}

/** The box around the confident keypoints, padded by 1.25 and widened to the input's aspect. */
export function followBox(kp, threshold, minKeypoints) {
  let x0 = Infinity;
  let y0 = Infinity;
  let x1 = -Infinity;
  let y1 = -Infinity;
  let count = 0;
  for (const p of kp) {
    if (p.s < threshold) continue;
    count++;
    x0 = Math.min(x0, p.x);
    y0 = Math.min(y0, p.y);
    x1 = Math.max(x1, p.x);
    y1 = Math.max(y1, p.y);
  }
  if (count < minKeypoints) return null;
  let w = (x1 - x0) * 1.25;
  let h = (y1 - y0) * 1.25;
  if (w * INPUT_HEIGHT > h * INPUT_WIDTH) h = (w * INPUT_HEIGHT) / INPUT_WIDTH;
  else w = (h * INPUT_WIDTH) / INPUT_HEIGHT;
  const cx = (x0 + x1) / 2;
  const cy = (y0 + y1) / 2;
  return { x0: cx - w / 2, y0: cy - h / 2, x1: cx + w / 2, y1: cy + h / 2 };
}

/** The box around the keypoints at least `threshold` confident (all if none). */
export function boxOf(kp, threshold) {
  const confident = kp.filter((k) => k.s >= threshold);
  const points = confident.length > 0 ? confident : kp;
  return {
    x0: Math.min(...points.map((p) => p.x)),
    y0: Math.min(...points.map((p) => p.y)),
    x1: Math.max(...points.map((p) => p.x)),
    y1: Math.max(...points.map((p) => p.y)),
  };
}

function argMax(values, offset, length) {
  let best = 0;
  for (let i = 1; i < length; i++) if (values[offset + i] > values[offset + best]) best = i;
  return best;
}

/** Cuts the box out of the RGBA frame into the planar, normalised RGB input; nearest pixels. */
function preprocess(frame, cx, cy, w, h, target) {
  const plane = INPUT_WIDTH * INPUT_HEIGHT;
  const { width, height, data } = frame;
  for (let y = 0; y < INPUT_HEIGHT; y++) {
    const iy = Math.trunc(cy - h / 2 + ((y + 0.5) * h) / INPUT_HEIGHT);
    const insideY = iy >= 0 && iy < height;
    for (let x = 0; x < INPUT_WIDTH; x++) {
      const ix = Math.trunc(cx - w / 2 + ((x + 0.5) * w) / INPUT_WIDTH);
      const index = y * INPUT_WIDTH + x;
      if (!insideY || ix < 0 || ix >= width) {
        for (let c = 0; c < 3; c++) target[c * plane + index] = -MEAN[c] / STD[c];
        continue;
      }
      const pixel = (iy * width + ix) * 4;
      for (let c = 0; c < 3; c++) target[c * plane + index] = (data[pixel + c] - MEAN[c]) / STD[c];
    }
  }
}
