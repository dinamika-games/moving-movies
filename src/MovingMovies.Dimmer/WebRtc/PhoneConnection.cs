using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using MovingMovies.Dimmer.Pairing;

namespace MovingMovies.Dimmer.WebRtc;

/// <summary>
/// One WebRTC connection to the phone, made from a <see cref="Pairing.Pairing"/> without any
/// signaling server.
/// </summary>
/// <remarks>
/// <para>The dimmer makes an offer with the pairing's ICE credentials and certificate, and builds
/// the phone's answer itself (<see cref="Sdp.SyntheticAnswer"/>): the phone puts the credentials
/// from the pairing into its answer and never sends it anywhere. The dimmer learns the phone's
/// address from its first ICE check (a peer-reflexive candidate), and accepts any DTLS
/// certificate from the phone; the phone checks ours against the fingerprint from the URL.</para>
/// <para>The data channel is negotiated with a fixed id on both sides, so neither side has to
/// announce it. The phone's first message must be the hello with the pairing's token.</para>
/// <para>Events are raised on libdatachannel's threads. A connection is used once: when it
/// closes, make a new one.</para>
/// </remarks>
public sealed unsafe class PhoneConnection : IDisposable
{
    public const string ChannelLabel = "moving-movies";

    private readonly Pairing.Pairing _pairing;
    private readonly int _pc;
    private readonly int _dc;
    private GCHandle _self;
    private int _closed;

    /// <summary>The offer is ready; the phone can reach the dimmer at these addresses.</summary>
    public event Action<IReadOnlyList<Candidate>>? Listening;

    /// <summary>A phone reached the dimmer over ICE (it has the pairing, but hasn't said hello yet).</summary>
    public event Action? PhoneReached;

    /// <summary>The data channel is open; the remote address is the phone's.</summary>
    public event Action<string?>? ChannelOpen;

    /// <summary>A text message from the phone.</summary>
    public event Action<string>? Message;

    /// <summary>The connection is over (the reason is for the log). Raised once.</summary>
    public event Action<string>? Closed;

    /// <summary>For the log.</summary>
    public event Action<string>? Log;

    public PhoneConnection(Pairing.Pairing pairing, int port)
    {
        _pairing = pairing;
        _self = GCHandle.Alloc(this);
        var cert = Marshal.StringToCoTaskMemUTF8(pairing.CertificatePem);
        var key = Marshal.StringToCoTaskMemUTF8(pairing.KeyPem);
        try
        {
            var config = new Rtc.Configuration
            {
                CertificatePemFile = (byte*)cert,
                KeyPemFile = (byte*)key,
                PortRangeBegin = (ushort)port,
                PortRangeEnd = (ushort)port,
                DisableAutoNegotiation = 1,
                DisableFingerprintVerification = 1,
            };
            _pc = Rtc.Check(Rtc.CreatePeerConnection(&config), "creating the peer connection");
        }
        finally
        {
            Marshal.ZeroFreeCoTaskMemUTF8(key);
            Marshal.FreeCoTaskMem(cert);
        }

        var self = GCHandle.ToIntPtr(_self);
        Rtc.SetUserPointer(_pc, self);
        Rtc.SetStateChangeCallback(_pc, &OnStateChange);
        Rtc.SetIceStateChangeCallback(_pc, &OnIceStateChange);
        Rtc.SetGatheringStateChangeCallback(_pc, &OnGatheringStateChange);

        var init = new Rtc.DataChannelInit { Negotiated = 1, ManualStream = 1, Stream = 0 };
        _dc = Rtc.Check(Rtc.CreateDataChannelEx(_pc, ChannelLabel, &init), "creating the data channel");
        Rtc.SetUserPointer(_dc, self);
        Rtc.SetOpenCallback(_dc, &OnOpen);
        Rtc.SetClosedCallback(_dc, &OnChannelClosed);
        Rtc.SetMessageCallback(_dc, &OnMessage);
    }

    /// <summary>Makes the offer; <see cref="Listening"/> follows once the candidates are gathered.</summary>
    public void Start()
    {
        var ufrag = Marshal.StringToCoTaskMemUTF8(_pairing.DimmerUfrag);
        var pwd = Marshal.StringToCoTaskMemUTF8(_pairing.DimmerPwd);
        try
        {
            var init = new Rtc.LocalDescriptionInit { IceUfrag = (byte*)ufrag, IcePwd = (byte*)pwd };
            Rtc.Check(Rtc.SetLocalDescriptionEx(_pc, "offer", &init), "making the offer");
        }
        finally
        {
            Marshal.FreeCoTaskMem(pwd);
            Marshal.FreeCoTaskMem(ufrag);
        }
    }

    /// <summary>Sends a text message; false if the channel isn't open.</summary>
    public bool Send(string text)
    {
        if (Volatile.Read(ref _closed) != 0) return false;
        var bytes = Encoding.UTF8.GetBytes(text + "\0");
        fixed (byte* p = bytes)
        {
            return Rtc.SendMessage(_dc, p, -1) >= 0;
        }
    }

    /// <summary>The phone's address once connected, e.g. "192.168.1.23:54321".</summary>
    public string? RemoteAddress =>
        Rtc.GetString((buffer, size) => Rtc.GetSelectedCandidatePair(_pc, null, 0, (byte*)buffer, size), 512) is { } c
            ? CandidateAddress(c)
            : null;

    /// <summary>Ends the connection (raises <see cref="Closed"/> if it hadn't closed yet).</summary>
    public void Close(string reason) => RaiseClosed(reason);

    public void Dispose()
    {
        RaiseClosed("disposed");
        // NOTE: Deleting waits for libdatachannel's threads, which may be running one of our
        // callbacks; so never dispose from within a callback (Closed handlers included).
        Rtc.DeleteDataChannel(_dc);
        Rtc.DeletePeerConnection(_pc);
        if (_self.IsAllocated) _self.Free();
    }

    private void RaiseClosed(string reason)
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        Rtc.ClosePeerConnection(_pc);
        Closed?.Invoke(reason);
    }

    // "a=candidate:1 1 UDP 2122317823 192.168.1.23 54321 typ prflx" → "192.168.1.23:54321"
    private static string CandidateAddress(string candidate)
    {
        var parts = candidate.Split(' ');
        return parts.Length > 5 ? $"{parts[4]}:{parts[5]}" : candidate;
    }

    private static void Dispatch(nint ptr, Action<PhoneConnection> action, [CallerMemberName] string? what = null)
    {
        if (ptr == 0) return;
        PhoneConnection? self = null;
        try
        {
            self = (PhoneConnection?)GCHandle.FromIntPtr(ptr).Target;
            if (self is not null) action(self);
        }
        catch (Exception e)
        {
            // NOTE: An exception must not escape into native code: that would end the process.
            self?.Log?.Invoke($"{what}: {e}");
        }
    }

    [UnmanagedCallersOnly]
    private static void OnStateChange(int pc, Rtc.State state, nint ptr) => Dispatch(ptr, self =>
    {
        self.Log?.Invoke($"connection: {state}");
        if (state is Rtc.State.Failed or Rtc.State.Closed or Rtc.State.Disconnected)
            self.RaiseClosed($"connection {state.ToString().ToLowerInvariant()}");
    });

    [UnmanagedCallersOnly]
    private static void OnIceStateChange(int pc, Rtc.IceState state, nint ptr) => Dispatch(ptr, self =>
    {
        self.Log?.Invoke($"ice: {state}");
        if (state == Rtc.IceState.Connected) self.PhoneReached?.Invoke();
    });

    [UnmanagedCallersOnly]
    private static void OnGatheringStateChange(int pc, Rtc.GatheringState state, nint ptr) => Dispatch(ptr, self =>
    {
        if (state != Rtc.GatheringState.Complete) return;
        var offer = Rtc.GetString((buffer, size) => Rtc.GetLocalDescription(pc, (byte*)buffer, size))
            ?? throw new InvalidOperationException("The offer is missing.");
        Rtc.Check(
            Rtc.SetRemoteDescription(pc, Sdp.SyntheticAnswer(Sdp.Mid(offer), self._pairing.PhoneUfrag, self._pairing.PhonePwd), "answer"),
            "setting the phone's answer");
        self.Listening?.Invoke(Sdp.HostCandidates(offer));
    });

    [UnmanagedCallersOnly]
    private static void OnOpen(int dc, nint ptr) => Dispatch(ptr, self => self.ChannelOpen?.Invoke(self.RemoteAddress));

    [UnmanagedCallersOnly]
    private static void OnChannelClosed(int dc, nint ptr) => Dispatch(ptr, self => self.RaiseClosed("channel closed"));

    [UnmanagedCallersOnly]
    private static void OnMessage(int dc, byte* data, int size, nint ptr) => Dispatch(ptr, self =>
    {
        // NOTE: A negative size marks a text message of -size bytes, NUL included.
        if (size >= 0)
        {
            self.Log?.Invoke($"dropped a binary message ({size} bytes)");
            return;
        }

        self.Message?.Invoke(Encoding.UTF8.GetString(data, -size - 1));
    });
}
