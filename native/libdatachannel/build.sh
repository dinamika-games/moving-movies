#!/usr/bin/env bash
# Builds libdatachannel (third-party/libdatachannel, a git submodule) as a shared library for
# Moving Movies Dimmer, with only what the dimmer needs: data channels, no media, no
# WebSockets. DTLS uses Mbed TLS (third-party/mbedtls, a git submodule too), linked in
# statically, so that the library needs nothing beyond the operating system: no OpenSSL (which
# macOS and Windows don't have), no Visual C++ Redistributable on Windows (the C runtime is
# linked in), and on Linux no particular libstdc++.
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
tls=third-party/mbedtls
if [ ! -f "$src/deps/libjuice/CMakeLists.txt" ] || [ ! -f "$tls/framework/CMakeLists.txt" ]; then
  echo "== fetching the submodules"
  # NOTE: Mbed TLS's CMake needs its own submodule (framework) even for the library alone.
  git submodule update --init --recursive --depth 1 "$src" "$tls"
fi

# For both, Mbed TLS and libdatachannel (with its own dependencies).
common=(-DCMAKE_BUILD_TYPE=Release -DCMAKE_POSITION_INDEPENDENT_CODE=ON)
case "$rid" in
  osx-arm64) common+=(-DCMAKE_OSX_ARCHITECTURES=arm64 -DCMAKE_OSX_DEPLOYMENT_TARGET=11.0) ;;
  osx-x64) common+=(-DCMAKE_OSX_ARCHITECTURES=x86_64 -DCMAKE_OSX_DEPLOYMENT_TARGET=11.0) ;;
  # NOTE: The policy makes CMake honor CMAKE_MSVC_RUNTIME_LIBRARY in the older projects too.
  # The static Mbed TLS needs bcrypt (random numbers), which libdatachannel's FindMbedTLS
  # doesn't add.
  win-*) common+=(-DCMAKE_POLICY_DEFAULT_CMP0091=NEW -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded
    -DCMAKE_SHARED_LINKER_FLAGS=bcrypt.lib) ;;
  linux-*) common+=("-DCMAKE_SHARED_LINKER_FLAGS=-static-libstdc++ -static-libgcc") ;;
esac

build="artifacts/native-build/$rid"
out="artifacts/native/$rid"
# NOTE: Absolute paths for CMake; in Git Bash on Windows as C:/..., which cmake.exe understands.
root="$(pwd -W 2>/dev/null || pwd)"

echo "== building Mbed TLS for $rid"
# NOTE: libdatachannel's DTLS code needs DTLS-SRTP, which the default config leaves out. The
# library and libdatachannel (through the installed headers) must see the same config.
mkdir -p "$build"
config="$root/$build/mbedtls_config.h"
# NOTE: No $ at the ends of the patterns: on Windows, git may check the header out with CRLF.
sed 's|^//#define MBEDTLS_SSL_DTLS_SRTP|#define MBEDTLS_SSL_DTLS_SRTP|' "$tls/include/mbedtls/mbedtls_config.h" > "$config"
grep -q '^#define MBEDTLS_SSL_DTLS_SRTP' "$config" || { echo "Could not turn on MBEDTLS_SSL_DTLS_SRTP" >&2; exit 1; }
cmake -S "$tls" -B "$build/mbedtls" "${common[@]}" \
  -DCMAKE_INSTALL_PREFIX="$root/$build/mbedtls-install" -DMBEDTLS_CONFIG_FILE="$config" \
  -DENABLE_PROGRAMS=OFF -DENABLE_TESTING=OFF -DUSE_SHARED_MBEDTLS_LIBRARY=OFF -DUSE_STATIC_MBEDTLS_LIBRARY=ON
cmake --build "$build/mbedtls" --config Release --target install -j
cp "$config" "$build/mbedtls-install/include/mbedtls/mbedtls_config.h"

echo "== building libdatachannel for $rid"
cmake -S "$src" -B "$build/libdatachannel" "${common[@]}" \
  -DCMAKE_PREFIX_PATH="$root/$build/mbedtls-install" \
  -DNO_MEDIA=ON -DNO_WEBSOCKET=ON -DNO_EXAMPLES=ON -DNO_TESTS=ON \
  -DUSE_MBEDTLS=ON -DUSE_GNUTLS=OFF -DUSE_NICE=OFF
cmake --build "$build/libdatachannel" --config Release --target datachannel -j

mkdir -p "$out"
# NOTE: -L copies the library itself, not the version symlinks (libdatachannel.so -> .so.0.25).
find "$build/libdatachannel" -maxdepth 2 \( -name 'libdatachannel.so' -o -name 'libdatachannel.dylib' -o -name 'datachannel.dll' \) \
  -exec cp -L {} "$out/" \;
# The symbols are most of the size, and nobody debugs the release build.
case "$rid" in
  linux-*) strip --strip-unneeded "$out/libdatachannel.so" ;;
  osx-*) strip -x "$out/libdatachannel.dylib" ;;
esac
ls -l "$out"
