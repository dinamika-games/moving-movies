using System.Diagnostics;
using System.Text.Json;
using MovingMovies.Core.Tracking;
using MovingMovies.Core.Config;
using MovingMovies.Core.Engine;
using MovingMovies.Dimmer.Pairing;
using MovingMovies.Dimmer.Protocol;
using MovingMovies.Dimmer.WebRtc;

namespace MovingMovies.Dimmer;

/// <summary>
/// Waits for the paired phone, takes its poses into the <see cref="MotionEngine"/>, and sends
/// the state back. When the phone goes away, it listens again with the same pairing, so the
/// phone can come back with the same URL.
/// </summary>
/// <remarks>
/// Without poses from the phone, the movie is not dimmed: a missing phone must not punish
/// anybody. Events are raised on background threads.
/// </remarks>
public sealed class DimmerSession : IDisposable
{
    /// <summary>The phone pings every second; after this much silence it's gone (closed tab, locked screen, out of Wi-Fi).</summary>
    public static readonly TimeSpan SilenceTimeout = TimeSpan.FromSeconds(5);

    /// <summary>A phone that reaches us over ICE but doesn't say hello in time is dropped, so that it can't block the dimmer.</summary>
    public static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Without poses for this long (the phone still loads its models, or its camera stopped), the engine starts over.</summary>
    public static readonly TimeSpan PosesTimeout = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(33);

    /// <summary>Every how many ticks the phone gets the state (about 15 times a second).</summary>
    private const int StateEveryTicks = 2;

    private static readonly IReadOnlyList<(Slice Slice, double Brightness)> FullBrightness = [(new Slice(0, 0, 1), 1.0)];

    private readonly Pairing.Pairing _pairing;
    private readonly int _port;
    private readonly Settings _settings;
    private readonly string? _recordPath;
    private readonly object _lock = new();
    private readonly Timer _ticker;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private PhoneConnection? _connection;
    private bool _authenticated;
    private TimeSpan _lastHeard;
    private TimeSpan? _reachedAt;
    private TimeSpan? _lastPoses;
    private TimeSpan _lastTick;
    private MotionEngine? _engine;
    private string? _frameSize;
    private long _ticks;
    private int _framesReceived;
    private bool _disposed;

    public DimmerSession(Pairing.Pairing pairing, int port, Settings settings, string? recordPath = null)
    {
        _pairing = pairing;
        _port = port;
        _settings = settings;
        _recordPath = recordPath;
        _ticker = new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>The dimmer listens; the phone can connect with this URL's fragment.</summary>
    public event Action<IReadOnlyList<Candidate>>? Listening;

    /// <summary>The phone said hello with the right token (its user agent).</summary>
    public event Action<string>? PhoneConnected;

    /// <summary>The phone went away (the reason, for the log).</summary>
    public event Action<string>? PhoneDisconnected;

    /// <summary>The brightness of the movie screen's slices, about 30 times a second.</summary>
    public event Action<IReadOnlyList<(Slice Slice, double Brightness)>>? Brightness;

    /// <summary>The engine's state after a tick, while the phone sends poses.</summary>
    public event Action<EngineSnapshot>? Snapshot;

    public event Action<string>? Log;

    /// <summary>
    /// The engine's state of the last tick while the phone sends poses; null while the movie
    /// isn't dimmed (no phone, or no poses from it).
    /// </summary>
    public EngineSnapshot? Current => Volatile.Read(ref _current);

    private EngineSnapshot? _current;

    /// <summary>While paused, the movie stays bright and nobody's energy runs down (or fills up).</summary>
    public bool Paused
    {
        get => Volatile.Read(ref _paused);
        set => Volatile.Write(ref _paused, value);
    }

    private bool _paused;

    /// <summary>Poses received from the phone since the start.</summary>
    public int FramesReceived => Volatile.Read(ref _framesReceived);

    /// <summary>
    /// Starts listening. Throws if libdatachannel is missing; if the port is still taken (e.g.
    /// by the connection of the previous pairing, which libdatachannel frees in the
    /// background), it keeps trying.
    /// </summary>
    public void Start()
    {
        _ticker.Change(TickInterval, TickInterval);
        try
        {
            Listen();
        }
        catch (InvalidOperationException e)
        {
            Log?.Invoke($"could not listen yet ({e.Message}); trying again");
            _ = ListenUntilItWorksAsync(RetryDelay);
        }
    }

    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(2);

    /// <summary>Listens again after <paramref name="delay"/>, and keeps trying until it works or the session ends.</summary>
    private async Task ListenUntilItWorksAsync(TimeSpan delay)
    {
        while (true)
        {
            await Task.Delay(delay);
            try
            {
                Listen();
                return;
            }
            catch (Exception e)
            {
                // NOTE: Nobody waits for this task: an escaping exception would leave the dimmer deaf.
                Log?.Invoke($"could not listen ({e.Message}); trying again");
                delay = TimeSpan.FromTicks(Math.Min(MaxRetryDelay.Ticks, Math.Max(RetryDelay.Ticks, delay.Ticks * 2)));
            }
        }
    }

    /// <summary>A new connection that listens for the phone. Throws if libdatachannel refuses.</summary>
    private void Listen()
    {
        PhoneConnection connection;
        lock (_lock)
        {
            if (_disposed) return;
            _authenticated = false;
            _reachedAt = null;
            _engine = null;
            _frameSize = null;
            _lastPoses = null;
            connection = new PhoneConnection(_pairing, _port);
            _connection = connection;
        }

        connection.Log += text => Log?.Invoke($"[webrtc] {text}");
        connection.Listening += candidates => Listening?.Invoke(candidates);
        connection.PhoneReached += () =>
        {
            lock (_lock) _reachedAt ??= _clock.Elapsed;
        };
        connection.ChannelOpen += address =>
        {
            Log?.Invoke($"channel open, phone at {address ?? "?"}");
            lock (_lock) _lastHeard = _clock.Elapsed;
        };
        connection.Message += text => OnMessage(connection, text);
        connection.Closed += reason => OnClosed(connection, reason);
        try
        {
            connection.Start();
        }
        catch
        {
            lock (_lock)
            {
                if (_connection == connection) _connection = null;
            }

            connection.Dispose();
            throw;
        }
    }

    private void OnClosed(PhoneConnection connection, string reason)
    {
        bool wasPhone;
        lock (_lock)
        {
            if (_connection != connection) return;
            wasPhone = _authenticated;
            _connection = null;
            _authenticated = false;
            _engine = null;
        }

        Log?.Invoke($"{reason}; listening again");
        if (wasPhone) PhoneDisconnected?.Invoke(reason);
        Brightness?.Invoke(FullBrightness);
        // NOTE: Not from within libdatachannel's callback, which deleting the connection would wait for.
        _ = Task.Run(() =>
        {
            connection.Dispose();
            return ListenUntilItWorksAsync(TimeSpan.FromMilliseconds(500));
        });
    }

    private void OnMessage(PhoneConnection connection, string text)
    {
        var message = Messages.Parse(text);
        bool authenticated;
        lock (_lock)
        {
            if (_connection != connection) return;
            _lastHeard = _clock.Elapsed;
            authenticated = _authenticated;
        }

        if (!authenticated)
        {
            if (message.Type == "hello" && _pairing.Accepts(message.GetString("token")))
            {
                lock (_lock) _authenticated = true;
                connection.Send(Messages.Welcome());
                PhoneConnected?.Invoke(message.GetString("userAgent") ?? "unknown device");
            }
            else
            {
                connection.Close("the first message was not a valid hello");
            }

            return;
        }

        switch (message.Type)
        {
            case "poses":
                OnPoses(message.Root);
                break;
            case "ping":
                connection.Send(Messages.Pong(message.Root));
                break;
            case "log" when message.GetString("text") is { } line:
                Log?.Invoke($"[phone] {line[..Math.Min(line.Length, 500)]}");
                break;
            default:
                Log?.Invoke($"unknown message: {text[..Math.Min(text.Length, 200)]}");
                break;
        }
    }

    private void OnPoses(JsonElement root)
    {
        Messages.PosesFrame frame;
        try
        {
            frame = Messages.DecodePoses(root);
        }
        catch (FormatException e)
        {
            Log?.Invoke($"dropped a message: {e.Message}");
            return;
        }

        if (frame.Info is { } info) Log?.Invoke($"[phone] {info.GetRawText()}");
        if (_recordPath is not null) Record(frame);
        Interlocked.Increment(ref _framesReceived);

        lock (_lock)
        {
            _lastPoses = _clock.Elapsed;
            // NOTE: The phone turned: the seats and the tracks no longer fit the picture.
            var size = $"{frame.Width}×{frame.Height}";
            if (_engine is not null && _frameSize is not null && size != _frameSize)
            {
                Log?.Invoke($"the phone turned ({_frameSize} → {size}); starting over");
                _engine = null;
            }

            _frameSize = size;
            _engine ??= new MotionEngine(_settings);
            _engine.OnPoses(frame.Poses, frame.Width, frame.Height, frame.Time);
        }
    }

    /// <summary>Appends the frame in the format of the spike's parity scenes, to replay a session.</summary>
    private void Record(Messages.PosesFrame frame)
    {
        var line = JsonSerializer.Serialize(new
        {
            t = frame.Time,
            w = frame.Width,
            h = frame.Height,
            poses = frame.Poses.Select(p => new
            {
                box = new { x0 = p.Box.X0, y0 = p.Box.Y0, x1 = p.Box.X1, y1 = p.Box.Y1 },
                score = p.Score,
                kp = p.Keypoints.Select(k => new { x = k.X, y = k.Y, s = k.Score }),
            }),
        });
        lock (_recordPath!) File.AppendAllText(_recordPath, line + "\n");
    }

    private void Tick()
    {
        PhoneConnection? connection;
        EngineSnapshot? snapshot = null;
        string? drop = null;
        lock (_lock)
        {
            var now = _clock.Elapsed;
            double dt = Math.Min(0.5, (now - _lastTick).TotalSeconds);
            _lastTick = now;
            connection = _connection;
            if (connection is null)
            {
                Volatile.Write(ref _current, null);
                return;
            }

            if (_authenticated && now - _lastHeard > SilenceTimeout) drop = "the phone went silent";
            else if (!_authenticated && _reachedAt is { } reached && now - reached > HandshakeTimeout) drop = "the phone did not say hello in time";
            else if (_authenticated)
            {
                if (_lastPoses is not { } lastPoses || now - lastPoses > PosesTimeout)
                {
                    if (_engine is not null) Log?.Invoke("no poses from the phone; not dimming until they come back");
                    _engine = null;
                }
                else if (_engine is not null)
                {
                    _engine.Paused = Paused;
                    snapshot = _engine.Tick(dt);
                }
            }
        }

        Volatile.Write(ref _current, drop is null ? snapshot : null);
        if (drop is not null)
        {
            connection.Close(drop);
            return;
        }

        if (snapshot is null)
        {
            Brightness?.Invoke(FullBrightness);
            return;
        }

        Brightness?.Invoke(snapshot.Slices);
        Snapshot?.Invoke(snapshot);
        if (Interlocked.Increment(ref _ticks) % StateEveryTicks == 0) connection.Send(Messages.EncodeState(snapshot));
    }

    public void Dispose()
    {
        PhoneConnection? connection;
        lock (_lock)
        {
            _disposed = true;
            connection = _connection;
            _connection = null;
        }

        _ticker.Dispose();
        connection?.Dispose();
    }
}
