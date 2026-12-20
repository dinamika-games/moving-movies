// The messages between the recorder and the dimmer over the data channel (JSON). Keep in
// sync with src/MovingMovies.Dimmer/Protocol/Messages.cs.
//
// The protocol has a version: the pairing code carries it (pairing.js), and each version of
// the recorder is deployed at its own URL (…/recorder/v1/, v2/, …), to which the dimmer's QR
// code points. Changes that keep the protocol update a version in place; only a change that
// breaks it starts a new version (see web/recorder/README.md).
//
// recorder → dimmer, every processed frame:
//   { type: 'poses', t, w, h, poses: [{ b: [x0, y0, x1, y1], s, k: [x, y, s, … × 17] }], info? }
//   info, now and then: how the phone fares (frame rate, timings, backends), for the log.
//   t: seconds on the phone's monotonic clock; w, h: frame size; coordinates in frame pixels
//   of the mirrored picture.
// dimmer → recorder, about 15 times a second:
//   { type: 'state', people: [{ id, seat, seen, energy, k }], ghosts: [k, …] }
//   energy: 0..1, how much of the most a person can bank is left; k as above, smoothed.

/** The version of the protocol (and of the pairing code); src/MovingMovies.Dimmer has the same. */
export const PROTOCOL_VERSION = 1;

const r1 = (v) => Math.round(v * 10) / 10;
const r2 = (v) => Math.round(v * 100) / 100;

export function encodePoses(poses, w, h, t, info = undefined) {
  return {
    ...(info ? { info } : {}),
    type: 'poses',
    t: Math.round(t * 1000) / 1000,
    w,
    h,
    poses: poses.map((p) => ({
      b: [r1(p.box.x0), r1(p.box.y0), r1(p.box.x1), r1(p.box.y1)],
      s: r2(p.score),
      k: p.kp.flatMap((q) => [r1(q.x), r1(q.y), r2(q.s)]),
    })),
  };
}

const unflatten = (k) => Array.from({ length: k.length / 3 }, (_, i) => ({ x: k[3 * i], y: k[3 * i + 1], s: k[3 * i + 2] }));

export function decodeState(msg) {
  return {
    people: msg.people.map((p) => ({ id: p.id, seat: p.seat, seen: p.seen, energy: p.energy, kp: unflatten(p.k) })),
    ghosts: msg.ghosts.map(unflatten),
  };
}
