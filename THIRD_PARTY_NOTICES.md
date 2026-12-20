# Third-party notices

Moving Movies and Moving Movies Dimmer are licensed under the MIT License (see `LICENSE`).
Their release packages also contain the following components, under their own licenses.
The license texts that the components ask to ship with them are in `licenses/`.

## In both apps

| Component | Used for | License |
|---|---|---|
| [.NET runtime](https://github.com/dotnet/runtime) | runs the app (self-contained) | MIT |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) (incl. Avalonia.Native, X11, Win32, FreeDesktop, Skia, HarfBuzz, Themes.Fluent) | windows and drawing | MIT |
| [ANGLE](https://chromium.googlesource.com/angle/angle) (Avalonia.Angle.Windows.Natives) | OpenGL on Windows | BSD-3-Clause |
| [SkiaSharp](https://github.com/mono/SkiaSharp) and Skia | drawing, JPEG decoding | MIT (Skia: BSD-3-Clause) |
| [HarfBuzzSharp](https://github.com/mono/SkiaSharp) and HarfBuzz | text shaping | MIT (HarfBuzz: MIT) |
| [MicroCom.Runtime](https://github.com/kekekeks/MicroCom), [Tmds.DBus.Protocol](https://github.com/tmds/Tmds.DBus) | Avalonia internals | MIT |

## In Moving Movies (the webcam app)

| Component | Used for | License |
|---|---|---|
| [FlashCap](https://github.com/kekyo/FlashCap) | camera capture on Windows and macOS | Apache-2.0 |
| [ONNX Runtime](https://github.com/microsoft/onnxruntime) 1.23.2 | runs the pose models | MIT; see `licenses/onnxruntime/` for its license and third-party notices |
| [System.Numerics.Tensors](https://github.com/dotnet/runtime) | ONNX Runtime internals | MIT |
| RTMO-t, RTMO-s and RTMPose-t ([MMPose](https://github.com/open-mmlab/mmpose), © OpenMMLab) | the pose models in `models/` | Apache-2.0; see `licenses/models-README.md` |

The pose models are the unmodified ONNX exports of OpenMMLab. They were trained on Body7,
a combination of seven public datasets; check the terms of those datasets before any
commercial use.

The Linux camera capture (V4L2) is our own code, following the order of calls of Godot's
camera feed (MIT).

## In Moving Movies Dimmer (the phone setup)

| Component | Used for | License |
|---|---|---|
| [QRCoder](https://github.com/Shane32/QRCoder) 1.7.0 | the pairing QR code | MIT |
| [libdatachannel](https://github.com/paullouisageneau/libdatachannel) 0.25.0 | WebRTC data channel to the phone | MPL-2.0 |
| [libjuice](https://github.com/paullouisageneau/libjuice) 1.7.6 (in libdatachannel) | ICE, finding the way to the phone | MPL-2.0 |
| [usrsctp](https://github.com/sctplab/usrsctp) (in libdatachannel) | SCTP, the data channel's transport | BSD-3-Clause |
| [plog](https://github.com/SergiusTheBest/plog) (in libdatachannel) | logging | MIT |
| [Mbed TLS](https://github.com/Mbed-TLS/mbedtls) 3.6.8 (in libdatachannel) | DTLS, the encryption | Apache-2.0 (or GPL-2.0-or-later) |

These are built, unmodified, into one native library (`libdatachannel.so`,
`libdatachannel.dylib` or `datachannel.dll`) from the exact versions that the git submodules
in `third-party/` of this repository pin; their license texts are in
`licenses/libdatachannel/`. The source code of libdatachannel and libjuice (MPL-2.0) is
available from their repositories above, and from this repository's submodules.

The phone's page (the recorder, served from GitHub Pages and not part of these packages)
uses [ONNX Runtime Web](https://github.com/microsoft/onnxruntime) (MIT) and the same pose
models.
