// The dark feedback picture on the phone, ported from
// src/MovingMovies.App/Views/FeedbackView.cs: dimmed grayscale camera image, thin skeletons
// (upper arms and thighs only) and a ring of 36 segments on each person's chest that shows
// how much energy they have left, with their seat number inside. The people, their seats and
// their energy come from the dimmer; without it, the phone's own poses are drawn faintly.

const Kp = { Nose: 0, LeftEye: 1, RightEye: 2, LeftEar: 3, RightEar: 4, LeftShoulder: 5, RightShoulder: 6, LeftHip: 11, RightHip: 12 };

// Upper arms and thighs (shoulder → elbow, hip → knee), the shoulders, hips and neck.
const BONES = [[5, 7], [6, 8], [5, 6], [5, 11], [6, 12], [11, 12], [11, 13], [12, 14], [0, 5], [0, 6]];

const RING_SEGMENTS = 36;
/** Time constant (s) with which a drawn skeleton glides towards the newest pose. */
const GLIDE_SECONDS = 0.25;
/** Time constant (s) with which the drawn ring follows the energy. */
const RING_GLIDE_SECONDS = 0.6;
/** How long a person who is momentarily not detected is still drawn. */
const HOLD_SECONDS = 0.6;

export class Feedback {
  constructor(canvas, video, { bright = false, threshold = 0.3 } = {}) {
    this.video = video;
    this.canvas = canvas;
    this.ctx = canvas.getContext('2d');
    this.bright = bright;
    this.threshold = threshold;
    // Brightness of the grayscale camera image (the C# app's CameraImageBrightness).
    this.imageBrightness = bright ? 0.6 : 0.25;
    // The size of the frames the poses are in (the pose worker may scale the video down).
    this.frameWidth = 0;
    this.frameHeight = 0;
    this.drawn = new Map();
    this.ringFill = new Map();
    this.ringRadius = new Map();
    this.lastSeen = new Map();
    this.lastRender = performance.now() / 1000;
  }

  /**
   * The frames the poses are in: their size, and how far (clockwise) the worker turned the
   * video's frames to make them (when the phone is held sideways but the screen stays upright).
   * `facing` is the camera's facingMode.
   */
  setFrameSize(width, height, turn = 0, facing = 'user') {
    this.frameWidth = width;
    this.frameHeight = height;
    this.videoTurn = turn;
    // NOTE: The screen is turned with the phone; a front camera sees the world mirrored, so it
    // turns the same way as the screen's content must, a back camera the other way.
    this.screenTurn = facing === 'user' ? turn : (360 - turn) % 360;
  }

  /**
   * Draws one frame. `state` is the dimmer's last state ({ people, ghosts }), or null; then
   * `localPoses` (the phone's own) are drawn as faint skeletons.
   */
  render(state, localPoses, message) {
    const ctx = this.ctx;
    const dpr = window.devicePixelRatio || 1;
    let cw = Math.round(this.canvas.clientWidth * dpr);
    let ch = Math.round(this.canvas.clientHeight * dpr);
    if (this.canvas.width !== cw || this.canvas.height !== ch) {
      this.canvas.width = cw;
      this.canvas.height = ch;
    }
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.fillStyle = '#000';
    ctx.fillRect(0, 0, this.canvas.width, this.canvas.height);
    // Held sideways while the screen stays upright: draw everything turned, so that it looks
    // upright to whoever looks at the phone. From here on, cw × ch is the turned canvas.
    const screenTurn = this.screenTurn ?? 0;
    if (screenTurn !== 0) {
      ctx.translate(cw / 2, ch / 2);
      ctx.rotate((screenTurn * Math.PI) / 180);
      if (screenTurn !== 180) [cw, ch] = [ch, cw];
      ctx.translate(-cw / 2, -ch / 2);
    }

    const vw = this.video.videoWidth;
    const vh = this.video.videoHeight;
    const videoTurn = this.videoTurn ?? 0;
    const sideways = videoTurn === 90 || videoTurn === 270;
    // The size of the frames as the worker turned them.
    const fw = sideways ? vh : vw;
    const fh = sideways ? vw : vh;
    const now = performance.now() / 1000;
    const k = 1 - Math.exp(-Math.min(0.5, Math.max(0, now - this.lastRender)) / GLIDE_SECONDS);
    this.lastRender = now;

    if (this.video.readyState < 2 || !vw) {
      this.text(message || 'Waiting for the camera…', cw / 2, ch / 2, 22 * dpr, 'rgba(170,150,120,0.7)');
      return;
    }

    // The video, turned as the worker turned it and mirrored like the poses, dimmed and grey.
    const videoScale = Math.min(cw / fw, ch / fh);
    const dw = fw * videoScale;
    const dh = fh * videoScale;
    const ox = (cw - dw) / 2;
    const oy = (ch - dh) / 2;
    ctx.save();
    ctx.filter = `grayscale(1) brightness(${this.imageBrightness})`;
    ctx.translate(ox + dw, oy);
    ctx.scale(-1, 1);
    if (videoTurn === 90) {
      ctx.translate(dw, 0);
      ctx.rotate(Math.PI / 2);
    } else if (videoTurn === 180) {
      ctx.translate(dw, dh);
      ctx.rotate(Math.PI);
    } else if (videoTurn === 270) {
      ctx.translate(0, dh);
      ctx.rotate(-Math.PI / 2);
    }
    ctx.drawImage(this.video, 0, 0, sideways ? dh : dw, sideways ? dw : dh);
    ctx.restore();
    const scale = this.frameWidth > 0 ? dw / this.frameWidth : videoScale;
    const map = (p) => [ox + p.x * scale, oy + p.y * scale];

    if (!state) {
      for (const pose of localPoses) this.skeleton(pose.kp, map, this.bright ? 'rgb(150,110,70)' : 'rgb(60,40,22)', 2 * dpr);
    } else {
      for (const ghost of state.ghosts) this.skeleton(ghost, map, this.bright ? 'rgb(90,70,50)' : 'rgb(28,20,13)', 1.5 * dpr);

      const alive = new Set();
      for (const person of state.people) {
        if (person.seen) this.lastSeen.set(person.id, now);
        const seen = this.lastSeen.get(person.id);
        if (seen === undefined || now - seen > HOLD_SECONDS) continue;
        alive.add(person.id);
        const kp = this.glide(person.id, person.kp, k);
        this.skeleton(kp, map, this.bright ? 'rgb(225,160,95)' : 'rgb(70,45,25)', (this.bright ? 4 : 3) * dpr);
        const anchor = this.chestOf(kp) ?? this.headOf(kp);
        if (anchor) {
          const [x, y] = map(anchor);
          const radius = this.radiusOf(person.id, kp, scale, now, dpr);
          this.ring(x, y, radius, this.fillOf(person.id, person.energy, k));
          this.text(String(person.seat), x, y, 18 * dpr, this.bright ? 'rgb(255,225,180)' : 'rgb(140,95,55)');
        }
      }
      for (const map_ of [this.drawn, this.ringFill, this.ringRadius]) {
        for (const id of [...map_.keys()]) if (!alive.has(id)) map_.delete(id);
      }
    }

    if (message) this.text(message, cw / 2, ch - 24 * dpr, 14 * dpr, 'rgba(170,150,120,0.6)');
  }

  skeleton(kp, map, color, width) {
    const ctx = this.ctx;
    ctx.strokeStyle = color;
    ctx.lineWidth = width;
    ctx.lineCap = 'round';
    ctx.beginPath();
    for (const [a, b] of BONES) {
      if (kp[a].s < this.threshold || kp[b].s < this.threshold) continue;
      ctx.moveTo(...map(kp[a]));
      ctx.lineTo(...map(kp[b]));
    }
    ctx.stroke();
    if (kp[Kp.Nose].s >= this.threshold) {
      ctx.beginPath();
      ctx.arc(...map(kp[Kp.Nose]), 6 * (window.devicePixelRatio || 1), 0, 2 * Math.PI);
      ctx.stroke();
    }
  }

  /** A ring of segments, lit clockwise from the top: the more energy, the more segments. */
  ring(cx, cy, radius, fraction) {
    const ctx = this.ctx;
    const full = this.bright ? 235 : Math.round(Math.min(125, Math.max(55, 100 * this.imageBrightness + 45)));
    const empty = this.bright ? 70 : Math.round(Math.max(18, full * 0.35));
    const lit = Math.min(1, Math.max(0, fraction)) * RING_SEGMENTS;
    const outer = radius;
    const inner = radius * 0.6;
    const step = (2 * Math.PI) / RING_SEGMENTS;
    const gap = step * 0.2;
    for (let i = 0; i < RING_SEGMENTS; i++) {
      const a0 = -Math.PI / 2 + i * step + gap / 2;
      const a1 = a0 + step - gap;
      const t = Math.min(1, Math.max(0, lit - i));
      const grey = Math.round(empty + (full - empty) * t);
      ctx.fillStyle = `rgb(${grey},${grey},${grey})`;
      ctx.beginPath();
      ctx.arc(cx, cy, outer, a0, a1);
      ctx.arc(cx, cy, inner, a1, a0, true);
      ctx.closePath();
      ctx.fill();
    }
  }

  text(text, x, y, size, color) {
    const ctx = this.ctx;
    ctx.font = `${Math.round(size)}px system-ui, sans-serif`;
    ctx.fillStyle = color;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillText(text, x, y);
  }

  /** Moves the drawn keypoints of a person a step `k` towards the newest ones. */
  glide(id, target, k) {
    const drawn = this.drawn.get(id);
    if (!drawn) {
      const copy = target.map((p) => ({ ...p }));
      this.drawn.set(id, copy);
      return copy;
    }
    for (let i = 0; i < target.length; i++) {
      const t = target[i];
      const d = drawn[i];
      drawn[i] = t.s < this.threshold || d.s < this.threshold
        ? { ...t }
        : { x: d.x + (t.x - d.x) * k, y: d.y + (t.y - d.y) * k, s: t.s };
    }
    return drawn;
  }

  /** The drawn fill of a person's ring; filling glides quicker than emptying. */
  fillOf(id, target, frameK) {
    const dt = -Math.log(1 - Math.min(frameK, 0.999999)) * GLIDE_SECONDS;
    const last = this.ringFill.get(id);
    const tau = last !== undefined && target > last ? RING_GLIDE_SECONDS / 2 : RING_GLIDE_SECONDS;
    const fill = last === undefined ? target : last + (target - last) * (1 - Math.exp(-dt / tau));
    this.ringFill.set(id, fill);
    return fill;
  }

  /** Ring size (canvas pixels) from the shoulder width, changed only slowly (time constant 2 s). */
  radiusOf(id, kp, scale, now, dpr) {
    const l = kp[Kp.LeftShoulder];
    const r = kp[Kp.RightShoulder];
    const target = l.s >= this.threshold && r.s >= this.threshold
      ? Math.min(160 * dpr, Math.max(34 * dpr, Math.abs(l.x - r.x) * scale * 0.45))
      : null;
    let last = this.ringRadius.get(id);
    if (!last) last = { radius: target ?? 40 * dpr, time: now };
    else if (target !== null) {
      const k = 1 - Math.exp(-Math.min(0.5, Math.max(0, now - last.time)) / 2.0);
      last = { radius: last.radius + (target - last.radius) * k, time: now };
    } else last = { radius: last.radius, time: now };
    this.ringRadius.set(id, last);
    return last.radius;
  }

  /** The middle of the chest, a bit below the shoulders; null without both shoulders. */
  chestOf(kp) {
    const l = kp[Kp.LeftShoulder];
    const r = kp[Kp.RightShoulder];
    if (l.s < this.threshold || r.s < this.threshold) return null;
    const x = (l.x + r.x) / 2;
    const y = (l.y + r.y) / 2;
    const hips = [kp[Kp.LeftHip], kp[Kp.RightHip]].filter((h) => h.s >= this.threshold);
    const hipY = hips.length ? hips.reduce((sum, h) => sum + h.y, 0) / hips.length : null;
    const down = hipY !== null && hipY > y ? 0.25 * (hipY - y) : 0.4 * Math.abs(l.x - r.x);
    return { x, y: y + down };
  }

  /** The nose, else the middle of the visible eyes and ears. */
  headOf(kp) {
    if (kp[Kp.Nose].s >= this.threshold) return kp[Kp.Nose];
    const parts = [Kp.LeftEye, Kp.RightEye, Kp.LeftEar, Kp.RightEar].map((i) => kp[i]).filter((p) => p.s >= this.threshold);
    if (!parts.length) return null;
    return { x: parts.reduce((s, p) => s + p.x, 0) / parts.length, y: parts.reduce((s, p) => s + p.y, 0) / parts.length };
  }
}
