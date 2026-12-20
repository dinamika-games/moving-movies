using System.Net;
using System.Runtime.Versioning;
using MovingMovies.Dimmer.Pairing;

namespace MovingMovies.Dimmer.Tests;

public sealed class PairingStoreTests : IDisposable
{
    private static readonly Candidate[] Candidates = [new(IPAddress.Parse("192.168.1.6"), 50000)];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"mm-pairing-{Guid.NewGuid():N}");

    private string FilePath => Path.Combine(_dir, "dimmer-pairing.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Pairs_once_then_resumes()
    {
        Pairing.Pairing first;
        using (var store = PairingStore.Open(FilePath))
        {
            var (pairing, resumed, note) = store.LoadOrCreate();
            Assert.False(resumed);
            Assert.Null(note);
            first = pairing;
        }

        using (var store = PairingStore.Open(FilePath))
        {
            var (pairing, resumed, _) = store.LoadOrCreate();
            Assert.True(resumed);
            Assert.Equal(first.Token, pairing.Token);
            Assert.Equal(first.CertificatePem, pairing.CertificatePem);
            Assert.Equal(first.KeyPem, pairing.KeyPem);
            // The same link: the phone connects again without scanning.
            Assert.Equal(PairingCode.Encode(first, Candidates), PairingCode.Encode(pairing, Candidates));
        }
    }

    [Fact]
    public void A_new_pairing_replaces_the_saved_one()
    {
        using var store = PairingStore.Open(FilePath);
        var (first, _, _) = store.LoadOrCreate();
        var (second, resumed, _) = store.LoadOrCreate(forceNew: true);
        Assert.False(resumed);
        Assert.NotEqual(first.Token, second.Token);
        Assert.Equal(second.Token, store.Load()!.Token);
    }

    [Fact]
    public void Only_one_dimmer_holds_the_pairing()
    {
        using (PairingStore.Open(FilePath))
        {
            Assert.Throws<PairingStoreLockedException>(() => PairingStore.Open(FilePath));
        }

        // Free again once the first one is gone.
        using var again = PairingStore.Open(FilePath);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Is_readable_only_by_the_user()
    {
        if (OperatingSystem.IsWindows()) Assert.Skip("Unix file modes");
        using var store = PairingStore.Open(FilePath);
        store.LoadOrCreate();
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(FilePath));
        store.LoadOrCreate(forceNew: true);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(FilePath));
    }

    [Fact]
    public void A_save_that_crashed_halfway_leaves_the_old_pairing()
    {
        Pairing.Pairing saved;
        using (var store = PairingStore.Open(FilePath))
        {
            saved = store.LoadOrCreate().Pairing;
        }

        // What a crash during Save leaves behind: half a temporary file next to the pairing.
        var leftover = $"{FilePath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(leftover, "{\"Token\":\"AAEC");

        using (var store = PairingStore.Open(FilePath))
        {
            Assert.False(File.Exists(leftover));
            var (pairing, resumed, _) = store.LoadOrCreate();
            Assert.True(resumed);
            Assert.Equal(saved.Token, pairing.Token);
        }

        Assert.Equal([FilePath, FilePath + ".lock"], Directory.GetFiles(_dir).Order());
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("""{"Token":"AAEC","DimmerUfrag":"a","DimmerPwd":"b","PhoneUfrag":"c","PhonePwd":"d","CertificatePem":"x","KeyPem":"y"}""")]
    public void A_broken_pairing_is_kept_aside_and_replaced(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, content);
        using var store = PairingStore.Open(FilePath);
        var (pairing, resumed, note) = store.LoadOrCreate();
        Assert.False(resumed);
        Assert.NotNull(note);
        Assert.Equal(content, File.ReadAllText(FilePath + ".broken"));
        Assert.Equal(pairing.Token, store.Load()!.Token);
    }
}
