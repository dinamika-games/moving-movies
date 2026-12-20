using System.Globalization;
using Avalonia;
using MovingMovies.Core.Config;
using MovingMovies.Dimmer.Pairing;
using QRCoder;

namespace MovingMovies.Dimmer;

// Moving Movies Dimmer: a phone in front of the sofa finds the poses and sends them over
// WebRTC; the dimmer counts the exercises and works out the brightness of the movie screen.
//
// Usage: MovingMovies.Dimmer [--headless] [--new-pairing] [--base-url URL] [--port PORT]
//                            [--pairing-file PATH] [--record FILE.jsonl] [--verbose]
//
// The dimmer pairs only if it isn't paired yet. It saves the pairing, so that after a restart
// (or a crash) the phone connects again with the same link; --new-pairing (or the window's
// button) makes a new one. The window also dims the movie screen with an overlay, as the
// webcam app does. --headless runs without a window or overlay: it prints the QR code, the link
// and the brightness in the terminal.
internal static class Program
{
    private const string Usage =
        "usage: MovingMovies.Dimmer [--headless] [--new-pairing] [--base-url URL] [--port PORT] [--pairing-file PATH] [--record FILE.jsonl] [--verbose]";

    [STAThread]
    public static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        // TODO: Point to web/recorder/v1/ on GitHub Pages once it is deployed (step 4 of the plan).
        string baseUrl = "https://dinamika-games.github.io/moving-movies/experimental/recorder/";
        int port = 50000;
        bool newPairing = false, verbose = false, headless = false;
        string pairingFile = Path.Combine(Settings.AppDataDir, "dimmer-pairing.json");
        string? record = null;
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                string Value() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
                switch (args[i])
                {
                    case "--base-url": baseUrl = Value(); break;
                    case "--port": port = int.Parse(Value()); break;
                    case "--pairing-file": pairingFile = Value(); break;
                    case "--record": record = Value(); break;
                    case "--new-pairing": newPairing = true; break;
                    case "--headless": headless = true; break;
                    case "--verbose": verbose = true; break;
                    default: throw new ArgumentException($"unknown option {args[i]}");
                }
            }
        }
        catch (Exception e) when (e is ArgumentException or FormatException)
        {
            Console.Error.WriteLine(e.Message);
            Console.Error.WriteLine(Usage);
            return 1;
        }

        PairingStore store;
        try
        {
            store = PairingStore.Open(pairingFile);
        }
        catch (PairingStoreLockedException e)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }

        // NOTE: Its own settings, next to those of the webcam app, so that the two apps don't
        // disturb each other (e.g. the screen to dim) when both are installed.
        var settingsPath = Path.Combine(Settings.AppDataDir, "dimmer-settings.json");
        var settings = Settings.Load(settingsPath);
        using (store)
        using (var controller = new DimmerController(store, settings, baseUrl, port, record))
        {
            controller.Log += text =>
            {
                if (verbose || !text.StartsWith("[webrtc]", StringComparison.Ordinal)) Log(text);
            };
            try
            {
                controller.Start(newPairing);
            }
            catch (DllNotFoundException)
            {
                Console.Error.WriteLine("libdatachannel is missing: run native/libdatachannel/build.sh (see CONTRIBUTING.md).");
                return 1;
            }

            if (headless) return RunHeadless(controller);
            DimmerApp.Controller = controller;
            DimmerApp.SettingsFile = (settings, settingsPath);
            AppBuilder.Configure<DimmerApp>()
                .UsePlatformDetect()
                .LogToTrace()
                .StartWithClassicDesktopLifetime(args);
            return 0;
        }
    }

    private static void Log(string text) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {text}");

    /// <summary>Without a window: the QR code and the link in the terminal, the brightness in the log.</summary>
    private static int RunHeadless(DimmerController controller)
    {
        string? shownUrl = null;
        void ShowUrl()
        {
            if (controller.Url is not { } url || url == shownUrl) return;
            shownUrl = url;
            using var data = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.L);
            Console.WriteLine();
            Console.WriteLine("=== Scan this QR code with the phone, or send it the link below ===");
            Console.WriteLine(new AsciiQRCode(data).GetGraphicSmall());
            Console.WriteLine(url);
            Console.WriteLine();
        }

        controller.Changed += ShowUrl;
        ShowUrl();

        var lastPrint = DateTime.UtcNow;
        int lastFrames = 0;
        controller.Snapshot += snapshot =>
        {
            var now = DateTime.UtcNow;
            if (now - lastPrint < TimeSpan.FromSeconds(2)) return;
            int frames = controller.FramesReceived;
            double fps = Math.Max(0, frames - lastFrames) / (now - lastPrint).TotalSeconds;
            lastFrames = frames;
            lastPrint = now;
            static string Bar(double b) => new string('#', (int)Math.Round(b * 10)).PadRight(10, '.');
            var people = snapshot.People.Count == 0
                ? $"nobody [{Bar(snapshot.Slices[0].Brightness)}]"
                : string.Join(" | ", snapshot.People.Select(p =>
                    $"seat {p.SeatNumber}: energy {p.CreditFraction * 100,3:F0} %, {p.Reps.Values.Sum():F0} reps [{Bar(p.Brightness)}]"));
            Log($"{fps:F1} frames/s · {people}");
        };

        using var quit = new ManualResetEventSlim();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            quit.Set();
        };
        quit.Wait();
        return 0;
    }
}
