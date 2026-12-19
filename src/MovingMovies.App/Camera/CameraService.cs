using FlashCap;
using MovingMovies.Core.Camera;

namespace MovingMovies.App.Camera;

public sealed record CameraInfo(string Name, string Label, CaptureDeviceDescriptor Descriptor);

/// <summary>
/// Cross-platform webcam capture with FlashCap (DirectShow/Media Foundation, V4L2, AVFoundation).
/// Delivers encoded frames (JPEG or BMP) — decoding happens on the processing thread.
/// </summary>
public sealed class CameraService : IAsyncDisposable
{
    private CaptureDevice? _device;
    private V4L2Capture? _v4l2;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public event Action<byte[]>? FrameArrived;

    public string Status { get; private set; } = "No camera";

    /// <summary>Frames per second actually delivered by the camera (drops in dim light).</summary>
    public double ActualFps { get; private set; }

    private long _lastFrameTicks;
    private volatile bool _frameRateFixPending;
    private bool _dynamicFrameRate = true;
    private string _cameraName = "";

    /// <summary>On Linux: whether the camera may slow down in the dark (dynamic frame rate).</summary>
    public string FrameRateNote { get; private set; } = "";

    public static IReadOnlyList<CameraInfo> Enumerate()
    {
        var result = new List<CameraInfo>();
        try
        {
            var devices = new CaptureDevices();
            foreach (var d in devices.EnumerateDescriptors())
            {
                if (d.Characteristics.Length == 0) continue;
                if (!d.Characteristics.Any(IsUsable)) continue;
                result.Add(new CameraInfo(d.Name, $"{d.Name} ({d.DeviceType})", d));
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Camera enumeration failed: {e.Message}");
        }

        // On Linux the same camera may show up via V4L2 and PipeWire: prefer V4L2 (most robust).
        return result
            .OrderBy(c => c.Descriptor.DeviceType.ToString().Contains("PipeWire", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ToList();
    }

    private static bool IsUsable(VideoCharacteristics c) =>
        c.PixelFormat != PixelFormats.Unknown && c.Width >= 320 && c.Height >= 240;

    /// <summary>
    /// Picks a mode good for pose estimation:
    /// <list type="bullet">
    /// <item>a frame rate close to <paramref name="targetFps"/> but not below it (lower rates expose
    /// longer, which matters in a dark room; the model cannot use more than ~10–15 fps anyway),</item>
    /// <item>640–1280 px wide (the models work at 416–640 px),</item>
    /// <item>widescreen, because webcams often crop the sides in 4:3 modes and a sofa is wide,</item>
    /// <item>JPEG over raw formats (cheap to decode at a reduced size).</item>
    /// </list>
    /// </summary>
    internal static VideoCharacteristics ChooseCharacteristics(IEnumerable<VideoCharacteristics> all, double targetFps)
    {
        return all.Where(IsUsable)
            .OrderByDescending(c =>
            {
                double fps = (double)c.FramesPerSecond;
                double score = 0;
                score += fps >= targetFps * 0.95 ? 100 - (fps - targetFps) * 2 : fps * 3;
                score += (double)c.Width / c.Height > 1.6 ? 40 : 0;
                score += c.Width is >= 640 and <= 1280 ? 50 - Math.Abs(c.Width - 960) / 20.0 : -Math.Abs(c.Width - 960) / 20.0;
                score += c.PixelFormat == PixelFormats.JPEG ? 30 : 0;
                return score;
            })
            .First();
    }

    public async Task OpenAsync(CameraInfo camera, double targetFps, bool dynamicFrameRate)
    {
        await _gate.WaitAsync();
        try
        {
            await CloseCoreAsync();
            var c = ChooseCharacteristics(camera.Descriptor.Characteristics, targetFps);
            Status = $"Opening {camera.Name}…";
            _cameraName = camera.Name;
            _dynamicFrameRate = dynamicFrameRate;
            _lastFrameTicks = 0;
            ActualFps = 0;
            string note = "";

            // Linux + MJPEG: our own V4L2 capture, which (unlike FlashCap) sets the frame rate.
            if (OperatingSystem.IsLinux() && c.PixelFormat == PixelFormats.JPEG &&
                camera.Descriptor.Identity is string path && path.StartsWith("/dev/", StringComparison.Ordinal))
            {
                var fps = c.FramesPerSecond;
                _v4l2 = V4L2Capture.TryStart(path, c.Width, c.Height, (uint)fps.Numerator, (uint)fps.Denominator,
                    OnFrame, out string error);
                if (_v4l2 is not null)
                {
                    ApplyDynamicFrameRate();
                    _frameRateFixPending = true;
                    Status = $"{camera.Name} · {c.Width}×{c.Height} MJPEG @ {_v4l2.FramesPerSecond:F0} fps";
                    return;
                }

                note = $" (own capture failed: {error}; frame rate not settable)";
            }

            _device = await camera.Descriptor.OpenAsync(c, bufferScope => OnFrame(bufferScope.Buffer.ExtractImage()));
            ApplyDynamicFrameRate();
            _frameRateFixPending = true;
            await _device.StartAsync();
            Status = $"{camera.Name} · {c.Width}×{c.Height} {c.PixelFormat} @ {(double)c.FramesPerSecond:F0} fps{note}";
        }
        catch (Exception e)
        {
            Status = $"Camera error: {e.Message}";
            _device = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Called on the capture thread with a self-contained image (JPEG or BMP).</summary>
    private void OnFrame(byte[] image)
    {
        if (_frameRateFixPending)
        {
            // Once more with the first frame: a driver may reset the controls when streaming starts.
            _frameRateFixPending = false;
            ApplyDynamicFrameRate();
        }

        long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_lastFrameTicks != 0)
        {
            double dt = System.Diagnostics.Stopwatch.GetElapsedTime(_lastFrameTicks, nowTicks).TotalSeconds;
            if (dt is > 0 and < 2) ActualFps = ActualFps <= 0 ? 1 / dt : ActualFps * 0.95 + 0.05 / dt;
        }

        _lastFrameTicks = nowTicks;
        FrameArrived?.Invoke(image);
    }

    /// <summary>
    /// Many webcams lower their frame rate in dim light to expose longer. On Linux we set that
    /// "dynamic frame rate" explicitly as configured (the camera remembers the last value, also
    /// from other programs). No-op elsewhere, where the driver decides.
    /// </summary>
    private void ApplyDynamicFrameRate()
    {
        if (!OperatingSystem.IsLinux()) return;
        var devices = LinuxCameraControls.SetDynamicFrameRate(_cameraName, _dynamicFrameRate);
        FrameRateNote = devices.Count == 0
            ? "dynamic frame rate unchanged (no such control)"
            : _dynamicFrameRate ? "slows down in the dark" : "dynamic frame rate off";
    }

    private async Task CloseCoreAsync()
    {
        if (_v4l2 is not null)
        {
            var capture = _v4l2;
            _v4l2 = null;
            await Task.Run(capture.Dispose);
            Status = "No camera";
        }

        if (_device is null) return;
        try
        {
            await _device.StopAsync();
        }
        catch
        {
            // Device may be gone already.
        }

        _device.Dispose();
        _device = null;
        Status = "No camera";
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await CloseCoreAsync();
        }
        finally
        {
            _gate.Release();
        }
    }
}
