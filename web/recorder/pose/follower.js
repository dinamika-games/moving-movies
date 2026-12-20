// Follows each person on every frame with the fast RTMPose-t, and looks for (new) people now
// and then with the slow RTMO; ported from src/MovingMovies.Core/Pose/PoseFollower.cs.
//
// As in the C# version, finding runs beside following, not in its way: `finder` (Finder
// below) runs RTMO in its own worker, best on the graphics card while following runs on the
// CPU. What it finds comes a while after the frame it looked at; it is merged in at the
// start of the next frame. People sitting on a sofa move little in that time.

import { iou, samePerson } from './geometry.js';

export class PoseFollower {
  constructor(finder, tracker) {
    this.finder = finder;
    this.tracker = tracker;
    this.follows = [];
    /** Look for people this often (seconds) while nobody is followed: as often as it can. */
    this.searchSeconds = 0;
    /** While people are followed, look for more this often (seconds). */
    this.detectSeconds = 0.5;
    this.matchIoU = 0.3;
    /** A followed person whose box matches a detection less than this is re-centred on it. */
    this.recentreIoU = 0.5;
    this.maxPersons = 8;
    this.detectedAt = -Infinity;
    this.found = null;
    this.trackMs = 0;
  }

  get detectMs() {
    return this.finder.ms;
  }

  /** A followed person no detection confirmed for this long is dropped (a box stuck on a cushion). */
  get confirmSeconds() {
    return Math.max(2.0, 2.5 * (this.detectSeconds + this.finder.ms / 1000));
  }

  /** Forgets everybody, e.g. when the phone turned: the boxes no longer fit. */
  reset() {
    this.follows = [];
    this.found = null;
    this.detectedAt = -Infinity;
    this.finder.forget();
  }

  /** The poses in `frame` ({ width, height, data } RGBA); `now` in seconds, only going forward. */
  async process(frame, now) {
    if (this.found) {
      this.merge(this.found.poses, now);
      this.found = null;
    }
    // Hand the finder this frame whenever it is free and due; it reports back later.
    const interval = this.follows.length === 0 ? this.searchSeconds : this.detectSeconds;
    if (!this.finder.busy && now - this.detectedAt >= interval) {
      this.detectedAt = now;
      const finding = this.finder.find(frame).then((poses) => {
        if (poses) this.found = { poses };
      });
      // Without a worker of its own, finding runs here, in line.
      if (this.finder.inline) await finding;
    }

    const started = performance.now();
    const results = await this.tracker.trackAll(frame, this.follows.map((f) => f.box));
    const poses = [];
    const kept = [];
    results.forEach((result, i) => {
      const follow = this.follows[i];
      if (!result || now - follow.confirmedAt > this.confirmSeconds) return;
      follow.box = result.next;
      follow.poseBox = result.pose.box;
      follow.pose = result.pose;
      kept.push(follow);
      poses.push(result.pose);
    });
    this.follows = kept;
    this.removeDuplicates(poses);
    this.trackMs = performance.now() - started;
    return poses;
  }

  /** Confirms (and if need be re-centres) matched persons and starts following new ones. */
  merge(found, now) {
    const taken = new Array(this.follows.length).fill(false);
    for (const detection of [...found].sort((a, b) => b.score - a.score)) {
      const seed = this.tracker.seedBox(detection);
      if (!seed) continue;

      let best = -1;
      let bestIoU = this.matchIoU;
      for (let i = 0; i < this.follows.length; i++) {
        if (taken[i]) continue;
        let overlap = iou(detection.box, this.follows[i].poseBox);
        if (this.follows[i].pose && samePerson(detection, this.follows[i].pose)) overlap = Math.max(overlap, 0.99);
        if (overlap >= bestIoU) {
          bestIoU = overlap;
          best = i;
        }
      }

      if (best >= 0) {
        taken[best] = true;
        const follow = this.follows[best];
        follow.confirmedAt = now;
        // NOTE: The detection is of an older frame: only a box that slid off the person is
        // moved back onto it.
        if (iou(detection.box, follow.poseBox) < this.recentreIoU) Object.assign(follow, { box: seed, poseBox: detection.box });
      } else if (this.follows.length < this.maxPersons) {
        this.follows.push({ box: seed, poseBox: detection.box, pose: detection, confirmedAt: now });
        taken.push(true);
      }
    }
  }

  /** Two boxes that slid onto the same person: keep the more confident one. */
  removeDuplicates(poses) {
    for (let i = poses.length - 1; i >= 0; i--) {
      for (let j = 0; j < i; j++) {
        if (!samePerson(poses[i], poses[j])) continue;
        const drop = poses[i].score <= poses[j].score ? i : j;
        poses.splice(drop, 1);
        this.follows.splice(drop, 1);
        i = poses.length;
        break;
      }
    }
  }
}

/**
 * Runs RTMO on a frame: in its own worker (finder-worker.js) where the browser lets a worker
 * start another, else in line.
 */
export class Finder {
  static async create(url, preferred) {
    const finder = new Finder();
    if (typeof Worker !== 'undefined') {
      try {
        await finder.startWorker(url, preferred);
        return finder;
      } catch (error) {
        console.warn('Finding people in line, without a worker of its own:', error);
        finder.worker?.terminate();
        finder.worker = null;
      }
    }
    const { Rtmo } = await import('./rtmo.js');
    const { pickBackend } = await import('./ort.js');
    finder.rtmo = await Rtmo.create(url, await pickBackend(preferred === 'webgpu' ? 'webgpu' : 'wasm'));
    finder.backend = finder.rtmo.backend;
    finder.inline = true;
    return finder;
  }

  constructor() {
    this.worker = null;
    this.rtmo = null;
    this.inline = false;
    this.backend = null;
    this.busy = false;
    this.ms = 0;
    this.id = 0;
    this.pending = null;
    this.spare = null;
    this.forgotten = -1;
  }

  async startWorker(url, preferred) {
    this.worker = new Worker(new URL('./finder-worker.js', import.meta.url), { type: 'module' });
    await new Promise((resolve, reject) => {
      this.worker.onerror = (event) => reject(new Error(event.message || 'The finder worker failed.'));
      this.worker.onmessage = (event) => {
        const message = event.data;
        if (message.type === 'ready') {
          this.backend = message.backend;
          resolve();
        } else if (message.type === 'error' && !this.backend) {
          reject(new Error(message.message));
        } else if (message.type === 'found' || message.type === 'error') {
          if (message.pixels) this.spare = message.pixels;
          if (message.type === 'found') this.ms = message.ms;
          else console.warn('Finding people failed:', message.message);
          const { resolve: done, id } = this.pending ?? {};
          this.pending = null;
          this.busy = false;
          // A frame from before forget() is of no use any more.
          done?.(message.type === 'found' && id > this.forgotten ? message.poses : null);
        }
      };
      this.worker.postMessage({ type: 'init', url, preferred });
    });
  }

  /** What was found in `frame`: a copy goes to the worker, so the frame can be reused at once. */
  find(frame) {
    this.busy = true;
    if (this.inline) {
      const started = performance.now();
      return this.rtmo.estimate(frame).then((poses) => {
        this.ms = performance.now() - started;
        this.busy = false;
        return poses;
      });
    }
    const size = frame.data.byteLength;
    const pixels = this.spare?.byteLength === size ? this.spare : new ArrayBuffer(size);
    this.spare = null;
    new Uint8ClampedArray(pixels).set(frame.data);
    const id = ++this.id;
    return new Promise((resolve) => {
      this.pending = { resolve, id };
      this.worker.postMessage({ type: 'find', id, width: frame.width, height: frame.height, pixels }, [pixels]);
    });
  }

  /** Whatever is being found now is dropped when it comes. */
  forget() {
    this.forgotten = this.id;
  }
}
