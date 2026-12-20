// Loads ONNX Runtime Web and creates sessions, on the graphics card (WebGPU) or on the CPU
// (WASM). Served from ort/ (fetch-ort.sh): the threads of WASM must come from our origin.
// Each worker loads only the build it needs: the plain CPU build or the WebGPU build.

const ORT_BASE = new URL('../ort/', import.meta.url).href;

let loading = null;
let loaded = null;

/** ONNX Runtime with `backend` ('webgpu' or 'wasm'); one build per worker. */
export function loadOrt(backend) {
  const build = backend === 'webgpu' ? 'ort.webgpu.min.mjs' : 'ort.wasm.min.mjs';
  if (loading && loaded !== build) throw new Error(`This worker already loaded ${loaded}, not ${build}.`);
  loaded = build;
  loading ??= import(`${ORT_BASE}${build}`).then((module) => {
    const ort = module.default ?? module;
    ort.env.wasm.wasmPaths = ORT_BASE;
    ort.env.wasm.numThreads = threads();
    ort.env.logLevel = 'error';
    return ort;
  });
  return loading;
}

/** The CPU threads ONNX Runtime may use: several only if the page is cross-origin isolated. */
export function threads() {
  if (!self.crossOriginIsolated) return 1;
  return Math.max(1, Math.min(4, Math.floor((navigator.hardwareConcurrency || 2) / 2)));
}

/** Whether the browser gives us a real graphics card through WebGPU (not its software fallback). */
async function hasWebGpu() {
  try {
    const adapter = await navigator.gpu?.requestAdapter();
    return adapter != null && adapter.info?.isFallbackAdapter !== true;
  } catch {
    return false;
  }
}

/** 'webgpu' or 'wasm', for 'auto' (a real GPU if there is one), 'webgpu' or 'wasm'. */
export async function pickBackend(preferred = 'auto') {
  if (preferred === 'wasm') return 'wasm';
  if (preferred === 'webgpu') return 'gpu' in navigator ? 'webgpu' : 'wasm';
  return (await hasWebGpu()) ? 'webgpu' : 'wasm';
}

/** A session for the model at `url` on `backend`, falling back to the CPU if WebGPU fails. */
export async function createSession(url, backend = 'wasm') {
  const ort = await loadOrt(backend);
  const response = await fetch(url);
  if (!response.ok) throw new Error(`Could not load ${url}: ${response.status}`);
  const model = new Uint8Array(await response.arrayBuffer());

  if (backend === 'webgpu') {
    try {
      const session = await ort.InferenceSession.create(model, { executionProviders: ['webgpu'], graphOptimizationLevel: 'all' });
      return { ort, session, backend: 'webgpu' };
    } catch (error) {
      console.warn('Could not run the model with WebGPU; falling back to the CPU.', error);
    }
  }
  const session = await ort.InferenceSession.create(model, {
    executionProviders: ['wasm'],
    graphOptimizationLevel: 'all',
    // NOTE: Idle threads sleep instead of spinning.
    extra: { session: { intra_op: { allow_spinning: '0' } } },
  });
  return { ort, session, backend: 'wasm' };
}
