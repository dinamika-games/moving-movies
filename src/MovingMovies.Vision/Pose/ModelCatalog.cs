namespace MovingMovies.Vision.Pose;

public sealed record ModelInfo(string Id, string Description);

/// <summary>
/// The pose models shipped with the app (committed with Git LFS in <c>models/</c> and copied
/// next to the executable). Nothing is ever downloaded: the app must work offline.
/// </summary>
public static class ModelCatalog
{
    public static readonly ModelInfo RtmoT = new("rtmo-t", "RTMO-t (416×416, fastest)");
    public static readonly ModelInfo RtmoS = new("rtmo-s", "RTMO-s (640×640, more accurate)");

    /// <summary>The person detectors to choose from.</summary>
    public static IReadOnlyList<ModelInfo> All { get; } = [RtmoT, RtmoS];

    /// <summary>The top-down tracker that follows each detected person on every frame.</summary>
    public static readonly ModelInfo RtmPoseT = new("rtmpose-t", "RTMPose-t (256×192, follows each person)");

    public static ModelInfo Find(string id) =>
        All.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)) ?? RtmoT;

    public static string ModelPath(string modelsDir, ModelInfo model) => Path.Combine(modelsDir, model.Id + ".onnx");

    /// <summary>
    /// Models shipped with the app: next to the executable, or, in a macOS app bundle, in
    /// <c>Contents/Resources/models</c> (Contents/MacOS holds only code, which is signed).
    /// </summary>
    public static string BundledDir
    {
        get
        {
            string beside = Path.Combine(AppContext.BaseDirectory, "models");
            string resources = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "models"));
            return !Directory.Exists(beside) && Directory.Exists(resources) ? resources : beside;
        }
    }

    /// <summary>
    /// True if the file exists and is a real model, not a Git LFS pointer (a small text file
    /// left behind when the repository was cloned without LFS).
    /// </summary>
    public static bool IsUsableModelFile(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < 1024 * 1024) return false;
        Span<byte> head = stackalloc byte[24];
        using var fs = info.OpenRead();
        int n = fs.Read(head);
        return !System.Text.Encoding.ASCII.GetString(head[..n]).StartsWith("version https://git-lfs", StringComparison.Ordinal);
    }

    /// <summary>Returns the path of the bundled model, or throws with a hint how to fix it.</summary>
    public static string Resolve(ModelInfo model)
    {
        var path = ModelPath(BundledDir, model);
        if (IsUsableModelFile(path)) return path;
        throw new FileNotFoundException(File.Exists(path)
            ? $"{model.Id}.onnx is only a Git LFS pointer; run `git lfs pull` and rebuild."
            : $"{model.Id}.onnx is missing next to the executable (expected in {BundledDir}).", path);
    }
}
