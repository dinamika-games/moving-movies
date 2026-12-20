// The WebRTC connection to the dimmer, paired by the secrets from the QR code (see
// pairing.js and experimental/dimmer/index.mjs). The answer is never sent anywhere.

import { decodePairing, offerSdp, withIceCredentials } from './pairing.js';

const CONNECT_TIMEOUT_MS = 15000;

/**
 * Connects to the dimmer. `handlers` gets:
 *   onStatus(text, kind), onLog(text), onReady(), onMessage(message), onClosed(), onUnreachable().
 * Returns { send(message), get ready }.
 */
export async function connect(fragment, handlers) {
  const { onStatus, onLog, onReady, onMessage, onClosed, onUnreachable } = handlers;
  const pairing = decodePairing(fragment);
  onLog(`dimmer at ${pairing.candidates.map((c) => `${c.address}:${c.port}`).join(', ')}`);

  const pc = new RTCPeerConnection({ iceServers: [] });
  // NOTE: Negotiated with a fixed id on both sides, so neither side has to announce it.
  const channel = pc.createDataChannel('moving-movies', { negotiated: true, id: 0 });
  let ready = false;

  pc.addEventListener('iceconnectionstatechange', () => onLog(`ice: ${pc.iceConnectionState}`));
  pc.addEventListener('connectionstatechange', () => {
    onLog(`connection: ${pc.connectionState}`);
    if (pc.connectionState === 'failed') {
      onStatus('Connection failed.', 'error');
      onUnreachable();
    }
  });

  await pc.setRemoteDescription({ type: 'offer', sdp: offerSdp(pairing) });
  const answer = await pc.createAnswer();
  await pc.setLocalDescription({
    type: 'answer',
    sdp: withIceCredentials(answer.sdp, pairing.phoneUfrag, pairing.phonePwd),
  });

  // The browser must have kept our credentials, otherwise the dimmer can't verify us.
  const applied = pc.localDescription.sdp;
  if (!applied.includes(`a=ice-ufrag:${pairing.phoneUfrag}`) || !applied.includes(`a=ice-pwd:${pairing.phonePwd}`)) {
    throw new Error('This browser did not accept the ICE credentials from the pairing code.');
  }
  onLog('answer set with the credentials from the pairing code');
  onStatus('Connecting to the movie computer…');

  const timeout = setTimeout(() => {
    if (channel.readyState !== 'open') {
      onStatus("Can't reach the movie computer.", 'error');
      onUnreachable();
    }
  }, CONNECT_TIMEOUT_MS);

  channel.addEventListener('open', () => {
    clearTimeout(timeout);
    onLog('channel open, sending the token');
    channel.send(JSON.stringify({ type: 'hello', token: pairing.token, userAgent: navigator.userAgent }));
  });

  let pingTimer = null;
  channel.addEventListener('message', (event) => {
    const message = JSON.parse(event.data);
    if (message.type === 'welcome') {
      ready = true;
      let n = 0;
      // NOTE: The dimmer drops a phone it hasn't heard from for 5 s, so we keep pinging even
      // when no poses go out (e.g. while the models load).
      pingTimer = setInterval(() => channel.send(JSON.stringify({ type: 'ping', n: n++, at: performance.now() })), 1000);
      onReady();
    } else {
      onMessage(message);
    }
  });

  channel.addEventListener('close', () => {
    ready = false;
    clearInterval(pingTimer);
    onClosed();
  });

  // Tell the dimmer right away when the page goes away, so it doesn't wait for the timeout.
  window.addEventListener('pagehide', () => pc.close());

  return {
    send(message) {
      if (ready && channel.readyState === 'open') channel.send(JSON.stringify(message));
    },
    get ready() {
      return ready;
    },
  };
}
