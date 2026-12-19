#!/usr/bin/env bash
# Publishes self-contained builds (no .NET installation needed on the target machine).
# Usage: dev/publish.sh [rid ...]   default: win-x64 linux-x64 osx-arm64 osx-x64
set -euo pipefail
cd "$(dirname "$0")/.."
rids=("$@")
[ ${#rids[@]} -eq 0 ] && rids=(win-x64 linux-x64 osx-arm64 osx-x64)
for rid in "${rids[@]}"; do
  echo "== $rid"
  dotnet publish src/MovingMovies.App -c Release -r "$rid" --self-contained true \
    -p:PublishSingleFile=false -o "publish/$rid"
done
