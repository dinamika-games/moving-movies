using System.Security.Cryptography;
using System.Text.Json;

namespace MovingMovies.Dimmer.Pairing;

/// <summary>Another dimmer of this user runs already and holds the pairing.</summary>
public sealed class PairingStoreLockedException(string path)
    : IOException($"Another Moving Movies Dimmer is running already (it holds {path}).");

/// <summary>
/// Keeps the last pairing on disk (<c>dimmer-pairing.json</c>), so that after a restart or a
/// crash the dimmer resumes it, and the phone connects again with the same link.
/// </summary>
/// <remarks>
/// <para><b>One dimmer at a time.</b> <see cref="Open"/> takes an exclusive lock
/// (<c>dimmer-pairing.json.lock</c>) for as long as the store is open. A second dimmer fails to
/// open it, instead of making its own pairing and overwriting the first one's. The operating
/// system drops the lock when the process ends, crashed or not.</para>
/// <para><b>Atomic.</b> <see cref="Save"/> writes a new temporary file next to the pairing,
/// flushes it to the disk, and only then renames it over the old one. Whenever the dimmer
/// crashes (or the power fails), the file holds either the old pairing or the new one, never
/// half of one.</para>
/// <para><b>Private.</b> The file holds the certificate's private key and the token. On Linux
/// and macOS it is created readable only by the user (0600); on Windows it lives in the user's
/// own %APPDATA%.</para>
/// </remarks>
public sealed class PairingStore : IDisposable
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly FileStream _lock;

    public string Path { get; }

    private PairingStore(string path, FileStream lockFile)
    {
        Path = path;
        _lock = lockFile;
    }

    /// <summary>Opens the store and locks it. Throws <see cref="PairingStoreLockedException"/> if another dimmer has it.</summary>
    public static PairingStore Open(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        FileStream lockFile;
        try
        {
            // NOTE: FileShare.None is a real lock on Windows, and an flock(LOCK_EX) on Linux and macOS.
            lockFile = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException e) when (e is not FileNotFoundException and not DirectoryNotFoundException)
        {
            throw new PairingStoreLockedException(path);
        }

        var store = new PairingStore(path, lockFile);
        store.RemoveLeftovers();
        return store;
    }

    /// <summary>
    /// The saved pairing, or a new one (saved before it is returned) if there is none, if it is
    /// unreadable (kept as <c>.broken</c>), or if <paramref name="forceNew"/>.
    /// </summary>
    public (Pairing Pairing, bool Resumed, string? Note) LoadOrCreate(bool forceNew = false)
    {
        string? note = null;
        if (!forceNew)
        {
            try
            {
                if (Load() is { } saved) return (saved, true, null);
            }
            catch (InvalidDataException e)
            {
                var broken = Path + ".broken";
                File.Move(Path, broken, overwrite: true);
                note = $"the saved pairing was unreadable ({e.Message}); kept it as {broken}";
            }
        }

        var pairing = Pairing.Create();
        Save(pairing);
        return (pairing, false, note);
    }

    /// <summary>The saved pairing; null if there is none. Throws <see cref="InvalidDataException"/> if it is unreadable.</summary>
    public Pairing? Load()
    {
        if (!File.Exists(Path)) return null;
        try
        {
            var pairing = JsonSerializer.Deserialize<Pairing>(File.ReadAllBytes(Path), Options)
                ?? throw new InvalidDataException("empty");
            if (pairing.Token is not { Length: Pairing.TokenLength }) throw new InvalidDataException("bad token");
            // Throws if the certificate is broken.
            _ = pairing.Fingerprint;
            return pairing;
        }
        catch (Exception e) when (e is JsonException or CryptographicException or ArgumentException or NullReferenceException)
        {
            throw new InvalidDataException(e.Message, e);
        }
    }

    /// <summary>Replaces the saved pairing, atomically.</summary>
    public void Save(Pairing pairing)
    {
        var temp = $"{Path}.{Guid.NewGuid():N}.tmp";
        try
        {
            // NOTE: CreateNew, so that the mode below applies: it is only set when a file is created.
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, options))
            {
                JsonSerializer.Serialize(stream, pairing, Options);
                stream.Flush(flushToDisk: true);
            }

            // NOTE: A rename within a directory is atomic (rename(2); MoveFileEx on Windows).
            File.Move(temp, Path, overwrite: true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    /// <summary>Forgets the pairing: the next <see cref="LoadOrCreate"/> makes a new one.</summary>
    public void Delete() => File.Delete(Path);

    /// <summary>Temporary files of a save that crashed halfway.</summary>
    private void RemoveLeftovers()
    {
        var directory = System.IO.Path.GetDirectoryName(Path)!;
        foreach (var temp in Directory.EnumerateFiles(directory, System.IO.Path.GetFileName(Path) + ".*.tmp"))
        {
            try
            {
                File.Delete(temp);
            }
            catch (IOException)
            {
                // Not ours to worry about.
            }
        }
    }

    public void Dispose() => _lock.Dispose();
}
