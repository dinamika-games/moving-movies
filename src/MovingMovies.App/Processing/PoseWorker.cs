using System.Diagnostics;
using MovingMovies.Core.Config;
using MovingMovies.Core.Engine;
using MovingMovies.Core.Pose;
using SkiaSharp;

namespace MovingMovies.App.Processing;

/// <summary>A pre-dimmed grayscale BGRA image for the feedback screen.</summary>
public sealed record DisplayFrame(int Width, int Height, byte[] Bgra, long Sequence);

/// <summary>
/// Background thread: decodes the newest camera frame (older ones are dropped), mirrors it,
/// runs pose estimation and feeds the engine. Also prepares the dark preview image.
/// </summary>
public sealed class PoseWorker : IDisposable
{
    private readonly MotionEngine _engine;
    private readonly Settings _settings;
    private readonly Thread _thread;
    private readonly AutoResetEvent _signal = new(false);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private volatile bool _stop;
    private byte[]? _pending;
    private PoseFollower? _follower;
    private readonly object _followerLock = new();
    private long _sequence;
    private readonly AutoBrightness _autoBrightness = new(110);
    private double _fps;
    private double _lastFrameTime;

    public PoseWorker(MotionEngine engine, Settings settings)
    {
        _engine = engine;
        _settings = settings;
        _thread = new Thread(Run) { IsBackground = true, Name = "pose-worker", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public DisplayFrame? LatestDisplay { get; private set; }

    public double Fps => _fps;

    public string? LastError { get; private set; }

    /// <summary>Current brightening gamma (1 = none).</summary>
    public double BrightnessGamma => _autoBrightness.Gamma;

    /// <summary>
    /// Smoothed milliseconds per frame spent decoding/converting and following the poses, and of
    /// the last person detection (which runs in the background).
    /// </summary>
    public (double DecodeMs, double InferMs, double DetectMs) Timing => (_decodeMs, _inferMs, _detectMs);

    private double _detectMs;

    private double _decodeMs;
    private double _inferMs;

    public bool HasFollower
    {
        get { lock (_followerLock) return _follower is not null; }
    }

    /// <summary>Swaps the pose models (null disables estimation). Disposes the previous ones.</summary>
    public void SetFollower(PoseFollower? estimator)
    {
        PoseFollower? old;
        lock (_followerLock)
        {
            old = _follower;
            _follower = estimator;
        }

        old?.Dispose();
    }

    /// <summary>Called from the camera thread with an encoded image.</summary>
    public void Submit(byte[] encoded)
    {
        Interlocked.Exchange(ref _pending, encoded);
        _signal.Set();
    }

    private void Run()
    {
        while (!_stop)
        {
            _signal.WaitOne(500);
            if (_stop) break;
            var data = Interlocked.Exchange(ref _pending, null);
            if (data is null) continue;

            try
            {
                Process(data);
                LastError = null;
            }
            catch (Exception e)
            {
                LastError = e.Message;
            }
        }
    }

    private void Process(byte[] encoded)
    {
        long t0 = Stopwatch.GetTimestamp();
        using var src = Decode(encoded, MinDecodeWidth());
        if (src is null) return;
        int w = src.Width, h = src.Height;
        var px = src.GetPixelSpan();
        int stride = src.RowBytes;

        bool mirror = _settings.Mirror;
        int brightness256 = (int)(Math.Clamp(_settings.CameraImageBrightness, 0, 1) * 256);
        var frame = BgrFrame.Create(w, h);
        var display = new byte[w * h * 4];
        var bgr = frame.Data;

        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            int outRow = y * w * 3;
            for (int x = 0; x < w; x++)
            {
                int s = row + (mirror ? w - 1 - x : x) * 4;
                int o = outRow + x * 3;
                bgr[o] = px[s];
                bgr[o + 1] = px[s + 1];
                bgr[o + 2] = px[s + 2];
            }
        }

        // Dark room: lift the shadows for the model (and the preview) before anything else.
        _autoBrightness.Target = _settings.AutoBrightnessTarget;
        _autoBrightness.Process(bgr);

        for (int i = 0, d = 0; i < bgr.Length; i += 3, d += 4)
        {
            byte gray = (byte)(((29 * bgr[i] + 150 * bgr[i + 1] + 77 * bgr[i + 2]) >> 8) * brightness256 >> 8);
            display[d] = gray;
            display[d + 1] = gray;
            display[d + 2] = gray;
            display[d + 3] = 255;
        }

        LatestDisplay = new DisplayFrame(w, h, display, Interlocked.Increment(ref _sequence));

        long t1 = Stopwatch.GetTimestamp();
        _decodeMs = _decodeMs * 0.9 + 0.1 * Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds;

        IReadOnlyList<PoseDetection> poses;
        lock (_followerLock)
        {
            if (_follower is null) return;
            _follower.ScoreThreshold = _settings.Detection.PersonScoreThreshold;
            poses = _follower.Process(frame, _clock.Elapsed.TotalSeconds);
            _detectMs = _follower.Timing.DetectMs;
        }

        _inferMs = _inferMs * 0.9 + 0.1 * Stopwatch.GetElapsedTime(t1).TotalMilliseconds;
        double now = _clock.Elapsed.TotalSeconds;
        _engine.OnPoses(poses, w, h, now);

        double dt = now - _lastFrameTime;
        _lastFrameTime = now;
        if (dt > 0 && dt < 5) _fps = _fps <= 0 ? 1 / dt : _fps * 0.9 + 0.1 / dt;
    }

    /// <summary>
    /// The model sees at most its input size (416 or 640 px), so decoding a bigger JPEG at full
    /// size is wasted work: decode at the smallest n/8 scale that stays above that width.
    /// </summary>
    private int MinDecodeWidth()
    {
        lock (_followerLock) return Math.Max(480, (int)((_follower?.InputWidth ?? 640) * 1.1));
    }

    private static SKBitmap? Decode(byte[] encoded, int minWidth)
    {
        using var data = SKData.CreateCopy(encoded);
        using var codec = SKCodec.Create(data);
        if (codec is not null)
        {
            var full = codec.Info;
            var dims = full.Width > minWidth ? codec.GetScaledDimensions((float)minWidth / full.Width) : full.Size;
            if (dims.Width < minWidth * 0.9) dims = full.Size;
            var info = new SKImageInfo(dims.Width, dims.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            var bitmap = new SKBitmap(info);
            var result = codec.GetPixels(info, bitmap.GetPixels());
            if (result is SKCodecResult.Success or SKCodecResult.IncompleteInput) return bitmap;
            bitmap.Dispose();
        }

        // Fallback: full-size decode in whatever format Skia picks, converted to BGRA.
        using var decoded = SKBitmap.Decode(encoded);
        if (decoded is null) return null;
        return decoded.ColorType == SKColorType.Bgra8888 ? decoded.Copy() : decoded.Copy(SKColorType.Bgra8888);
    }

    public void Dispose()
    {
        _stop = true;
        _signal.Set();
        _thread.Join(2000);
        SetFollower(null);
        _signal.Dispose();
    }
}
