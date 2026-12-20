using MovingMovies.Core.Pose;
using MovingMovies.Vision.Pose;

namespace MovingMovies.Vision.Tests;

public class BundledModelTests
{
    public static TheoryData<string> Models => new(ModelCatalog.All.Select(m => m.Id));

    [Theory]
    [MemberData(nameof(Models))]
    public void BundledModelLoadsAndRuns(string id)
    {
        var model = ModelCatalog.Find(id);
        var path = ModelCatalog.ModelPath(ModelCatalog.BundledDir, model);
        Assert.True(ModelCatalog.IsUsableModelFile(path),
            $"{path} is missing or a Git LFS pointer – run `git lfs pull`.");

        using var estimator = new RtmoEstimator(path);
        Assert.Equal(id == "rtmo-t" ? 416 : 640, estimator.InputWidth);

        // A uniform grey frame contains nobody.
        var frame = BgrFrame.Create(640, 480);
        Array.Fill(frame.Data, (byte)128);
        Assert.Empty(estimator.Estimate(frame));
    }

    [Fact]
    public void LfsPointerIsNotAUsableModel()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pointer-{Guid.NewGuid():N}.onnx");
        File.WriteAllText(path, "version https://git-lfs.github.com/spec/v1\noid sha256:abc\nsize 27342008\n");
        try
        {
            Assert.False(ModelCatalog.IsUsableModelFile(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
