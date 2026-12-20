using System.Net;
using System.Text.RegularExpressions;
using MovingMovies.Dimmer.Pairing;

namespace MovingMovies.Dimmer.WebRtc;

/// <summary>The bits of SDP the dimmer reads from its offer, and the phone's answer it makes up.</summary>
public static partial class Sdp
{
    /// <summary>The mid of the data channel's media section ("0" if the offer names none).</summary>
    public static string Mid(string sdp) => MidLine().Match(sdp) is { Success: true } m ? m.Groups[1].Value : "0";

    /// <summary>The IPv4 host candidates of an SDP, without loopback.</summary>
    public static IReadOnlyList<Candidate> HostCandidates(string sdp)
    {
        var candidates = new List<Candidate>();
        foreach (Match m in CandidateLine().Matches(sdp))
        {
            var address = IPAddress.Parse(m.Groups[1].Value);
            if (IPAddress.IsLoopback(address)) continue;
            var candidate = new Candidate(address, int.Parse(m.Groups[2].Value));
            if (!candidates.Contains(candidate)) candidates.Add(candidate);
        }

        return candidates;
    }

    /// <summary>
    /// The phone's answer, as the dimmer expects it. Only the ICE credentials matter, which the
    /// phone puts into its real answer; the fingerprint is a placeholder, as the dimmer doesn't
    /// check the phone's certificate (the token authenticates the phone).
    /// </summary>
    public static string SyntheticAnswer(string mid, string phoneUfrag, string phonePwd) =>
        string.Join("\r\n",
            "v=0",
            "o=- 1 1 IN IP4 0.0.0.0",
            "s=-",
            "t=0 0",
            $"a=group:BUNDLE {mid}",
            "m=application 9 UDP/DTLS/SCTP webrtc-datachannel",
            "c=IN IP4 0.0.0.0",
            $"a=mid:{mid}",
            $"a=ice-ufrag:{phoneUfrag}",
            $"a=ice-pwd:{phonePwd}",
            $"a=fingerprint:sha-256 {string.Join(':', Enumerable.Repeat("00", 32))}",
            "a=setup:active",
            "a=sctp-port:5000",
            "a=max-message-size:262144",
            "");

    [GeneratedRegex(@"^a=mid:(\S+)", RegexOptions.Multiline)]
    private static partial Regex MidLine();

    // a=candidate:<foundation> <component> <transport> <priority> <address> <port> typ <type>
    [GeneratedRegex(@"^a=candidate:\S+ 1 UDP \d+ (\d+\.\d+\.\d+\.\d+) (\d+) typ host", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex CandidateLine();
}
