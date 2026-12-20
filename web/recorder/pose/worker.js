// The pose estimation, off the main thread, as in ../learn-by-boxing: the camera's frames
// come straight into the worker (a stream of VideoFrames where the browser can, else
// ImageBitmaps from the page), the newest one is processed and the ones that came meanwhile
// are dropped, so the poses never lag behind. Following people (RTMPose) runs here, on the
// CPU by default; finding them (RTMO) in a worker of its own (Finder), by default on the
// graphics card, so the two run at the same time.
//
// Messages in:
//   { type: 'init', modelBase, detector, follow, find }   backends: 'wasm', 'webgpu' or 'auto'
//   { type: 'stream', frames, width, height }   a ReadableStream<VideoFrame> (transferred), and
//                                       the size the page shows the video at (upright)
//   { type: 'size', width, height }     the video's shown size changed (the phone turned)
//   { type: 'turn', side, facing }      the phone is held sideways ('left' or 'right': the edge
//                                       down) while the screen, and so the frames, stay upright;
//                                       null when not; facing: the camera's facingMode
//   { type: 'frame', image }            an ImageBitmap (transferred), when there is no stream
// Messages out:
//   { type: 'ready', backend: { tracker, detector }, threads }
//   { type: 'poses', t, w, h, poses, ms, trackMs, detectMs, turn }   mirrored frame pixels;
//                                       turn: how far (clockwise) the worker turned the frames
//   { type: 'want' }                    ready for the next ImageBitmap
//   { type: 'unstream' }                the frames of the stream can't be turned upright: send
//                                       ImageBitmaps instead
//   { type: 'error', message }

import { AutoBrightness } from './auto-brightness.js';
import { Finder, PoseFollower } from './follower.js';
import { pickBackend, threads } from './ort.js';
import { RtmPose } from './rtmpose.js';

/** Frames are scaled to at most this width: the models look at 416 px at most anyway. */
const MAX_WIDTH = 640;

let follower = null;
const autoBrightness = new AutoBrightness(110);
// NOTE: Mirrored, so that the person sitting on the left (seen from the sofa) is on the left
// of the picture and gets the left part of the movie screen, as in the C# app. Only the poses
// are mirrored, not the pixels.
const mirror = true;
let canvas = null;
let context = null;
let pixels = new Uint8ClampedArray(0);
let reader = null;
let rotated = new Uint8ClampedArray(0);
/** The size the page shows the video at, which is upright. */
let shown = { width: 0, height: 0 };
let mismatches = 0;
/**
 * Turning the frames when the phone is held sideways but they come upright (see tilt.js):
 * `turn` degrees clockwise. Which way is right depends on the camera and the sensor, so the
 * first time, the finder looks both ways and keeps the way it sees people better (`trial`);
 * the answer (`swap`) holds for the rest of the session.
 */
const turning = { side: null, facing: 'user', turn: 0, swap: false, swapKnown: false, trial: null };
let turnBuffer = new Uint8ClampedArray(0);

function guessTurn() {
  if (turning.side === null) return 0;
  // NOTE: Worked out for a front camera whose frames aren't mirrored, with the gravity
  // sensor as in the spec; a back camera sees the other way.
  let turn = turning.side === 'left' ? 90 : 270;
  if (turning.facing === 'environment') turn = 360 - turn;
  return turning.swap ? (turn + 180) % 360 : turn;
}

function setTurn(turn) {
  if (turn === turning.turn) return;
  turning.turn = turn;
  follower?.reset();
}

/** Score of what the finder found: how clearly it sees people. */
const seen = (poses) => poses.reduce((sum, p) => sum + p.score, 0);

/** During a trial, judges what the finder found; true if it was used up by the trial. */
function judgeTrial() {
  const trial = turning.trial;
  const found = follower.found;
  if (!trial || !found) return false;
  const score = seen(found.poses);
  if (trial.first === undefined) {
    trial.first = score;
    setTurn((turning.turn + 180) % 360);
    return true;
  }
  turning.trial = null;
  if (Math.max(score, trial.first) > 0) turning.swapKnown = true;
  if (score > trial.first) {
    turning.swap = !turning.swap;
    return false;
  }
  setTurn((turning.turn + 180) % 360);
  return true;
}

/** The size of the last frame: when it changes, the phone turned. */
let frameSize = '';

/** Seconds on a clock shared by all the phone's threads. */
const clock = () => (performance.timeOrigin + performance.now()) / 1000;

const post = (message) => self.postMessage(message);

async function init({ modelBase, detector, follow, find }) {
  // NOTE: One build of ONNX Runtime per worker: here the CPU one unless following on the GPU.
  const [tracker, finder] = await Promise.all([
    pickBackend(follow).then((backend) => RtmPose.create(new URL('rtmpose-t.onnx', modelBase).href, backend)),
    Finder.create(new URL(`${detector}.onnx`, modelBase).href, find),
  ]);
  follower = new PoseFollower(finder, tracker);
  post({ type: 'ready', backend: { tracker: tracker.backend, detector: finder.backend }, threads: threads() });
}

/**
 * Turns RGBA `source` (width × height) by `rotation` degrees clockwise, then mirrors it if
 * `flip`, as a VideoFrame says to show it. Exported for the tests.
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

/** The pixels as RGBA, upright: straight from the VideoFrame's memory where we can, else through a canvas. */
async function readFrame(image) {
  if (typeof VideoFrame !== 'undefined' && image instanceof VideoFrame) {
    // NOTE: Phones give the camera's frames as the sensor sees them, often turned by 90°,
    // with a note how to turn them for display (which the <video> follows, but copyTo not).
    const rotation = image.rotation ?? 0;
    const flip = image.flip ?? false;
    const width = image.visibleRect?.width ?? image.codedWidth;
    const height = image.visibleRect?.height ?? image.codedHeight;
    if (width <= MAX_WIDTH && height <= MAX_WIDTH) {
      try {
        if (pixels.length !== width * height * 4) pixels = new Uint8ClampedArray(width * height * 4);
        await image.copyTo(pixels, { format: 'RGBA', colorSpace: 'srgb' });
        const turnKnown = image.rotation !== undefined;
        if (rotation === 0 && !flip) return { width, height, data: pixels, turnKnown };
        if (rotated.length !== pixels.length) rotated = new Uint8ClampedArray(pixels.length);
        const size = upright(pixels, width, height, rotation, flip, rotated);
        return { ...size, data: rotated, turnKnown };
      } catch {
        // Some browsers can't convert to RGBA; draw it instead.
      }
    }
  }
  const width = image.displayWidth ?? image.width;
  const height = image.displayHeight ?? image.height;
  const scale = Math.min(1, MAX_WIDTH / width);
  const w = Math.round(width * scale);
  const h = Math.round(height * scale);
  if (!canvas || canvas.width !== w || canvas.height !== h) {
    canvas = new OffscreenCanvas(w, h);
    context = canvas.getContext('2d', { willReadFrequently: true });
  }
  context.drawImage(image, 0, 0, w, h);
  const data = context.getImageData(0, 0, w, h);
  // NOTE: Drawing turns a VideoFrame upright; a bitmap of the video is upright anyway.
  return { width: w, height: h, data: data.data, turnKnown: true };
}

function mirrored(pose, width) {
  if (!mirror) return pose;
  return {
    ...pose,
    box: { x0: width - pose.box.x1, y0: pose.box.y0, x1: width - pose.box.x0, y1: pose.box.y1 },
    kp: pose.kp.map((k) => ({ x: width - k.x, y: k.y, s: k.s })),
  };
}

async function processFrame(image) {
  const started = performance.now();
  const t = clock();
  let frame;
  try {
    frame = await readFrame(image);
  } finally {
    image.close();
  }
  // Still turned (a browser that doesn't say how)? Then the page sends upright bitmaps instead.
  // NOTE: Several frames in a row, as the page learns of a turn of the phone a bit late.
  const portrait = (w, h) => h > w;
  if (!frame.turnKnown && shown.width > 0 && shown.width !== shown.height
    && portrait(frame.width, frame.height) !== portrait(shown.width, shown.height)) {
    if (++mismatches >= 10) {
      await reader?.cancel().catch(() => {});
      reader = null;
      post({ type: 'unstream' });
    }
    return;
  }
  mismatches = 0;
  // NOTE: Before turning this frame: the trial may turn the other way.
  judgeTrial();
  if (turning.turn !== 0) {
    if (turnBuffer.length !== frame.data.length) turnBuffer = new Uint8ClampedArray(frame.data.length);
    const size = upright(frame.data, frame.width, frame.height, turning.turn, false, turnBuffer);
    // NOTE: Frames are handled one after the other, so one buffer will do.
    frame = { ...frame, ...size, data: turnBuffer };
  }
  // The phone turned: the people are elsewhere in the picture now.
  const turnedSize = `${frame.width}x${frame.height}`;
  if (turnedSize !== frameSize) {
    if (frameSize) follower.reset();
    frameSize = turnedSize;
  }
  // Dark room: lift the shadows for the models.
  autoBrightness.process(frame.data);
  const poses = await follower.process(frame, t);
  post({
    type: 'poses',
    t,
    w: frame.width,
    h: frame.height,
    poses: poses.map((p) => mirrored(p, frame.width)),
    ms: performance.now() - started,
    trackMs: follower.trackMs,
    detectMs: follower.detectMs,
    turn: turning.turn,
  });
}

/** Takes the camera's frames as they come; always the newest, dropping those that came meanwhile. */
async function pump(frames) {
  await reader?.cancel().catch(() => {});
  reader = frames.getReader();
  const own = reader;
  let waiting = null;
  let busy = false;
  const work = async () => {
    busy = true;
    while (waiting !== null) {
      const frame = waiting;
      waiting = null;
      try {
        await processFrame(frame);
      } catch (error) {
        post({ type: 'error', message: String(error?.message ?? error) });
      }
    }
    busy = false;
  };
  for (;;) {
    const { value, done } = await own.read().catch(() => ({ done: true }));
    if (done) break;
    waiting?.close();
    waiting = value;
    if (!busy) work();
  }
}

let ready = Promise.resolve();

self.onmessage = async (event) => {
  const message = event.data;
  try {
    if (message.type === 'init') {
      ready = init(message);
      await ready;
      post({ type: 'want' });
    } else if (message.type === 'turn') {
      turning.side = message.side;
      turning.facing = message.facing ?? 'user';
      const turn = guessTurn();
      turning.trial = turn !== 0 && !turning.swapKnown ? {} : null;
      setTurn(turn);
    } else if (message.type === 'size') {
      shown = { width: message.width, height: message.height };
    } else if (message.type === 'stream') {
      shown = { width: message.width ?? 0, height: message.height ?? 0 };
      mismatches = 0;
      await ready;
      await pump(message.frames);
    } else if (message.type === 'frame') {
      await ready;
      await processFrame(message.image);
      post({ type: 'want' });
    }
  } catch (error) {
    post({ type: 'error', message: String(error?.message ?? error) });
  }
};
