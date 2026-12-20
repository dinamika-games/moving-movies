using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MovingMovies.Dimmer.Pairing;

/// <summary>
/// Everything the dimmer and the phone share to connect without a signaling server: the ICE
/// credentials of both sides, the dimmer's DTLS certificate, and the token with which the phone
/// proves itself. The phone gets it from the URL fragment (see <see cref="PairingCode"/>).
/// </summary>
/// <remarks>
/// A pairing is saved (<see cref="PairingStore"/>) and stays good until the user pairs again, so
/// that after a restart (or a crash) the dimmer listens with the same secrets, the same
/// certificate and on the same port, and the phone can connect again with the same URL.
/// </remarks>
public sealed record Pairing(
    byte[] Token,
    string DimmerUfrag,
    string DimmerPwd,
    string PhoneUfrag,
    string PhonePwd,
    string CertificatePem,
    string KeyPem)
{
    public const int TokenLength = 16;

    /// <summary>The token as the phone sends it in its hello (base64url, no padding).</summary>
    [JsonIgnore]
    public string TokenText => PairingCode.ToBase64Url(Token);

    /// <summary>SHA-256 of the certificate (DER), as the phone checks it during the DTLS handshake.</summary>
    [JsonIgnore]
    public byte[] Fingerprint
    {
        get
        {
            using var certificate = X509Certificate2.CreateFromPem(CertificatePem);
            return SHA256.HashData(certificate.RawData);
        }
    }

    /// <summary>New secrets and a new self-signed certificate (ECDSA P-256, as browsers use).</summary>
    public static Pairing Create()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Moving Movies Dimmer", key, HashAlgorithmName.SHA256);
        var now = DateTimeOffset.UtcNow;
        // NOTE: The phone checks only the fingerprint, not the dates; the long validity keeps a
        // saved pairing usable.
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(20));
        return new Pairing(
            RandomNumberGenerator.GetBytes(TokenLength),
            RandomIceString(8),
            RandomIceString(24),
            RandomIceString(8),
            RandomIceString(24),
            certificate.ExportCertificatePem(),
            key.ExportPkcs8PrivateKeyPem());
    }

    /// <summary>Whether <paramref name="token"/> (from the phone's hello) is ours, in constant time.</summary>
    public bool Accepts(string? token)
    {
        if (token is null) return false;
        byte[] given;
        try
        {
            given = PairingCode.FromBase64Url(token);
        }
        catch (FormatException)
        {
            return false;
        }

        return given.Length == Token.Length && CryptographicOperations.FixedTimeEquals(given, Token);
    }

    // NOTE: ICE allows only letters, digits, "+" and "/" in the credentials.
    private static string RandomIceString(int length)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        return RandomNumberGenerator.GetString(alphabet, length);
    }
}

/// <summary>An address where the phone can reach the dimmer (a host candidate).</summary>
public readonly record struct Candidate(IPAddress Address, int Port)
{
    public override string ToString() => $"{Address}:{Port}";
}

/// <summary>Saves the last pairing, so that the dimmer resumes it after a restart.</summary>
public sealed class PairingStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public string Path { get; } = path;

    public Pairing? Load()
    {
        if (!File.Exists(Path)) return null;
        try
        {
            var pairing = JsonSerializer.Deserialize<Pairing>(File.ReadAllText(Path), Options);
            // Throws if the certificate is broken.
            _ = pairing?.Fingerprint;
            return pairing is { Token.Length: Pairing.TokenLength } ? pairing : null;
        }
        catch (Exception e) when (e is JsonException or CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    public void Save(Pairing pairing)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!);
        var temp = Path + ".tmp";
        // NOTE: The file holds the certificate's private key and the token: only the user may read it.
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(temp, options))
        {
            JsonSerializer.Serialize(stream, pairing, Options);
        }

        File.Move(temp, Path, overwrite: true);
    }

    public void Delete()
    {
        if (File.Exists(Path)) File.Delete(Path);
    }
}
