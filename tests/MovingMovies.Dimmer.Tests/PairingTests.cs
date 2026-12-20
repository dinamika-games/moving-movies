using System.Net;
using System.Text.RegularExpressions;
using MovingMovies.Dimmer.Pairing;

namespace MovingMovies.Dimmer.Tests;

public class PairingTests
{
    private static readonly Candidate[] Candidates =
    [
        new(IPAddress.Parse("192.168.1.6"), 50000),
        new(IPAddress.Parse("10.0.0.2"), 50000),
    ];

    /// <summary>
    /// Made by the spike's encoder (experimental/dimmer/pairing.mjs on the experimental branch)
    /// from the values below. The recorder's tests (web/recorder/test/pairing.test.js) decode it.
    /// </summary>
    private const string SpikeFragment =
        "AQABAgMEBQYHCAkKCwwNDg8IZFVmcmFnMDEYZGltbWVyUGFzc3dvcmQwMTIzNDU2Nzg5CHBVZnJhZzAxGHBob25lUGFzc3dvcmQwMTIzNDU2Nzg5MKurq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urAsCoAQbDUAoAAALDUA";

    [Fact]
    public void Encodes_like_the_spike()
    {
        var fragment = PairingCode.Encode(
            Enumerable.Range(0, 16).Select(i => (byte)i).ToArray(),
            "dUfrag01", "dimmerPassword0123456789", "pUfrag01", "phonePassword01234567890",
            Enumerable.Repeat((byte)0xab, 32).ToArray(),
            Candidates);
        Assert.Equal(SpikeFragment, fragment);
    }

    [Fact]
    public void Decodes_what_it_encodes()
    {
        var pairing = Pairing.Pairing.Create();
        var decoded = PairingCode.Decode(PairingCode.Encode(pairing, Candidates));
        Assert.Equal(pairing.Token, decoded.Token);
        Assert.Equal(pairing.DimmerUfrag, decoded.DimmerUfrag);
        Assert.Equal(pairing.DimmerPwd, decoded.DimmerPwd);
        Assert.Equal(pairing.PhoneUfrag, decoded.PhoneUfrag);
        Assert.Equal(pairing.PhonePwd, decoded.PhonePwd);
        Assert.Equal(pairing.Fingerprint, decoded.Fingerprint);
        Assert.Equal(Candidates, decoded.Candidates);
    }

    [Fact]
    public void Url_puts_the_pairing_into_the_fragment()
    {
        var pairing = Pairing.Pairing.Create();
        var url = PairingCode.Url("https://example.org/recorder/v1/", pairing, Candidates);
        Assert.StartsWith("https://example.org/recorder/v1/#", url);
        // Short enough for a QR code that can be scanned from the sofa, and safe in a URL.
        Assert.InRange(url.Length, 100, 250);
        Assert.Matches("^[A-Za-z0-9_-]+$", url.Split('#')[1]);
    }

    [Fact]
    public void Same_version_as_the_recorder()
    {
        // NOTE: The recorder is in the repository, next to the tests (not in their output).
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MovingMovies.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var protocol = File.ReadAllText(Path.Combine(dir.FullName, "web", "recorder", "protocol.js"));
        // NOTE: On Windows, git may check the file out with CRLF line endings.
        var match = Regex.Match(protocol, @"^export const PROTOCOL_VERSION = (\d+);\r?$", RegexOptions.Multiline);
        Assert.True(match.Success, "No PROTOCOL_VERSION in web/recorder/protocol.js");
        Assert.Equal(PairingCode.Version.ToString(), match.Groups[1].Value);
        Assert.EndsWith($"/recorder/v{PairingCode.Version}/", PairingCode.DefaultBaseUrl);
    }

    [Fact]
    public void New_pairings_differ()
    {
        var a = Pairing.Pairing.Create();
        var b = Pairing.Pairing.Create();
        Assert.NotEqual(a.Token, b.Token);
        Assert.NotEqual(a.DimmerPwd, b.DimmerPwd);
        Assert.NotEqual(a.Fingerprint, b.Fingerprint);
        Assert.Matches("^[A-Za-z0-9]{8}$", a.PhoneUfrag);
        Assert.Matches("^[A-Za-z0-9]{24}$", a.PhonePwd);
    }

    [Fact]
    public void Accepts_only_its_token()
    {
        var pairing = Pairing.Pairing.Create();
        Assert.True(pairing.Accepts(pairing.TokenText));
        Assert.False(pairing.Accepts(Pairing.Pairing.Create().TokenText));
        Assert.False(pairing.Accepts(null));
        Assert.False(pairing.Accepts(""));
        Assert.False(pairing.Accepts("not base64 !"));
        Assert.False(pairing.Accepts(pairing.TokenText[..10]));
    }
}
