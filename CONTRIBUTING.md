# Contributing

How to set up a development machine for Moving Movies. The [README](README.md) covers
running the app, the project layout, and how CI builds the releases.

## Cloning

The pose models are in Git LFS, and libdatachannel and Mbed TLS (for the Dimmer) are git
submodules:

```bash
git clone --recurse-submodules https://github.com/dinamika-games/moving-movies.git
cd moving-movies
git lfs install && git lfs pull
```

In a clone made without `--recurse-submodules`:

```bash
git submodule update --init --recursive --depth 1
```

## The .NET apps

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet build
dotnet test
dotnet format whitespace --verify-no-changes   # the formatting check that CI runs
```

## The recorder (the phone's page)

`web/recorder/` is plain JavaScript without a build step or dependencies; its tests need
[Node.js](https://nodejs.org/) 22 or newer:

```bash
cd web/recorder
npm test
```

See [web/recorder/README.md](web/recorder/README.md) for running it locally with a phone and
for how its versions work.

## libdatachannel (for Moving Movies Dimmer)

The Dimmer talks WebRTC to the phone through
[libdatachannel](https://github.com/paullouisageneau/libdatachannel), a C/C++ library that
the C# code calls through its C API (P/Invoke). We build it ourselves from the source in
`third-party/libdatachannel`, a git submodule pinned to a release tag, so that every
build and every release uses the same version. Nobody has to install it: the release zips
of the Dimmer carry it.

For DTLS (the encryption of the connection) it uses [Mbed TLS](https://github.com/Mbed-TLS/mbedtls),
from `third-party/mbedtls` (a submodule pinned to a 3.6 LTS release), built as a static
library into libdatachannel. The library then needs nothing beyond the operating system:
no OpenSSL (which macOS and Windows don't have), no Visual C++ Redistributable on Windows
(the C runtime is linked in), and on Linux only glibc (libstdc++ is linked in). The
default config of Mbed TLS lacks DTLS-SRTP, which libdatachannel's code needs; the script
turns it on.

**Why we build it and don't take a package:** the Dimmer needs libdatachannel 0.25 or later.
Only from 0.25 on can the C API skip the check of the phone's DTLS fingerprint
(`disableFingerprintVerification`, as the phone never sends it during our pairing), set our
own ICE credentials (`rtcSetLocalDescriptionEx`), and load the dimmer's certificate from
files (`certificatePemFile`, `keyPemFile`, to resume a pairing after a restart). Linux
distributions don't ship it (Ubuntu 26.04 has no package) or ship older versions.

**What you need:** CMake 3.13 or later and a C++17 compiler.

* Ubuntu/Debian: `sudo apt install cmake build-essential`
* macOS: `xcode-select --install`, then `brew install cmake`
* Windows: Visual Studio with the C++ workload and CMake; run the script in Git Bash

**Building:**

```bash
native/libdatachannel/build.sh             # for this machine → artifacts/native/<rid>/
native/libdatachannel/build.sh osx-x64     # for another rid of the same OS (macOS: arm64 and x64)
```

It builds only what the Dimmer needs: data channels, without media and WebSockets
(`NO_MEDIA`, `NO_WEBSOCKET`). The script fetches the submodules if they are missing. CI
builds it on each platform (`.github/workflows/native.yaml`), cached until a submodule or
the script changes.

**Updating to a new release** of libdatachannel:

```bash
cd third-party/libdatachannel
git fetch --depth 1 origin tag v0.26.0
git checkout v0.26.0
git submodule update --init --recursive --depth 1
cd ../..
native/libdatachannel/build.sh && dotnet test
git add third-party/libdatachannel
```

Check the release notes for changes to `include/rtc/rtc.h`. The structs there are passed to
the library as they are, so the C# declarations must match them field by field. Update the
versions in `THIRD_PARTY_NOTICES.md` too.

**Updating Mbed TLS** works the same way in `third-party/mbedtls` (stay on the 3.6 LTS
line, tags `v3.6.x`; its own submodule `framework` is needed for its CMake).
