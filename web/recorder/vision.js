// The page's side of the pose estimation (pose/worker.js): starts the worker and hands it the
// camera, as a stream of frames where the browser can (MediaStreamTrackProcessor), else one
// ImageBitmap at a time whenever the worker is ready for the next.

export class Vision {
  /** `onPoses(message)`, `onError(text)`. */
  constructor({ onPoses, onError }) {
    this.onPoses = onPoses;
    this.onError = onError;
    this.worker = null;
    this.backend = null;
    this.streamed = null;
    this.video = null;
    this.wanted = false;
    this.looping = false;
  }

  /** `follow` and `find`: where to run following and finding ('wasm', 'webgpu' or 'auto'). */
  async start(modelBase, { detector = 'rtmo-t', follow = 'wasm', find = 'auto' } = {}) {
    this.worker = new Worker(new URL('./pose/worker.js', import.meta.url), { type: 'module' });
    const ready = new Promise((resolve, reject) => {
      this.worker.onmessage = (event) => {
        const message = event.data;
        if (message.type === 'ready') {
          this.backend = message.backend;
          this.threads = message.threads;
          resolve();
        } else if (message.type === 'poses') {
          this.onPoses(message);
        } else if (message.type === 'want') {
          this.wanted = true;
        } else if (message.type === 'unstream') {
          // The worker can't turn the stream's frames upright: send it bitmaps of the video.
          console.warn('The camera frames come turned; drawing them from the video instead.');
          this.streamed?.stop();
          this.streamed = null;
          this.wanted = true;
          if (!this.looping) {
            this.looping = true;
            this.loop();
          }
        } else if (message.type === 'error') {
          if (!this.backend) reject(new Error(message.message));
          else this.onError(message.message);
        }
      };
      this.worker.onerror = (event) => reject(new Error(event.message || 'The pose worker failed to start.'));
    });
    this.worker.postMessage({ type: 'init', modelBase: modelBase.href, detector, follow, find });
    await ready;
  }

  /**
   * Hands the worker the camera of `stream`, shown in `video`. `bitmaps` forces the slower way
   * without a stream of frames (for tests: ?frames=bitmap).
   */
  feed(stream, video, { bitmaps = false } = {}) {
    this.streamed?.stop();
    this.streamed = null;
    if (this.video !== video) {
      video.addEventListener('resize', () => {
        this.worker.postMessage({ type: 'size', width: video.videoWidth, height: video.videoHeight });
      });
    }
    this.video = video;
    this.bitmaps = bitmaps;
    const Processor = window.MediaStreamTrackProcessor;
    if (Processor !== undefined && !bitmaps) {
      // NOTE: A clone, so the worker's reading doesn't hold up the video on the page.
      this.streamed = stream.getVideoTracks()[0].clone();
      const frames = new Processor({ track: this.streamed }).readable;
      this.worker.postMessage({ type: 'stream', frames, width: video.videoWidth, height: video.videoHeight }, [frames]);
    } else if (!this.looping) {
      this.looping = true;
      this.loop();
    }
  }

  /** The phone is held sideways (`side`: the edge down) while the frames come upright; or null. */
  turn(side, facing) {
    this.worker?.postMessage({ type: 'turn', side, facing });
  }

  /** Without a stream of frames (e.g. Safari): a bitmap of the video whenever the worker wants one. */
  async loop() {
    for (;;) {
      await new Promise((resolve) => requestAnimationFrame(resolve));
      if (!this.wanted || !this.video || this.video.readyState < 2 || document.hidden) continue;
      this.wanted = false;
      try {
        const image = await createImageBitmap(this.video);
        this.worker.postMessage({ type: 'frame', image }, [image]);
      } catch {
        this.wanted = true;
      }
    }
  }
}
