using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MovingMovies.Dimmer.Pairing;

/// <summary>
/// The pairing as it travels in the fragment of the recorder's URL (after the "#"). Browsers
/// never send the fragment to the server, so the static page host never sees the secrets.
/// </summary>
/// <remarks>
/// The format is binary, encoded in base64url, so that the QR code stays small enough to scan
/// from the sofa. The recorder (web/recorder, pairing.js) decodes it; keep the two in sync.
/// <code>
///   version         1 byte  (currently 1)
///   token          16 bytes the phone sends this as its first message to authenticate
///   dimmer ufrag    1 byte length + ASCII
///   dimmer pwd      1 byte length + ASCII
///   phone ufrag     1 byte length + ASCII  (the phone puts these into its own answer,
///   phone pwd       1 byte length + ASCII   so that the dimmer knows them in advance)
///   fingerprint    32 bytes SHA-256 of the dimmer's DTLS certificate
///   candidates      1 byte count, then per candidate 4 bytes IPv4 + 2 bytes port (big endian)
/// </code>
/// </remarks>
public static class PairingCode
{
    /// <summary>
    /// The version of the protocol between the dimmer and the recorder (PROTOCOL_VERSION in
    /// web/recorder/protocol.js): the pairing code's first byte, and the recorder's version the
    /// QR code points to (<see cref="DefaultBaseUrl"/>).
    /// </summary>
    public const byte Version = 1;

    /// <summary>
    /// The recorder of this version on GitHub Pages (deployed by .github/workflows/pages.yaml).
    /// </summary>
    public static readonly string DefaultBaseUrl = $"https://dinamika-games.github.io/moving-movies/recorder/v{Version}/";

    public static string Encode(Pairing pairing, IReadOnlyList<Candidate> candidates) =>
        Encode(pairing.Token, pairing.DimmerUfrag, pairing.DimmerPwd, pairing.PhoneUfrag, pairing.PhonePwd, pairing.Fingerprint, candidates);

    internal static string Encode(
        byte[] token, string dimmerUfrag, string dimmerPwd, string phoneUfrag, string phonePwd, byte[] fingerprint,
        IReadOnlyList<Candidate> candidates)
    {
        var bytes = new List<byte> { Version };
        bytes.AddRange(token);
        foreach (var text in new[] { dimmerUfrag, dimmerPwd, phoneUfrag, phonePwd })
        {
            var ascii = Encoding.ASCII.GetBytes(text);
            bytes.Add(checked((byte)ascii.Length));
            bytes.AddRange(ascii);
        }

        bytes.AddRange(fingerprint);
        var ipv4 = candidates.Where(c => c.Address.AddressFamily == AddressFamily.InterNetwork).Take(255).ToList();
        bytes.Add((byte)ipv4.Count);
        foreach (var c in ipv4)
        {
            bytes.AddRange(c.Address.GetAddressBytes());
            bytes.Add((byte)(c.Port >> 8));
            bytes.Add((byte)c.Port);
        }

        return ToBase64Url(bytes.ToArray());
    }

    /// <summary>The recorder's URL with the pairing in its fragment.</summary>
    public static string Url(string baseUrl, Pairing pairing, IReadOnlyList<Candidate> candidates) =>
        $"{baseUrl}#{Encode(pairing, candidates)}";

    /// <summary>What the recorder decodes from a fragment; for tests and checks.</summary>
    public sealed record Decoded(
        byte[] Token,
        string DimmerUfrag,
        string DimmerPwd,
        string PhoneUfrag,
        string PhonePwd,
        byte[] Fingerprint,
        IReadOnlyList<Candidate> Candidates);

    public static Decoded Decode(string fragment)
    {
        var bytes = FromBase64Url(fragment);
        int offset = 0;
        byte[] Take(int n)
        {
            if (offset + n > bytes.Length) throw new FormatException("The pairing code is too short.");
            var slice = bytes[offset..(offset + n)];
            offset += n;
            return slice;
        }

        string Text() => Encoding.ASCII.GetString(Take(Take(1)[0]));

        byte version = Take(1)[0];
        if (version != Version) throw new FormatException($"The pairing code has version {version}, not {Version}.");
        var token = Take(Pairing.TokenLength);
        var dimmerUfrag = Text();
        var dimmerPwd = Text();
        var phoneUfrag = Text();
        var phonePwd = Text();
        var fingerprint = Take(32);
        int count = Take(1)[0];
        var candidates = new List<Candidate>(count);
        for (int i = 0; i < count; i++)
        {
            var c = Take(6);
            candidates.Add(new Candidate(new IPAddress(c[..4]), (c[4] << 8) | c[5]));
        }

        return new Decoded(token, dimmerUfrag, dimmerPwd, phoneUfrag, phonePwd, fingerprint, candidates);
    }

    public static string ToBase64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] FromBase64Url(string text)
    {
        var base64 = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(base64 + new string('=', (4 - base64.Length % 4) % 4));
    }
}
