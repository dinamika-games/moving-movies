import assert from 'node:assert/strict';
import { test } from 'node:test';

import { PAIRING_VERSION, decodePairing, offerSdp, withIceCredentials } from '../pairing.js';
import { PROTOCOL_VERSION } from '../protocol.js';

/**
 * The same fragment as in tests/MovingMovies.Dimmer.Tests/PairingTests.cs (Encodes_like_the_spike):
 * the C# dimmer encodes these values into exactly this.
 */
const FRAGMENT =
  'AQABAgMEBQYHCAkKCwwNDg8IZFVmcmFnMDEYZGltbWVyUGFzc3dvcmQwMTIzNDU2Nzg5CHBVZnJhZzAxGHBob25lUGFzc3dvcmQwMTIzNDU2Nzg5MKurq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urAsCoAQbDUAoAAALDUA';

test('decodes what the dimmer encodes', () => {
  const pairing = decodePairing(FRAGMENT);
  assert.equal(pairing.token, 'AAECAwQFBgcICQoLDA0ODw');
  assert.equal(pairing.dimmerUfrag, 'dUfrag01');
  assert.equal(pairing.dimmerPwd, 'dimmerPassword0123456789');
  assert.equal(pairing.phoneUfrag, 'pUfrag01');
  assert.equal(pairing.phonePwd, 'phonePassword01234567890');
  assert.equal(pairing.fingerprint, Array(32).fill('AB').join(':'));
  assert.deepEqual(pairing.candidates, [
    { address: '192.168.1.6', port: 50000 },
    { address: '10.0.0.2', port: 50000 },
  ]);
});

test('the pairing code is for this version of the protocol', () => {
  assert.equal(PAIRING_VERSION, PROTOCOL_VERSION);
  const bytes = Buffer.from(FRAGMENT, 'base64url');
  bytes[0] = PROTOCOL_VERSION + 1;
  assert.throws(() => decodePairing(bytes.toString('base64url')), /version 2 of the recorder.*Scan the QR code/);
});

test('rejects a cut-off code', () => {
  assert.throws(() => decodePairing(FRAGMENT.slice(0, 40)), /too short/);
});

test("rebuilds the dimmer's offer", () => {
  const sdp = offerSdp(decodePairing(FRAGMENT));
  const lines = sdp.split('\r\n');
  assert.ok(lines.includes('a=ice-ufrag:dUfrag01'));
  assert.ok(lines.includes('a=ice-pwd:dimmerPassword0123456789'));
  assert.ok(lines.includes(`a=fingerprint:sha-256 ${Array(32).fill('AB').join(':')}`));
  assert.ok(lines.includes('a=setup:actpass'));
  assert.ok(lines.includes('m=application 9 UDP/DTLS/SCTP webrtc-datachannel'));
  const candidates = lines.filter((l) => l.startsWith('a=candidate:'));
  assert.equal(candidates.length, 2);
  assert.match(candidates[0], / 192\.168\.1\.6 50000 typ host$/);
  assert.match(candidates[1], / 10\.0\.0\.2 50000 typ host$/);
  assert.ok(lines.includes('a=end-of-candidates'));
  assert.ok(sdp.endsWith('\r\n'));
});

test('puts the ICE credentials from the pairing into the answer', () => {
  const answer = 'v=0\r\na=ice-ufrag:browser1\r\na=ice-pwd:browserPassword\r\na=mid:0\r\n';
  const changed = withIceCredentials(answer, 'pUfrag01', 'phonePassword01234567890');
  assert.equal(changed, 'v=0\r\na=ice-ufrag:pUfrag01\r\na=ice-pwd:phonePassword01234567890\r\na=mid:0\r\n');
});
