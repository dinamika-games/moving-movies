// Decodes the pairing secrets from the URL fragment. See
// src/MovingMovies.Dimmer/Pairing/PairingCode.cs for the format; keep the two in sync.

import { PROTOCOL_VERSION } from './protocol.js';

/** The pairing code's first byte: the version of the protocol it is for. */
export const PAIRING_VERSION = PROTOCOL_VERSION;

function fromBase64Url(text) {
  const base64 = text.replaceAll('-', '+').replaceAll('_', '/');
  const binary = atob(base64 + '='.repeat((4 - (base64.length % 4)) % 4));
  return Uint8Array.from(binary, (c) => c.charCodeAt(0));
}

export function decodePairing(fragment) {
  const bytes = fromBase64Url(fragment);
  let offset = 0;
  const take = (n) => {
    if (offset + n > bytes.length) throw new Error('The pairing code is too short.');
    const slice = bytes.slice(offset, offset + n);
    offset += n;
    return slice;
  };
  const text = () => String.fromCharCode(...take(take(1)[0]));

  const version = take(1)[0];
  if (version !== PAIRING_VERSION) {
    throw new Error(`This pairing code is for version ${version} of the recorder, but this page is version ${PAIRING_VERSION}. Scan the QR code on the movie computer again.`);
  }
  const token = take(16);
  const dimmerUfrag = text();
  const dimmerPwd = text();
  const phoneUfrag = text();
  const phonePwd = text();
  const fingerprint = Array.from(take(32), (b) => b.toString(16).padStart(2, '0').toUpperCase()).join(':');
  const count = take(1)[0];
  const candidates = [];
  for (let i = 0; i < count; i++) {
    const c = take(6);
    candidates.push({ address: `${c[0]}.${c[1]}.${c[2]}.${c[3]}`, port: (c[4] << 8) | c[5] });
  }
  const tokenText = btoa(String.fromCharCode(...token)).replaceAll('+', '-').replaceAll('/', '_').replace(/=+$/, '');
  return { token: tokenText, dimmerUfrag, dimmerPwd, phoneUfrag, phonePwd, fingerprint, candidates };
}

// The dimmer's offer, rebuilt from the secrets.
export function offerSdp({ dimmerUfrag, dimmerPwd, fingerprint, candidates }) {
  const lines = [
    'v=0',
    'o=- 1 1 IN IP4 0.0.0.0',
    's=-',
    't=0 0',
    'a=group:BUNDLE 0',
    'm=application 9 UDP/DTLS/SCTP webrtc-datachannel',
    'c=IN IP4 0.0.0.0',
    'a=mid:0',
    `a=ice-ufrag:${dimmerUfrag}`,
    `a=ice-pwd:${dimmerPwd}`,
    `a=fingerprint:sha-256 ${fingerprint}`,
    'a=setup:actpass',
    'a=sctp-port:5000',
    'a=max-message-size:262144',
  ];
  candidates.forEach(({ address, port }, i) => {
    // NOTE: The priority only orders the candidates; any valid value works here.
    lines.push(`a=candidate:${i + 1} 1 UDP ${2122260223 - i} ${address} ${port} typ host`);
  });
  lines.push('a=end-of-candidates', '');
  return lines.join('\r\n');
}

// Puts the credentials the dimmer picked for us into our answer, so that the dimmer
// knows them without us sending the answer anywhere.
export function withIceCredentials(sdp, ufrag, pwd) {
  return sdp
    .replace(/^a=ice-ufrag:.*$/gm, `a=ice-ufrag:${ufrag}`)
    .replace(/^a=ice-pwd:.*$/gm, `a=ice-pwd:${pwd}`);
}
