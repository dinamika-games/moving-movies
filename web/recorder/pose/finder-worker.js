// Finds people with RTMO, in its own worker (started by pose/worker.js), so that finding,
// slow and best on the graphics card, runs at the same time as following people on the CPU.
//
// Messages in:  { type: 'init', url, preferred }
//               { type: 'find', id, width, height, pixels }   RGBA (transferred)
// Messages out: { type: 'ready', backend }
//               { type: 'found', id, poses, ms, pixels }      the pixels back, to reuse
//               { type: 'error', message }

import { pickBackend } from './ort.js';
import { Rtmo } from './rtmo.js';

let rtmo = null;

self.onmessage = async (event) => {
  const message = event.data;
  try {
    if (message.type === 'init') {
      rtmo = await Rtmo.create(message.url, await pickBackend(message.preferred));
      self.postMessage({ type: 'ready', backend: rtmo.backend });
    } else if (message.type === 'find') {
      const started = performance.now();
      const data = new Uint8ClampedArray(message.pixels);
      const poses = await rtmo.estimate({ width: message.width, height: message.height, data });
      const ms = performance.now() - started;
      self.postMessage({ type: 'found', id: message.id, poses, ms, pixels: message.pixels }, [message.pixels]);
    }
  } catch (error) {
    self.postMessage({ type: 'error', id: message.id, message: String(error?.message ?? error) });
  }
};
