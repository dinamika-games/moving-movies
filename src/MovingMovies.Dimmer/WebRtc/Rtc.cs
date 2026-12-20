using System.Runtime.InteropServices;

namespace MovingMovies.Dimmer.WebRtc;

/// <summary>
/// The parts of libdatachannel's C API (<c>third-party/libdatachannel/include/rtc/rtc.h</c>,
/// v0.25) that the dimmer uses. The structs are passed to the library as they are, so they must
/// match rtc.h field by field; check them when updating the submodule.
/// </summary>
/// <remarks>
/// The callbacks run on libdatachannel's own threads. They must not throw, and must not delete
/// the peer connection or channel that called them.
/// </remarks>
internal static unsafe partial class Rtc
{
    private const string Lib = "datachannel";

    public const int ErrSuccess = 0;

    public enum State
    {
        New = 0,
        Connecting = 1,
        Connected = 2,
        Disconnected = 3,
        Failed = 4,
        Closed = 5,
    }

    public enum IceState
    {
        New = 0,
        Checking = 1,
        Connected = 2,
        Completed = 3,
        Failed = 4,
        Disconnected = 5,
        Closed = 6,
    }

    public enum GatheringState
    {
        New = 0,
        InProgress = 1,
        Complete = 2,
    }

    public enum LogLevel
    {
        None = 0,
        Fatal = 1,
        Error = 2,
        Warning = 3,
        Info = 4,
        Debug = 5,
        Verbose = 6,
    }

    /// <summary>rtcConfiguration. C's bool is one byte.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Configuration
    {
        public byte** IceServers;
        public int IceServersCount;
        public byte* ProxyServer;
        public byte* BindAddress;
        public int CertificateType;
        /// <summary>A path, or the PEM text itself (libdatachannel looks for "-----BEGIN CERTIFICATE-----").</summary>
        public byte* CertificatePemFile;
        public byte* KeyPemFile;
        public byte* KeyPemPass;
        public int IceTransportPolicy;
        public byte EnableIceTcp;
        public byte EnableIceUdpMux;
        public byte DisableAutoNegotiation;
        public byte ForceMediaTransport;
        public ushort PortRangeBegin;
        public ushort PortRangeEnd;
        public int Mtu;
        public int MaxMessageSize;
        public byte DisableFingerprintVerification;
    }

    /// <summary>rtcLocalDescriptionInit.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct LocalDescriptionInit
    {
        public byte* IceUfrag;
        public byte* IcePwd;
    }

    /// <summary>rtcReliability.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Reliability
    {
        public byte Unordered;
        public byte Unreliable;
        public uint MaxPacketLifeTime;
        public uint MaxRetransmits;
    }

    /// <summary>rtcDataChannelInit.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DataChannelInit
    {
        public Reliability Reliability;
        public byte* Protocol;
        public byte Negotiated;
        public byte ManualStream;
        public ushort Stream;
    }

    [LibraryImport(Lib, EntryPoint = "rtcInitLogger")]
    public static partial void InitLogger(LogLevel level, delegate* unmanaged<LogLevel, byte*, void> callback);

    [LibraryImport(Lib, EntryPoint = "rtcSetUserPointer")]
    public static partial void SetUserPointer(int id, nint ptr);

    [LibraryImport(Lib, EntryPoint = "rtcCreatePeerConnection")]
    public static partial int CreatePeerConnection(Configuration* config);

    [LibraryImport(Lib, EntryPoint = "rtcClosePeerConnection")]
    public static partial int ClosePeerConnection(int pc);

    [LibraryImport(Lib, EntryPoint = "rtcDeletePeerConnection")]
    public static partial int DeletePeerConnection(int pc);

    [LibraryImport(Lib, EntryPoint = "rtcSetStateChangeCallback")]
    public static partial int SetStateChangeCallback(int pc, delegate* unmanaged<int, State, nint, void> callback);

    [LibraryImport(Lib, EntryPoint = "rtcSetIceStateChangeCallback")]
    public static partial int SetIceStateChangeCallback(int pc, delegate* unmanaged<int, IceState, nint, void> callback);

    [LibraryImport(Lib, EntryPoint = "rtcSetGatheringStateChangeCallback")]
    public static partial int SetGatheringStateChangeCallback(int pc, delegate* unmanaged<int, GatheringState, nint, void> callback);

    [LibraryImport(Lib, EntryPoint = "rtcSetLocalDescriptionEx", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetLocalDescriptionEx(int pc, string type, LocalDescriptionInit* init);

    [LibraryImport(Lib, EntryPoint = "rtcSetRemoteDescription", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetRemoteDescription(int pc, string sdp, string type);

    [LibraryImport(Lib, EntryPoint = "rtcGetLocalDescription")]
    public static partial int GetLocalDescription(int pc, byte* buffer, int size);

    [LibraryImport(Lib, EntryPoint = "rtcGetSelectedCandidatePair")]
    public static partial int GetSelectedCandidatePair(int pc, byte* local, int localSize, byte* remote, int remoteSize);

    [LibraryImport(Lib, EntryPoint = "rtcCreateDataChannelEx", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int CreateDataChannelEx(int pc, string label, DataChannelInit* init);

    [LibraryImport(Lib, EntryPoint = "rtcSetOpenCallback")]
    public static partial int SetOpenCallback(int id, delegate* unmanaged<int, nint, void> callback);

    [LibraryImport(Lib, EntryPoint = "rtcSetClosedCallback")]
    public static partial int SetClosedCallback(int id, delegate* unmanaged<int, nint, void> callback);

    [LibraryImport(Lib, EntryPoint = "rtcSetMessageCallback")]
    public static partial int SetMessageCallback(int id, delegate* unmanaged<int, byte*, int, nint, void> callback);

    /// <summary>A negative size sends <paramref name="data"/> as a NUL-terminated text message.</summary>
    [LibraryImport(Lib, EntryPoint = "rtcSendMessage")]
    public static partial int SendMessage(int id, byte* data, int size);

    [LibraryImport(Lib, EntryPoint = "rtcDeleteDataChannel")]
    public static partial int DeleteDataChannel(int dc);

    /// <summary>Calls a function that fills a buffer with a NUL-terminated string.</summary>
    public static string? GetString(Func<nint, int, int> get, int size = 16384)
    {
        var buffer = new byte[size];
        fixed (byte* p = buffer)
        {
            int n = get((nint)p, size);
            if (n < 0) return null;
            return Marshal.PtrToStringUTF8((nint)p);
        }
    }

    /// <summary>Throws when a call returned an error code.</summary>
    public static int Check(int result, string what) =>
        result < 0 ? throw new InvalidOperationException($"libdatachannel: {what} failed ({result}).") : result;
}
