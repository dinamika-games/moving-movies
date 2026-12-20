using System.Diagnostics;
using MovingMovies.Core.Pose;
using MovingMovies.Vision.Pose;
using SkiaSharp;

// Small developer tool:
//   pose IMAGE [rtmo-t|rtmo-s]   run pose estimation on an image with a bundled model and print
//                                the result (writes IMAGE.pose.png with the skeletons drawn)
//   follow IMAGE [rtmo-t|rtmo-s] find the persons with RTMO, then follow them with RTMPose-t on
//                                the same image for 60 frames; compares both and times them
//   blur-faces DIR [SIGMA]       blur every face a little in the PNG frames of DIR, in place
//                                (for the GIF of the README; dev/recording/make_gif.sh)

var argv = args.ToList();
int threads = 0;
int threadsIdx = argv.IndexOf("--threads");
if (threadsIdx >= 0 && threadsIdx + 1 < argv.Count)
{
    threads = int.Parse(argv[threadsIdx + 1]);
    argv.RemoveRange(threadsIdx, 2);
}
if (argv.Count == 0)
{
    Console.WriteLine("usage: pose IMAGE [rtmo-t|rtmo-s] [--threads N]");
    return 1;
}

switch (argv[0])
{
    case "pose" when argv.Count >= 2:
        {
            var model = ModelCatalog.Find(argv.ElementAtOrDefault(2) ?? "rtmo-t");
            var path = ModelCatalog.Resolve(model);
            using var bitmap = SKBitmap.Decode(argv[1]) ?? throw new InvalidDataException("Cannot decode image.");
            var frame = ToBgr(bitmap);

            using var estimator = new RtmoEstimator(path, threads);
            Console.WriteLine($"model {model.Id}, input {estimator.InputWidth}x{estimator.InputHeight}, image {frame.Width}x{frame.Height}");
            estimator.Estimate(frame); // warm-up
            var sw = Stopwatch.StartNew();
            const int runs = 30;
            IReadOnlyList<PoseDetection> poses = [];
            for (int i = 0; i < runs; i++) poses = estimator.Estimate(frame);
            Console.WriteLine($"inference: {sw.Elapsed.TotalMilliseconds / runs:F1} ms/frame");

            foreach (var p in poses)
            {
                Console.WriteLine($"person score={p.Score:F2} box=({p.Box.X0:F0},{p.Box.Y0:F0})-({p.Box.X1:F0},{p.Box.Y1:F0})");
                foreach (Kp kp in Enum.GetValues<Kp>())
                {
                    var k = p[kp];
                    Console.WriteLine($"   {kp,-14} {k.X,7:F1} {k.Y,7:F1}  {k.Score:F2}");
                }
            }

            Draw(bitmap, poses);
            var outPath = argv[1] + ".pose.png";
            using (var fs = File.Create(outPath)) bitmap.Encode(fs, SKEncodedImageFormat.Png, 90);
            Console.WriteLine($"wrote {outPath}");
            return 0;
        }
    case "blur-faces" when argv.Count >= 2:
        {
            double sigma = argv.Count >= 3 ? double.Parse(argv[2], System.Globalization.CultureInfo.InvariantCulture) : 7;
            using var estimator = new RtmoEstimator(ModelCatalog.Resolve(ModelCatalog.Find("rtmo-s")), threads);
            var files = Directory.GetFiles(argv[1], "*.png").Order(StringComparer.Ordinal).ToList();
            // Heads of the last frame: kept for a few frames in which a head is not found.
            var last = new List<(float X, float Y, float R)>();
            int missed = 0, blurred = 0;
            foreach (var file in files)
            {
                using var bitmap = SKBitmap.Decode(file) ?? throw new InvalidDataException($"Cannot decode {file}.");
                var heads = estimator.Estimate(ToBgr(bitmap)).Select(HeadOf).OfType<(float X, float Y, float R)>().ToList();
                if (heads.Count == 0 && missed++ < 8) heads = last;
                else if (heads.Count > 0) missed = 0;
                last = heads;
                if (heads.Count == 0) continue;

                using var surface = SKSurface.Create(new SKImageInfo(bitmap.Width, bitmap.Height));
                var canvas = surface.Canvas;
                using var image = SKImage.FromBitmap(bitmap);
                canvas.DrawImage(image, 0, 0);
                using var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur((float)sigma, (float)sigma) };
                foreach (var (x, y, r) in heads)
                {
                    canvas.Save();
                    using var oval = new SKPath();
                    oval.AddOval(new SKRect(x - r, y - 1.25f * r, x + r, y + 1.1f * r));
                    canvas.ClipPath(oval, antialias: true);
                    canvas.DrawImage(image, 0, 0, paint);
                    canvas.Restore();
                }

                using var snapshot = surface.Snapshot();
                using var data = snapshot.Encode(SKEncodedImageFormat.Png, 90);
                using (var fs = File.Create(file)) data.SaveTo(fs);
                blurred++;
            }

            Console.WriteLine($"blurred faces in {blurred} of {files.Count} frames");
            return 0;
        }
    case "follow" when argv.Count >= 2:
        {
            var model = ModelCatalog.Find(argv.ElementAtOrDefault(2) ?? "rtmo-t");
            using var bitmap = SKBitmap.Decode(argv[1]) ?? throw new InvalidDataException("Cannot decode image.");
            var frame = ToBgr(bitmap);
            var finder = new RtmoEstimator(ModelCatalog.Resolve(model), 2);
            var reference = finder.Estimate(frame);
            using var follower = new PoseFollower(finder, new RtmPoseTracker(ModelCatalog.Resolve(ModelCatalog.RtmPoseT)));
            IReadOnlyList<PoseDetection> poses = [];
            var sw = Stopwatch.StartNew();
            double trackMs = 0;
            int counted = 0;
            for (int i = 0; i < 60; i++)
            {
                poses = follower.Process(frame, i / 30.0);
                if (i >= 20) { trackMs += follower.Timing.TrackMs; counted++; }
                Thread.Sleep(Math.Max(0, (int)(i * 33.3 - sw.Elapsed.TotalMilliseconds)));
            }

            Console.WriteLine($"RTMO found {reference.Count}, following {poses.Count}; tracking {trackMs / counted:F1} ms/frame " +
                              $"for all, finding {follower.Timing.DetectMs:F0} ms (background)");
            foreach (var p in poses)
            {
                var match = reference.OrderByDescending(r => r.Box.IoU(p.Box)).FirstOrDefault();
                if (match is null) continue;
                double err = 0;
                int n = 0;
                for (int k = 0; k < PoseDetection.KeypointCount; k++)
                {
                    if (argv.Contains("--details"))
                        Console.WriteLine($"    {(Kp)k,-14} RTMO ({match.Keypoints[k].X,5:F0},{match.Keypoints[k].Y,5:F0}) {match.Keypoints[k].Score:F2}   " +
                                          $"RTMPose ({p.Keypoints[k].X,5:F0},{p.Keypoints[k].Y,5:F0}) {p.Keypoints[k].Score:F2}");
                    if (match.Keypoints[k].Score < 0.5f) continue;
                    err += Math.Sqrt(Math.Pow(p.Keypoints[k].X - match.Keypoints[k].X, 2) + Math.Pow(p.Keypoints[k].Y - match.Keypoints[k].Y, 2));
                    n++;
                }

                Console.WriteLine($"  person {p.Box.Height:F0} px tall: IoU {match.Box.IoU(p.Box):F2} with RTMO, " +
                                  $"mean keypoint distance {err / Math.Max(1, n):F1} px over {n} keypoints, mean score {p.Score:F2}");
            }

            return 0;
        }
    default:
        Console.WriteLine("unknown command");
        return 1;
}

// The head of a person: the middle of the confident face keypoints, and a radius from the
// distance of the ears or eyes, or from the shoulder width if the face is turned away.
static (float X, float Y, float R)? HeadOf(PoseDetection p)
{
    const float min = 0.3f;
    var face = new[] { Kp.Nose, Kp.LeftEye, Kp.RightEye, Kp.LeftEar, Kp.RightEar }
        .Select(k => p[k]).Where(k => k.Score >= min).ToList();
    if (face.Count == 0) return null;
    float x = face.Average(k => k.X), y = face.Average(k => k.Y);
    static float Apart(Keypoint a, Keypoint b) => a.Score >= min && b.Score >= min ? MathF.Abs(a.X - b.X) : 0;
    float r = MathF.Max(1.1f * Apart(p[Kp.LeftEar], p[Kp.RightEar]), 1.9f * Apart(p[Kp.LeftEye], p[Kp.RightEye]));
    r = MathF.Max(r, 0.45f * Apart(p[Kp.LeftShoulder], p[Kp.RightShoulder]));
    if (r <= 0) r = 0.2f * (p.Box.Y1 - p.Box.Y0);
    return (x, y, MathF.Max(r, 12));
}

static BgrFrame ToBgr(SKBitmap bitmap)
{
    using var rgba = bitmap.Copy(SKColorType.Rgba8888);
    var frame = BgrFrame.Create(rgba.Width, rgba.Height);
    var px = rgba.GetPixelSpan();
    for (int i = 0, j = 0; i < px.Length; i += 4, j += 3)
    {
        frame.Data[j] = px[i + 2];
        frame.Data[j + 1] = px[i + 1];
        frame.Data[j + 2] = px[i];
    }

    return frame;
}

static void Draw(SKBitmap bitmap, IReadOnlyList<PoseDetection> poses)
{
    using var canvas = new SKCanvas(bitmap);
    using var line = new SKPaint { Color = SKColors.Orange, StrokeWidth = 3, IsAntialias = true, Style = SKPaintStyle.Stroke };
    using var box = new SKPaint { Color = SKColors.LimeGreen, StrokeWidth = 2, Style = SKPaintStyle.Stroke };
    int[,] bones = { { 5, 7 }, { 7, 9 }, { 6, 8 }, { 8, 10 }, { 5, 6 }, { 5, 11 }, { 6, 12 }, { 11, 12 }, { 11, 13 }, { 13, 15 }, { 12, 14 }, { 14, 16 }, { 0, 5 }, { 0, 6 } };
    foreach (var p in poses)
    {
        canvas.DrawRect(p.Box.X0, p.Box.Y0, p.Box.Width, p.Box.Height, box);
        for (int b = 0; b < bones.GetLength(0); b++)
        {
            var a = p.Keypoints[bones[b, 0]];
            var c = p.Keypoints[bones[b, 1]];
            if (a.Score < 0.3 || c.Score < 0.3) continue;
            canvas.DrawLine(a.X, a.Y, c.X, c.Y, line);
        }
    }
}
