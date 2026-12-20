import assert from 'node:assert/strict';
import { test } from 'node:test';

import { Tilt } from '../tilt.js';

/** A Tilt on a fake clock, and the sides it reported. */
function tilt() {
  const clock = { ms: 0 };
  const sides = [];
  const t = new Tilt((side) => sides.push(side), { events: null, now: () => clock.ms });
  /** Gravity (m/s²) along the phone's x and y, held for `ms`, sampled every 100 ms. */
  const hold = (x, y, ms) => {
    for (let i = 0; i <= ms; i += 100) {
      t.handle({ x, y, z: 0 });
      clock.ms += 100;
    }
  };
  return { t, sides, hold };
}

test('starts upright', () => {
  assert.equal(tilt().t.side, 'up');
});

test('a phone held sideways counts once it stays so', () => {
  const { t, sides, hold } = tilt();
  hold(9.8, 0, 300);
  assert.deepEqual(sides, []);
  hold(9.8, 0, 600);
  assert.deepEqual(sides, ['left']);
  assert.equal(t.side, 'left');
  hold(-9.8, 0, 800);
  assert.deepEqual(sides, ['left', 'right']);
  hold(0, -9.8, 800);
  assert.deepEqual(sides, ['left', 'right', 'down']);
  hold(0, 9.8, 800);
  assert.deepEqual(sides, ['left', 'right', 'down', 'up']);
});

test('a short wobble does not count', () => {
  const { sides, hold } = tilt();
  hold(9.8, 0, 300);
  hold(0, 9.8, 300);
  hold(9.8, 0, 300);
  assert.deepEqual(sides, []);
});

test('lying flat or halfway keeps the last side', () => {
  const { t, sides, hold } = tilt();
  hold(9.8, 0, 800);
  hold(0.2, 0.3, 2000); // flat on the table: gravity along z
  hold(6, 5, 2000); // at 45°: neither side clearly
  assert.deepEqual(sides, ['left']);
  assert.equal(t.side, 'left');
});

test('ignores readings without gravity', () => {
  const { t, sides } = tilt();
  t.handle(null);
  t.handle({ x: null, y: null, z: null });
  assert.deepEqual(sides, []);
});
