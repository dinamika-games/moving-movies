#!/usr/bin/env bash
# Builds libdatachannel (third-party/libdatachannel, a git submodule) as a shared library for
# Moving Movies Dimmer, with only what the dimmer needs: data channels, no media, no
# WebSockets. DTLS uses OpenSSL.
#
# Usage: native/libdatachannel/build.sh [rid]   default: the rid of this machine
# Output: artifacts/native/<rid>/ (libdatachannel.so, libdatachannel.dylib or datachannel.dll)
set -euo pipefail
cd "$(dirname "$0")/../.."

rid="${1:-}"
if [ -z "$rid" ]; then
  case "$(uname -s)-$(uname -m)" in
    Linux-x86_64) rid=linux-x64 ;;
    Linux-aarch64) rid=linux-arm64 ;;
    Darwin-arm64) rid=osx-arm64 ;;
    Darwin-x86_64) rid=osx-x64 ;;
    MINGW*-x86_64 | MSYS*-x86_64) rid=win-x64 ;;
    *) echo "Unknown platform $(uname -s)-$(uname -m); pass the rid." >&2; exit 1 ;;
  esac
fi

src=third-party/libdatachannel
if [ ! -f "$src/deps/libjuice/CMakeLists.txt" ]; then
  echo "== fetching the submodules"
  git submodule update --init --recursive --depth 1 "$src"
fi

extra=()
case "$rid" in
  osx-arm64) extra+=(-DCMAKE_OSX_ARCHITECTURES=arm64 -DCMAKE_OSX_DEPLOYMENT_TARGET=11.0) ;;
  osx-x64) extra+=(-DCMAKE_OSX_ARCHITECTURES=x86_64 -DCMAKE_OSX_DEPLOYMENT_TARGET=11.0) ;;
esac

build="artifacts/native-build/$rid"
out="artifacts/native/$rid"
echo "== building libdatachannel for $rid"
cmake -S "$src" -B "$build" -DCMAKE_BUILD_TYPE=Release \
  -DNO_MEDIA=ON -DNO_WEBSOCKET=ON -DNO_EXAMPLES=ON -DNO_TESTS=ON \
  -DUSE_GNUTLS=OFF -DUSE_NICE=OFF ${extra[@]+"${extra[@]}"}
cmake --build "$build" --config Release --target datachannel -j

mkdir -p "$out"
# NOTE: -L copies the library itself, not the version symlinks (libdatachannel.so -> .so.0.25).
find "$build" -maxdepth 2 \( -name 'libdatachannel.so' -o -name 'libdatachannel.dylib' -o -name 'datachannel.dll' \) \
  -exec cp -L {} "$out/" \;
ls -l "$out"
