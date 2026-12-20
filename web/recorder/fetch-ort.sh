#!/bin/sh
# Puts the files of ONNX Runtime Web the recorder loads into ort/ (not in git): the page must
# serve them itself, as its threads must come from its own origin. build.sh runs this too.
#
# Usage: fetch-ort.sh [DIR]   default: next to this script (DIR/ort)
set -eu
VERSION=1.31.1
DIR=${1:-$(cd "$(dirname "$0")" && pwd)}
TMP=$(mktemp -d)
trap 'rm -rf "$TMP"' EXIT
curl -sfL "https://registry.npmjs.org/onnxruntime-web/-/onnxruntime-web-$VERSION.tgz" | tar xz -C "$TMP"
mkdir -p "$DIR/ort"
# The CPU build (following people) and the WebGPU build (finding them).
for f in ort.wasm.min.mjs ort-wasm-simd-threaded.mjs ort-wasm-simd-threaded.wasm \
  ort.webgpu.min.mjs ort-wasm-simd-threaded.asyncify.mjs ort-wasm-simd-threaded.asyncify.wasm; do
  cp "$TMP/package/dist/$f" "$DIR/ort/"
done
echo "ONNX Runtime Web $VERSION in $DIR/ort"
