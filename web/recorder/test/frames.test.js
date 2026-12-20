import assert from 'node:assert/strict';
import { test } from 'node:test';

import { turnFor, upright } from '../pose/frames.js';

/**
 * A 3 × 2 picture whose pixels are numbered row by row:
 *   1 2 3
 *   4 5 6
 */
const W = 3;
const H = 2;
const picture = () => new Uint8ClampedArray(new Uint32Array([1, 2, 3, 4, 5, 6]).buffer);

function turn(rotation, flip) {
  const target = new Uint8ClampedArray(W * H * 4);
  const size = upright(picture(), W, H, rotation, flip, target);
  const pixels = Array.from(new Uint32Array(target.buffer));
  const rows = [];
  for (let y = 0; y < size.height; y++) rows.push(pixels.slice(y * size.width, (y + 1) * size.width));
  return { size, rows };
}

test('0°: as it is', () => {
  assert.deepEqual(turn(0, false), { size: { width: 3, height: 2 }, rows: [[1, 2, 3], [4, 5, 6]] });
});

test('90° clockwise: the left column becomes the top row', () => {
  assert.deepEqual(turn(90, false), { size: { width: 2, height: 3 }, rows: [[4, 1], [5, 2], [6, 3]] });
});

test('180°: upside down', () => {
  assert.deepEqual(turn(180, false), { size: { width: 3, height: 2 }, rows: [[6, 5, 4], [3, 2, 1]] });
});

test('270° clockwise: the right column becomes the top row', () => {
  assert.deepEqual(turn(270, false), { size: { width: 2, height: 3 }, rows: [[3, 6], [2, 5], [1, 4]] });
});

test('mirrored after turning', () => {
  assert.deepEqual(turn(0, true).rows, [[3, 2, 1], [6, 5, 4]]);
  assert.deepEqual(turn(90, true).rows, [[1, 4], [2, 5], [3, 6]]);
});

test('four quarter turns come back', () => {
  let pixels = picture();
  let [w, h] = [W, H];
  for (let i = 0; i < 4; i++) {
    const target = new Uint8ClampedArray(pixels.length);
    ({ width: w, height: h } = upright(pixels, w, h, 90, false, target));
    pixels = target;
  }
  assert.deepEqual([w, h], [W, H]);
  assert.deepEqual(Array.from(new Uint32Array(pixels.buffer)), [1, 2, 3, 4, 5, 6]);
});

test('turns the frames of a phone held sideways on an upright screen', () => {
  assert.equal(turnFor(null, 'user', false), 0);
  assert.equal(turnFor('left', 'user', false), 90);
  assert.equal(turnFor('right', 'user', false), 270);
  // The back camera sees the other way.
  assert.equal(turnFor('left', 'environment', false), 270);
  assert.equal(turnFor('right', 'environment', false), 90);
  // A phone on which the guess was the wrong way round.
  assert.equal(turnFor('left', 'user', true), 270);
  assert.equal(turnFor('right', 'environment', true), 270);
});
