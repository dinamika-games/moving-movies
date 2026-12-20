using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using MovingMovies.Core.Pose;

namespace MovingMovies.Vision.Pose;

/// <summary>
/// One-stage multi-person pose estimation with an RTMO end-to-end ONNX export
/// (as published by OpenMMLab: NMS is part of the graph).
/// Input: BGR float tensor [1,3,H,W], letterboxed into the top-left corner, padding 114,
/// no mean/std normalisation. Outputs: dets [1,N,5] (x0,y0,x1,y1,score) and keypoints [1,N,17,3].
/// </summary>
public sealed class RtmoEstimator : IDisposable
{
    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly int _inW;
    private readonly int _inH;
    private readonly float[] _input;

    public float ScoreThreshold { get; set; } = 0.3f;

    public int InputWidth => _inW;
    public int InputHeight => _inH;

    public RtmoEstimator(string modelPath, int intraOpThreads = 0)
    {
        var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
        };
        if (intraOpThreads > 0)
        {
            options.IntraOpNumThreads = intraOpThreads;
        }

        _session = new InferenceSession(modelPath, options);
        var input = _session.InputMetadata.First();
        _inputName = input.Key;
        var dims = input.Value.Dimensions;
        (_inH, _inW) = dims.Length == 4 && dims[2] > 0 && dims[3] > 0
            ? (dims[2], dims[3])
            : GuessSizeFromFileName(modelPath);
        _input = new float[3 * _inH * _inW];
    }

    private static (int, int) GuessSizeFromFileName(string path)
    {
        var name = Path.GetFileName(path);
        return name.Contains("416") || name.Contains("rtmo-t") ? (416, 416) : (640, 640);
    }

    public IReadOnlyList<PoseDetection> Estimate(BgrFrame frame)
    {
        float ratio = Preprocess(frame);
        var tensor = new DenseTensor<float>(_input, [1, 3, _inH, _inW]);
        using var results = _session.Run([NamedOnnxValue.CreateFromTensor(_inputName, tensor)]);

        Tensor<float>? dets = null;
        Tensor<float>? kps = null;
        foreach (var r in results)
        {
            var t = r.AsTensor<float>();
            if (t.Rank == 3 && t.Dimensions[2] == 5) dets = t;
            else if (t.Rank == 4) kps = t;
        }

        if (dets is null || kps is null)
        {
            throw new InvalidOperationException("Unexpected RTMO model outputs; expected dets [1,N,5] and keypoints [1,N,K,3].");
        }

        return Postprocess(dets, kps, ratio, frame.Width, frame.Height, ScoreThreshold);
    }

    internal static List<PoseDetection> Postprocess(
        Tensor<float> dets, Tensor<float> kps, float ratio, int imgW, int imgH, float scoreThreshold)
    {
        int n = dets.Dimensions[1];
        int k = kps.Dimensions[2];
        var list = new List<PoseDetection>();
        for (int i = 0; i < n; i++)
        {
            float score = dets[0, i, 4];
            if (score < scoreThreshold) continue;

            var box = new Box(
                Math.Clamp(dets[0, i, 0] / ratio, 0, imgW),
                Math.Clamp(dets[0, i, 1] / ratio, 0, imgH),
                Math.Clamp(dets[0, i, 2] / ratio, 0, imgW),
                Math.Clamp(dets[0, i, 3] / ratio, 0, imgH));
            if (box.Width < 2 || box.Height < 2) continue;

            var points = new Keypoint[PoseDetection.KeypointCount];
            for (int j = 0; j < Math.Min(k, points.Length); j++)
            {
                points[j] = new Keypoint(kps[0, i, j, 0] / ratio, kps[0, i, j, 1] / ratio, kps[0, i, j, 2]);
            }

            list.Add(new PoseDetection(box, score, points));
        }

        return list;
    }

    /// <summary>Bilinear letterbox resize into the planar input buffer. Returns the scale ratio.</summary>
    private float Preprocess(BgrFrame frame)
    {
        float ratio = Math.Min((float)_inH / frame.Height, (float)_inW / frame.Width);
        int newW = Math.Max(1, (int)(frame.Width * ratio));
        int newH = Math.Max(1, (int)(frame.Height * ratio));
        int plane = _inW * _inH;
        Array.Fill(_input, 114f);

        var src = frame.Data;
        int srcStride = frame.Width * 3;
        float invRatio = 1f / ratio;
        int maxX = frame.Width - 1;
        int maxY = frame.Height - 1;

        for (int y = 0; y < newH; y++)
        {
            float sy = Math.Clamp((y + 0.5f) * invRatio - 0.5f, 0, maxY);
            int y0 = (int)sy;
            int y1 = Math.Min(y0 + 1, maxY);
            float fy = sy - y0;
            int row0 = y0 * srcStride;
            int row1 = y1 * srcStride;
            int dstRow = y * _inW;
            for (int x = 0; x < newW; x++)
            {
                float sx = Math.Clamp((x + 0.5f) * invRatio - 0.5f, 0, maxX);
                int x0 = (int)sx;
                int x1 = Math.Min(x0 + 1, maxX);
                float fx = sx - x0;
                int a = row0 + x0 * 3, b = row0 + x1 * 3, c = row1 + x0 * 3, d = row1 + x1 * 3;
                int dst = dstRow + x;
                for (int ch = 0; ch < 3; ch++)
                {
                    float top = src[a + ch] + (src[b + ch] - src[a + ch]) * fx;
                    float bottom = src[c + ch] + (src[d + ch] - src[c + ch]) * fx;
                    _input[ch * plane + dst] = top + (bottom - top) * fy;
                }
            }
        }

        return ratio;
    }

    public void Dispose() => _session.Dispose();
}
