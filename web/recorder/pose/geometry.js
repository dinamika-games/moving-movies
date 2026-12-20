// Pose geometry the recorder needs, from src/MovingMovies.Core/Pose/PoseTypes.cs (the same
// as experimental/dimmer/engine/pose.mjs, copied because the two are deployed separately).
//
// A pose is { box: { x0, y0, x1, y1 }, score, kp: [{ x, y, s } × 17] } in frame pixels.

export const KEYPOINT_COUNT = 17;

const width = (b) => b.x1 - b.x0;
const height = (b) => b.y1 - b.y0;
const area = (b) => Math.max(0, width(b)) * Math.max(0, height(b));

export function iou(a, b) {
  const ix = Math.max(0, Math.min(a.x1, b.x1) - Math.max(a.x0, b.x0));
  const iy = Math.max(0, Math.min(a.y1, b.y1) - Math.max(a.y0, b.y0));
  const inter = ix * iy;
  const union = area(a) + area(b) - inter;
  return union <= 0 ? 0 : inter / union;
}

export function samePerson(a, b, threshold = 0.3) {
  const ix = Math.min(a.box.x1, b.box.x1) - Math.max(a.box.x0, b.box.x0);
  const iy = Math.min(a.box.y1, b.box.y1) - Math.max(a.box.y0, b.box.y0);
  const smaller = Math.min(area(a.box), area(b.box));
  if (ix > 0 && iy > 0 && smaller > 0 && (ix * iy) / smaller >= 0.6) return true;

  const size = Math.max(1, Math.max(width(a.box), height(a.box), width(b.box), height(b.box)));
  let shared = 0;
  let close = 0;
  for (let k = 0; k < KEYPOINT_COUNT; k++) {
    const p = a.kp[k];
    const q = b.kp[k];
    if (p.s < threshold || q.s < threshold) continue;
    shared++;
    const dx = p.x - q.x;
    const dy = p.y - q.y;
    if (dx * dx + dy * dy < 0.1 * 0.1 * size * size) close++;
  }
  return shared >= 3 && close * 2 > shared;
}
