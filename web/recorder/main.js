// The recorder: the phone in front of the sofa. It finds the people's poses with the camera
// and the pose models, sends them to the dimmer, and draws the feedback (skeletons, and per
// person a ring with the energy left) from the state the dimmer sends back.
//
// URL parameters (all optional):
//   #<secrets>       the pairing code from the dimmer's QR code
//   ?follow=wasm|webgpu    where RTMPose follows people (default wasm: the CPU, every frame)
//   ?find=auto|webgpu|wasm where RTMO finds them (default auto: a real GPU if there is one;
//                          in its own worker, in parallel)
//   ?ep=webgpu|wasm        both at once
//   ?frames=bitmap   take the frames from the <video>, not as a stream (for tests)
//   ?detector=rtmo-t|rtmo-s
//   ?bright=1        draw the feedback bright (for trying it out in daylight)

import { Camera } from './camera.js';
import { connect } from './connection.js';
import { Feedback } from './feedback.js';
import { PROTOCOL_VERSION, decodeState, encodePoses } from './protocol.js';
import { Tilt } from './tilt.js';
import { Vision } from './vision.js';

// NOTE: First of all, before anything connects: the page may have to reload (see isolate).
await isolate();

/**
 * Makes the page cross-origin isolated, so ONNX Runtime can use several threads: on hosts
 * that can't send the headers (GitHub Pages), coi-sw.js adds them, which takes effect after
 * one reload (the pairing code in the fragment survives it). Without isolation (no service
 * workers, or it didn't take), ONNX Runtime runs on one thread.
 */
async function isolate() {
  if (self.crossOriginIsolated) {
    sessionStorage.removeItem('coi-reloaded');
    // A newer service worker, if there is one, for the next visit.
    navigator.serviceWorker?.getRegistration().then((r) => r?.update()).catch(() => {});
    return;
  }
  if (!('serviceWorker' in navigator) || sessionStorage.getItem('coi-reloaded')) return;
  try {
    await navigator.serviceWorker.register(new URL('coi-sw.js', import.meta.url), { updateViaCache: 'none' });
    await navigator.serviceWorker.ready;
  } catch (error) {
    console.warn('No cross-origin isolation:', error);
    return;
  }
  sessionStorage.setItem('coi-reloaded', '1');
  location.reload();
  await new Promise(() => {});
}

/** The commit the recorder was built from (the Pages workflow fills it in). */
const BUILD = '__BUILD__';
const params = new URLSearchParams(location.search);
const MODEL_BASE = new URL('models/', location.href);
/** The dimmer's state counts as current for this long; then the phone's own poses are drawn. */
const STATE_STALE_SECONDS = 1.5;

const elements = {
  view: document.getElementById('view'),
  video: document.getElementById('video'),
  panel: document.getElementById('panel'),
  status: document.getElementById('status'),
  start: document.getElementById('start'),
  flip: document.getElementById('flip'),
  stats: document.getElementById('stats'),
  help: document.getElementById('help'),
  log: document.getElementById('log'),
};

const camera = new Camera(elements.video);
const feedback = new Feedback(elements.view, elements.video, { bright: params.get('bright') === '1' });
let connection = null;
let vision = null;
let timing = { ms: 0, trackMs: 0, detectMs: 0 };
let running = false;
let localPoses = [];
let state = null;
let stateAt = -Infinity;
let message = '';
const stats = { fps: 0, lastFrame: 0, rtt: null, infoAt: 0 };

function setStatus(text, kind = '') {
  elements.status.textContent = text;
  elements.status.className = kind;
}

/** Log lines not yet sent to the dimmer (before the connection is ready). */
const unsentLog = [];

function log(text) {
  const time = new Date().toISOString().slice(11, 23);
  elements.log.textContent += `${time} ${text}\n`;
  console.log(text);
  // NOTE: Also to the dimmer, for its log: there is no console on a phone.
  unsentLog.push(text);
  if (unsentLog.length > 50) unsentLog.shift();
  flushLog();
}

function flushLog() {
  if (!connection?.ready) return;
  while (unsentLog.length > 0) connection.send({ type: 'log', text: unsentLog.shift().slice(0, 500) });
}

window.addEventListener('error', (event) => log(`error: ${event.message} (${event.filename}:${event.lineno})`));
window.addEventListener('unhandledrejection', (event) => log(`error: ${event.reason?.message ?? event.reason}`));

/**
 * The pairing: from the link (the QR code), else the one kept from the last time. The dimmer
 * keeps its pairing until the user makes a new one, so the phone keeps it too: a reload, or
 * opening the page again later, connects to the same movie computer. We remove it from the
 * address bar, so that it doesn't end up in the history or in a shared screenshot.
 */
// NOTE: Per version: all versions of the recorder share the origin, and so the storage.
const PAIRING_KEY = `moving-movies-pairing-v${PROTOCOL_VERSION}`;

function readPairing() {
  const fragment = location.hash.slice(1);
  if (fragment) {
    history.replaceState(null, '', location.pathname + location.search);
    try {
      localStorage.setItem(PAIRING_KEY, fragment);
    } catch {
      // NOTE: Private browsing may refuse; then the pairing lasts as long as the page.
    }
    return fragment;
  }
  try {
    return localStorage.getItem(PAIRING_KEY) ?? '';
  } catch {
    return '';
  }
}

/** Waits before connecting again, growing with every failed try. */
const RETRY_MS = [2000, 4000, 8000, 10000];
let retries = 0;
let retryTimer = null;

function connectAgain(text) {
  if (retryTimer !== null) return;
  state = null;
  const delay = RETRY_MS[Math.min(retries, RETRY_MS.length - 1)];
  retries++;
  setStatus(text, 'error');
  showPanel(true);
  log(`connecting again in ${delay / 1000} s`);
  retryTimer = setTimeout(() => {
    retryTimer = null;
    startConnection(pairing).catch((error) => {
      setStatus(error.message, 'error');
      log(`error: ${error.stack ?? error}`);
    });
  }, delay);
}

async function startConnection(fragment) {
  connection?.close();
  connection = null;
  connection = await connect(fragment, {
    onStatus: setStatus,
    onLog: log,
    onReady: () => {
      retries = 0;
      setStatus(running ? 'Connected to the movie computer.' : 'Connected. Press Start.', 'ok');
      elements.help.hidden = true;
      // NOTE: Connected again after a loss: the panel no longer needs to cover the feedback.
      if (running) showPanel(false);
      setTimeout(flushLog, 0);
    },
    onMessage: (msg) => {
      if (msg.type === 'state') {
        state = decodeState(msg);
        stateAt = performance.now() / 1000;
      } else if (msg.type === 'pong') {
        stats.rtt = performance.now() - msg.at;
      }
    },
    onClosed: () => connectAgain('Lost the movie computer. Connecting again…'),
    onUnreachable: () => {
      elements.help.hidden = false;
      connectAgain("Can't reach the movie computer. Trying again…");
    },
  });
}

let wakeLock = null;
async function keepAwake() {
  try {
    wakeLock = await navigator.wakeLock?.request('screen');
  } catch (error) {
    log(`wake lock: ${error.message}`);
  }
}
document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'visible' && running && !wakeLock) keepAwake();
  if (document.visibilityState === 'hidden') wakeLock = null;
});

function showPanel(visible) {
  elements.panel.classList.toggle('hidden', !visible);
}

async function start() {
  elements.start.disabled = true;
  try {
    await document.documentElement.requestFullscreen?.().catch(() => {});
    await keepAwake();
    message = 'Starting the camera…';
    log(`recorder ${BUILD}: starting the camera`);
    const stillWaiting = setTimeout(() => log('the camera has not started after 10 s; does another tab or app use it?'), 10000);
    const stream = await camera.start().finally(() => clearTimeout(stillWaiting));
    log(`recorder ${BUILD}, camera: ${elements.video.videoWidth}×${elements.video.videoHeight}`);

    if (!vision) {
      message = 'Loading the pose models (about 40 MB, once)…';
      vision = new Vision({ onPoses, onError: (text) => log(`pose estimation: ${text}`) });
      await vision.start(MODEL_BASE, {
        detector: params.get('detector') ?? 'rtmo-t',
        follow: params.get('follow') ?? params.get('ep') ?? 'wasm',
        find: params.get('find') ?? params.get('ep') ?? 'auto',
      });
      log(`models: following on ${vision.backend.tracker} (${vision.threads} CPU threads), finding on ${vision.backend.detector}`);
    }
    vision.feed(stream, elements.video, { bitmaps: params.get('frames') === 'bitmap' });
    sendTurn();
    message = '';
    running = true;
    elements.start.hidden = true;
    elements.flip.hidden = false;
    if (connection?.ready) setStatus('Connected to the movie computer.', 'ok');
    showPanel(false);
  } catch (error) {
    message = '';
    setStatus(error.message, 'error');
    log(`error: ${error.stack ?? error}`);
    elements.start.disabled = false;
  }
}

/** Poses from the worker: shown, and sent to the dimmer. */
/** Tells the worker whether to turn the frames: the phone sideways, the screen upright. */
function sendTurn() {
  vision?.turn(tilt.sidewaysOnUprightScreen(), camera.facingMode);
}
const tilt = new Tilt((side) => {
  log(`phone held: ${side} edge down`);
  sendTurn();
});
screen.orientation?.addEventListener('change', sendTurn);

function onPoses(msg) {
  localPoses = msg.poses;
  feedback.setFrameSize(msg.w, msg.h, msg.turn, camera.facingMode);
  // NOTE: Now and then, how the phone fares, for the dimmer's log.
  const info = msg.t - stats.infoAt >= 2
    ? { fps: Math.round(stats.fps * 10) / 10, followMs: Math.round(msg.trackMs), findMs: Math.round(msg.detectMs),
      follow: vision.backend.tracker, find: vision.backend.detector, threads: vision.threads, turn: msg.turn, held: tilt.side,
      build: BUILD }
    : undefined;
  if (info) stats.infoAt = msg.t;
  connection?.send(encodePoses(msg.poses, msg.w, msg.h, msg.t, info));
  timing = msg;
  const dt = msg.t - stats.lastFrame;
  stats.lastFrame = msg.t;
  if (dt > 0 && dt < 5) stats.fps = stats.fps <= 0 ? 1 / dt : stats.fps * 0.9 + 0.1 / dt;
}

function render() {
  const now = performance.now() / 1000;
  const current = now - stateAt < STATE_STALE_SECONDS ? state : null;
  feedback.render(current, localPoses, message);
  if (running && !elements.panel.classList.contains('hidden')) {
    const rtt = stats.rtt === null ? '' : ` · ${stats.rtt.toFixed(0)} ms to the dimmer`;
    const where = vision.backend.tracker === 'wasm' ? `cpu ×${vision.threads}` : vision.backend.tracker;
    elements.stats.textContent = `${stats.fps.toFixed(0)} fps · following ${timing.trackMs.toFixed(0)} ms (${where})`
      + ` · finding ${timing.detectMs.toFixed(0)} ms (${vision.backend.detector}) · ${localPoses.length} people${rtt}`;
  }
  requestAnimationFrame(render);
}

elements.start.addEventListener('click', start);
elements.flip.addEventListener('click', async () => {
  const stream = await camera.start(camera.facingMode === 'user' ? 'environment' : 'user');
  vision?.feed(stream, elements.video, { bitmaps: params.get('frames') === 'bitmap' });
});
// A tap on the picture shows or hides the panel.
elements.view.addEventListener('click', () => {
  if (running) showPanel(elements.panel.classList.contains('hidden'));
});

const pairing = readPairing();
if (pairing) {
  startConnection(pairing).catch((error) => {
    setStatus(error.message, 'error');
    log(`error: ${error.stack ?? error}`);
  });
} else {
  setStatus('Scan the QR code on the movie computer to connect, or try the camera on its own.');
  elements.start.textContent = 'Try the camera';
}
requestAnimationFrame(render);
