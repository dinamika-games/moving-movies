# Contributing

How to set up a development machine for Moving Movies. The [README](README.md) covers
running the app, the project layout, and how CI builds the releases.

## Cloning

The pose models are in Git LFS, and libdatachannel (for the Dimmer) is a git submodule:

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

**Why we build it and don't take a package:** the Dimmer needs libdatachannel 0.25 or later.
Only from 0.25 on can the C API skip the check of the phone's DTLS fingerprint
(`disableFingerprintVerification`, as the phone never sends it during our pairing), set our
own ICE credentials (`rtcSetLocalDescriptionEx`), and load the dimmer's certificate from
files (`certificatePemFile`, `keyPemFile`, to resume a pairing after a restart). Linux
distributions don't ship it (Ubuntu 26.04 has no package) or ship older versions.

**What you need:** CMake 3.13 or later, a C++17 compiler and the OpenSSL headers.

* Ubuntu/Debian: `sudo apt install cmake build-essential libssl-dev`
* macOS: `xcode-select --install`, then `brew install cmake openssl@3`
* Windows: Visual Studio with the C++ workload, CMake, and OpenSSL (e.g. through vcpkg)

**Building:**

```bash
native/libdatachannel/build.sh             # for this machine → artifacts/native/<rid>/
native/libdatachannel/build.sh osx-x64     # for another rid of the same OS (macOS: arm64 and x64)
```

It builds only what the Dimmer needs: data channels, without media and WebSockets
(`NO_MEDIA`, `NO_WEBSOCKET`). The script fetches the submodules if they are missing.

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
the library as they are, so the C# declarations must match them field by field.
