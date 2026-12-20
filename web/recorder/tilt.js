// How the phone is held, from the gravity sensor: the screen doesn't turn with the phone when
// rotation is locked (or the browser keeps the page upright), and then neither do the
// camera's frames. The pose worker then turns the frames itself.

/** Gravity must point this much (m/s²) more along one axis than the other to count. */
const MARGIN = 3;
/** A way of holding the phone must last this long (ms) before it counts. */
const STEADY_MS = 600;

export class Tilt {
  /**
   * `onChange(side)`: 'up' (upright), 'down', 'left' or 'right' (the edge that points down).
   * `options.events` gives the devicemotion events (null: none, the tests call handle), and
   * `options.now` the time in ms.
   */
  constructor(onChange, { events = window, now = () => performance.now() } = {}) {
    this.onChange = onChange;
    this.now = now;
    this.side = 'up';
    this.candidate = null;
    this.since = 0;
    events?.addEventListener('devicemotion', (event) => this.handle(event.accelerationIncludingGravity));
  }

  handle(g) {
    if (!g || g.x == null || g.y == null) return;
    const ax = Math.abs(g.x);
    const ay = Math.abs(g.y);
    let side = null;
    // NOTE: Lying flat (gravity along z) says nothing: keep the last side.
    if (ax > 5 && ax > ay + MARGIN) side = g.x > 0 ? 'left' : 'right';
    else if (ay > 5 && ay > ax + MARGIN) side = g.y > 0 ? 'up' : 'down';
    if (side === null || side === this.side) {
      this.candidate = null;
      return;
    }
    const now = this.now();
    if (side !== this.candidate) {
      this.candidate = side;
      this.since = now;
    } else if (now - this.since >= STEADY_MS) {
      this.side = side;
      this.candidate = null;
      this.onChange(side);
    }
  }

  /**
   * The side if the phone is held sideways while the screen stays upright (the frames then
   * come turned), else null.
   */
  sidewaysOnUprightScreen() {
    const type = screen.orientation?.type ?? (innerWidth > innerHeight ? 'landscape' : 'portrait');
    const screenLandscape = type.startsWith('landscape');
    return (this.side === 'left' || this.side === 'right') && !screenLandscape ? this.side : null;
  }
}
