#!/bin/sh
# Builds the recorder into a folder, ready to be served as one version (…/recorder/vN/): the
# page, the pose models and ONNX Runtime Web, with the build (the commit) filled in.
#
# Usage: build.sh OUT [MODELS]   MODELS: the folder with the .onnx models (default ../../models)
#
# NOTE: The Pages workflow runs this script of every deployed version, from its own commit, with
# OUT and MODELS: keep these two arguments when changing it.
set -eu
DIR=$(cd "$(dirname "$0")" && pwd)
OUT=${1:?usage: build.sh OUT [MODELS]}
MODELS=${2:-$DIR/../../models}
BUILD=${BUILD:-$(git -C "$DIR" rev-parse --short HEAD 2>/dev/null || echo dev)}

rm -rf "$OUT"
mkdir -p "$OUT/pose" "$OUT/models"
cp "$DIR"/index.html "$DIR"/*.js "$OUT/"
cp "$DIR"/pose/*.js "$OUT/pose/"
for model in rtmo-t rtmo-s rtmpose-t; do
  # NOTE: Git LFS leaves small pointer files when the models weren't pulled.
  if [ "$(wc -c < "$MODELS/$model.onnx")" -lt 100000 ]; then
    echo "$MODELS/$model.onnx is not the model (git lfs pull)" >&2
    exit 1
  fi
  cp "$MODELS/$model.onnx" "$OUT/models/"
done
"$DIR/fetch-ort.sh" "$OUT"
sed -i.bak "s/__BUILD__/$BUILD/" "$OUT/main.js" && rm "$OUT/main.js.bak"
echo "Recorder (build $BUILD) in $OUT"
