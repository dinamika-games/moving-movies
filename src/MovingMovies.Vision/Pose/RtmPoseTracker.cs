using Microsoft.ML.OnnxRuntime;
using MovingMovies.Core.Pose;

namespace MovingMovies.Vision.Pose;

/// <summary>Switches off ONNX Runtime telemetry (Windows builds emit it) before any session.</summary>
public static class OnnxRuntimePrivacy
{
    private static int _done;

    public static void DisableTelemetry()
    {
        if (Interlocked.Exchange(ref _done, 1) == 0) OrtEnv.Instance().DisableTelemetryEvents();
    }
}

/// <summary>
/// Follows persons' poses on every frame with RTMPose-t, a top-down pose estimator that only
/// looks at the box around a person. Ported from ski-lioness (RtmPoseTracker); the box is
/// passed in, so one session serves all persons.
/// </summary>
/// <remarks>
/// <para>
/// RTMO finds all persons in the whole picture but takes ~70 ms on a modest laptop, so it runs
/// only a few times a second. RTMPose-t takes ~13 ms per person and keeps up with the camera.
/// </para>
/// <para>
/// It needs a box: the confident keypoints of the previous frame, padded by 1.25 and widened to
/// the input's aspect, or of an RTMO pose to start with (<see cref="Seed"/>).
/// </para>
/// <para>Not thread-safe; use one instance from one thread.</para>
/// </remarks>
public sealed class RtmPoseTracker : IDisposable
{
    public const int InputWidth = 192;
    public const int InputHeight = 256;

    private static readonly float[] Mean = [123.675f, 116.28f, 103.53f]; // R, G, B
    private static readonly float[] Std = [58.395f, 57.12f, 57.375f];

    private readonly InferenceSession _session;
    private readonly RunOptions _runOptions = new();
    private readonly string[] _inputNames;
    private readonly string[] _outputNames = ["simcc_x", "simcc_y"];
    private readonly float[] _input = new float[3 * InputWidth * InputHeight];
    private readonly OrtValue _inputValue;

    /// <summary>Keypoints at least this confident give the box of the next frame.</summary>
    public float TrackThreshold { get; set; } = 0.4f;

    /// <summary>Keypoints of an RTMO pose at least this confident give the first box.</summary>
    public float SeedThreshold { get; set; } = 0.3f;

    /// <summary>
    /// A box needs at least this many confident keypoints. Four, so a person of whom only the
    /// head and shoulders are visible (nose, eyes, ears, shoulders, some of them weak) is
    /// still followed instead of being lost and found again every few frames.
    /// </summary>
    public int MinKeypoints { get; set; } = 4;

    public RtmPoseTracker(string modelPath, int threads = 1)
    {
        OnnxRuntimePrivacy.DisableTelemetry();
        using var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            IntraOpNumThreads = threads,
            InterOpNumThreads = 1,
        };
        // Do not burn a core spinning while waiting for the next frame.
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");

        _session = new InferenceSession(modelPath, options);
        foreach (string name in _outputNames)
        {
            if (!_session.OutputMetadata.ContainsKey(name))
            {
                _session.Dispose();
                throw new InvalidOperationException(
                    $"Expected RTMPose to have the output {name}, got: {string.Join(", ", _session.OutputMetadata.Keys)}");
            }
        }

        _inputNames = [_session.InputMetadata.Keys.First()];
        _inputValue = OrtValue.CreateTensorValueFromMemory(_input, [1, 3, InputHeight, InputWidth]);
    }

    /// <summary>The box in which to look for the person of an RTMO pose; null if the pose is too vague.</summary>
    public Box? SeedBox(PoseDetection pose) => FollowBox(pose.Keypoints, SeedThreshold, MinKeypoints);

    /// <summary>
    /// Estimates the pose of the person in <paramref name="box"/> (frame pixels) and the box in
    /// which to look for them in the next frame; null if the person was lost.
    /// </summary>
    public (PoseDetection Pose, Box Next)? Track(BgrFrame frame, Box box)
    {
        float cx = box.CenterX, cy = box.CenterY, w = box.Width, h = box.Height;
        if (!(w > 1 && h > 1)) return null;
        Preprocess(frame, cx, cy, w, h, _input);

        using var outputs = _session.Run(_runOptions, _inputNames, [_inputValue], _outputNames);
        var simccX = outputs[0].GetTensorDataAsSpan<float>();
        var simccY = outputs[1].GetTensorDataAsSpan<float>();
        int binsX = InputWidth * 2;
        int binsY = InputHeight * 2;

        var keypoints = new Keypoint[PoseDetection.KeypointCount];
        float scoreSum = 0;
        for (int k = 0; k < keypoints.Length; k++)
        {
            var rowX = simccX.Slice(k * binsX, binsX);
            var rowY = simccY.Slice(k * binsY, binsY);
            int bx = ArgMax(rowX);
            int by = ArgMax(rowY);
            float x = cx - w / 2 + bx / 2f * w / InputWidth;
            float y = cy - h / 2 + by / 2f * h / InputHeight;
            float score = Math.Min(rowX[bx], rowY[by]);
            keypoints[k] = new Keypoint(x, y, score);
            scoreSum += score;
        }

        var next = FollowBox(keypoints, TrackThreshold, MinKeypoints);
        if (next is null) return null;
        return (new PoseDetection(BoxOf(keypoints, TrackThreshold), scoreSum / keypoints.Length, keypoints), next.Value);
    }

    /// <summary>
    /// The box around the confident keypoints, padded by 1.25 and widened to the input's aspect;
    /// null if fewer than <paramref name="minKeypoints"/> are confident.
    /// </summary>
    public static Box? FollowBox(Keypoint[] keypoints, float threshold, int minKeypoints)
    {
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        int count = 0;
        foreach (var p in keypoints)
        {
            if (p.Score < threshold) continue;
            count++;
            x0 = Math.Min(x0, p.X);
            y0 = Math.Min(y0, p.Y);
            x1 = Math.Max(x1, p.X);
            y1 = Math.Max(y1, p.Y);
        }

        if (count < minKeypoints) return null;
        float w = (x1 - x0) * 1.25f;
        float h = (y1 - y0) * 1.25f;
        if (w * InputHeight > h * InputWidth) h = w * InputHeight / InputWidth;
        else w = h * InputWidth / InputHeight;
        float cx = (x0 + x1) / 2, cy = (y0 + y1) / 2;
        return new Box(cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2);
    }

    /// <summary>The box around the keypoints at least <paramref name="threshold"/> confident (all if none).</summary>
    public static Box BoxOf(Keypoint[] keypoints, float threshold)
    {
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        foreach (var p in keypoints.Any(k => k.Score >= threshold) ? keypoints.Where(k => k.Score >= threshold) : keypoints)
        {
            x0 = Math.Min(x0, p.X);
            y0 = Math.Min(y0, p.Y);
            x1 = Math.Max(x1, p.X);
            y1 = Math.Max(y1, p.Y);
        }

        return new Box(x0, y0, x1, y1);
    }

    private static int ArgMax(ReadOnlySpan<float> values)
    {
        int best = 0;
        for (int i = 1; i < values.Length; i++)
        {
            if (values[i] > values[best]) best = i;
        }

        return best;
    }

    /// <summary>
    /// Cuts the box out of the BGR frame into the planar, normalised RGB input; nearest pixels,
    /// black outside the frame.
    /// </summary>
    public static void Preprocess(BgrFrame frame, float cx, float cy, float w, float h, float[] target)
    {
        int plane = InputWidth * InputHeight;
        byte[] bgr = frame.Data;
        for (int y = 0; y < InputHeight; y++)
        {
            int iy = (int)(cy - h / 2 + (y + 0.5f) * h / InputHeight);
            bool insideY = iy >= 0 && iy < frame.Height;
            for (int x = 0; x < InputWidth; x++)
            {
                int ix = (int)(cx - w / 2 + (x + 0.5f) * w / InputWidth);
                int index = y * InputWidth + x;
                if (!insideY || ix < 0 || ix >= frame.Width)
                {
                    for (int c = 0; c < 3; c++) target[c * plane + index] = -Mean[c] / Std[c];
                    continue;
                }

                int pixel = (iy * frame.Width + ix) * 3;
                // Planes are R, G, B; the frame is B, G, R.
                for (int c = 0; c < 3; c++) target[c * plane + index] = (bgr[pixel + 2 - c] - Mean[c]) / Std[c];
            }
        }
    }

    public void Dispose()
    {
        _inputValue.Dispose();
        _runOptions.Dispose();
        _session.Dispose();
    }
}
