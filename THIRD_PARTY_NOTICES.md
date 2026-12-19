# Third-party notices

Moving Movies is licensed under the MIT License (see `LICENSE`). The release packages also
contain the following components, under their own licenses.

| Component | Used for | License |
|---|---|---|
| [.NET runtime](https://github.com/dotnet/runtime) | runs the app (self-contained) | MIT |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) (incl. Avalonia.Native, X11, Win32, FreeDesktop, Skia, HarfBuzz, Themes.Fluent) | windows and drawing | MIT |
| [ANGLE](https://chromium.googlesource.com/angle/angle) (Avalonia.Angle.Windows.Natives) | OpenGL on Windows | BSD-3-Clause |
| [SkiaSharp](https://github.com/mono/SkiaSharp) and Skia | drawing, JPEG decoding | MIT (Skia: BSD-3-Clause) |
| [HarfBuzzSharp](https://github.com/mono/SkiaSharp) and HarfBuzz | text shaping | MIT (HarfBuzz: MIT) |
| [MicroCom.Runtime](https://github.com/kekekeks/MicroCom), [Tmds.DBus.Protocol](https://github.com/tmds/Tmds.DBus) | Avalonia internals | MIT |
| [FlashCap](https://github.com/kekyo/FlashCap) | camera capture on Windows and macOS | Apache-2.0 |
| [ONNX Runtime](https://github.com/microsoft/onnxruntime) 1.23.2 | runs the pose models | MIT; see `licenses/onnxruntime/` for its license and third-party notices |
| [System.Numerics.Tensors](https://github.com/dotnet/runtime) | ONNX Runtime internals | MIT |
| RTMO-t, RTMO-s and RTMPose-t ([MMPose](https://github.com/open-mmlab/mmpose), © OpenMMLab) | the pose models in `models/` | Apache-2.0; see `licenses/models-README.md` |

The pose models are the unmodified ONNX exports of OpenMMLab. They were trained on Body7,
a combination of seven public datasets; check the terms of those datasets before any
commercial use.

The Linux camera capture (V4L2) is our own code, following the order of calls of Godot's
camera feed (MIT).
