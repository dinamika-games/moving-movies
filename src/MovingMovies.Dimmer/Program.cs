using System.Globalization;
using MovingMovies.Core.Config;
using MovingMovies.Dimmer;
using MovingMovies.Dimmer.Pairing;
using MovingMovies.Dimmer.WebRtc;
using QRCoder;

// Moving Movies Dimmer, for now on the console: a phone in front of the sofa finds the poses
// and sends them over WebRTC; the dimmer counts the exercises and works out the brightness.
//
// Usage: MovingMovies.Dimmer [--new-pairing] [--base-url URL] [--port PORT] [--pairing-file PATH]
//                            [--record FILE.jsonl] [--verbose]
//
// The dimmer pairs only if it isn't paired yet. It saves the pairing, so that after a restart
// (or a crash) the phone connects again with the same URL; --new-pairing forgets it and makes a
// new one. The URL can also be copied and sent to the phone (WhatsApp, e-mail, …).

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

// TODO: Point to web/recorder/v1/ on GitHub Pages once it is deployed (step 4 of the plan).
string baseUrl = "https://dinamika-games.github.io/moving-movies/experimental/recorder/";
int port = 50000;
bool newPairing = false, verbose = false;
string pairingFile = Path.Combine(Settings.AppDataDir, "dimmer-pairing.json");
string? record = null;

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
        case "--verbose": verbose = true; break;
        default:
            Console.Error.WriteLine("usage: MovingMovies.Dimmer [--new-pairing] [--base-url URL] [--port PORT] [--pairing-file PATH] [--record FILE.jsonl] [--verbose]");
            return 1;
    }
}

void Log(string text) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {text}");

var store = new PairingStore(pairingFile);
var pairing = newPairing ? null : store.Load();
if (pairing is null)
{
    pairing = Pairing.Create();
    store.Save(pairing);
    Log($"new pairing, saved in {store.Path}");
}
else
{
    Log($"resuming the pairing from {store.Path} (--new-pairing for a new one)");
}

using var session = new DimmerSession(pairing, port, Settings.Load(), record);
string? lastUrl = null;
session.Listening += candidates =>
{
    if (candidates.Count == 0)
    {
        Log("no IPv4 address on the local network; are you connected to Wi-Fi?");
        return;
    }

    var url = PairingCode.Url(baseUrl, pairing, candidates);
    if (url == lastUrl)
    {
        Log($"waiting for the phone at {string.Join(", ", candidates)}");
        return;
    }

    lastUrl = url;
    using var data = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.L);
    Console.WriteLine();
    Console.WriteLine("=== Scan this QR code with the phone, or send it the link below ===");
    Console.WriteLine(new AsciiQRCode(data).GetGraphicSmall());
    Console.WriteLine(url);
    Console.WriteLine($"({url.Length} characters; listening on {string.Join(", ", candidates)})");
    Console.WriteLine();
};
session.PhoneConnected += device => Log($"phone connected ({device})");
session.PhoneDisconnected += reason => Log($"phone gone: {reason}");
session.Log += text =>
{
    if (verbose || !text.StartsWith("[webrtc]", StringComparison.Ordinal)) Log(text);
};

var lastPrint = DateTime.MinValue;
int lastFrames = 0;
session.Snapshot += snapshot =>
{
    var now = DateTime.UtcNow;
    if (now - lastPrint < TimeSpan.FromSeconds(2)) return;
    double fps = (session.FramesReceived - lastFrames) / Math.Max(0.001, (now - lastPrint).TotalSeconds);
    lastFrames = session.FramesReceived;
    lastPrint = now;
    static string Bar(double b) => new string('#', (int)Math.Round(b * 10)).PadRight(10, '.');
    var people = snapshot.People.Count == 0
        ? $"nobody [{Bar(snapshot.Slices[0].Brightness)}]"
        : string.Join(" | ", snapshot.People.Select(p =>
            $"seat {p.SeatNumber}: energy {p.CreditFraction * 100,3:F0} %, {p.Reps.Values.Sum():F0} reps [{Bar(p.Brightness)}]"));
    Log($"{fps:F1} frames/s · {people}");
};

try
{
    session.Start();
}
catch (DllNotFoundException)
{
    Console.Error.WriteLine("libdatachannel is missing: run native/libdatachannel/build.sh (see CONTRIBUTING.md).");
    return 1;
}

using var quit = new ManualResetEventSlim();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    quit.Set();
};
quit.Wait();
return 0;
