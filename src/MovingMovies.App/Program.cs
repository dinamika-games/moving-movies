using Avalonia;

namespace MovingMovies.App;

internal static class Program
{
    /// <summary>
    /// Headless check of the camera path (no windows): opens the saved (or first) camera like the
    /// app does, captures for 8 seconds and reports the frame rate and whether frames decode.
    /// </summary>
    private static async Task TestCamera()
    {
        var settings = Core.Config.Settings.Load();
        var cameras = Vision.Camera.CameraService.Enumerate();
        var cam = cameras.FirstOrDefault(c => c.Name == settings.CameraName) ?? cameras.FirstOrDefault();
        if (cam is null)
        {
            Console.WriteLine("No camera found.");
            return;
        }

        int frames = 0;
        var engine = new Core.Engine.MotionEngine(settings);
        using var worker = new Processing.PoseWorker(engine, settings);
        var model = Vision.Pose.ModelCatalog.Find(settings.Model);
        worker.SetFollower(new Vision.Pose.PoseFollower(
            new Vision.Pose.RtmoEstimator(Vision.Pose.ModelCatalog.Resolve(model), intraOpThreads: 2),
            new Vision.Pose.RtmPoseTracker(Vision.Pose.ModelCatalog.Resolve(Vision.Pose.ModelCatalog.RtmPoseT))));
        await using var service = new Vision.Camera.CameraService();
        service.FrameArrived += image =>
        {
            Interlocked.Increment(ref frames);
            worker.Submit(image);
        };
        await service.OpenAsync(cam, settings.CameraFps, settings.DynamicFrameRate);
        Console.WriteLine(service.Status);
        for (int s = 0; s < 4; s++)
        {
            await Task.Delay(TimeSpan.FromSeconds(3));
            var t = worker.Timing;
            Console.WriteLine($"camera {service.ActualFps:F1} fps · processed {worker.Fps:F1} fps · decode {t.DecodeMs:F0} ms, " +
                              $"tracking {t.InferMs:F0} ms, finding {t.DetectMs:F0} ms · people {engine.Snapshot.People.Count} · " +
                              $"gamma {worker.BrightnessGamma:F2}{(worker.LastError is { } e ? " · error " + e : "")}");
        }

        Console.WriteLine($"{frames} frames in 12 s; {service.FrameRateNote}");
    }

    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Contains("--list-cameras"))
        {
            foreach (var cam in Vision.Camera.CameraService.Enumerate())
            {
                Console.WriteLine(cam.Label);
                foreach (var c in cam.Descriptor.Characteristics)
                {
                    Console.WriteLine($"   {c.Width}x{c.Height} {c.PixelFormat} @ {(double)c.FramesPerSecond:F1} fps");
                }
            }

            return;
        }

        if (args.Contains("--test-camera"))
        {
            TestCamera().GetAwaiter().GetResult();
            return;
        }

        AppController.Verbose = args.Contains("--verbose");
        Ui.Views.FeedbackView.Bright = args.Contains("--bright-feedback");
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args);
    }
}
