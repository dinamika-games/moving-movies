import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

import { decodeState, encodePoses } from '../protocol.js';

const data = (path) => readFileSync(new URL(path, import.meta.url), 'utf8');

/** What a recorder sent to the dimmer (shared with the C# tests; see its README.md there). */
const recorded = data('../../../tests/MovingMovies.Dimmer.Tests/data/recorder-session.jsonl')
  .split('\n')
  .filter((line) => line.length > 0)
  .map((line) => JSON.parse(line));

const unflatten = (k) => Array.from({ length: k.length / 3 }, (_, i) => ({ x: k[3 * i], y: k[3 * i + 1], s: k[3 * i + 2] }));

test('encodes the poses as the dimmer reads them (the recorded session, round trip)', () => {
  const frames = recorded.filter((m) => m.type === 'poses');
  assert.ok(frames.length >= 100);
  for (const message of frames) {
    const poses = message.poses.map((p) => ({
      box: { x0: p.b[0], y0: p.b[1], x1: p.b[2], y1: p.b[3] },
      score: p.s,
      kp: unflatten(p.k),
    }));
    assert.deepEqual(encodePoses(poses, message.w, message.h, message.t, message.info), message);
  }
});

test('rounds to what the dimmer needs', () => {
  const kp = Array.from({ length: 17 }, (_, i) => ({ x: i + 0.123456, y: 2 * i + 0.98765, s: 0.876543 }));
  const message = encodePoses([{ box: { x0: 1.234, y0: 2.345, x1: 3.456, y1: 4.567 }, score: 0.98765, kp }], 640, 480, 12.3456789);
  assert.deepEqual(Object.keys(message), ['type', 't', 'w', 'h', 'poses']);
  assert.equal(message.type, 'poses');
  assert.equal(message.t, 12.346);
  assert.deepEqual(message.poses[0].b, [1.2, 2.3, 3.5, 4.6]);
  assert.equal(message.poses[0].s, 0.99);
  assert.equal(message.poses[0].k.length, 51);
  assert.deepEqual(message.poses[0].k.slice(0, 3), [0.1, 1, 0.88]);
});

test('info goes along only when given', () => {
  assert.ok(!('info' in encodePoses([], 640, 480, 1)));
  assert.deepEqual(encodePoses([], 640, 480, 1, { fps: 4.5 }).info, { fps: 4.5 });
});

test('decodes the state the dimmer sends', () => {
  // Sent by the C# dimmer (src/MovingMovies.Dimmer/Protocol/Messages.cs) to a recorder.
  const state = decodeState(JSON.parse(data('data/dimmer-state.json')));
  assert.equal(state.people.length, 1);
  const person = state.people[0];
  assert.equal(person.seat, 1);
  assert.equal(person.seen, true);
  assert.ok(person.energy >= 0 && person.energy <= 1);
  assert.equal(person.kp.length, 17);
  assert.deepEqual(Object.keys(person.kp[0]), ['x', 'y', 's']);
  assert.ok(Array.isArray(state.ghosts));
});
