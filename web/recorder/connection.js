// The WebRTC connection to the dimmer, paired by the secrets from the QR code (see pairing.js
// and src/MovingMovies.Dimmer/WebRtc/PhoneConnection.cs). The answer is never sent anywhere.

import { decodePairing, offerSdp, withIceCredentials } from './pairing.js';

const CONNECT_TIMEOUT_MS = 15000;
/**
 * The dimmer answers every ping (once a second); without a word from it for this long, it is
 * gone (it quit, or the Wi-Fi went away), long before the browser would notice.
 */
const SILENCE_TIMEOUT_MS = 5000;

/**
 * Connects to the dimmer. `handlers` gets:
 *   onStatus(text, kind), onLog(text), onReady(), onMessage(message), onClosed(), onUnreachable().
 * onClosed (the connection was up and went down) or onUnreachable (it never came up) ends the
 * connection; at most one of them is called, and none after close(). Connect again for a new one.
 * Returns { send(message), close(), get ready }.
 */
export async function connect(fragment, handlers) {
  const { onStatus, onLog, onReady, onMessage, onClosed, onUnreachable } = handlers;
  const pairing = decodePairing(fragment);
  onLog(`dimmer at ${pairing.candidates.map((c) => `${c.address}:${c.port}`).join(', ')}`);

  const pc = new RTCPeerConnection({ iceServers: [] });
  // NOTE: Negotiated with a fixed id on both sides, so neither side has to announce it.
  const channel = pc.createDataChannel('moving-movies', { negotiated: true, id: 0 });
  let ready = false;
  let over = false;
  let pingTimer = null;
  let timeout = null;
  // Tell the dimmer right away when the page goes away, so it doesn't wait for the timeout.
  const onPageHide = () => pc.close();
  window.addEventListener('pagehide', onPageHide);

  /** Ends the connection; `then` (onClosed, onUnreachable or nothing) is told, once. */
  const end = (then) => {
    if (over) return;
    over = true;
    ready = false;
    clearInterval(pingTimer);
    clearTimeout(timeout);
    window.removeEventListener('pagehide', onPageHide);
    pc.close();
    then?.();
  };

  pc.addEventListener('iceconnectionstatechange', () => onLog(`ice: ${pc.iceConnectionState}`));
  pc.addEventListener('connectionstatechange', () => {
    onLog(`connection: ${pc.connectionState}`);
    if (pc.connectionState === 'failed' && !over) {
      if (ready) end(onClosed);
      else end(onUnreachable);
    }
  });

  try {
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
  } catch (error) {
    end();
    throw error;
  }
  onLog('answer set with the credentials from the pairing code');
  onStatus('Connecting to the movie computer…');

  timeout = setTimeout(() => {
    if (!ready) end(onUnreachable);
  }, CONNECT_TIMEOUT_MS);

  channel.addEventListener('open', () => {
    onLog('channel open, sending the token');
    channel.send(JSON.stringify({ type: 'hello', token: pairing.token, userAgent: navigator.userAgent }));
  });

  let lastHeard = 0;
  channel.addEventListener('message', (event) => {
    if (over) return;
    lastHeard = performance.now();
    const message = JSON.parse(event.data);
    if (message.type === 'welcome') {
      ready = true;
      let n = 0;
      // NOTE: The dimmer drops a phone it hasn't heard from for 5 s, so we keep pinging even
      // when no poses go out (e.g. while the models load).
      pingTimer = setInterval(() => {
        if (performance.now() - lastHeard > SILENCE_TIMEOUT_MS) {
          onLog('no answer from the dimmer');
          end(onClosed);
          return;
        }
        if (channel.readyState === 'open') channel.send(JSON.stringify({ type: 'ping', n: n++, at: performance.now() }));
      }, 1000);
      onReady();
    } else {
      onMessage(message);
    }
  });

  // NOTE: Closed before the welcome (e.g. the dimmer rejected us) counts as unreachable.
  channel.addEventListener('close', () => end(ready ? onClosed : onUnreachable));

  return {
    send(message) {
      if (ready && channel.readyState === 'open') channel.send(JSON.stringify(message));
    },
    close() {
      end();
    },
    get ready() {
      return ready;
    },
  };
}
