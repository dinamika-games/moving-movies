using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using MovingMovies.Core.Config;
using MovingMovies.Dimmer.Pairing;
using MovingMovies.Dimmer.WebRtc;

namespace MovingMovies.Dimmer.Tests;

/// <summary>
/// The dimmer against a phone made with libdatachannel, which does what the recorder does
/// (web/recorder, connection.js): it rebuilds the dimmer's offer from the URL fragment, answers
/// with the ICE credentials from it, checks the dimmer's certificate against the fingerprint,
/// and says hello with the token. Skipped if libdatachannel isn't built (see CONTRIBUTING.md).
/// </summary>
public class LoopbackTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Skips the test without libdatachannel, unless MOVING_MOVIES_REQUIRE_LIBDATACHANNEL is 1
    /// (as in CI, which builds it): then it fails, so that the tests can't pass by skipping.
    /// </summary>
    private static void RequireLibDataChannel()
    {
        if (NativeLibrary.TryLoad("datachannel", typeof(Rtc).Assembly, null, out _)) return;
        const string missing = "libdatachannel is not built (native/libdatachannel/build.sh)";
        if (Environment.GetEnvironmentVariable("MOVING_MOVIES_REQUIRE_LIBDATACHANNEL") == "1") Assert.Fail(missing);
        Assert.Skip(missing);
    }

    /// <summary>
    /// Takes the UDP port the way libjuice listens: on a dual-stack IPv6 socket, IPv4 only
    /// where there's no IPv6.
    /// </summary>
    /// <remarks>
    /// An IPv4 socket alone doesn't take the port on macOS: there, the dual-stack socket of
    /// libjuice still binds to [::] beside it. On Windows, a socket on the wildcard address
    /// doesn't take the port from one bound to a specific address, unless it is exclusive.
    /// </remarks>
    private static System.Net.Sockets.Socket TakeUdpPort(int port)
    {
        if (System.Net.Sockets.Socket.OSSupportsIPv6)
        {
            var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetworkV6, System.Net.Sockets.SocketType.Dgram, System.Net.Sockets.ProtocolType.Udp) { DualMode = true };
            try
            {
                if (OperatingSystem.IsWindows()) socket.ExclusiveAddressUse = true;
                socket.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.IPv6Any, port));
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        var v4 = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, System.Net.Sockets.ProtocolType.Udp);
        if (OperatingSystem.IsWindows()) v4.ExclusiveAddressUse = true;
        v4.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Any, port));
        return v4;
    }

    [Fact]
    public async Task Pairs_and_exchanges_poses_and_state()
    {
        RequireLibDataChannel();
        var pairing = Pairing.Pairing.Create();
        using var session = new DimmerSession(pairing, Random.Shared.Next(40000, 49000), new Settings());
        var listening = new TaskCompletionSource<IReadOnlyList<Candidate>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var connected = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Listening += c => listening.TrySetResult(c);
        session.PhoneConnected += d => connected.TrySetResult(d);
        session.Start();
        var candidates = await listening.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.SkipWhen(candidates.Count == 0, "no IPv4 address on a local network");

        using var phone = new TestPhone(PairingCode.Encode(pairing, candidates));
        await phone.Open.WaitAsync(Wait, TestContext.Current.CancellationToken);
        phone.Send(JsonSerializer.Serialize(new { type = "hello", token = pairing.TokenText, userAgent = "loopback" }));
        Assert.Equal("welcome", Type(await phone.Next("welcome")));
        Assert.Equal("loopback", await connected.Task.WaitAsync(Wait, TestContext.Current.CancellationToken));

        phone.Send("""{"type":"ping","n":3,"at":42}""");
        Assert.Equal(3, JsonDocument.Parse(await phone.Next("pong")).RootElement.GetProperty("n").GetInt32());

        for (int i = 0; i < 30; i++) phone.Send(ProtocolTests.PosesMessage(i / 15.0));
        string state = await phone.Next("state", s => JsonDocument.Parse(s).RootElement.GetProperty("people").GetArrayLength() > 0);
        Assert.Equal(1, JsonDocument.Parse(state).RootElement.GetProperty("people")[0].GetProperty("seat").GetInt32());
        Assert.True(session.FramesReceived >= 30);
    }

    [Fact]
    public async Task Drops_a_phone_with_the_wrong_token_and_listens_again()
    {
        RequireLibDataChannel();
        var pairing = Pairing.Pairing.Create();
        using var session = new DimmerSession(pairing, Random.Shared.Next(40000, 49000), new Settings());
        var listening = new BlockingCollection<IReadOnlyList<Candidate>>();
        session.Listening += c => listening.Add(c);
        session.Start();
        Assert.True(listening.TryTake(out var candidates, Wait));
        Assert.SkipWhen(candidates.Count == 0, "no IPv4 address on a local network");

        using (var intruder = new TestPhone(PairingCode.Encode(pairing, candidates)))
        {
            await intruder.Open.WaitAsync(Wait, TestContext.Current.CancellationToken);
            intruder.Send(JsonSerializer.Serialize(new { type = "hello", token = Pairing.Pairing.Create().TokenText }));
            await intruder.Closed.WaitAsync(Wait, TestContext.Current.CancellationToken);
        }

        // The same pairing works again right after.
        Assert.True(listening.TryTake(out candidates, Wait));
        using var phone = new TestPhone(PairingCode.Encode(pairing, candidates));
        await phone.Open.WaitAsync(Wait, TestContext.Current.CancellationToken);
        phone.Send(JsonSerializer.Serialize(new { type = "hello", token = pairing.TokenText }));
        Assert.Equal("welcome", Type(await phone.Next("welcome")));
    }

    [Fact]
    public async Task A_new_pairing_listens_on_the_same_port_and_the_old_link_stops_working()
    {
        RequireLibDataChannel();
        var dir = Path.Combine(Path.GetTempPath(), $"mm-pairing-{Guid.NewGuid():N}");
        try
        {
            using var store = PairingStore.Open(Path.Combine(dir, "dimmer-pairing.json"));
            using var controller = new DimmerController(store, new Settings(), "https://example.org/", Random.Shared.Next(40000, 49000));
            async Task<string> UrlAsync()
            {
                for (var deadline = DateTime.UtcNow + Wait; DateTime.UtcNow < deadline; await Task.Delay(50, TestContext.Current.CancellationToken))
                {
                    if (controller.Status == DimmerStatus.WaitingForPhone && controller.Url is { } url) return url;
                    Assert.NotEqual(DimmerStatus.NoNetwork, controller.Status);
                }

                throw new TimeoutException("the dimmer did not listen");
            }

            controller.Start();
            var oldUrl = await UrlAsync();
            var oldPairing = controller.Pairing!;
            controller.NewPairing();
            var newUrl = await UrlAsync();
            Assert.NotEqual(oldUrl, newUrl);

            // The phone with the old link no longer gets in.
            using (var stale = new TestPhone(oldUrl.Split('#')[1]))
            {
                await Assert.ThrowsAsync<TimeoutException>(() => stale.Open.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));
            }

            using var phone = new TestPhone(newUrl.Split('#')[1]);
            await phone.Open.WaitAsync(Wait, TestContext.Current.CancellationToken);
            phone.Send(JsonSerializer.Serialize(new { type = "hello", token = controller.Pairing!.TokenText }));
            Assert.Equal("welcome", Type(await phone.Next("welcome")));
            Assert.False(oldPairing.Accepts(controller.Pairing.TokenText));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Keeps_trying_while_the_port_is_taken()
    {
        RequireLibDataChannel();
        int port = Random.Shared.Next(40000, 49000);
        using var taken = TakeUdpPort(port);
        using var session = new DimmerSession(Pairing.Pairing.Create(), port, new Settings());
        var listening = new TaskCompletionSource<IReadOnlyList<Candidate>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var log = new ConcurrentQueue<string>();
        session.Log += log.Enqueue;
        session.Listening += c => listening.TrySetResult(c);
        session.Start();

        await Task.Delay(1000, TestContext.Current.CancellationToken);
        Assert.False(listening.Task.IsCompleted, "listened although the port was taken");
        Assert.Contains(log, line => line.Contains("could not listen"));

        taken.Dispose();
        var candidates = await listening.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.All(candidates, c => Assert.Equal(port, c.Port));
    }

    [Fact]
    public async Task Replays_a_recorded_session()
    {
        RequireLibDataChannel();
        var pairing = Pairing.Pairing.Create() with { Token = RecordedSessionTests.Token };
        using var session = new DimmerSession(pairing, Random.Shared.Next(40000, 49000), new Settings());
        var listening = new TaskCompletionSource<IReadOnlyList<Candidate>>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Listening += c => listening.TrySetResult(c);
        session.Start();
        var candidates = await listening.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.SkipWhen(candidates.Count == 0, "no IPv4 address on a local network");

        using var phone = new TestPhone(PairingCode.Encode(pairing, candidates));
        await phone.Open.WaitAsync(Wait, TestContext.Current.CancellationToken);
        var messages = RecordedSessionTests.Messages();
        phone.Send(messages[0]);
        Assert.Equal("welcome", Type(await phone.Next("welcome")));
        foreach (var message in messages.Skip(1)) phone.Send(message);

        await phone.Next("pong");
        string state = await phone.Next("state", s => JsonDocument.Parse(s).RootElement.GetProperty("people").GetArrayLength() > 0);
        var person = JsonDocument.Parse(state).RootElement.GetProperty("people")[0];
        Assert.Equal(1, person.GetProperty("seat").GetInt32());
        Assert.Equal(51, person.GetProperty("k").GetArrayLength());
        // NOTE: The state can come back before the last poses are in (the machine may be busy,
        // e.g. with other tests); the channel is reliable, so they all arrive.
        int sent = messages.Count(m => m.Contains("\"type\":\"poses\""));
        var deadline = DateTime.UtcNow + Wait;
        while (session.FramesReceived < sent && DateTime.UtcNow < deadline)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(sent, session.FramesReceived);
    }

    private static string? Type(string message) => JsonDocument.Parse(message).RootElement.GetProperty("type").GetString();

    /// <summary>The phone's side of the pairing, as the recorder does it.</summary>
    private sealed unsafe class TestPhone : IDisposable
    {
        private readonly int _pc;
        private readonly int _dc;
        private readonly GCHandle _self;
        private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly BlockingCollection<string> _messages = new();

        public Task Open => _open.Task;
        public Task Closed => _closed.Task;

        public TestPhone(string fragment)
        {
            var p = PairingCode.Decode(fragment);
            _self = GCHandle.Alloc(this);
            var config = new Rtc.Configuration { DisableAutoNegotiation = 1 };
            _pc = Rtc.Check(Rtc.CreatePeerConnection(&config), "phone peer connection");
            Rtc.SetUserPointer(_pc, GCHandle.ToIntPtr(_self));
            var init = new Rtc.DataChannelInit { Negotiated = 1, ManualStream = 1, Stream = 0 };
            _dc = Rtc.Check(Rtc.CreateDataChannelEx(_pc, PhoneConnection.ChannelLabel, &init), "phone data channel");
            Rtc.SetUserPointer(_dc, GCHandle.ToIntPtr(_self));
            Rtc.SetOpenCallback(_dc, &OnOpen);
            Rtc.SetClosedCallback(_dc, &OnClosed);
            Rtc.SetMessageCallback(_dc, &OnMessage);

            // The dimmer's offer, rebuilt from the fragment (as pairing.js, offerSdp, does).
            var offer = new StringBuilder();
            offer.Append("v=0\r\no=- 1 1 IN IP4 0.0.0.0\r\ns=-\r\nt=0 0\r\na=group:BUNDLE 0\r\n");
            offer.Append("m=application 9 UDP/DTLS/SCTP webrtc-datachannel\r\nc=IN IP4 0.0.0.0\r\na=mid:0\r\n");
            offer.Append($"a=ice-ufrag:{p.DimmerUfrag}\r\na=ice-pwd:{p.DimmerPwd}\r\n");
            offer.Append($"a=fingerprint:sha-256 {string.Join(':', p.Fingerprint.Select(b => b.ToString("X2")))}\r\n");
            offer.Append("a=setup:actpass\r\na=sctp-port:5000\r\na=max-message-size:262144\r\n");
            for (int i = 0; i < p.Candidates.Count; i++)
                offer.Append($"a=candidate:{i + 1} 1 UDP {2122260223 - i} {p.Candidates[i].Address} {p.Candidates[i].Port} typ host\r\n");
            offer.Append("a=end-of-candidates\r\n");
            Rtc.Check(Rtc.SetRemoteDescription(_pc, offer.ToString(), "offer"), "phone: the dimmer's offer");

            var ufrag = Marshal.StringToCoTaskMemUTF8(p.PhoneUfrag);
            var pwd = Marshal.StringToCoTaskMemUTF8(p.PhonePwd);
            try
            {
                var credentials = new Rtc.LocalDescriptionInit { IceUfrag = (byte*)ufrag, IcePwd = (byte*)pwd };
                Rtc.Check(Rtc.SetLocalDescriptionEx(_pc, "answer", &credentials), "phone: the answer");
            }
            finally
            {
                Marshal.FreeCoTaskMem(pwd);
                Marshal.FreeCoTaskMem(ufrag);
            }
        }

        public void Send(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text + "\0");
            fixed (byte* b = bytes) Rtc.Check(Rtc.SendMessage(_dc, b, -1), "phone: sending");
        }

        /// <summary>The next message of the given type (and condition), skipping others.</summary>
        public Task<string> Next(string type, Func<string, bool>? condition = null) => Task.Run(() =>
        {
            var deadline = DateTime.UtcNow + Wait;
            while (_messages.TryTake(out var m, deadline - DateTime.UtcNow > TimeSpan.Zero ? deadline - DateTime.UtcNow : TimeSpan.Zero))
            {
                if (Type(m) == type && (condition is null || condition(m))) return m;
            }

            throw new TimeoutException($"no '{type}' message from the dimmer");
        });

        public void Dispose()
        {
            Rtc.DeleteDataChannel(_dc);
            Rtc.DeletePeerConnection(_pc);
            _self.Free();
        }

        private static TestPhone Of(nint ptr) => (TestPhone)GCHandle.FromIntPtr(ptr).Target!;

        [UnmanagedCallersOnly]
        private static void OnOpen(int dc, nint ptr) => Of(ptr)._open.TrySetResult();

        [UnmanagedCallersOnly]
        private static void OnClosed(int dc, nint ptr) => Of(ptr)._closed.TrySetResult();

        [UnmanagedCallersOnly]
        private static void OnMessage(int dc, byte* data, int size, nint ptr)
        {
            if (size < 0) Of(ptr)._messages.Add(Encoding.UTF8.GetString(data, -size - 1));
        }
    }
}
