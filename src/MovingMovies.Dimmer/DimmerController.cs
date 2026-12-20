using MovingMovies.Core.Config;
using MovingMovies.Core.Engine;
using MovingMovies.Dimmer.Pairing;

namespace MovingMovies.Dimmer;

/// <summary>What the dimmer is doing, for the pairing window and the console.</summary>
public enum DimmerStatus
{
    Starting,
    /// <summary>Listening; the phone can connect with <see cref="DimmerController.Url"/>.</summary>
    WaitingForPhone,
    PhoneConnected,
    /// <summary>The computer has no IPv4 address on a local network.</summary>
    NoNetwork,
}

/// <summary>
/// Runs the dimmer: resumes the saved pairing (or makes one), listens for the phone with it,
/// and makes a new pairing when asked. Used by the pairing window and by the console.
/// </summary>
public sealed class DimmerController : IDisposable
{
    private readonly PairingStore _store;
    private readonly Settings _settings;
    private readonly string _baseUrl;
    private readonly int _port;
    private readonly string? _recordPath;
    private readonly object _lock = new();
    private DimmerSession? _session;

    public DimmerController(PairingStore store, Settings settings, string baseUrl, int port, string? recordPath = null)
    {
        _store = store;
        _settings = settings;
        _baseUrl = baseUrl;
        _port = port;
        _recordPath = recordPath;
    }

    public Pairing.Pairing? Pairing { get; private set; }

    /// <summary>The link for the phone (the QR code's content); null until the dimmer listens.</summary>
    public string? Url { get; private set; }

    public DimmerStatus Status { get; private set; } = DimmerStatus.Starting;

    /// <summary>The phone's browser, while it is connected.</summary>
    public string? PhoneDevice { get; private set; }

    /// <summary><see cref="Url"/>, <see cref="Status"/> or <see cref="PhoneDevice"/> changed (on a background thread).</summary>
    public event Action? Changed;

    /// <summary>The engine's state while the phone sends poses (on a background thread).</summary>
    public event Action<EngineSnapshot>? Snapshot;

    /// <summary>What the overlay shows: the engine's state while the phone sends poses, else the movie at full brightness.</summary>
    public EngineSnapshot Current => _session?.Current ?? EngineSnapshot.Empty;

    /// <summary>While paused, the movie stays bright and nobody's energy runs down; kept across new pairings.</summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            _paused = value;
            if (_session is { } session) session.Paused = value;
        }
    }

    private volatile bool _paused;

    /// <summary>Poses received from the phone in the current session.</summary>
    public int FramesReceived => _session?.FramesReceived ?? 0;

    public event Action<string>? Log;

    /// <summary>Resumes the saved pairing, or makes a new one if there is none (or <paramref name="newPairing"/>).</summary>
    public void Start(bool newPairing = false)
    {
        var (pairing, resumed, note) = _store.LoadOrCreate(newPairing);
        if (note is not null) Log?.Invoke(note);
        Log?.Invoke(resumed
            ? $"resuming the pairing from {_store.Path}"
            : $"new pairing, saved in {_store.Path}");
        Run(pairing);
    }

    /// <summary>Forgets the pairing and makes a new one: the old link stops working.</summary>
    public void NewPairing()
    {
        var (pairing, _, _) = _store.LoadOrCreate(forceNew: true);
        Log?.Invoke($"new pairing, saved in {_store.Path}; the old link no longer works");
        Run(pairing);
    }

    private void Run(Pairing.Pairing pairing)
    {
        DimmerSession session;
        DimmerSession? old;
        lock (_lock)
        {
            old = _session;
            session = new DimmerSession(pairing, _port, _settings, _recordPath) { Paused = _paused };
            _session = session;
            Pairing = pairing;
            Url = null;
            Status = DimmerStatus.Starting;
            PhoneDevice = null;
        }

        old?.Dispose();
        Changed?.Invoke();

        bool Current() => ReferenceEquals(_session, session);
        session.Log += text => Log?.Invoke(text);
        session.Listening += candidates =>
        {
            if (!Current()) return;
            if (candidates.Count == 0)
            {
                Url = null;
                Status = DimmerStatus.NoNetwork;
            }
            else
            {
                Url = PairingCode.Url(_baseUrl, pairing, candidates);
                Status = DimmerStatus.WaitingForPhone;
                Log?.Invoke($"waiting for the phone at {string.Join(", ", candidates)}");
            }

            PhoneDevice = null;
            Changed?.Invoke();
        };
        session.PhoneConnected += device =>
        {
            if (!Current()) return;
            Status = DimmerStatus.PhoneConnected;
            PhoneDevice = device;
            Log?.Invoke($"phone connected ({device})");
            Changed?.Invoke();
        };
        session.PhoneDisconnected += reason =>
        {
            if (Current()) Log?.Invoke($"phone gone: {reason}");
        };
        session.Snapshot += snapshot =>
        {
            if (Current()) Snapshot?.Invoke(snapshot);
        };
        session.Start();
    }

    public void Dispose()
    {
        DimmerSession? session;
        lock (_lock)
        {
            session = _session;
            _session = null;
        }

        session?.Dispose();
    }
}
