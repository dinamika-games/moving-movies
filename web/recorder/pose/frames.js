// Turning the camera's frames upright, for the pose worker (worker.js). Phones give the frames
// as the sensor sees them, often turned by 90°; and when the phone is held sideways while the
// screen stays upright (rotation locked), the frames come upright for the screen but sideways
// for the people in them (see tilt.js).

/**
 * Turns RGBA `source` (width × height) by `rotation` degrees clockwise, then mirrors it if
 * `flip` (as a VideoFrame says to show it), into `target`. Returns the turned size.
 */
export function upright(source, width, height, rotation, flip, target) {
  const turned = rotation === 90 || rotation === 270;
  const w = turned ? height : width;
  const h = turned ? width : height;
  const src = new Uint32Array(source.buffer, source.byteOffset, width * height);
  const dst = new Uint32Array(target.buffer, target.byteOffset, w * h);
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      const ox = flip ? w - 1 - x : x;
      let sx;
      let sy;
      if (rotation === 90) {
        sx = y;
        sy = height - 1 - ox;
      } else if (rotation === 180) {
        sx = width - 1 - ox;
        sy = height - 1 - y;
      } else if (rotation === 270) {
        sx = width - 1 - y;
        sy = ox;
      } else {
        sx = ox;
        sy = y;
      }
      dst[y * w + x] = src[sy * width + sx];
    }
  }
  return { width: w, height: h };
}

/**
 * How far (degrees clockwise) to turn the frames when the phone is held sideways on an upright
 * screen: `side` is the edge that points down ('left' or 'right', null when upright), `facing`
 * the camera's facingMode, and `swap` whether the guess turned out the wrong way round on this
 * phone (the worker tries both ways once and keeps the better one).
 */
export function turnFor(side, facing, swap) {
  if (side === null || side === undefined) return 0;
  // NOTE: Worked out for a front camera whose frames aren't mirrored, with the gravity
  // sensor as in the spec; a back camera sees the other way.
  let turn = side === 'left' ? 90 : 270;
  if (facing === 'environment') turn = 360 - turn;
  return swap ? (turn + 180) % 360 : turn;
}
